using System;
using System.Collections.Generic;
using AdminToys;
using Exiled.API.Features;
using Exiled.API.Features.Pickups;
using Exiled.API.Features.Toys;
using InventorySystem.Items;
using InventorySystem.Items.Armor;
using LabApi.Events.Arguments.PlayerEvents;
using MEC;
using PlayerRoles;
using ProjectMER.Events.Arguments;
using ProjectMER.Features;
using ProjectMER.Features.Objects;
using ProjectMER.Features.Serializable;
using Slafight_Plugin_EXILED.API.Constants;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.CustomItems.SCPs;
using Slafight_Plugin_EXILED.CustomItems.Utils;
using Slafight_Plugin_EXILED.CustomItems.Weapons;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;

using ExiledPlayer = Exiled.API.Features.Player;
using InteractableToy = LabApi.Features.Wrappers.InteractableToy;
using MerSchematic = ProjectMER.Events.Handlers.Schematic;
using ServerHandlers = Exiled.Events.Handlers.Server;

namespace Slafight_Plugin_EXILED.CustomMaps.Features.Rooms;

/// <summary>
/// 上層武器庫（<c>EzUpperArmory</c>）のアノマリー対策ケージ内アイテム、壁掛け銃・弾薬ピックアップ、
/// および着脱可能なアーマースタンドを制御します。
/// </summary>
public sealed class EzUpperArmoryController : EventHandlerBase
{
    private const string SchematicName = "EzUpperArmory";
    private const float SpawnHeightOffset = 0.06f;
    private const float RoomWaypointPriority = 2f;
    private static readonly Vector3 RoomWaypointLocalCenter = new(0f, 1.5f, 5.5f);
    private const float ArmorInteractDuration = 0.25f;
    private static readonly Vector3 ArmorInteractBoxScale = new(0.75f, 0.95f, 0.60f);

    private static readonly CustomSpawnEntry[] CustomSpawnTable =
    [
        new("Spawn_LavenderOil", typeof(LavenderOilGrenade), 1.00f),
        new("Spawn_CoolingGasGrenade", typeof(CoolingGasGrenade), 1.00f),
        new("Spawn_DecontamGasGrenade_1", typeof(DecontamGasGrenade), 1.00f),
        new("Spawn_DecontamGasGrenade_2", typeof(DecontamGasGrenade), 1.00f),
        new("Spawn_PortableSra", typeof(PortableSra), 0.50f),
        new("Spawn_ContainmentCase", typeof(ContainmentCase), 0.25f),
    ];

    private static readonly FixedPickupEntry[] FixedPickupTable =
    [
        // 壁掛け銃 4 丁（Pegboard）
        new("Anchor_WallGun_1", ItemType.GunCOM18),
        new("Anchor_WallGun_2", ItemType.GunFSP9),
        new("Anchor_WallGun_3", ItemType.GunCrossvec),
        new("Anchor_WallGun_4", ItemType.GunE11SR),
        // 弾薬棚 4 段（Supplies）
        new("Anchor_Ammo_9mm_1", ItemType.Ammo9x19),
        new("Anchor_Ammo_9mm_2", ItemType.Ammo9x19),
        new("Anchor_Ammo_556_1", ItemType.Ammo556x45),
        new("Anchor_Ammo_556_2", ItemType.Ammo556x45),
        new("Anchor_Ammo_12ga_1", ItemType.Ammo12gauge),
        new("Anchor_Ammo_12ga_2", ItemType.Ammo12gauge),
        new("Anchor_Ammo_762_1", ItemType.Ammo762x39),
        new("Anchor_Ammo_762_2", ItemType.Ammo762x39),
    ];

    private readonly Dictionary<int, ArmoryInstance> armories = new();
    private readonly Dictionary<uint, ArmorStandBinding> armorStandBindings = new();

    public override void RegisterEvents()
    {
        MerSchematic.SchematicSpawned += OnSchematicSpawned;
        MerSchematic.SchematicDestroyed += OnSchematicDestroyed;
        ServerHandlers.RestartingRound += OnRestartingRound;

        base.RegisterEvents();
    }

    public override void UnregisterEvents()
    {
        MerSchematic.SchematicSpawned -= OnSchematicSpawned;
        MerSchematic.SchematicDestroyed -= OnSchematicDestroyed;
        ServerHandlers.RestartingRound -= OnRestartingRound;

        base.UnregisterEvents();
    }

    protected override void OnEnabled()
    {
        ScanLoadedSchematics();
        base.OnEnabled();
    }

    protected override void OnDisposed()
    {
        ClearAllInstances();
        base.OnDisposed();
    }

    public override void OnServerRoundStarted()
    {
        foreach (ArmoryInstance armory in new List<ArmoryInstance>(armories.Values))
            SpawnLootForInstance(armory);
    }

    public override void OnPlayerSearchedToy(PlayerSearchedToyEventArgs ev)
    {
        if (ev.Interactable?.Base == null || ev.Player?.ReferenceHub is not { } hub)
            return;

        if (!armorStandBindings.TryGetValue(ev.Interactable.Base.netId, out ArmorStandBinding binding))
            return;

        ExiledPlayer? player = ExiledPlayer.Get(hub);
        if (player == null || !player.IsSafePlayer() || !player.IsAlive)
            return;

        if (player.Role.Team == Team.SCPs || player.IsCuffed)
        {
            player.ShowHint("<color=orange>現在の状態ではアーマーを装備できません。</color>", 2.5f);
            return;
        }

        if (HasBodyArmor(player))
        {
            player.ShowHint("<color=orange>既にアーマーを装備しています。外してから取得してください。</color>", 3f);
            return;
        }

        if (!binding.Armory.IsValid || binding.Stand.Taken)
            return;

        if (player.AddItem(ItemType.ArmorCombat) == null)
        {
            player.ShowHint("<color=orange>アーマーを取得できませんでした。</color>", 2.5f);
            return;
        }

        binding.Stand.MarkTaken(binding.Armory);
        armorStandBindings.Remove(binding.ToyNetId);

        try
        {
            SpeakerApi.Play(AudioPaths.Items.Pickup, $"ez_armory_armor_{binding.ToyNetId}",
                binding.Stand.AnchorPosition, destroyOnEnd: true, isSpatial: false, maxDistance: 10f, minDistance: 0.1f);
        }
        catch
        {
            // 音声再生エラーは無視する。
        }

        player.ShowHint("<color=#70E0FF>コンバットアーマーを取得しました。</color>", 3f);
    }

    private void OnSchematicSpawned(SchematicSpawnedEventArgs ev)
    {
        if (ev.Schematic == null || !string.Equals(ev.Name, SchematicName, StringComparison.OrdinalIgnoreCase))
            return;

        ArmoryInstance instance = BindSchematic(ev.Schematic);
        if (Round.IsStarted && !Round.IsEnded)
            SpawnLootForInstance(instance);
    }

    private void OnSchematicDestroyed(SchematicDestroyedEventArgs ev)
    {
        if (ev.Schematic == null)
            return;

        UnbindSchematic(ev.Schematic.GetInstanceID());
    }

    private void OnRestartingRound()
    {
        ClearAllInstances();
    }

    private void ScanLoadedSchematics()
    {
        foreach (MapSchematic map in MapUtils.LoadedMaps.Values)
        {
            if (map?.SpawnedObjects == null)
                continue;

            foreach (MapEditorObject obj in map.SpawnedObjects)
            {
                if (obj == null)
                    continue;

                if (obj.TryGetComponent(out SchematicObject schematic) &&
                    string.Equals(schematic.Name, SchematicName, StringComparison.OrdinalIgnoreCase))
                {
                    BindSchematic(schematic);
                }
            }
        }
    }

    private ArmoryInstance BindSchematic(SchematicObject schematic)
    {
        int id = schematic.GetInstanceID();
        if (armories.ContainsKey(id))
            UnbindSchematic(id);

        var instance = new ArmoryInstance(schematic);
        instance.EnsureRoomWaypoint();
        instance.InitializeArmorStands(RegisterArmorStand);
        armories[id] = instance;
        return instance;
    }

    private void UnbindSchematic(int id)
    {
        if (!armories.TryGetValue(id, out ArmoryInstance instance))
            return;

        armories.Remove(id);
        instance.Dispose(UnregisterArmorStand);
    }

    private void ClearAllInstances()
    {
        foreach (ArmoryInstance instance in new List<ArmoryInstance>(armories.Values))
            instance.Dispose(UnregisterArmorStand);

        armories.Clear();
        armorStandBindings.Clear();
    }

    private void RegisterArmorStand(uint netId, ArmoryInstance armory, ArmorStandSlot stand) =>
        armorStandBindings[netId] = new ArmorStandBinding(armory, stand, netId);

    private void UnregisterArmorStand(uint netId) =>
        armorStandBindings.Remove(netId);

    private static bool HasBodyArmor(ExiledPlayer player)
    {
        foreach (ItemBase item in player.ReferenceHub.inventory.UserInventory.Items.Values)
        {
            if (item is BodyArmor)
                return true;
        }

        return false;
    }

    private static void SpawnLootForInstance(ArmoryInstance instance)
    {
        if (instance.LootSpawnedThisRound || !instance.IsValid)
            return;

        instance.EnsureRoomWaypoint();
        instance.LootSpawnedThisRound = true;

        // 1. ケージ内のカスタムアイテム
        foreach (CustomSpawnEntry entry in CustomSpawnTable)
        {
            if (entry.Chance < 1f && UnityEngine.Random.value >= entry.Chance)
                continue;

            SchematicBlock? anchor = instance.Schematic.FindBlock(entry.AnchorName, allowPartial: false);
            if (anchor == null)
            {
                Log.Warn($"[Slafight] [EzUpperArmoryController] アンカー '{entry.AnchorName}' が見つかりませんでした。");
                continue;
            }

            Vector3 spawnPos = anchor.transform.position + Vector3.up * SpawnHeightOffset;
            CustomItem.Spawn(entry.ItemType, spawnPos, anchor.transform.rotation);
        }

        // 2. 壁掛け銃 & 弾薬（重力無効・固定 Pickup）
        foreach (FixedPickupEntry entry in FixedPickupTable)
        {
            SchematicBlock? anchor = instance.Schematic.FindBlock(entry.AnchorName, allowPartial: false);
            if (anchor == null)
                continue;

            Vector3 pos = anchor.transform.position;
            Quaternion rot = anchor.transform.rotation;
            Pickup? pickup = Pickup.CreateAndSpawn(entry.ItemType, pos, rot);
            if (pickup == null)
                continue;

            FreezePickupInPlace(pickup, pos, rot);
            // 物理初期化直後に重力が戻らないよう 1 フレーム後にも再固定する。
            Timing.CallDelayed(0.1f, () =>
            {
                if (pickup.Base != null && pickup.IsSpawned)
                    FreezePickupInPlace(pickup, pos, rot);
            });
        }
    }

    private static void FreezePickupInPlace(Pickup pickup, Vector3 pos, Quaternion rot)
    {
        pickup.Position = pos;
        pickup.Rotation = rot;

        if (pickup.Rigidbody is { } rb)
        {
            rb.useGravity = false;
            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
            rb.isKinematic = true;
            rb.constraints = RigidbodyConstraints.FreezeAll;
            rb.position = pos;
            rb.rotation = rot;
        }
    }

    private readonly struct CustomSpawnEntry
    {
        public CustomSpawnEntry(string anchorName, Type itemType, float chance)
        {
            AnchorName = anchorName;
            ItemType = itemType;
            Chance = chance;
        }

        public string AnchorName { get; }
        public Type ItemType { get; }
        public float Chance { get; }
    }

    private readonly struct FixedPickupEntry
    {
        public FixedPickupEntry(string anchorName, ItemType itemType)
        {
            AnchorName = anchorName;
            ItemType = itemType;
        }

        public string AnchorName { get; }
        public ItemType ItemType { get; }
    }

    private readonly struct ArmorStandBinding
    {
        public ArmorStandBinding(ArmoryInstance armory, ArmorStandSlot stand, uint toyNetId)
        {
            Armory = armory;
            Stand = stand;
            ToyNetId = toyNetId;
        }

        public ArmoryInstance Armory { get; }
        public ArmorStandSlot Stand { get; }
        public uint ToyNetId { get; }
    }

    private sealed class ArmorStandSlot
    {
        private readonly Transform? modelRoot;
        private InteractableToy? toy;

        public ArmorStandSlot(Transform? modelRoot, Vector3 anchorPosition, uint toyNetId, InteractableToy toy)
        {
            this.modelRoot = modelRoot;
            AnchorPosition = anchorPosition;
            ToyNetId = toyNetId;
            this.toy = toy;
        }

        public Vector3 AnchorPosition { get; }
        public uint ToyNetId { get; }
        public bool Taken { get; private set; }

        public void MarkTaken(ArmoryInstance armory)
        {
            Taken = true;

            if (modelRoot != null)
            {
                foreach (PrimitiveObjectToy primitive in modelRoot.GetComponentsInChildren<PrimitiveObjectToy>(true))
                {
                    if (primitive == null)
                        continue;

                    armory.PromotePrimitive(primitive);
                    primitive.NetworkPrimitiveFlags &= ~PrimitiveFlags.Visible;
                    primitive.NetworkPrimitiveFlags &= ~PrimitiveFlags.Collidable;
                }
            }

            if (toy != null && !toy.IsDestroyed)
                toy.Destroy();
            toy = null;
        }

        public void Dispose(Action<uint> unregister)
        {
            unregister(ToyNetId);
            if (toy != null && !toy.IsDestroyed)
                toy.Destroy();
            toy = null;
        }
    }

    private sealed class ArmoryInstance
    {
        private readonly List<ArmorStandSlot> armorStands = new();
        private Waypoint? roomWaypoint;
        private bool promotedWholeSchematic;

        public ArmoryInstance(SchematicObject schematic) => Schematic = schematic;

        public SchematicObject Schematic { get; }
        public bool IsValid => Schematic != null;
        public bool LootSpawnedThisRound { get; set; }

        /// <summary>
        /// 上空配置（例: 1040, 295, 960）で PickupStandardPhysics の RelativePosition が
        /// OutOfRange 破棄・WaypointChunkStreamer の GC による ID 失効を起こさないよう、
        /// 部屋常駐の静的 Waypoint を配置します。
        /// </summary>
        public void EnsureRoomWaypoint()
        {
            if (roomWaypoint != null || !IsValid)
                return;

            Vector3 center = Schematic.transform.TransformPoint(RoomWaypointLocalCenter);
            Waypoint wp = Waypoint.Create(
                parent: null,
                position: center,
                rotation: Quaternion.identity,
                scale: Vector3.one * 32f,
                priority: RoomWaypointPriority,
                visualizeBounds: false,
                spawn: false);
            wp.IsStatic = true;
            wp.MovementSmoothing = 0;
            wp.Spawn();
            roomWaypoint = wp;
        }

        public void InitializeArmorStands(Action<uint, ArmoryInstance, ArmorStandSlot> register)
        {
            for (int i = 1; i <= 3; i++)
            {
                SchematicBlock? anchor = Schematic.FindBlock($"Anchor_ArmorStand_{i}", allowPartial: false);
                SchematicBlock? modelBlock = Schematic.FindBlock($"ArmorModel_{i}", allowPartial: false);
                if (anchor == null)
                    continue;

                Vector3 worldPos = anchor.transform.position;
                InteractableToy toy = InteractableToy.Create(
                    worldPos,
                    anchor.transform.rotation,
                    ArmorInteractBoxScale,
                    parent: null,
                    networkSpawn: false);

                toy.Shape = InvisibleInteractableToy.ColliderShape.Box;
                toy.InteractionDuration = ArmorInteractDuration;
                InteractableHintMetadata.SetDisplayName(toy.Base, "コンバットアーマーを取得");
                toy.Spawn();

                uint netId = toy.Base.netId;
                var slot = new ArmorStandSlot(modelBlock?.transform, worldPos, netId, toy);
                armorStands.Add(slot);
                register(netId, this, slot);
            }
        }

        public void PromotePrimitive(PrimitiveObjectToy primitive)
        {
            PrimitiveOptimizationManager.Promote(primitive);
            if (!promotedWholeSchematic && primitive.netIdentity != null && primitive.netIdentity.netId == 0)
            {
                promotedWholeSchematic = true;
                PrimitiveOptimizationManager.PromoteSchematic(Schematic);
            }
        }

        public void Dispose(Action<uint> unregister)
        {
            foreach (ArmorStandSlot stand in armorStands)
                stand.Dispose(unregister);

            armorStands.Clear();

            if (roomWaypoint != null)
            {
                try
                {
                    roomWaypoint.Destroy();
                }
                catch
                {
                    // 破棄時の競合は無視する。
                }

                roomWaypoint = null;
            }
        }
    }
}
