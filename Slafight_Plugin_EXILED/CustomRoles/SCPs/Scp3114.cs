using Exiled.API.Enums;
using Exiled.API.Features;
using Exiled.Events.EventArgs.Player;
using Exiled.Events.EventArgs.Scp3114;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Core.Structs;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.CustomTeams;
using UnityEngine;

using PlayerHandlers = Exiled.Events.Handlers.Player;
using Ragdoll = Exiled.API.Features.Ragdoll.Ragdoll;
using Scp3114Handlers = Exiled.Events.Handlers.Scp3114;

namespace Slafight_Plugin_EXILED.CustomRoles.SCPs;

/// <summary>
/// HCZ-127 上層にスポーンし、初期擬態用ラグドールと延長された擬態時間を持つ SCP-3114 です。
/// </summary>
public sealed class Scp3114 : CustomRole
{
    private const float ExtendedDisguiseSeconds = 300f;
    private static readonly Vector3 Hcz127Offset = new(0f, 13f, 0f);

    public override string Name => "SCP-3114";
    public override string CustomInfo => Name;
    public override string Description => "人の皮をかぶって擬態し、周りに溶け込む事が出来る骨。\n混沌とした施設に絶大な恐怖の一撃を与えよ！";
    public override string Objective => "皮をかぶって集団に潜り、恐怖と壊滅を与えよ。";
    public override CustomTeam Team => CustomTeam.Get<ScpTeam>();
    public override RoleTypeId BaseRole => RoleTypeId.Scp3114;
    public override float? MaxHealth => 3114f;
    public override RoleVoiceSettings Voice => RoleVoiceSettings.WithProximity();

    public override Vector3? SpawnPosition => ResolveSpawnRoom() is { } room
        ? room.WorldPosition(Hcz127Offset)
        : null;

    public override Quaternion? SpawnRotation => ResolveSpawnRoom()?.Rotation;

    protected override void RegisterEvents()
    {
        Scp3114Handlers.Disguised += OnDisguised;
        PlayerHandlers.Dying += OnDying;
        base.RegisterEvents();
    }

    protected override void UnregisterEvents()
    {
        Scp3114Handlers.Disguised -= OnDisguised;
        PlayerHandlers.Dying -= OnDying;
        base.UnregisterEvents();
    }

    protected override void OnSpawned()
    {
        Room spawnRoom = ResolveSpawnRoom();
        if (spawnRoom is null)
            return;

        Vector3 spawnPos = spawnRoom.WorldPosition(Hcz127Offset);
        Quaternion spawnRot = spawnRoom.Rotation;

        Scope.Delay(0.25f, _ =>
        {
            Ragdoll.CreateAndSpawn(RoleTypeId.ClassD, "D-9341", "For You", spawnPos, spawnRot);
            Ragdoll.CreateAndSpawn(RoleTypeId.Scientist, "Dr. Maynard", "For You", spawnPos, spawnRot);
        });
    }

    private void OnDisguised(DisguisedEventArgs ev)
    {
        if (!IsMine(ev.Player))
            return;

        ev.Scp3114.DisguiseDuration = ExtendedDisguiseSeconds;
    }

    private void OnDying(DyingEventArgs ev)
    {
        if (!ev.IsAllowed || !IsMine(ev.Player))
            return;

        CassieHelper.AnnounceTermination(ev, "SCP 3 1 1 4", $"<color={Team.Color}>{Name}</color>", true);
    }

    private static Room ResolveSpawnRoom() => Room.Get(RoomType.Hcz127);
}
