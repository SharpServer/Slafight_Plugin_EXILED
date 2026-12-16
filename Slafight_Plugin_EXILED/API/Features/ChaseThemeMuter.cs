using System.Collections.Generic;
using System.Linq;
using AdminToys;
using Exiled.API.Features;
using Exiled.API.Features.Toys;
using MEC;
using PlayerRoles;
using PlayerRoles.FirstPersonControl;
using PlayerRoles.PlayableScps.Scp096;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.CustomEffects;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;

using ServerHandlers = Exiled.Events.Handlers.Server;

namespace Slafight_Plugin_EXILED.API.Features;

/// <summary>
/// 指定したプレイヤーのクライアントだけ、SCP のチェイス曲を鳴らなくします。付け外しは <see cref="ChaseThemeMute"/> を使ってください。
/// </summary>
/// <remarks>
/// チェイス曲はクライアントが <c>Physics.Linecast</c> で決め、サーバーから直接は止められません
/// (<c>ChaseThemeSoundtrack.IsMuteable</c> は false で、SoundtrackMute も効きません)。ただし判定は必ず SCP の中心を通ります。
/// 通常の SCP は「カメラ → 中心」(<c>FpcStandardChaseThemeProvider</c>)、173 は「中心 → 参照点」
/// (<c>Scp173ObserversTracker.CheckLineOfSight</c>) です。
/// そこで SCP の中心に、描画されず当たり判定だけを持つ一辺 14cm の中空の箱を埋めます。内側から出る線も切るため中空です。
/// 体の中に収まるので移動も射撃も妨げず、当たり判定はサーバーでは切り、箱そのものも対象者のクライアントにしか送りません。<br/>
/// 例外は SCP-096 の標的で、視線と無関係に鳴ります。こちらは標的リストの送り方で止めます (<c>ChaseThemeMutePatch</c>)。
/// </remarks>
public sealed class ChaseThemeMuter : EventHandlerBase
{
    private const float HalfSize = 0.07f;
    private const float WallThickness = 0.02f;

    /// <summary>サーバー側の当たりを切り終えるまで置いておく場所。SCP 自身の CharacterController を押さないため。</summary>
    private static readonly Vector3 ArmingOffset = Vector3.down * 4000f;

    private static readonly HashSet<uint> MutedNetIds = [];
    private static readonly Dictionary<uint, List<Primitive>> CoresByScp = [];

    public static bool IsMuted(Player player) => IsMuted(player?.ReferenceHub);

    internal static bool IsMuted(ReferenceHub hub) => hub != null && MutedNetIds.Contains(hub.netId);

    internal static void Mute(uint netId)
    {
        if (netId == 0 || !MutedNetIds.Add(netId))
            return;

        foreach (ReferenceHub hub in ReferenceHub.AllHubs.ToArray())
            EnsureCore(hub);

        RefreshVisibility();
        ResendTargets();
    }

    internal static void Unmute(uint netId)
    {
        if (!MutedNetIds.Remove(netId))
            return;

        if (MutedNetIds.Count == 0)
            ClearCores();
        else
            RefreshVisibility();

        ResendTargets();
    }

    /// <summary>すでに SCP-096 の標的になっている人にも、付け外しをすぐ反映する。</summary>
    private static void ResendTargets()
    {
        foreach (ReferenceHub hub in ReferenceHub.AllHubs)
        {
            if (hub.roleManager.CurrentRole is Scp096Role role && role.SubroutineModule.TryGetSubroutine(out Scp096TargetsTracker tracker))
                tracker._sendTargetsNextFrame = true;
        }
    }

    public override void RegisterEvents()
    {
        PlayerRoleManager.OnRoleChanged += OnRoleChanged;
        ReferenceHub.OnPlayerRemoved += OnPlayerRemoved;
        ServerHandlers.RestartingRound += Reset;

        base.RegisterEvents();
    }

    public override void UnregisterEvents()
    {
        ServerHandlers.RestartingRound -= Reset;
        ReferenceHub.OnPlayerRemoved -= OnPlayerRemoved;
        PlayerRoleManager.OnRoleChanged -= OnRoleChanged;
        Reset();

        base.UnregisterEvents();
    }

    private static void Reset()
    {
        MutedNetIds.Clear();
        ClearCores();
    }

    private static void OnPlayerRemoved(ReferenceHub hub)
    {
        MutedNetIds.Remove(hub.netId);
        RemoveCore(hub.netId);
    }

    private static void OnRoleChanged(ReferenceHub hub, PlayerRoleBase previous, PlayerRoleBase current)
    {
        if (current is not IFpcRole || current.Team != Team.SCPs)
            RemoveCore(hub.netId);
        else if (MutedNetIds.Count > 0)
            EnsureCore(hub);
    }

    private static void EnsureCore(ReferenceHub hub)
    {
        if (hub == null || hub.netId == 0 || CoresByScp.ContainsKey(hub.netId) ||
            hub.roleManager.CurrentRole is not IFpcRole || hub.GetTeam() != Team.SCPs)
            return;

        var walls = new List<Primitive>(6);
        for (int axis = 0; axis < 3; axis++)
        {
            for (int sign = -1; sign <= 1; sign += 2)
            {
                Vector3 scale = Vector3.one * (HalfSize * 2f);
                scale[axis] = WallThickness;
                Primitive wall = Primitive.Create(
                    parent: hub.transform,
                    position: ArmingOffset + WallOffset(axis, sign),
                    rotation: Quaternion.identity,
                    scale: scale,
                    type: PrimitiveToyType.Cube,
                    flags: PrimitiveFlags.Collidable,
                    color: Color.clear,
                    spawn: true);
                wall.Base.netIdentity.InitShowState(new NetworkShowState { VisibilityPredicate = IsMuted });
                walls.Add(wall);
            }
        }

        CoresByScp[hub.netId] = walls;
        Timing.RunCoroutine(Arm(walls));
    }

    private static Vector3 WallOffset(int axis, int sign)
    {
        Vector3 offset = Vector3.zero;
        offset[axis] = sign * HalfSize;
        return offset;
    }

    /// <summary>コライダーは Start で作られるので、数フレームかけてサーバー側だけ切ってから体の中へ移します。</summary>
    private static IEnumerator<float> Arm(List<Primitive> walls)
    {
        for (int frame = 0; frame < 3; frame++)
        {
            yield return Timing.WaitForOneFrame;
            foreach (Primitive wall in walls)
                DisableServerCollider(wall);
        }

        for (int i = 0; i < walls.Count; i++)
        {
            if (walls[i]?.Base != null)
                walls[i].Base.transform.localPosition = WallOffset(i / 2, i % 2 == 0 ? -1 : 1);
        }

        yield return Timing.WaitForSeconds(0.2f);

        // 親に付いて動くだけなので、以後の位置同期は要らない。
        foreach (Primitive wall in walls)
        {
            if (wall?.Base != null)
                wall.Base.NetworkIsStatic = true;
        }
    }

    private static void DisableServerCollider(Primitive wall)
    {
        if (wall?.Base == null)
            return;

        foreach (Collider collider in wall.Base.GetComponents<Collider>())
            collider.enabled = false;
    }

    private static void RefreshVisibility()
    {
        foreach (List<Primitive> walls in CoresByScp.Values)
        {
            foreach (Primitive wall in walls)
            {
                if (wall?.Base != null)
                    wall.Base.netIdentity.ApplyShowState();
            }
        }
    }

    private static void RemoveCore(uint netId)
    {
        if (!CoresByScp.TryGetValue(netId, out List<Primitive> walls))
            return;

        CoresByScp.Remove(netId);
        foreach (Primitive wall in walls)
        {
            if (wall?.Base == null)
                continue;

            wall.Base.netIdentity.RemoveShowState();
            wall.Destroy();
        }
    }

    private static void ClearCores()
    {
        foreach (uint netId in CoresByScp.Keys.ToArray())
            RemoveCore(netId);
    }
}
