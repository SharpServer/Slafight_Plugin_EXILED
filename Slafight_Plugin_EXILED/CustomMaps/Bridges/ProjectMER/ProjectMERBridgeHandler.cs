using InventorySystem.Items;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Exiled.API.Features;
using InventorySystem.Items.Pickups;
using LabApi.Events.Arguments.ServerEvents;
using MEC;
using Mirror;
using ProjectMER.Features;
using ProjectMER.Features.Interfaces;
using ProjectMER.Features.Objects;
using ProjectMER.Features.Serializable;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.API.Interface;
using UnityEngine;
using LabPlayer = LabApi.Features.Wrappers.Player;

namespace Slafight_Plugin_EXILED.CustomMaps.Bridges.ProjectMER;

/// <summary>
/// ProjectMER のマーカー・型情報・ItemSpawnPoint を Slafight API へ接続します。
/// マーカー処理はイベント駆動、型解決は起動時キャッシュです。
/// </summary>
public sealed class ProjectMERBridgeHandler : EventHandlerBase, IObjectPrefabInfoProvider
{
    private const double MarkerBudgetMilliseconds = 3.0;

    private readonly List<PendingMarker> pendingMarkers = [];
    private readonly HashSet<EntityId> pendingMarkerIds = [];
    private readonly Dictionary<EntityId, MarkerBinding> markerBindings = [];
    private readonly Dictionary<string, Type?> customItemTypes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IReadOnlyList<ObjectPrefabOptionInfo>> optionDefinitions =
        new(StringComparer.OrdinalIgnoreCase);

    private IReadOnlyList<ObjectPrefabTypeInfo> prefabTypes = [];
    private CoroutineHandle markerWorker;
    private int pendingMarkerIndex;

    public override void RegisterEvents()
    {
        SchematicObjectPrefabObject.Spawned += OnMarkerSpawned;
        SchematicObjectPrefabObject.Destroyed += OnMarkerDestroyed;

        base.RegisterEvents();
    }

    public override void UnregisterEvents()
    {
        SchematicObjectPrefabObject.Spawned -= OnMarkerSpawned;
        SchematicObjectPrefabObject.Destroyed -= OnMarkerDestroyed;

        base.UnregisterEvents();
    }

    protected override void OnEnabled()
    {
        BuildPrefabMetadataCache();
        BuildCustomItemTypeCache();
        ObjectPrefabInfoRegistry.Provider = this;
        ItemSpawnpointCustomItemRegistry.Register(TrySpawnCustomItem, TryGiveCustomItem, TryGetCustomItemBaseType);

        // プラグインの再読込時だけ既存マーカーを一度回収する。通常経路は Spawned イベントのみ。
        foreach (SchematicObjectPrefabObject marker in
                 UnityEngine.Object.FindObjectsByType<SchematicObjectPrefabObject>())
            QueueMarker(marker);
    }

    protected override void OnDisposed()
    {
        ItemSpawnpointCustomItemRegistry.Unregister(TrySpawnCustomItem, TryGiveCustomItem);
        if (ReferenceEquals(ObjectPrefabInfoRegistry.Provider, this))
            ObjectPrefabInfoRegistry.Provider = null;

        StopMarkerWorker();
        DestroyBindings();
        pendingMarkers.Clear();
        pendingMarkerIds.Clear();
        pendingMarkerIndex = 0;
    }

    public override void OnServerRoundRestarted()
        => ResetRoundState();

    public override void OnServerRoundEnded(RoundEndedEventArgs ev)
        => ResetRoundState();

    private void ResetRoundState()
    {
        StopMarkerWorker();
        ReleaseBindings();
        pendingMarkers.Clear();
        pendingMarkerIds.Clear();
        pendingMarkerIndex = 0;
    }

    public IReadOnlyList<ObjectPrefabTypeInfo> GetPrefabTypes() => prefabTypes;

    public bool TryGetOptionDefinitions(
        string prefabTypeName,
        out IReadOnlyList<ObjectPrefabOptionInfo> definitions,
        out string error)
    {
        definitions = [];
        if (!ObjectPrefabRegistry.TryResolveExact(prefabTypeName, out ObjectPrefabDescriptor descriptor, out error))
            return false;

        if (!optionDefinitions.TryGetValue(descriptor.Key, out definitions!))
        {
            error = $"ObjectPrefab '{descriptor.Key}' has no cached option schema.";
            return false;
        }

        error = string.Empty;
        return true;
    }

    private void BuildPrefabMetadataCache()
    {
        ObjectPrefabDescriptor[] descriptors = [.. ObjectPrefabRegistry.All];
        prefabTypes =
        [
            .. descriptors.Select(descriptor => new ObjectPrefabTypeInfo
            {
                Key = descriptor.Key,
                DisplayName = descriptor.DisplayName,
                Aliases = descriptor.Aliases,
            })
        ];

        optionDefinitions.Clear();
        foreach (ObjectPrefabDescriptor descriptor in descriptors)
        {
            if (!ObjectPrefabRegistry.TryCreate(descriptor, out ObjectPrefab prefab, out string error))
            {
                Log.Warn($"[ProjectMERBridge] {descriptor.Key} の Option 定義をキャッシュできませんでした: {error}");
                continue;
            }

            optionDefinitions[descriptor.Key] =
            [
                .. prefab.GetOptionDefinitions()
                    .Select(definition => new ObjectPrefabOptionInfo
                    {
                        Name = definition.Name,
                        ValueType = definition.ValueType,
                        DefaultValue = definition.DefaultValue,
                        ConstraintDescription = definition.ConstraintDescription,
                    })
            ];
        }
    }

    private void BuildCustomItemTypeCache()
    {
        customItemTypes.Clear();
        foreach (Type type in TypeParser.FindTypes<CustomItem>())
        {
            AddUnambiguousCustomItemName(type.Name, type);
            if (!string.IsNullOrWhiteSpace(type.FullName))
                customItemTypes[type.FullName!] = type;
        }
    }

    private void AddUnambiguousCustomItemName(string name, Type type)
    {
        if (!customItemTypes.TryGetValue(name, out Type? existing))
            customItemTypes[name] = type;
        else if (existing != type)
            customItemTypes[name] = null;
    }

    private bool TryResolveCustomItem(string name, out Type type)
    {
        type = null!;
        string key = name?.Trim() ?? string.Empty;
        if (key.Length == 0)
            return false;

        if (customItemTypes.TryGetValue(key, out Type? cached))
        {
            type = cached!;
            return cached != null;
        }

        // LegacyName は初回だけ TypeParser へ問い合わせ、失敗も含めて記憶する。
        if (TypeParser.TryParse<CustomItem>(key, out Type? resolved))
        {
            customItemTypes[key] = resolved;
            type = resolved!;
            return true;
        }

        customItemTypes[key] = null;
        return false;
    }

    private bool TryGetCustomItemBaseType(string key, out ItemType baseType)
    {
        baseType = ItemType.None;
        if (!TryResolveCustomItem(key, out Type type)) return false;
        baseType = ((CustomItem)Activator.CreateInstance(type, nonPublic: true)).BaseType;
        return baseType != ItemType.None;
    }

    private bool TrySpawnCustomItem(
        string customItemKey,
        SerializableItemSpawnpoint spawnpoint,
        Vector3 position,
        Quaternion rotation,
        Transform parent,
        out ItemPickupBase? pickup)
    {
        pickup = null;
        if (!TryResolveCustomItem(customItemKey, out Type type))
            return false;

        CustomItem custom = CustomItem.Spawn(type, position, rotation, spawnpoint.Scale);
        pickup = custom?.Pickup?.Base;
        if (pickup == null)
        {
            Log.Warn($"[ProjectMERBridge] Custom item '{customItemKey}' の Pickup スポーンに失敗しました。");
            return false;
        }

        pickup.transform.SetParent(parent, true);
        Log.Warn($"[ProjectMERBridge] Custom item '{customItemKey}' を serial={pickup.Info.Serial} でスポーンしました。 " +
                 $"requestedPos={position} actualPos={pickup.transform.position} scale={pickup.transform.lossyScale}");
        return true;
    }

    private bool TryGiveCustomItem(string customItemKey, ItemPickupBase pickup, LabPlayer player)
    {
        if (!TryResolveCustomItem(customItemKey, out Type type))
        {
            Log.Warn($"[ProjectMERBridge] Custom item '{customItemKey}' を解決できず、拾得時付与に失敗しました。");
            return false;
        }

        if (player?.ReferenceHub == null)
        {
            Log.Warn($"[ProjectMERBridge] Custom item '{customItemKey}' の付与先プレイヤーの ReferenceHub がありません。");
            return false;
        }

        Player target = Player.Get(player.ReferenceHub);
        if (target is null)
        {
            Log.Warn($"[ProjectMERBridge] Custom item '{customItemKey}' の付与先 Exiled Player を取得できませんでした。");
            return false;
        }

        if (CustomItem.Give(type, target) is null)
        {
            Log.Warn($"[ProjectMERBridge] Custom item '{customItemKey}' のインベントリ付与に失敗しました。");
            return false;
        }

        return true;
    }

    private void OnMarkerSpawned(SchematicObjectPrefabObject marker) => QueueMarker(marker);

    private void QueueMarker(SchematicObjectPrefabObject marker)
    {
        if (marker == null)
            return;

        EntityId id = marker.GetEntityId();
        if (!pendingMarkerIds.Add(id))
            return;

        pendingMarkers.Add(new PendingMarker(id, marker));
        if (!markerWorker.IsRunning)
            markerWorker = Timing.RunCoroutine(ProcessMarkers());
    }

    private IEnumerator<float> ProcessMarkers()
    {
        // SchematicObject の構築中へ再入しないよう、最低 1 フレーム待つ。
        yield return Timing.WaitForOneFrame;

        var stopwatch = new Stopwatch();
        while (pendingMarkerIndex < pendingMarkers.Count)
        {
            stopwatch.Restart();
            do
            {
                PendingMarker pending = pendingMarkers[pendingMarkerIndex++];
                pendingMarkerIds.Remove(pending.Id);
                if (pending.Marker != null && pending.Marker.GetEntityId() == pending.Id)
                    ApplyMarker(pending.Id, pending.Marker);
            }
            while (pendingMarkerIndex < pendingMarkers.Count &&
                   stopwatch.Elapsed.TotalMilliseconds < MarkerBudgetMilliseconds);

            if (pendingMarkerIndex < pendingMarkers.Count)
                yield return Timing.WaitForOneFrame;
        }

        pendingMarkers.Clear();
        pendingMarkerIndex = 0;
        markerWorker = default;
    }

    private void ApplyMarker(EntityId markerId, SchematicObjectPrefabObject marker)
    {
        if (!ObjectPrefabRegistry.TryResolveExact(marker.PrefabType, out ObjectPrefabDescriptor descriptor, out string error))
        {
            Log.Warn($"[ProjectMERBridge] ObjectPrefab marker '{marker.name}' を解決できません: {error}");
            RemoveBinding(markerId, destroyPrefab: true);
            return;
        }

        if (markerBindings.TryGetValue(markerId, out MarkerBinding existing) &&
            existing.Marker == marker && existing.Prefab.GetType() == descriptor.PrefabType)
        {
            DetachFromMarker(existing.Prefab);
            ConfigurePrefab(existing.Prefab, marker);
            AttachToMarker(existing.Prefab, marker);
            return;
        }

        RemoveBinding(markerId, destroyPrefab: true);
        if (!ObjectPrefabRegistry.TryCreate(descriptor, out ObjectPrefab prefab, out error))
        {
            Log.Warn($"[ProjectMERBridge] ObjectPrefab marker '{marker.name}' の生成に失敗しました: {error}");
            return;
        }

        ConfigurePrefab(prefab, marker);
        try
        {
            prefab.Create();
            AttachToMarker(prefab, marker);
            markerBindings[markerId] = new MarkerBinding(marker, prefab);
        }
        catch (Exception exception)
        {
            prefab.Destroy();
            Log.Error($"[ProjectMERBridge] ObjectPrefab '{descriptor.Key}' の Create に失敗しました: {exception}");
        }
    }

    private static void ConfigurePrefab(ObjectPrefab prefab, SchematicObjectPrefabObject marker)
    {
        prefab.Position = marker.transform.position;
        prefab.Rotation = marker.transform.rotation;
        prefab.Scale = marker.transform.lossyScale;
        prefab.MaxRooms = marker.MaxRooms <= 0 ? 1 : marker.MaxRooms;
        prefab.AutoDestroyEnabled = marker.AutoDestroyEnabled;
        prefab.AutoDestroyTime = marker.AutoDestroyTime;
        prefab.ApplyOptions(marker.Options ?? []);
        prefab.Tag = marker.EffectiveTag;
        if (prefab is IObjectPrefabMarkerReceiver receiver)
            receiver.BindMarker(marker);
        prefab.SyncManagedObjects();
    }

    private static void AttachToMarker(ObjectPrefab prefab, SchematicObjectPrefabObject marker)
    {
        if (!prefab.FollowMarkerTransform || marker == null)
            return;

        // AdminToy は直親の netId とローカル座標を送る。サーバーにしかないマーカーを
        // 親にすると、クライアントでは親なしでその座標（ほぼ原点）が使われてしまう。
        // マップ直置きならワールド座標のまま、埋め込みなら同期される最寄りの親に追従する。
        Transform parent = marker.transform;
        while (parent != null && (!parent.TryGetComponent(out NetworkIdentity identity) || identity.netId == 0))
            parent = parent.parent;

        if (parent == null)
            return;

        if (prefab.Schematic != null)
            prefab.Schematic.transform.SetParent(parent, true);

        foreach (InteractableHandle handle in prefab.Interactables)
        {
            if (handle.OwnsToy && handle.Toy?.Transform != null)
                handle.Toy.Transform.SetParent(parent, true);
        }
    }

    private static void DetachFromMarker(ObjectPrefab prefab)
    {
        if (prefab.Schematic != null)
            prefab.Schematic.transform.SetParent(null, true);

        foreach (InteractableHandle handle in prefab.Interactables)
        {
            if (handle.OwnsToy && handle.Toy?.Transform != null)
                handle.Toy.Transform.SetParent(null, true);
        }
    }

    private void OnMarkerDestroyed(SchematicObjectPrefabObject marker)
    {
        if (ReferenceEquals(marker, null))
            return;

        EntityId markerId = marker.GetEntityId();
        pendingMarkerIds.Remove(markerId);
        RemoveBinding(markerId, destroyPrefab: true);
    }

    private void RemoveBinding(EntityId markerId, bool destroyPrefab)
    {
        if (!markerBindings.TryGetValue(markerId, out MarkerBinding binding))
            return;

        markerBindings.Remove(markerId);
        if (destroyPrefab)
            binding.Prefab.Destroy();
    }

    private void DestroyBindings()
    {
        foreach (MarkerBinding binding in markerBindings.Values.ToArray())
            binding.Prefab.Destroy();
        markerBindings.Clear();
    }

    private void ReleaseBindings()
    {
        foreach (MarkerBinding binding in markerBindings.Values.ToArray())
            binding.Prefab.InvokeRoundRestarting();
        markerBindings.Clear();
    }

    private void StopMarkerWorker()
    {
        if (markerWorker.IsRunning)
            Timing.KillCoroutines(markerWorker);
        markerWorker = default;
    }

    private readonly struct PendingMarker(EntityId id, SchematicObjectPrefabObject marker)
    {
        public EntityId Id { get; } = id;
        public SchematicObjectPrefabObject Marker { get; } = marker;
    }

    private readonly struct MarkerBinding(SchematicObjectPrefabObject marker, ObjectPrefab prefab)
    {
        public SchematicObjectPrefabObject Marker { get; } = marker;
        public ObjectPrefab Prefab { get; } = prefab;
    }
}
