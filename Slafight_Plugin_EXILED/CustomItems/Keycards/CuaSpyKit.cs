using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Exiled.API.Enums;
using Exiled.API.Extensions;
using Exiled.API.Features;
using Exiled.Events.EventArgs.Player;
using LabApi.Events.Arguments.PlayerEvents;
using MEC;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Enums;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Enums;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.CustomRoles.ChaosInsurgents;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;

using PlayerHandlers = Exiled.Events.Handlers.Player;
using ServerHandlers = Exiled.Events.Handlers.Server;

namespace Slafight_Plugin_EXILED.CustomItems.Keycards;

/// <summary>
/// カオス潜入諜報員 (Chaos Undercover Agent) が持つ潜入任務用変装セットです。
/// T キー（投擲操作）で変装先を切り替え、I キー（カード確認）で変装を実行します。
/// </summary>
public sealed class CuaSpyKit : CustomKeycard
{
    private const float AppearanceSyncInterval = 5f;
    private const float MenuHintStartDelay = 1.5f;
    private const float MenuHintRefreshInterval = 1f;
    private const float HintDuration = 2.5f;
    private const string UndisguisedCustomInfoFallback = "Chaos Insurgency Undercover Agent";

    private static readonly Regex RichTextTagRegex = new("<.*?>", RegexOptions.Compiled);

    private readonly record struct SpyInfo(RoleTypeId RoleTypeId, string RoleName, bool IsDisguise);

    private static readonly SpyInfo[] Infos =
    [
        new(RoleTypeId.ChaosConscript, $"<color={ServerColors.Green}>変装を解除</color>", IsDisguise: false),
        new(RoleTypeId.ClassD, $"<color={ServerColors.Pumpkin}>Class-D Personnel</color>", IsDisguise: true),
        new(RoleTypeId.Scientist, $"<color={ServerColors.Yellow}>Scientist Personnel</color>", IsDisguise: true),
    ];

    private static readonly Dictionary<uint, RoleTypeId> ActiveDisguises = new();
    private static readonly HashSet<uint> ControlledAppearances = new();

    private int selectedIndex;
    private uint morphedNetId;
    private float suppressMenuHintUntil;
    private CoroutineHandle menuDelayCoroutine;
    private CoroutineHandle menuLoopCoroutine;
    private CoroutineHandle appearanceSyncCoroutine;

    public override string Name => "CUA式スパイキット";
    public override string Description =>
        "カオスの潜入工作員が持つ、潜入任務用変装セット。\n" +
        "Tキーで変装先を切り替え、Iキーで変装を実行できる\n" +
        "※カオスの一部の工作員のみが使用可能です";
    public override Rarity Rarity => Rarity.Rare;

    protected override CustomKeycardType KeycardType => CustomKeycardType.Site02;
    protected override string Label => "SITE-02 STAFF";
    protected override Color32? LabelColor => new(230, 235, 240, 255);
    protected override Color32? TintColor => new(76, 94, 108, 255);
    protected override Color32? PermissionsColor => new(0, 0, 0, 255);
    protected override KeycardPermissions Permissions => KeycardPermissions.None;

    /// <summary>
    /// 指定プレイヤーの外観がこのスパイキットによって切り替えられた（または解除された）後かを返します。
    /// </summary>
    internal static bool HasControlledAppearance(Player player)
        => player.IsSafePlayer() && ControlledAppearances.Contains(player.GetNetId());

    /// <summary>
    /// 指定プレイヤーがスパイキットで変装中なら、その変装先ロールを返します。
    /// </summary>
    internal static bool TryGetActiveDisguise(Player player, out RoleTypeId disguiseRole)
    {
        disguiseRole = RoleTypeId.None;
        return player.IsSafePlayer() && ActiveDisguises.TryGetValue(player.GetNetId(), out disguiseRole);
    }

    internal static void ClearPlayerState(uint netId)
    {
        if (netId == 0)
            return;

        ActiveDisguises.Remove(netId);
        ControlledAppearances.Remove(netId);
    }

    protected override void RegisterEvents()
    {
        PlayerHandlers.Handcuffing += OnHandcuffing;
        PlayerHandlers.Left += OnPlayerLeft;
        ServerHandlers.RestartingRound += OnRestartingRound;
        StartAppearanceSyncLoop();
        base.RegisterEvents();
    }

    protected override void UnregisterEvents()
    {
        PlayerHandlers.Handcuffing -= OnHandcuffing;
        PlayerHandlers.Left -= OnPlayerLeft;
        ServerHandlers.RestartingRound -= OnRestartingRound;
        StopMenuHintCoroutines();
        StopAppearanceSyncLoop();

        if (morphedNetId != 0)
        {
            ClearPlayerState(morphedNetId);
            morphedNetId = 0;
        }

        base.UnregisterEvents();
    }

    protected override void OnTrackingStopped()
    {
        selectedIndex = 0;
        suppressMenuHintUntil = 0f;
        StopMenuHintCoroutines();
        StopAppearanceSyncLoop();
        base.OnTrackingStopped();
    }

    protected override void OnPickupCompleted(PlayerPickedUpItemEventArgs ev)
    {
        selectedIndex = 0;
        base.OnPickupCompleted(ev);
    }

    protected override void OnSelected(PlayerChangedItemEventArgs ev)
    {
        base.OnSelected(ev);

        Player player = Player.Get(ev.Player.ReferenceHub);
        if (!IsUndercoverAgent(player))
            return;

        StartMenuHintDelayed(player.GetNetId());
    }

    protected override void OnDeselected(PlayerChangedItemEventArgs ev)
    {
        StopMenuHintCoroutines();
        base.OnDeselected(ev);
    }

    protected override void OnDropStarting(PlayerDroppingItemEventArgs ev)
    {
        Player player = Player.Get(ev.Player.ReferenceHub);
        if (!IsUndercoverAgent(player))
        {
            base.OnDropStarting(ev);
            return;
        }

        if (!ev.Throw)
        {
            StopMenuHintCoroutines();
            Morph(player, Infos[0]);
            base.OnDropStarting(ev);
            return;
        }

        ev.IsAllowed = false;
        selectedIndex = (selectedIndex + 1) % Infos.Length;
        suppressMenuHintUntil = 0f;
        ShowMenuHint(player);
    }

    protected override void OnKeycardInspectionStarting(PlayerInspectingKeycardEventArgs ev)
    {
        Player player = Player.Get(ev.Player.ReferenceHub);
        if (!IsUndercoverAgent(player))
        {
            base.OnKeycardInspectionStarting(ev);
            return;
        }

        ev.IsAllowed = false;
        Morph(player, Infos[selectedIndex]);
    }

    protected override void OnOwnerDying(PlayerDyingEventArgs ev)
    {
        StopMenuHintCoroutines();

        uint netId = ev.Player?.ReferenceHub?.netId ?? 0;
        if (netId != 0)
        {
            ClearPlayerState(netId);
            if (morphedNetId == netId)
                morphedNetId = 0;
        }

        base.OnOwnerDying(ev);
    }

    private void OnHandcuffing(HandcuffingEventArgs ev)
    {
        if (!ev.IsAllowed)
            return;

        Player owner = Owner;
        if (!IsUndercoverAgent(owner))
            return;

        if (ev.Player == owner || ev.Target == owner)
            Morph(owner, Infos[0]);
    }

    private void OnPlayerLeft(LeftEventArgs ev)
    {
        if (ev.Player == null)
            return;

        uint netId = ev.Player.GetNetId();
        ClearPlayerState(netId);

        if (morphedNetId == netId)
            morphedNetId = 0;
    }

    private void OnRestartingRound()
    {
        ActiveDisguises.Clear();
        ControlledAppearances.Clear();
        morphedNetId = 0;
        selectedIndex = 0;
        suppressMenuHintUntil = 0f;
        StopMenuHintCoroutines();
        StopAppearanceSyncLoop();
    }

    private void Morph(Player player, SpyInfo spyInfo)
    {
        if (!IsUndercoverAgent(player))
            return;

        uint netId = player.GetNetId();
        if (netId == 0)
            return;

        RoleTypeId targetRole = spyInfo.IsDisguise
            ? spyInfo.RoleTypeId
            : (player.Role.Team == Team.ChaosInsurgency ? player.Role.Type : spyInfo.RoleTypeId);

        player.SetAppearance(targetRole, showIntroScreen: false, skipJump: true, includeSelf: true);
        ControlledAppearances.Add(netId);
        morphedNetId = netId;
        suppressMenuHintUntil = Time.time + HintDuration;

        CustomRole role = CustomRole.Of(player);
        if (spyInfo.IsDisguise)
        {
            ActiveDisguises[netId] = targetRole;
            string cleanRoleName = StripRichText(targetRole.GetFullName());
            CustomInfoDisplay.Apply(player, cleanRoleName, role?.CustomInfoOptions);
            player.ShowHint($"<size=24>{spyInfo.RoleName}に変装しました</size>", HintDuration);
        }
        else
        {
            ActiveDisguises.Remove(netId);
            string restoredInfo = role is not null &&
                                  !string.IsNullOrWhiteSpace(role.CustomInfo) &&
                                  !string.Equals(role.CustomInfo, "Facility Guard", StringComparison.OrdinalIgnoreCase)
                ? role.CustomInfo
                : UndisguisedCustomInfoFallback;
            CustomInfoDisplay.Apply(player, restoredInfo, role?.CustomInfoOptions);
            player.ShowHint($"<size=24>{spyInfo.RoleName}しました</size>", HintDuration);
        }

        ForceSystem.ForceDisguiseTracker.OnDisguiseChanged(player.ReferenceHub);
    }

    private void ShowMenuHint(Player player)
    {
        if (!IsUndercoverAgent(player))
            return;

        SpyInfo info = Infos[selectedIndex];
        player.ShowHint(
            $"<size=24>[変装メニュー]\n現在選択中： {info.RoleName}\nTキーで切り替えられ、Iで実行します。</size>",
            HintDuration);
    }

    private void StartMenuHintDelayed(uint netId)
    {
        StopMenuHintCoroutines();
        if (netId == 0)
            return;

        menuDelayCoroutine = Timing.CallDelayed(MenuHintStartDelay, () =>
        {
            Player player = FindPlayerByNetId(netId);
            if (!IsUndercoverAgent(player) || !CheckHeld(player))
                return;

            menuLoopCoroutine = Timing.RunCoroutine(MenuHintLoop(netId));
        });
    }

    private IEnumerator<float> MenuHintLoop(uint netId)
    {
        while (true)
        {
            Player player = FindPlayerByNetId(netId);
            if (Round.IsLobby || !IsUndercoverAgent(player) || !CheckHeld(player))
                yield break;

            if (Time.time >= suppressMenuHintUntil)
                ShowMenuHint(player);

            yield return Timing.WaitForSeconds(MenuHintRefreshInterval);
        }
    }

    private void StartAppearanceSyncLoop()
    {
        StopAppearanceSyncLoop();
        appearanceSyncCoroutine = Timing.RunCoroutine(AppearanceSyncCoroutine());
    }

    private IEnumerator<float> AppearanceSyncCoroutine()
    {
        while (true)
        {
            yield return Timing.WaitForSeconds(AppearanceSyncInterval);

            if (morphedNetId == 0 || !ActiveDisguises.TryGetValue(morphedNetId, out RoleTypeId disguiseRole))
                continue;

            Player player = FindPlayerByNetId(morphedNetId);
            if (!IsUndercoverAgent(player))
            {
                ClearPlayerState(morphedNetId);
                morphedNetId = 0;
                continue;
            }

            player.SetAppearance(disguiseRole, showIntroScreen: false, skipJump: true, includeSelf: false);
        }
    }

    private void StopMenuHintCoroutines()
    {
        if (menuDelayCoroutine.IsRunning)
            Timing.KillCoroutines(menuDelayCoroutine);
        menuDelayCoroutine = default;

        if (menuLoopCoroutine.IsRunning)
            Timing.KillCoroutines(menuLoopCoroutine);
        menuLoopCoroutine = default;
    }

    private void StopAppearanceSyncLoop()
    {
        if (appearanceSyncCoroutine.IsRunning)
            Timing.KillCoroutines(appearanceSyncCoroutine);
        appearanceSyncCoroutine = default;
    }

    private static bool IsUndercoverAgent(Player player)
        => player.IsSafePlayer() && CustomRole.Of(player) is ChaosUndercoverAgent;

    private static Player FindPlayerByNetId(uint netId)
        => netId == 0
            ? null
            : Player.List.FirstOrDefault(p => p.IsSafePlayer() && p.GetNetId() == netId);

    private static string StripRichText(string value)
        => string.IsNullOrEmpty(value) ? string.Empty : RichTextTagRegex.Replace(value, string.Empty).Trim();
}
