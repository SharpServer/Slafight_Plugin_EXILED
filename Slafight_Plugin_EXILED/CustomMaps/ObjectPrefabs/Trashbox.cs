using System;
using System.Collections.Generic;
using System.Linq;
using CustomPlayerEffects;
using InventorySystem.Items;
using LabApi.Events.Arguments.PlayerEvents;
using LabApi.Features.Wrappers;
using PlayerRoles;
using PlayerStatsSystem;
using Slafight_Plugin_EXILED.API.Constants;
using Slafight_Plugin_EXILED.API.Core.Extensions;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.CustomItems.Keycards;
using Slafight_Plugin_EXILED.CustomItems.Utils;
using Slafight_Plugin_EXILED.CustomItems.Weapons;
using Slafight_Plugin_EXILED.CustomRoles.Fifthists;
using Slafight_Plugin_EXILED.CustomTeams;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;
using Player = Exiled.API.Features.Player;
using Random = System.Random;

namespace Slafight_Plugin_EXILED.CustomMaps.ObjectPrefabs;

public class Trashbox : ObjectPrefab
{
    private static readonly string[] SecretSongPaths =
    [
        AudioPaths.Objects.TrashboxEgg0,
        AudioPaths.Objects.TrashboxEgg1,
        AudioPaths.Objects.TrashboxEgg2,
        AudioPaths.Objects.TrashboxEgg3,
        AudioPaths.Objects.TrashboxEgg4,
    ];

    private static readonly Dictionary<uint, byte> TriggeredSecretCountsByPlayer = [];
    private static RoundScope? sharedStateScope;

    private readonly Dictionary<uint, List<TrashboxEventType>> _triggeredEventsByPlayer = [];
    private InteractableHandle? _interactable;

    protected override string SchematicName => "trashbox_obj";

    public int TriggeredEventCount => _triggeredEventsByPlayer.Values.Sum(events => events.Count);
    public IReadOnlyDictionary<uint, List<TrashboxEventType>> TriggeredEventsByPlayer => _triggeredEventsByPlayer;
    public static IReadOnlyDictionary<uint, byte> TriggeredSecretCounts => TriggeredSecretCountsByPlayer;
    public static bool HimselfTriggered { get; private set; }

    public enum TrashboxEventType
    {
        Nothing,
        Painkillers,
        NeutralizeGrenade,
        MagicMissile,
        MasterCard,
        Quarter,
        Zombie,
        Secret
    }

    protected override void OnCreate()
    {
        _triggeredEventsByPlayer.Clear();
        EnsureRoundStateHook();
    }

    protected override void OnSetup()
    {
        UnsubscribeInteractable();
        _interactable = GetInteractable("Interactable");
        if (_interactable == null)
            return;

        _interactable.Interacted += OnHandleInteracted;
    }

    protected override void OnDestroy()
    {
        UnsubscribeInteractable();
        base.OnDestroy();
    }

    protected override void OnRoundRestarting()
    {
        UnsubscribeInteractable();
        ResetSharedRoundState();
        base.OnRoundRestarting();
    }

    private void OnHandleInteracted(Player _, PlayerSearchedToyEventArgs ev) => OnInteracted(ev);

    private void UnsubscribeInteractable()
    {
        if (_interactable == null)
            return;

        _interactable.Interacted -= OnHandleInteracted;
        _interactable = null;
    }

    private void OnInteracted(PlayerSearchedToyEventArgs ev)
    {
        var player = Player.Get(ev.Player);
        if (player == null)
            return;

        EnsureRoundStateHook();

        uint netId = player.GetNetId();
        var pos = Schematic?.Position ?? Position;
        var triggeredEvents = GetTriggeredEvents(netId);

        if (triggeredEvents.Count >= 3)
        {
            player.ShowHint("<size=26>あなたはゴミ箱を漁った・・・\n" +
                            "しかし、何も見つからなかった。\n" +
                            "<color=yellow>もうここには何もないようだ</color></size>", 5);
            return;
        }

        var values = Enum.GetValues(typeof(TrashboxEventType))
            .Cast<TrashboxEventType>()
            .ToArray();

        var elected = values[UnityEngine.Random.Range(0, values.Length)];
        if (HimselfTriggered && elected is TrashboxEventType.Zombie)
        {
            elected = TrashboxEventType.Secret;
        }

        triggeredEvents.Add(elected);

        switch (elected)
        {
            case TrashboxEventType.Nothing:
                player.ShowHint("<size=26>あなたはゴミ箱を漁った・・・\n" +
                                "しかし、何も見つからなかった。</size>", 5);
                break;

            case TrashboxEventType.Painkillers:
                player.ShowHint("<size=26>あなたはゴミ箱を漁った・・・\n" +
                                "<color=yellow>鎮痛剤を手に入れた！</color></size>", 5);
                player.GiveOrDrop(ItemType.Painkillers);
                break;

            case TrashboxEventType.NeutralizeGrenade:
                player.ShowHint("<size=26>あなたはゴミ箱を漁った・・・\n" +
                                "<color=yellow>無力化グレネードを手に入れた！</color></size>", 5);
                player.GiveOrDrop<NeutralizeGrenade>();
                break;

            case TrashboxEventType.MagicMissile:
                player.ShowHint("<size=26>あなたはゴミ箱を漁った・・・\n" +
                                "<color=yellow>マジックミサイルを手に入れた！</color></size>", 5);
                if (player.GiveOrDrop<Mindblaster>() is Mindblaster blaster)
                    blaster.ConfigureUses(1, 0f);
                break;

            case TrashboxEventType.MasterCard:
                player.ShowHint("<size=26>あなたはゴミ箱を漁った・・・\n" +
                                "<color=yellow>マスターカードを手に入れた！</color></size>", 5);
                player.GiveOrDrop<MasterCard>();
                break;

            case TrashboxEventType.Quarter:
                player.ShowHint("<size=26>あなたはゴミ箱を漁った・・・\n" +
                                "<color=yellow>硬貨を手に入れた！</color></size>", 5);
                player.GiveOrDrop<Quarter>();
                break;

            case TrashboxEventType.Zombie:
                player.ShowHint("<size=26>あなたはゴミ箱を漁った・・・\n" +
                                "<color=red>ワオ！なぞの死体が出てきた。</color></size>", 5);
                var ragdoll = Ragdoll.SpawnRagdoll(
                    RoleTypeId.Scp0492,
                    player.Position,
                    Quaternion.identity,
                    new CustomReasonDamageHandler("???"),
                    "Dr. Redheart");
                CustomItem.Spawn<KeycardHimself>(ragdoll?.Position ?? player.Position + Vector3.up * 0.25f);
                HimselfTriggered = true;
                break;

            case TrashboxEventType.Secret:
                var triggeredSecretCount = GetTriggeredSecretCount(netId);
                string teamColor = CustomTeam.Get<FifthistTeam>().Color;
                var text = triggeredSecretCount switch
                {
                    0 => "何だか安心感を与える曲が流れてきた。",
                    1 => "頭が活性化するような曲が流れてきた。",
                    2 => "不安を与える曲が流れてきた。",
                    3 => "虚無になる曲が流れてきた。",
                    4 => $"<b><color={teamColor}>星のシグナル</color></b>を感じる曲が流れてきた・・・！",
                    _ => string.Empty
                };
                var combinedText = "<size=26>あなたはゴミ箱を漁った・・・\n" +
                                   $"<color=yellow>{text}</color></size>";
                player.ShowHint(combinedText, 10);

                var random = new Random();
                string songPath = SecretSongPaths[random.Next(0, SecretSongPaths.Length)];
                SpeakerApi.Play(songPath, "Trashbox___PLS_HL_55555", pos, true, null, false, 5f, 0f);

                triggeredSecretCount++;
                if (triggeredSecretCount >= 4)
                {
                    TriggeredSecretCountsByPlayer[netId] = 0;
                    player.EnableEffect<Flashed>(255, 5);
                    PlayerScope.Of(player).Delay(5f, target =>
                        CustomRole.Spawn<FifthistConvert>(target, RoleSpawnFlags.AssignInventory | RoleSpawnFlags.ShowIntroScreen));
                }
                else
                {
                    TriggeredSecretCountsByPlayer[netId] = triggeredSecretCount;
                }
                break;
        }
    }

    private List<TrashboxEventType> GetTriggeredEvents(uint netId)
    {
        if (_triggeredEventsByPlayer.TryGetValue(netId, out var triggeredEvents))
            return triggeredEvents;

        triggeredEvents = [];
        _triggeredEventsByPlayer[netId] = triggeredEvents;
        return triggeredEvents;
    }

    private static byte GetTriggeredSecretCount(uint netId)
        => TriggeredSecretCountsByPlayer.TryGetValue(netId, out var count) ? count : (byte)0;

    private static void EnsureRoundStateHook()
    {
        RoundScope current = RoundScope.Current;
        if (ReferenceEquals(sharedStateScope, current))
            return;

        sharedStateScope = current;
        ResetSharedRoundState();
        current.OnEnd(ResetSharedRoundState);
    }

    public static void ResetSharedRoundState()
    {
        TriggeredSecretCountsByPlayer.Clear();
        HimselfTriggered = false;
    }
}
