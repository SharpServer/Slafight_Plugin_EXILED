using System.Collections.Generic;
using CustomPlayerEffects;
using Exiled.API.Enums;
using Exiled.API.Features;
using Exiled.Events.EventArgs.Scp173;
using PlayerRoles;
using Slafight_Plugin_EXILED.Abilities;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Core.Structs;
using Slafight_Plugin_EXILED.CustomTeams;
using UnityEngine;

using Scp173Handlers = Exiled.Events.Handlers.Scp173;
using ServerHandlers = Exiled.Events.Handlers.Server;

namespace Slafight_Plugin_EXILED.CustomRoles.SCPs;

/// <summary>
/// LCZ の SCP-173 収容室から開始し、汚物展開能力と多人数視線制限を持つ SCP-173 です。
/// </summary>
public class Scp173 : CustomRole
{
    private static readonly Vector3 Lcz173LocalSpawn = new(19.128f, 12.809f, 11.438f);
    private const int BlinkBlockTargetCount = 3;

    public override string Name => "SCP-173";
    public override string Description => "瞬きした相手に近づき、首をへし折る彫刻。\n開始 60 秒間は強い減速を受け、3 人以上に見られているとブリンクできない。";
    public override string Objective => "人間の脅威を容赦なく排除せよ。";
    public override string CustomInfo => Name;
    public override CustomTeam Team => CustomTeam.Get<ScpTeam>();
    public override RoleTypeId BaseRole => RoleTypeId.Scp173;

    public override float? MaxHealth => 4500f;
    public override float? MaxHumeShield => 1500f;
    public override Vector3? SpawnPosition => ResolveLcz173SpawnPosition();
    public override IReadOnlyList<RoleEffect> Effects => [RoleEffect.Of<Slowness>(95, 60f)];

    /// <summary>
    /// 下層 SCP-173 収容室の基準スポーン座標を返します。部屋が見つからない場合は null。
    /// </summary>
    public static Vector3? ResolveLcz173SpawnPosition()
        => Room.Get(RoomType.Lcz173)?.WorldPosition(Lcz173LocalSpawn);

    protected override void RegisterEvents()
    {
        Scp173Handlers.Blinking += OnBlinking;

        base.RegisterEvents();
    }

    protected override void UnregisterEvents()
    {
        Scp173Handlers.Blinking -= OnBlinking;

        base.UnregisterEvents();
    }

    protected override void OnSpawned()
    {
        AbilityBase.Give<PlaceTantrumAbility>(Player);
        AbilityBase.Give<LightFlickerAbility>(Player);
        AbilityBase.Give<TeleportRandomAbility>(Player);
    }

    protected override void OnRemoved() => AbilityBase.Revoke<TeleportRandomAbility>(Player);

    private void OnBlinking(BlinkingEventArgs ev)
    {
        if (!IsMine(ev.Player))
            return;

        if (ev.Targets.Count >= BlinkBlockTargetCount)
        {
            ev.IsAllowed = false;
            ShowStatus("<color=#ff6666>3人以上に見られているためブリンク不可</color>", 2.5f);
        }
    }
}

/// <summary>
/// ラウンド開始直後に下層 SCP-173 収容室へ初期汚物を配置します。
/// </summary>
public sealed class Lcz173TantrumHandler : EventHandlerBase
{
    private const float SpawnDelaySeconds = 2.25f;

    public override void RegisterEvents()
    {
        ServerHandlers.RoundStarted += OnRoundStarted;

        base.RegisterEvents();
    }

    public override void UnregisterEvents()
    {
        ServerHandlers.RoundStarted -= OnRoundStarted;

        base.UnregisterEvents();
    }

    private static void OnRoundStarted()
    {
        RoundScope.Current.Delay(SpawnDelaySeconds, () =>
        {
            if (Scp173.ResolveLcz173SpawnPosition() is not { } spawnPos)
                return;

            PlaceTantrumAbility.PlaceAround(spawnPos + Vector3.down * 0.5f);
        });
    }
}
