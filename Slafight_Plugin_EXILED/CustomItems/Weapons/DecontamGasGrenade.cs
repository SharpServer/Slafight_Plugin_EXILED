using System.Collections.Generic;
using CustomPlayerEffects;
using Exiled.API.Enums;
using Exiled.Events.EventArgs.Player;
using Exiled.API.Features.Items;
using Exiled.Events.EventArgs.Map;
using InventorySystem.Items;
using InventorySystem.Items.ThrowableProjectiles;
using LabApi.Events.Arguments.PlayerEvents;
using PlayerStatsSystem;
using Slafight_Plugin_EXILED.API.Core.Extensions;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Enums;
using Slafight_Plugin_EXILED.CustomTeams;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;
using MapHandlers = Exiled.Events.Handlers.Map;

namespace Slafight_Plugin_EXILED.CustomItems.Weapons;

/// <summary>SCPと民間人を汚染ガスで除染する、威力を抑えたグレネードです。</summary>
public sealed class DecontamGasGrenade : CustomItem
{
    private const float FuseTime = 1f;
    private const float DamageScale = 0.15f;
    private const float DecontaminatingDuration = 5f;
    private const float GasRadius = 6f;

    /// <summary>このガスによる除染ダメージの倍率です。バニラは 5 秒で「最大HP の 50% + 50」になり強すぎるため抑える。</summary>
    internal const float GasDamageScale = 0.3f;

    /// <summary>このガスで除染状態になったプレイヤー (netId → 効果が切れる時刻)。LCZ 本来の除染と区別するために使う。</summary>
    internal static readonly Dictionary<uint, float> GasExposures = new();

    private ushort thrownProjectileSerial;

    public override string Name => "劣化除染ガスグレネード";
    protected override string PickupSchematicName => "Item_DecontamGasGrenade";
    protected override bool UseSchematicPickupProxy => true;
    protected override bool ForcePickupUprightOnLanding => true;
    public override string Description =>
        "爆発の威力を抑えた劣化除染ガスを散布し、範囲内の SCP・D クラス・科学者を 5 秒間除染する（効き目は本来の 3 割）。\n" +
        "財団部隊・警備員・カオスなどの軍事勢力はガスマスクで防護される。";
    public override ItemType BaseType => ItemType.GrenadeHE;
    public override Rarity Rarity => Rarity.Uncommon;
    public override bool IgnoreCategoryLimits => true;

    protected override bool PickupLightEnabled => true;
    protected override Color PickupLightColor => Color.green;

    protected override void RegisterEvents()
    {
        MapHandlers.ExplodingGrenade += OnExploding;
        base.RegisterEvents();
    }

    protected override void UnregisterEvents()
    {
        MapHandlers.ExplodingGrenade -= OnExploding;
        base.UnregisterEvents();
    }

    protected override void OnTrackingStopped()
    {
        thrownProjectileSerial = 0;
        base.OnTrackingStopped();
    }

    protected override void OnProjectileThrowStarting(PlayerThrowingProjectileEventArgs ev)
    {
        if (Exiled.API.Features.Items.Item.Get(ev.ThrowableItem.Serial) is ExplosiveGrenade grenade)
            grenade.FuseTime = FuseTime;
    }

    protected override void OnProjectileThrown(PlayerThrewProjectileEventArgs ev)
        => thrownProjectileSerial = ev.Projectile?.Serial ?? Serial;

    private void OnExploding(ExplodingGrenadeEventArgs ev)
    {
        if (ev.Projectile == null)
            return;

        ushort projectileSerial = ev.Projectile.Serial;
        if (!Check(projectileSerial) && (thrownProjectileSerial == 0 || projectileSerial != thrownProjectileSerial))
            return;

        // 各爆発物が持つ曲線だけを変更し、通常の手榴弾には影響させません。
        if (ev.Projectile.Base is ExplosionGrenade grenade && grenade._playerDamageOverDistance != null)
        {
            Keyframe[] keys = grenade._playerDamageOverDistance.keys;
            for (int i = 0; i < keys.Length; i++)
            {
                keys[i].value *= DamageScale;
                keys[i].inTangent *= DamageScale;
                keys[i].outTangent *= DamageScale;
            }
            grenade._playerDamageOverDistance = new AnimationCurve(keys);
        }

        foreach (var player in Exiled.API.Features.Player.List)
        {
            if (!player.IsSafePlayer() || !ReceivesGas(player) ||
                (player.Position - ev.Position).sqrMagnitude > GasRadius * GasRadius)
                continue;

            ApplyScaledDecontamination(player, DecontaminatingDuration);
        }
    }

    /// <summary>対象プレイヤーへ劣化除染ガス相当の減衰付き除染効果を付与します。</summary>
    internal static void ApplyScaledDecontamination(Exiled.API.Features.Player player, float duration)
    {
        if (!player.IsSafePlayer() || !player.IsAlive || duration <= 0f)
            return;

        uint netId = player.GetNetId();
        float expiresAt = Time.time + duration + 0.5f;
        if (!GasExposures.TryGetValue(netId, out float existing) || expiresAt > existing)
            GasExposures[netId] = expiresAt;

        player.EnableEffect<Decontaminating>(1, duration);
    }

    private static bool ReceivesGas(Exiled.API.Features.Player player) =>
        player.IsInTeam<ScpTeam>() ||
        player.IsInTeam<ClassDTeam>() ||
        player.IsInTeam<ScientistTeam>();
}

/// <summary>劣化除染ガスによる除染ダメージだけを減衰させます。</summary>
public sealed class DecontamGasDamageHandler : EventHandlerBase
{
    public override void RegisterEvents()
    {
        Exiled.Events.Handlers.Player.Hurting += OnHurting;
        Exiled.Events.Handlers.Server.RestartingRound += OnRestartingRound;
        base.RegisterEvents();
    }

    public override void UnregisterEvents()
    {
        Exiled.Events.Handlers.Player.Hurting -= OnHurting;
        Exiled.Events.Handlers.Server.RestartingRound -= OnRestartingRound;
        DecontamGasGrenade.GasExposures.Clear();
        base.UnregisterEvents();
    }

    private static void OnHurting(HurtingEventArgs ev)
    {
        if (!ev.IsAllowed || ev.DamageHandler.Type != DamageType.Decontamination || !ev.Player.IsSafePlayer())
            return;

        uint netId = ev.Player.GetNetId();
        if (!DecontamGasGrenade.GasExposures.TryGetValue(netId, out float expiresAt))
            return;

        if (Time.time > expiresAt)
        {
            DecontamGasGrenade.GasExposures.Remove(netId);
            return;
        }

        ev.Amount *= DecontamGasGrenade.GasDamageScale;
    }

    private static void OnRestartingRound() => DecontamGasGrenade.GasExposures.Clear();
}
