using System.Collections.Generic;
using System.Linq;
using CustomPlayerEffects;
using Exiled.API.Enums;
using Exiled.API.Features;
using Exiled.Events.EventArgs.Scp330;
using InventorySystem.Items.Usables.Scp330;
using LabApi.Events.Arguments.PlayerEvents;
using MapGeneration.Holidays;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.CustomEffects;
using Slafight_Plugin_EXILED.CustomRoles.SCPs;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;

using Scp330Handlers = Exiled.Events.Handlers.Scp330;

namespace Slafight_Plugin_EXILED.Handlers.Changes;

/// <summary>
/// SCP-330 の器から出る飴の割合を変え、ハロウィン限定の飴を通年で食べられるようにします。
/// </summary>
/// <remarks>
/// 灰・白・橙のバニラ効果 (<see cref="Metal"/> など) は、ハロウィン以外では本体が登録しない。代わりの効果をここで付ける。
/// 橙は <see cref="OrangeGlow"/> が本物と同じ光り方を再現する。
/// </remarks>
public sealed class CandyChanges : EventHandlerBase
{
    private const float PinkChance = 0.25f;
    private const float RareChance = 0.1f;

    private const float MetalShield = 10000f;
    private const float MetalSeconds = 60f;

    private const float OrangeSeconds = 20f;
    private const float GhostSeconds = 40f;

    private static readonly CandyKindID[] RareCandies =
    [
        CandyKindID.Black,
        CandyKindID.Brown,
        CandyKindID.Gray,
        CandyKindID.Orange,
        CandyKindID.White,
        CandyKindID.Evil,
    ];

    private static readonly CandyKindID[] NormalCandies =
    [
        CandyKindID.Red,
        CandyKindID.Blue,
        CandyKindID.Green,
        CandyKindID.Purple,
        CandyKindID.Rainbow,
        CandyKindID.Yellow,
    ];

    /// <summary>灰色の飴の盾が切れる時刻です。効いている間に食べ直した分だけ延びます。</summary>
    private static readonly Dictionary<uint, float> MetalUntil = [];

    /// <inheritdoc />
    public override void RegisterEvents()
    {
        // 本体は季節外の種類を辞書に入れない。無いままだと、食べても何も起こらない。
        foreach (ICandy candy in Scp330Candies.HauntedCandies.Where(candy => !Scp330Candies.CandiesById.ContainsKey(candy.Kind)))
            Scp330Candies.CandiesById[candy.Kind] = candy;

        Scp330Handlers.EatenScp330 += OnEaten;
        base.RegisterEvents();
    }

    /// <inheritdoc />
    public override void UnregisterEvents()
    {
        Scp330Handlers.EatenScp330 -= OnEaten;
        MetalUntil.Clear();
        base.UnregisterEvents();
    }

    /// <inheritdoc />
    public override void OnServerRoundRestarted() => MetalUntil.Clear();

    /// <inheritdoc />
    public override void OnPlayerInteractingScp330(PlayerInteractingScp330EventArgs ev)
    {
        float roll = Random.value;

        ev.CandyType = roll < PinkChance
            ? CandyKindID.Pink
            : (roll < PinkChance + RareChance ? RareCandies : NormalCandies).RandomItem();
    }

    private static void OnEaten(EatenScp330EventArgs ev)
    {
        if (ev.Candy is null || HolidayUtils.IsHolidayActive(HolidayType.Halloween))
            return;

        Player player = ev.Player;

        switch (ev.Candy.Kind)
        {
            case CandyKindID.Black:
                ShowScent(player, "この世全ての混沌を混ぜて煮詰めた匂いがする...");
                break;

            case CandyKindID.Gray:
                ShowScent(player, "埃っぽく鉄臭い匂いが鼻を刺す...");
                GrantMetalShield(player);
                break;

            case CandyKindID.Orange:
                ShowScent(player, "眩しいほどに爽やかなオレンジの匂いがする...");
                player.EnableEffect<OrangeGlow>(OrangeSeconds, addDurationIfActive: true);
                break;

            case CandyKindID.White:
                ShowScent(player, "透き通るようなミルクの香りがする...");
                player.EnableEffect(EffectType.Ghostly, GhostSeconds);
                player.EnableEffect(EffectType.MovementBoost, 20, GhostSeconds);
                break;

            case CandyKindID.Evil:
                // 食べ終わりの処理がまだ袋を触っているので、済んでから変える。
                int lifeId = player.LifeIdentifier;
                RoundScope.Current.Delay(0.1f, () =>
                {
                    if (player.IsSafePlayer() && player.LifeIdentifier == lifeId)
                        Zombify(player);
                });
                break;
        }
    }

    private static void ShowScent(Player player, string text) => player.ShowHint($"<size=24>{text}</size>");

    private static void GrantMetalShield(Player player)
    {
        uint netId = player.GetNetId();
        int lifeId = player.LifeIdentifier;

        MetalUntil[netId] = Time.time + MetalSeconds;
        player.EnableEffect(EffectType.Slowness, 35, MetalSeconds);
        player.MaxHumeShield = MetalShield;
        player.HumeShield = MetalShield;

        RoundScope.Current.Delay(MetalSeconds, () =>
        {
            // 死亡や役職変更では本体が盾を消す。次のライフの盾には触らない。
            if (!player.IsSafePlayer() || player.LifeIdentifier != lifeId || MetalUntil[netId] > Time.time + 0.5f)
                return;

            player.MaxHumeShield = float.MinValue;
            player.HumeShield = 0f;
        });
    }

    private static void Zombify(Player player)
    {
        player.DropItems();

        if (CustomRole.Spawn<Zombified>(player, RoleSpawnFlags.None) is null)
            return;

        player.EnableEffect(EffectType.Scp207, 2);
        player.Scale = Vector3.one * 1.08f;
        PlayerScope.Of(player).OnDispose(owner => owner.Scale = Vector3.one);
        ShowScent(player, "冒涜的な匂いに気が狂いそうになる...");
    }
}
