using System.Collections.Generic;
using CustomPlayerEffects;
using Exiled.API.Enums;
using Exiled.API.Features;
using Exiled.Events.EventArgs.Player;
using Exiled.Events.EventArgs.Scp173;
using LabApi.Events.Arguments.Scp173Events;
using LabApi.Events.Handlers;
using PlayerRoles;
using Slafight_Plugin_EXILED.Abilities;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Core.Structs;
using Slafight_Plugin_EXILED.CustomTeams;
using UnityEngine;

using PlayerHandlers = Exiled.Events.Handlers.Player;
using Scp173Handlers = Exiled.Events.Handlers.Scp173;
using ServerHandlers = Exiled.Events.Handlers.Server;

namespace Slafight_Plugin_EXILED.CustomRoles.SCPs;

/// <summary>
/// LCZ の SCP-173 収容室から開始する SCP-173 です。見ている人間の瞬きの隙に動き、3 人以上には抑え込まれます。
/// </summary>
/// <remarks>視線と瞬きの扱いは <see cref="Scp173Gaze"/> が持ちます。</remarks>
public class Scp173 : CustomRole
{
    private static readonly Vector3 Lcz173LocalSpawn = new(19.128f, 12.809f, 11.438f);
    private const float GazeTickInterval = 0.05f;

    /// <summary>抑え込まれている間に受けるダメージの倍率です。撃ち倒すより、収容ケースで仕留める方が早くなります。</summary>
    private const float HeldDamageMultiplier = 0.5f;

    public override string Name => "SCP-173";
    public override string Description => "瞬きした相手に近づき、首をへし折る彫刻。\n開始 60 秒間は強い減速を受け、3 人以上に見られると交代で瞬きされて抑え込まれる。";
    public override string Objective => "人間の脅威を容赦なく排除せよ。";
    public override string CustomInfo => Name;
    public override CustomTeam Team => CustomTeam.Get<ScpTeam>();
    public override RoleTypeId BaseRole => RoleTypeId.Scp173;

    public override float? MaxHealth => 4500f;
    public override float? MaxHumeShield => 1500f;
    public override Vector3? SpawnPosition => ResolveLcz173SpawnPosition();
    public override IReadOnlyList<RoleEffect> Effects => [RoleEffect.Of<Slowness>(95, 60f)];
    public override string Status => Gaze switch
    {
        { IsHeld: true } => $"<color=#ff6666>{Gaze.Count} 人に抑え込まれている</color>",
        { Count: > 0 } => $"{Gaze.Count} 人に見られている",
        _ => base.Status,
    };

    /// <summary>この SCP-173 を見ている人たちの目の状態です。</summary>
    public Scp173Gaze Gaze { get; private set; }

    /// <summary>本人の操作で瞬きさせます。SCP-173 を見ていなければ何も起きません。</summary>
    public static void Blink(Player player)
    {
        foreach (Scp173 statue in AllOf<Scp173>())
            statue.Gaze?.Blink(player);
    }

    /// <summary>
    /// 下層 SCP-173 収容室の基準スポーン座標を返します。部屋が見つからない場合は null。
    /// </summary>
    public static Vector3? ResolveLcz173SpawnPosition()
        => Room.Get(RoomType.Lcz173)?.WorldPosition(Lcz173LocalSpawn);

    protected override void RegisterEvents()
    {
        Gaze = new Scp173Gaze(Player);
        Scp173Handlers.AddingObserver += OnAddingObserver;
        Scp173Events.Teleported += OnTeleported;
        PlayerHandlers.Hurting += OnHurting;
        PlayerHandlers.Died += OnDied;

        base.RegisterEvents();
    }

    protected override void UnregisterEvents()
    {
        Scp173Handlers.AddingObserver -= OnAddingObserver;
        Scp173Events.Teleported -= OnTeleported;
        PlayerHandlers.Hurting -= OnHurting;
        PlayerHandlers.Died -= OnDied;

        base.UnregisterEvents();
    }

    protected override void OnSpawned()
    {
        AbilityBase.Give<PlaceTantrumAbility>(Player);
        AbilityBase.Give<LightFlickerAbility>(Player);
        AbilityBase.Give<TeleportRandomAbility>(Player);
        Scope.RunLoop(GazeTickInterval, _ => Gaze.Tick());
    }

    protected override void OnRemoved()
    {
        Gaze?.Dispose();
        AbilityBase.Revoke<TeleportRandomAbility>(Player);
    }

    private void OnAddingObserver(AddingObserverEventArgs ev)
    {
        if (IsMine(ev.Player) && ev.Observer is not null && Gaze.HasClosedEyes(ev.Observer))
            ev.IsAllowed = false;
    }

    private void OnTeleported(Scp173TeleportedEventArgs ev)
    {
        if (IsMine(ev.Player?.ReferenceHub))
            Gaze.OnTeleported();
    }

    private void OnHurting(HurtingEventArgs ev)
    {
        // 即死扱いのダメージは負の値で届く。
        if (ev.IsAllowed && ev.Amount > 0f && IsMine(ev.Player) && Gaze.IsHeld)
            ev.Amount *= HeldDamageMultiplier;
    }

    private void OnDied(DiedEventArgs ev)
    {
        if (IsMine(ev.Attacker) && !IsMine(ev.Player))
            Gaze.OnKilled();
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
