using System;
using System.Collections.Generic;
using System.Reflection;
using AdminToys;
using InventorySystem;
using InventorySystem.Configs;
using InventorySystem.Items;
using InventorySystem.Items.Armor;
using InventorySystem.Items.Pickups;
using LabApi.Events.Arguments.PlayerEvents;
using LabApi.Events.Arguments.Scp914Events;
using LabApi.Events.Arguments.ServerEvents;
using LabApi.Events.Handlers;
using MEC;
using PlayerRoles;
using ProjectMER.Features;
using ProjectMER.Features.Enums;
using ProjectMER.Features.Objects;
using Slafight_Plugin_EXILED.API.Enums;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;

using Log = Exiled.API.Features.Log;
using Player = Exiled.API.Features.Player;
using ExiledItem = Exiled.API.Features.Items.Item;
using Item = LabApi.Features.Wrappers.Item;
using Pickup = LabApi.Features.Wrappers.Pickup;
using LabPlayer = LabApi.Features.Wrappers.Player;
using LightSourceToy = LabApi.Features.Wrappers.LightSourceToy;
using InteractableToy = LabApi.Features.Wrappers.InteractableToy;

namespace Slafight_Plugin_EXILED.API.Core.Features;

/// <summary>
/// カスタムアイテムです。アイテム 1 個 (シリアル) につき 1 インスタンス生成され、型そのものが識別子になります。
/// </summary>
/// <remarks>実体とイベントは LabApi のものを使いますが、プレイヤーは EXILED の <see cref="Player"/> で渡します。</remarks>
public abstract class CustomItem
{
    private static readonly Dictionary<ushort, CustomItem> BySerial = new Dictionary<ushort, CustomItem>();
    private static readonly Dictionary<InvisibleInteractableToy, CustomItem> ByInteractable = new Dictionary<InvisibleInteractableToy, CustomItem>();

    private const float MinimumInteractableExtent = 0.14f;
    private const float MaximumInteractableExtent = 1.5f;

    private static bool globalEventsRegistered;

    private LightSourceToy? pickupLight;

    private SchematicObject? pickupSchematic;

    private InteractableToy? pickupInteractable;
    private CoroutineHandle pickupUprightCoroutine;

    private ushort trackedSerial;
    private bool eventsRegistered;
    private bool pickupStored;
    private bool isCoinProxyPickup;
    private bool pickingUpViaProxy;
    private bool pendingThrowProxyReplacement;

    // CustomHybrid のモード定義が、実際に紐付いた物理アイテムを参照するための文脈。
    private ushort hybridContextSerial;
    private Action hybridDestroyAction;
    private Action hybridRefreshPickupSchematicAction;

    /// <summary>
    /// このアイテムのシリアルです。生成時に決まります。
    /// </summary>
    public ushort Serial => trackedSerial != 0 ? trackedSerial : hybridContextSerial;

    /// <summary>
    /// 土台になるバニラアイテムです。
    /// </summary>
    public abstract ItemType BaseType { get; }

    /// <summary>
    /// 表示名です。既定はクラス名。
    /// </summary>
    public virtual string Name => GetType().Name;

    /// <summary>
    /// 説明です。
    /// </summary>
    public virtual string Description => string.Empty;

    /// <summary>
    /// このアイテム自身をカテゴリ所持上限へ数えないか。総インベントリ上限は変わりません。
    /// </summary>
    public virtual bool IgnoreCategoryLimits => false;

    /// <summary>
    /// 拾ったときに本人へ出す文言です。null / 空なら出しません。
    /// </summary>
    protected virtual string PickupHint => $"<size=24>あなたは{Name}を拾いました！\n{Description}</size>";

    /// <summary>
    /// 手に持ち替えたときに本人へ出す文言です。null / 空なら出しません。
    /// </summary>
    protected virtual string SelectedHint => $"<size=24>あなたは{Name}を選択しました！\n{Description}</size>";

    /// <summary><see cref="PickupHint"/> の表示秒数です。</summary>
    protected virtual float PickupHintDuration => 6f;

    /// <summary><see cref="SelectedHint"/> の表示秒数です。</summary>
    protected virtual float SelectedHintDuration => 5f;

    /// <summary>
    /// 地面に落ちている間、ピックアップを光らせるかどうか。
    /// 暗がりで見失いやすい特別なアイテムだけ true にします。
    /// </summary>
    protected virtual bool PickupLightEnabled => Rarity != Rarity.None;

    /// <summary>ピックアップライトの色です。</summary>
    protected virtual Color PickupLightColor => Rarity == Rarity.None ? Color.white : GetRarityColor(Rarity);

    /// <summary>ピックアップライトの強さです。</summary>
    protected virtual float PickupLightIntensity => 0.7f;

    /// <summary>ピックアップライトの届く距離です。</summary>
    protected virtual float PickupLightRange => 3.75f;

    /// <summary>ピックアップライトの影です。既定は影なし。</summary>
    protected virtual LightShadows PickupLightShadowType => LightShadows.None;

    /// <summary>
    /// ピックアップに重ねる ProjectMER スキマティック名です。null / 空なら重ねません。
    /// </summary>
    protected virtual string PickupSchematicName => null;

    /// <summary>重ねるスキマティックの拡大率です。</summary>
    protected virtual Vector3 PickupSchematicScale => Vector3.one;

    /// <summary>重ねるスキマティックの親ピックアップ基準のローカルオフセットです。</summary>
    protected virtual Vector3 PickupSchematicOffset => Vector3.zero;

    /// <summary>重ねるスキマティックの親ピックアップ基準のローカル回転オフセットです。</summary>
    protected virtual Quaternion PickupSchematicRotationOffset => Quaternion.identity;

    /// <summary>
    /// true のとき、地面の Pickup 親を極小の Coin へ差し替えて元のアイテムモデルを隠します。
    /// 既定では <see cref="PickupSchematicName"/> が指定されていれば有効です。
    /// </summary>
    protected virtual bool UseSchematicPickupProxy => !string.IsNullOrEmpty(PickupSchematicName);

    /// <summary>
    /// true のとき、<see cref="UseSchematicPickupProxy"/> 利用時にスキマティックの寸法に合わせた
    /// InteractableToy を重ねて取得判定を行います。既定は false（親の Coin Pickup 自身の取得判定を使用）。
    /// </summary>
    protected virtual bool UseSchematicPickupInteractable => false;

    /// <summary>
    /// true のとき、地面に落とした / 投げたピックアップが着地して静止したタイミングで
    /// 姿勢の上方向を強制的にワールド Y+ へ水平整列させます。既定は false。
    /// </summary>
    protected virtual bool ForcePickupUprightOnLanding => false;

    /// <summary>
    /// 地面からの取得所要時間 (秒) です。null のときは <see cref="BaseType"/> の標準重量（または <see cref="Customize(Pickup)"/> で変更した重量）に自動同期します。
    /// </summary>
    protected virtual float? PickupDuration => null;

    /// <summary>
    /// スキマティック取得用 InteractableToy のサイズ明示上書きです。null ならスキマティックの外接ボックスから自動算出します。
    /// </summary>
    protected virtual Vector3? PickupInteractableSizeOverride => null;

    /// <summary>
    /// スキマティック取得用 InteractableToy の中心オフセット補正です。
    /// </summary>
    protected virtual Vector3 PickupInteractableOffset => Vector3.zero;

    /// <summary>
    /// スキマティックの外接ボックスへ足す余白 (m) です。
    /// </summary>
    protected virtual float PickupInteractablePadding => 0.04f;

    /// <summary>
    /// アイテムのレアリティです。ライト未設定の時レアリティ標準ライトが使われます。
    /// </summary>
    public virtual Rarity Rarity => Rarity.None;

    /// <summary>
    /// インベントリ内の実体です。地面に落ちていれば null。
    /// </summary>
    public Item Item
    {
        get
        {
            ushort serial = Serial;
            if (serial == 0) return null;

            // シリアルキャッシュは生成直後だとまだ埋まっていないことがある。
            // EXILED が保持している実体から取得すれば LabApi 側のラッパーも同期的に作られる。
            return Item.Get(serial) ??
                   (ExiledItem.Get(serial) is { } item ? Item.Get(item.Base) : null);
        }
    }

    /// <summary>
    /// 地面のピックアップです。誰かが持っていれば null。
    /// </summary>
    public Pickup Pickup
    {
        get
        {
            ushort serial = Serial;
            if (serial == 0) return null;

            return Pickup.Get(serial) ??
                   (Exiled.API.Features.Pickups.Pickup.Get(serial) is { } pickup
                       ? Pickup.Get(pickup.Base)
                       : null);
        }
    }

    /// <summary>
    /// 現在の所持者です。地面にあれば null。
    /// </summary>
    public Player Owner => ToExiled(Item?.CurrentOwner);

    /// <summary>
    /// 追跡中のカスタムアイテムをすべて返します。
    /// </summary>
    public static IReadOnlyCollection<CustomItem> Tracked => BySerial.Values;

    /// <summary>
    /// 指定したアセンブリで定義されたカスタムアイテムの追跡だけを解除します。
    /// </summary>
    public static void ReleaseAssembly(Assembly assembly)
    {
        if (assembly is null) return;

        foreach (CustomItem custom in new List<CustomItem>(BySerial.Values))
        {
            if (custom.GetType().Assembly == assembly)
                custom.Release();
        }
    }

    /// <summary>
    /// 全アイテムを解放し、静的イベント購読を解除します。
    /// </summary>
    public static void Shutdown()
    {
        OnRoundRestarted();

        UnregisterGlobalEvents();
    }

    /// <summary>
    /// このシリアルのカスタムアイテムです。無ければ null。
    /// </summary>
    public static CustomItem Of(ushort serial) =>
        BySerial.TryGetValue(serial, out CustomItem item) ? item : null;

    /// <summary>
    /// このシリアルのカスタムアイテムを <typeparamref name="T"/> として返します。
    /// 別の種類か、カスタムアイテムでなければ null。
    /// </summary>
    public static T Of<T>(ushort serial) where T : CustomItem => Of(serial) as T;

    /// <inheritdoc cref="Of(ushort)"/>
    public static CustomItem Of(Item item) => item is null ? null : Of(item.Serial);

    /// <inheritdoc cref="Of{T}(ushort)"/>
    public static T Of<T>(Item item) where T : CustomItem => item is null ? null : Of<T>(item.Serial);

    /// <inheritdoc cref="Of(ushort)"/>
    public static CustomItem Of(Pickup pickup) => pickup is null ? null : Of(pickup.Serial);

    /// <inheritdoc cref="Of{T}(ushort)"/>
    public static T Of<T>(Pickup pickup) where T : CustomItem => pickup is null ? null : Of<T>(pickup.Serial);

    /// <summary>
    /// このシリアルがカスタムアイテムなら、そのインスタンスを返します。
    /// </summary>
    public static bool TryGet(ushort serial, out CustomItem customItem)
    {
        customItem = Of(serial);
        return customItem is not null;
    }

    /// <summary>
    /// このシリアルが <typeparamref name="T"/> のカスタムアイテムなら、
    /// 型付けされたインスタンスを返します。
    /// </summary>
    public static bool TryGet<T>(ushort serial, out T customItem) where T : CustomItem
    {
        customItem = Of<T>(serial);
        return customItem is not null;
    }

    /// <inheritdoc cref="TryGet(ushort, out CustomItem)"/>
    public static bool TryGet(Item item, out CustomItem customItem) =>
        TryGet(item?.Serial ?? 0, out customItem);

    /// <inheritdoc cref="TryGet{T}(ushort, out T)"/>
    public static bool TryGet<T>(Item item, out T customItem) where T : CustomItem =>
        TryGet(item?.Serial ?? 0, out customItem);

    /// <inheritdoc cref="TryGet(ushort, out CustomItem)"/>
    public static bool TryGet(Pickup pickup, out CustomItem customItem) =>
        TryGet(pickup?.Serial ?? 0, out customItem);

    /// <inheritdoc cref="TryGet{T}(ushort, out T)"/>
    public static bool TryGet<T>(Pickup pickup, out T customItem) where T : CustomItem =>
        TryGet(pickup?.Serial ?? 0, out customItem);

    /// <summary>
    /// このシリアルが T のカスタムアイテムかどうか。
    /// </summary>
    public static bool Is<T>(ushort serial) where T : CustomItem => Of(serial) is T;

    /// <summary>
    /// このシリアルが何らかのカスタムアイテムなら、そのインスタンスを返します。
    /// </summary>
    public static bool Is(ushort serial, out CustomItem customItem) => TryGet(serial, out customItem);

    /// <summary>
    /// このシリアルが <typeparamref name="T"/> なら、型付けされたインスタンスを返します。
    /// </summary>
    public static bool Is<T>(ushort serial, out T customItem) where T : CustomItem =>
        TryGet(serial, out customItem);

    /// <summary>
    /// このシリアルが実行時に指定した型なら、そのインスタンスを返します。
    /// 派生型も一致します。
    /// </summary>
    public static bool Is(ushort serial, Type customItemType, out CustomItem customItem)
    {
        customItem = Of(serial);
        return customItemType is not null && customItem is not null && customItemType.IsInstanceOfType(customItem);
    }

    /// <inheritdoc cref="Is(ushort, out CustomItem)"/>
    public static bool Is(Item item, out CustomItem customItem) => TryGet(item, out customItem);

    /// <inheritdoc cref="Is{T}(ushort, out T)"/>
    public static bool Is<T>(Item item, out T customItem) where T : CustomItem => TryGet(item, out customItem);

    /// <inheritdoc cref="Is(ushort, Type, out CustomItem)"/>
    public static bool Is(Item item, Type customItemType, out CustomItem customItem) =>
        Is(item?.Serial ?? 0, customItemType, out customItem);

    /// <inheritdoc cref="Is(ushort, out CustomItem)"/>
    public static bool Is(Pickup pickup, out CustomItem customItem) => TryGet(pickup, out customItem);

    /// <inheritdoc cref="Is{T}(ushort, out T)"/>
    public static bool Is<T>(Pickup pickup, out T customItem) where T : CustomItem => TryGet(pickup, out customItem);

    /// <inheritdoc cref="Is(ushort, Type, out CustomItem)"/>
    public static bool Is(Pickup pickup, Type customItemType, out CustomItem customItem) =>
        Is(pickup?.Serial ?? 0, customItemType, out customItem);

    /// <summary>
    /// プレイヤーに新しいカスタムアイテムを渡します。
    /// </summary>
    public static T Give<T>(Player player) where T : CustomItem, new() => (T)Give(new T(), player);

    /// <summary>
    /// 実行時に決めた型のアイテムをプレイヤーに渡します。
    /// </summary>
    public static CustomItem Give(Type type, Player player) => Give(Instantiate(type), player);

    /// <summary>
    /// 指定した位置に新しいカスタムアイテムを落とします。
    /// </summary>
    public static T Spawn<T>(Vector3 position, Quaternion? rotation = null, Vector3? scale = null)
        where T : CustomItem, new()
        => (T)Spawn(new T(), position, rotation, scale);

    /// <summary>
    /// 型を実行時に決めて、指定した位置に落とします。
    /// </summary>
    public static CustomItem Spawn(Type type, Vector3 position, Quaternion? rotation = null, Vector3? scale = null)
        => Spawn(Instantiate(type), position, rotation, scale);

    /// <summary>
    /// 既に存在するアイテムを、このカスタムアイテムとして追跡し始めます。
    /// SCP-914 での変換や、マップに配置済みのピックアップを引き取るときに使います。
    /// </summary>
    public static T Adopt<T>(ushort serial) where T : CustomItem, new() => (T)Adopt(new T(), serial);

    /// <summary>
    /// 型を実行時に決めて追跡し始めます。
    /// </summary>
    public static CustomItem Adopt(Type type, ushort serial) => Adopt(Instantiate(type), serial);

    /// <summary>
    /// このアイテムの追跡をやめます。以後、イベントは届きません。
    /// </summary>
    public void Release()
    {
        if (trackedSerial == 0) return;

        StopPickupUprightWatcher();
        DetachPickupLight();
        DetachPickupInteractable();
        DetachPickupSchematic();
        BySerial.Remove(trackedSerial);
        Invoke(StopTracking, nameof(OnTrackingStopped));
        trackedSerial = 0;
        pickupStored = false;
        isCoinProxyPickup = false;
        pickingUpViaProxy = false;
        pendingThrowProxyReplacement = false;
        hybridContextSerial = 0;
        hybridDestroyAction = null;
        hybridRefreshPickupSchematicAction = null;
    }

    // A container can destroy the world pickup while keeping the original
    // serial and the live custom instance, including its registered events.
    internal bool HasStoredPickup => pickupStored && ReferenceEquals(Of(trackedSerial), this);

    internal bool TryStorePickup(Pickup pickup)
    {
        if (pickupStored || !ReferenceEquals(Of(pickup), this) || !pickup.IsSpawned)
            return false;

        pickupStored = true;
        return true;
    }

    internal void RestoreStoredPickup(Item item)
    {
        if (!HasStoredPickup || !Check(item))
            return;

        pickupStored = false;
        ApplyItemCustomization(item, initialize: false);
    }

    /// <summary>
    /// このアイテムを消します。
    /// </summary>
    public void Destroy()
    {
        ushort serial = Serial;
        Pickup?.Destroy();

        if (Owner is { } owner && ExiledItem.Get(serial) is { } held)
            owner.RemoveItem(held);

        if (trackedSerial != 0)
            Release();
        else
            hybridDestroyAction?.Invoke();
    }

    /// <summary>
    /// 追跡開始時に追加イベントを購読します。インスタンスごとに 1 回だけ呼ばれます。
    /// シリアル変更では再購読せず、Release・破棄・ラウンド再開時に解除します。
    /// </summary>
    protected virtual void RegisterEvents() { }

    /// <summary>RegisterEvents で購読したイベントを解除します。Serial はまだ参照できます。</summary>
    protected virtual void UnregisterEvents() { }

    /// <summary>このインスタンスのシリアルかを判定します。未追跡なら false。</summary>
    public bool Check(ushort serial) => Serial != 0 && Serial == serial;

    /// <summary>このインスタンスのアイテムかを判定します。</summary>
    public bool Check(ExiledItem item) => item is not null && Check(item.Serial);

    /// <summary>このインスタンスのピックアップかを判定します。</summary>
    public bool Check(Exiled.API.Features.Pickups.Pickup pickup) => pickup is not null && Check(pickup.Serial);

    /// <summary>LabAPI のアイテムをシリアルで判定します。</summary>
    public bool Check(Item item) => item is not null && Check(item.Serial);

    /// <summary>LabAPI のピックアップをシリアルで判定します。</summary>
    public bool Check(Pickup pickup) => pickup is not null && Check(pickup.Serial);

    /// <summary>プレイヤーが現在手に持っているアイテムが、このインスタンスかを判定します。</summary>
    public bool Check(Player player) => player.IsSafePlayer() && Check(player.CurrentItem);

    /// <summary>旧 API と同じ名前で、プレイヤーの装備中アイテムを判定します。</summary>
    public bool CheckHeld(Player player) => Check(player);

    /// <summary>LabAPI プレイヤーの装備中アイテムを判定します。</summary>
    public bool Check(LabPlayer player) => player is not null && Check(ToExiled(player));

    /// <summary>シリアルへの追跡を開始した直後に呼ばれます。</summary>
    protected virtual void OnTrackingStarted()
    {
    }

    /// <summary>シリアルへの追跡を終了するときに呼ばれます。</summary>
    protected virtual void OnTrackingStopped()
    {
    }

    /// <summary><see cref="Spawn{T}"/> で地面へ生成された直後に呼ばれます。</summary>
    protected virtual void OnPickupSpawned(Pickup pickup)
    {
    }

    /// <summary>追跡中の Pickup 実体が破棄されたときに呼ばれます。</summary>
    protected virtual void OnPickupDestroyed(PickupDestroyedEventArgs ev)
    {
    }

    /// <summary>
    /// 通常アイテムを拾う直前に呼ばれます。<c>ev.IsAllowed = false</c> で拾得を止められます。
    /// </summary>
    protected virtual void OnPickupStarting(PlayerPickingUpItemEventArgs ev)
    {
    }

    /// <summary>アーマーを拾う直前に呼ばれます。</summary>
    protected virtual void OnArmorPickupStarting(PlayerPickingUpArmorEventArgs ev)
    {
    }

    /// <summary>SCP-330 のキャンディを拾う直前に呼ばれます。</summary>
    protected virtual void OnCandyPickupStarting(PlayerPickingUpScp330EventArgs ev)
    {
    }

    /// <summary>
    /// このアイテムの所持者が通常アイテムを拾う直前に呼ばれます。
    /// 所持者のインベントリを拡張するコンテナ系アイテムで使います。
    /// </summary>
    protected virtual void OnOwnerPickupStarting(PlayerPickingUpItemEventArgs ev)
    {
    }

    /// <summary>通常アイテムの拾得が完了したときに呼ばれます。</summary>
    protected virtual void OnPickupCompleted(PlayerPickedUpItemEventArgs ev)
    {
    }

    /// <summary>アーマーの拾得が完了したときに呼ばれます。</summary>
    protected virtual void OnArmorPickupCompleted(PlayerPickedUpArmorEventArgs ev)
    {
    }

    /// <summary>SCP-330 のキャンディの拾得が完了したときに呼ばれます。</summary>
    protected virtual void OnCandyPickupCompleted(PlayerPickedUpScp330EventArgs ev)
    {
    }

    /// <summary>
    /// 落とされる直前に呼ばれます。<c>ev.IsAllowed = false</c> で止められます。
    /// 投げ捨てを射出操作として使うアイテムは <c>ev.Throw</c> を見てください。
    /// </summary>
    protected virtual void OnDropStarting(PlayerDroppingItemEventArgs ev)
    {
    }

    /// <summary>落とし終えたときに呼ばれ、生成された Pickup も参照できます。</summary>
    protected virtual void OnDropCompleted(PlayerDroppedItemEventArgs ev)
    {
    }

    /// <summary>このアイテムへの持ち替えが完了したときに呼ばれます。</summary>
    protected virtual void OnSelected(PlayerChangedItemEventArgs ev)
    {
    }

    /// <summary>このアイテムから別のアイテムへ持ち替えたときに呼ばれます。</summary>
    protected virtual void OnDeselected(PlayerChangedItemEventArgs ev)
    {
    }

    /// <summary>使用モーションを開始する直前に呼ばれます。<c>ev.IsAllowed = false</c> で止められます。</summary>
    protected virtual void OnUseStarting(PlayerUsingItemEventArgs ev)
    {
    }

    /// <summary>
    /// バニラの使用効果が適用される直前に呼ばれます。<c>IsAllowed = false</c> で差し替えると <see cref="OnUseCompleted"/> は呼ばれません。
    /// </summary>
    protected virtual void OnUseEffectsApplying(PlayerItemUsageEffectsApplyingEventArgs ev)
    {
    }

    /// <summary>
    /// 使用とバニラ効果の適用が完了したときに呼ばれます。
    /// <see cref="OnUseEffectsApplying"/> で差し止めた場合は呼ばれません。
    /// </summary>
    protected virtual void OnUseCompleted(PlayerUsedItemEventArgs ev)
    {
    }

    /// <summary>使用のキャンセルを要求したときに呼ばれます。</summary>
    protected virtual void OnUseCancelling(PlayerCancellingUsingItemEventArgs ev)
    {
    }

    /// <summary>使用のキャンセルが完了したときに呼ばれます。</summary>
    protected virtual void OnUseCancelled(PlayerCancelledUsingItemEventArgs ev)
    {
    }

    /// <summary>発砲直前に呼ばれます。</summary>
    protected virtual void OnShotStarting(PlayerShootingWeaponEventArgs ev)
    {
    }

    /// <summary>発砲完了時に呼ばれ、発砲イベントの詳細も参照できます。</summary>
    protected virtual void OnShotCompleted(PlayerShotWeaponEventArgs ev)
    {
    }

    /// <summary>空撃ちの直前に呼ばれます。</summary>
    protected virtual void OnDryFireStarting(PlayerDryFiringWeaponEventArgs ev)
    {
    }

    /// <summary>空撃ちが完了したときに呼ばれます。</summary>
    protected virtual void OnDryFireCompleted(PlayerDryFiredWeaponEventArgs ev)
    {
    }

    /// <summary>リロード直前に呼ばれます。</summary>
    protected virtual void OnReloadStarting(PlayerReloadingWeaponEventArgs ev)
    {
    }

    /// <summary>リロード完了時に呼ばれます。</summary>
    protected virtual void OnReloadCompleted(PlayerReloadedWeaponEventArgs ev)
    {
    }

    /// <summary>アタッチメント変更直前に呼ばれます。</summary>
    protected virtual void OnAttachmentsChanging(PlayerChangingAttachmentsEventArgs ev)
    {
    }

    /// <summary>アタッチメント変更完了時に呼ばれます。</summary>
    protected virtual void OnAttachmentsChanged(PlayerChangedAttachmentsEventArgs ev)
    {
    }

    /// <summary>このアイテムを手に持った攻撃者が別プレイヤーを傷つける直前に呼ばれます。</summary>
    protected virtual void OnHurtingPlayer(PlayerHurtingEventArgs ev)
    {
    }

    /// <summary>
    /// このアイテムの所持者が傷つけられる直前に呼ばれます。
    /// アーマーや護符のように、選択中でなくても所持者へ作用するアイテムで使います。
    /// </summary>
    protected virtual void OnOwnerHurting(PlayerHurtingEventArgs ev)
    {
    }

    /// <summary>このアイテムの所持者が死亡する直前に呼ばれます。</summary>
    protected virtual void OnOwnerDying(PlayerDyingEventArgs ev)
    {
    }

    /// <summary>投擲アイテムを投げる直前に呼ばれます。</summary>
    protected virtual void OnProjectileThrowStarting(PlayerThrowingProjectileEventArgs ev)
    {
    }

    /// <summary>投擲アイテムを投げた直後に呼ばれます。</summary>
    protected virtual void OnProjectileThrown(PlayerThrewProjectileEventArgs ev)
    {
    }

    /// <summary>キーカードの表面確認を始める直前に呼ばれます。</summary>
    protected virtual void OnKeycardInspectionStarting(PlayerInspectingKeycardEventArgs ev)
    {
    }

    /// <summary>キーカードの表面確認が完了したときに呼ばれます。</summary>
    protected virtual void OnKeycardInspected(PlayerInspectedKeycardEventArgs ev)
    {
    }

    /// <summary>SCP-914 が地面の Pickup を処理する直前に呼ばれます。</summary>
    protected virtual void OnScp914ProcessingPickup(Scp914ProcessingPickupEventArgs ev)
    {
    }

    /// <summary>SCP-914 がインベントリアイテムを処理する直前に呼ばれます。</summary>
    protected virtual void OnScp914ProcessingInventoryItem(Scp914ProcessingInventoryItemEventArgs ev)
    {
    }

    /// <summary>
    /// Hybrid のモード切替などで、現在の物理アイテムの状態を保存します。
    /// 既定では保存する状態はありません。
    /// </summary>
    protected virtual object OnCaptureState(Item item) => null;

    /// <summary><see cref="OnCaptureState"/> で保存した状態を復元します。</summary>
    protected virtual void OnRestoreState(Item item, object state)
    {
    }

    /// <summary>
    /// Hybrid のモード切替で、このモードが手持ちになった直後に呼ばれます。
    /// </summary>
    protected virtual void OnModeActivated(Item item)
    {
    }

    /// <summary>
    /// インベントリ内の実体に対する見た目・性能の調整です。
    /// </summary>
    protected virtual void Customize(Item item)
    {
    }

    /// <summary>
    /// <see cref="Give{T}(Player)"/> で新規作成したアイテムを調整します。既定は <see cref="Customize(Item)"/> と同じです。
    /// </summary>
    protected virtual void CustomizeNewItem(Item item) => Customize(item);

    /// <summary>
    /// 地面のピックアップに対する見た目の調整です。
    /// </summary>
    protected virtual void Customize(Pickup pickup)
    {
    }

    /// <summary>
    /// 地面へ出す Pickup を生成します。Spawn は基底側が行うので、ここではしないでください。
    /// </summary>
    protected virtual Pickup CreatePickup(Vector3 position, Quaternion rotation, Vector3 scale) =>
        Pickup.Create(BaseType, position, rotation, scale, networkSpawn: false);

    /// <summary>
    /// 重ねているスキマティックを今の <see cref="PickupSchematicName"/> で作り直します。
    /// 状態で見た目が変わるアイテムが、状態を変えた後に呼びます。
    /// </summary>
    protected void RefreshPickupSchematic()
    {
        if (trackedSerial == 0 && hybridRefreshPickupSchematicAction != null)
        {
            hybridRefreshPickupSchematicAction();
            return;
        }

        DetachPickupInteractable();
        DetachPickupSchematic();
        AttachPickupSchematic();
        AttachPickupInteractable();
    }

    private static CustomItem Give(CustomItem custom, Player player)
    {
        if (custom is null || player is null) return null;

        if (player.AddItem(custom.BaseType) is not { } item) return null;

        custom.Attach(item.Serial);

        // AddItem の戻り値が持つ実体を直接橋渡しする。生成直後の serial 検索は
        // LabApi のキャッシュ登録より早いことがあり、その場合だけ初期調整が抜けていた。
        if (Item.Get(item.Base) is not { } wrapper)
        {
            Log.Error($"[Slafight] {custom.GetType().Name} の生成直後のアイテムを取得できませんでした (serial: {item.Serial})。");
            custom.Release();
            player.RemoveItem(item);
            return null;
        }

        custom.ApplyItemCustomization(wrapper, initialize: true);

        return custom;
    }

    private static CustomItem Spawn(CustomItem custom, Vector3 position, Quaternion? rotation, Vector3? scale)
    {
        if (custom is null) return null;

        // networkSpawn: false で作る。
        // Mirror の SpawnMessage はスケールを含むので、Customize で見た目を決めてから Spawn する。
        // 先にネットワーク生成すると UnSpawn → 変更 → Spawn の焼き直しが要り、netId も変わる。
        bool useProxy = custom.UseSchematicPickupProxy;
        Quaternion rot = rotation ?? Quaternion.identity;
        Vector3 scl = scale ?? Vector3.one;
        Pickup pickup = useProxy
            ? CreateCoinProxyPickup(position, rot, scl)
            : custom.CreatePickup(position, rot, scl);

        if (pickup is null) return null;

        custom.Attach(pickup.Serial);
        custom.PreparePickup(pickup, useProxy);

        pickup.Spawn();
        custom.Invoke(() => custom.OnPickupSpawned(pickup), nameof(OnPickupSpawned));
        custom.AttachPickupVisuals();

        return custom;
    }

    private static CustomItem Adopt(CustomItem custom, ushort serial)
    {
        if (custom is null) return null;

        custom.Attach(serial);

        if (custom.Item is { } item)
        {
            custom.ApplyItemCustomization(item, initialize: false);
        }
        else if (custom.Pickup is { } pickup)
        {
            bool useProxy = custom.UseSchematicPickupProxy;
            if (useProxy && pickup.Type != ItemType.Coin)
            {
                if (custom.TryReplacePickupWithCoinProxy(pickup, out Pickup proxy))
                {
                    custom.ApplyPickupCustomization(proxy);
                    custom.AttachPickupVisuals();
                    return custom;
                }
            }

            custom.PreparePickup(pickup, useProxy);
            custom.AttachPickupVisuals();
        }

        return custom;
    }

    /// <summary>
    /// 型からインスタンスを作ります。カスタムアイテムでない型を渡されたら null を返します。
    /// </summary>
    private static CustomItem Instantiate(Type type)
    {
        if (type is null || !typeof(CustomItem).IsAssignableFrom(type) || type.IsAbstract)
        {
            Log.Error($"[Slafight] {type?.FullName ?? "null"} はカスタムアイテムとして生成できません。");

            return null;
        }

        try
        {
            return (CustomItem)Activator.CreateInstance(type);
        }
        catch (Exception exception)
        {
            Log.Error($"[Slafight] カスタムアイテム {type.FullName} の生成に失敗しました: {exception}");

            return null;
        }
    }

    /// <summary>
    /// LabApi のプレイヤーを EXILED のものへ変換します。
    /// 機能側に LabApi の型を見せないための境界です。
    /// </summary>
    private static Player ToExiled(LabPlayer player) =>
        player?.ReferenceHub is { } hub ? Player.Get(hub) : null;

    public static Color GetRarityColor(Rarity rarity)
    {
        return rarity switch
        {
            Rarity.None => Color.black,
            Rarity.Common => Color.gray,
            Rarity.Uncommon => Color.green,
            Rarity.Rare => Color.cyan,
            Rarity.Epic => Color.magenta,
            Rarity.Legendary => Color.red,
            _ => Color.black
        };
    }

    /// <summary>
    /// ピックアップにライトを付けます。位置は親からのローカル座標です。
    /// </summary>
    private void AttachPickupLight()
    {
        if (!PickupLightEnabled || pickupLight is not null) return;
        if (Pickup is not { } pickup) return;

        LightSourceToy light = LightSourceToy.Create(
            Vector3.zero,
            Quaternion.identity,
            Vector3.one,
            pickup.Transform,
            networkSpawn: false);

        if (light is null) return;

        light.Color = PickupLightColor;
        light.Intensity = PickupLightIntensity;
        light.Range = PickupLightRange;
        light.ShadowType = PickupLightShadowType;
        light.Spawn();

        pickupLight = light;
    }

    /// <summary>ピックアップライトを片付けます。二重に呼んでも安全です。</summary>
    private void DetachPickupLight()
    {
        if (pickupLight is null) return;

        // ピックアップごと消えたときは子のライトも一緒に消えている。
        if (!pickupLight.IsDestroyed)
            pickupLight.Destroy();

        pickupLight = null;
    }

    /// <summary>ライト・スキマティック・スキマティック取得用 Interactable をまとめて付与します。</summary>
    private void AttachPickupVisuals()
    {
        AttachPickupLight();
        AttachPickupSchematic();
        AttachPickupInteractable();
        StartPickupUprightWatcher();
    }

    private void StartPickupUprightWatcher()
    {
        StopPickupUprightWatcher();
        if (!ForcePickupUprightOnLanding) return;
        if (Pickup is not { } pickup) return;

        pickupUprightCoroutine = Timing.RunCoroutine(WatchPickupLandingUpright(pickup, Serial));
    }

    private void StopPickupUprightWatcher()
    {
        if (pickupUprightCoroutine.IsRunning)
            Timing.KillCoroutines(pickupUprightCoroutine);

        pickupUprightCoroutine = default;
    }

    private IEnumerator<float> WatchPickupLandingUpright(Pickup pickup, ushort expectedSerial)
    {
        const float tick = 0.05f;
        const float minWaitSeconds = 0.15f;
        const float requiredSettledSeconds = 0.20f;
        const float maxWaitSeconds = 3.0f;

        float elapsed = 0f;
        float settled = 0f;

        while (elapsed < maxWaitSeconds)
        {
            yield return Timing.WaitForSeconds(tick);
            elapsed += tick;

            if (Serial != expectedSerial || pickup == null || !pickup.IsSpawned || pickup.Transform == null)
                yield break;

            if (elapsed < minWaitSeconds)
                continue;

            Rigidbody? rb = pickup.Rigidbody;
            bool isSettled = rb == null ||
                             rb.IsSleeping() ||
                             (rb.linearVelocity.sqrMagnitude <= 0.04f && rb.angularVelocity.sqrMagnitude <= 0.36f);

            if (isSettled)
                settled += tick;
            else
                settled = 0f;

            if (settled >= requiredSettledSeconds)
                break;
        }

        if (Serial != expectedSerial || pickup == null || !pickup.IsSpawned || pickup.Transform == null)
            yield break;

        AlignPickupUpright(pickup, liftSlightly: pickup.Transform.up.y < 0.96f);

        // 軽く持ち上げて水平化させた後、跳ね返りで再び傾いた場合のためにもう一度だけ確定補正する。
        yield return Timing.WaitForSeconds(0.25f);

        if (Serial != expectedSerial || pickup == null || !pickup.IsSpawned || pickup.Transform == null)
            yield break;

        if (pickup.Transform.up.y < 0.98f)
            AlignPickupUpright(pickup, liftSlightly: false);
    }

    private static void AlignPickupUpright(Pickup pickup, bool liftSlightly)
    {
        Transform tf = pickup.Transform;
        if (tf == null) return;

        // 水平方向の向き（Yaw）は保ったまま、上方向（up）をワールド Y+ へ強制整列させる。
        Vector3 horizontalForward = tf.forward;
        horizontalForward.y = 0f;
        if (horizontalForward.sqrMagnitude < 0.001f)
        {
            horizontalForward = Vector3.Cross(Vector3.up, tf.right);
            horizontalForward.y = 0f;
        }

        Quaternion uprightRotation = horizontalForward.sqrMagnitude > 0.001f
            ? Quaternion.LookRotation(horizontalForward.normalized, Vector3.up)
            : Quaternion.identity;

        Vector3 targetPos = liftSlightly ? tf.position + Vector3.up * 0.015f : tf.position;
        tf.SetPositionAndRotation(targetPos, uprightRotation);

        if (pickup.Rigidbody is { } rb)
        {
            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
            rb.position = targetPos;
            rb.rotation = uprightRotation;
            // スリープ状態だと PickupStandardPhysics が姿勢更新を送信しないため一度起こす。
            rb.WakeUp();
        }
    }

    private static Pickup CreateCoinProxyPickup(Vector3 position, Quaternion rotation, Vector3 scale) =>
        Pickup.Create(ItemType.Coin, position, rotation, scale, networkSpawn: false);

    private void PreparePickup(Pickup pickup, bool useCoinProxy)
    {
        isCoinProxyPickup = useCoinProxy;

        // IsLocked = true にすると PickupStandardPhysics が剛体を凍結して重力が失われるためロックしない。
        ApplyPickupDurationToWeight(pickup, useCoinProxy);
        ApplyPickupCustomization(pickup);
    }

    private void ApplyPickupDurationToWeight(Pickup pickup, bool useCoinProxy)
    {
        if (pickup is null) return;

        if (PickupDuration is { } customDuration)
        {
            float clamped = Mathf.Max(0f, customDuration);
            float weight = ItemPickupBase.WeightToTime > 0f
                ? Mathf.Max(0f, (clamped - ItemPickupBase.MinimalPickupTime) / ItemPickupBase.WeightToTime)
                : 0f;
            pickup.Weight = weight;
            return;
        }

        if (useCoinProxy)
            pickup.Weight = GetBaseItemWeight(BaseType);
    }

    private float ResolvePickupDuration(Pickup pickup)
    {
        if (PickupDuration is { } customDuration)
            return Mathf.Max(0f, customDuration);

        float weight = pickup != null ? pickup.Weight : GetBaseItemWeight(BaseType);
        return Mathf.Max(0f, ItemPickupBase.MinimalPickupTime + weight * ItemPickupBase.WeightToTime);
    }

    private static float GetBaseItemWeight(ItemType itemType) =>
        InventoryItemLoader.TryGetItem(itemType, out ItemBase template) ? template.Weight : 0f;

    /// <summary>
    /// ドロップ・Adopt された元の Pickup を、位置・姿勢・物理速度を引き継いだ Coin 親 Pickup へ差し替えます。
    /// </summary>
    private bool TryReplacePickupWithCoinProxy(Pickup original, out Pickup coinPickup)
    {
        coinPickup = null;
        if (original is null) return false;

        Vector3 position = original.Position;
        Quaternion rotation = original.Rotation;
        Vector3 scale = original.Transform.localScale;
        var previousOwner = original.Base.PreviousOwner;

        bool hasVelocity = false;
        Vector3 velocity = Vector3.zero;
        Vector3 angularVelocity = Vector3.zero;
        if (original.Rigidbody is { } origBody)
        {
            hasVelocity = true;
            velocity = origBody.linearVelocity;
            angularVelocity = origBody.angularVelocity;
        }

        coinPickup = CreateCoinProxyPickup(position, rotation, scale);
        if (coinPickup is null) return false;

        coinPickup.Base.PreviousOwner = previousOwner;
        ApplyPickupDurationToWeight(coinPickup, useCoinProxy: true);

        Rebind(coinPickup.Serial);
        isCoinProxyPickup = true;

        original.Destroy();
        coinPickup.Spawn();

        if (hasVelocity && coinPickup.Rigidbody is { } newBody)
        {
            newBody.linearVelocity = velocity;
            newBody.angularVelocity = angularVelocity;
            newBody.WakeUp();
        }

        return true;
    }

    /// <summary>
    /// 地面のピックアップへスキマティックを重ねます。既に重なっていれば何もしません。
    /// </summary>
    private void AttachPickupSchematic()
    {
        if (pickupSchematic is not null) return;
        if (PickupSchematicName is not { Length: > 0 } model) return;
        if (Pickup is not { } pickup) return;

        Transform parent = pickup.Transform;
        Vector3 worldPos = parent.TransformPoint(PickupSchematicOffset);
        Quaternion worldRot = parent.rotation * PickupSchematicRotationOffset;

        if (!SchematicSpawner.TrySpawnMovable(model, worldPos, worldRot.eulerAngles, out SchematicObject schematic) ||
            schematic is null)
        {
            Log.Warn($"[Slafight] {GetType().Name} のスキマティック '{model}' を出せませんでした。");

            return;
        }

        // 親の Rigidbody と衝突しないよう、スキマティック側の物理衝突はすべて切る。
        foreach (PrimitiveObjectToy primitive in schematic.GetComponentsInChildren<PrimitiveObjectToy>(true))
            primitive.NetworkPrimitiveFlags &= ~PrimitiveFlags.Collidable;

        foreach (Collider collider in schematic.GetComponentsInChildren<Collider>(true))
            collider.enabled = false;

        schematic.Scale = PickupSchematicScale;
        schematic.transform.SetParent(parent, true);

        pickupSchematic = schematic;
    }

    /// <summary>重ねたスキマティックを片付けます。二重に呼んでも安全です。</summary>
    private void DetachPickupSchematic()
    {
        SchematicObject schematic = pickupSchematic;
        pickupSchematic = null;

        if (schematic == null) return;

        schematic.Destroy();
    }

    /// <summary>
    /// Coin プロキシ利用時に、スキマティック全体を包む InteractableToy を親ピックアップ配下へ載せます。
    /// 取得時間は <see cref="ResolvePickupDuration"/> と同期します。
    /// </summary>
    private void AttachPickupInteractable()
    {
        if (!isCoinProxyPickup || !UseSchematicPickupInteractable || pickupInteractable is not null) return;
        if (Pickup is not { } pickup) return;

        Bounds localBounds = ComputeSchematicLocalBounds(pickupSchematic, pickup.Transform);
        float pad = Mathf.Max(0f, PickupInteractablePadding);
        Vector3 localSize = PickupInteractableSizeOverride ?? new Vector3(
            Mathf.Clamp(localBounds.size.x + pad, MinimumInteractableExtent, MaximumInteractableExtent),
            Mathf.Clamp(localBounds.size.y + pad, MinimumInteractableExtent, MaximumInteractableExtent),
            Mathf.Clamp(localBounds.size.z + pad, MinimumInteractableExtent, MaximumInteractableExtent));

        Vector3 localCenter = localBounds.center + PickupInteractableOffset;

        InteractableToy toy = InteractableToy.Create(
            localCenter,
            Quaternion.identity,
            localSize,
            pickup.Transform,
            networkSpawn: false);

        if (toy is null) return;

        toy.Shape = InvisibleInteractableToy.ColliderShape.Box;
        toy.InteractionDuration = ResolvePickupDuration(pickup);
        toy.Base.NetworkIsStatic = false;
        toy.Base.NetworkMovementSmoothing = 60;
        toy.Spawn();
        toy.Base.UpdatePositionServer();

        if (!string.IsNullOrEmpty(Name))
            InteractableHintMetadata.SetDisplayName(toy.Base, Name);

        ByInteractable[toy.Base] = this;
        pickupInteractable = toy;
    }

    /// <summary>取得用 InteractableToy を片付けます。二重に呼んでも安全です。</summary>
    private void DetachPickupInteractable()
    {
        InteractableToy toy = pickupInteractable;
        pickupInteractable = null;

        if (toy is null) return;

        if (toy.Base != null)
            ByInteractable.Remove(toy.Base);

        if (!toy.IsDestroyed)
            toy.Destroy();
    }

    /// <summary>
    /// 可視プリミティブのみ（Empty 等の不可視ノードを除外）の Transform から、
    /// 親ピックアップローカル空間での外接ボックスを算出します。
    /// </summary>
    private static Bounds ComputeSchematicLocalBounds(SchematicObject schematic, Transform pickupTransform)
    {
        if (schematic == null || pickupTransform == null)
            return new Bounds(Vector3.zero, Vector3.one * 0.25f);

        bool initialized = false;
        Bounds bounds = default;

        foreach (SchematicBlock block in schematic.Blocks)
        {
            if (block == null || block.BlockType != BlockType.Primitive)
                continue;

            if (!block.TryGetComponent(out PrimitiveObjectToy primitive))
                continue;

            if ((primitive.NetworkPrimitiveFlags & PrimitiveFlags.Visible) == 0)
                continue;

            Vector3 half = primitive.PrimitiveType switch
            {
#if SCPSL_15
                PrimitiveToyType.Cylinder or PrimitiveToyType.Capsule => new Vector3(0.5f, 1.0f, 0.5f),
                PrimitiveToyType.Plane => new Vector3(5.0f, 0.01f, 5.0f),
                PrimitiveToyType.Quad => new Vector3(0.5f, 0.5f, 0.01f),
#else
                PrimitiveType.Cylinder or PrimitiveType.Capsule => new Vector3(0.5f, 1.0f, 0.5f),
                PrimitiveType.Plane => new Vector3(5.0f, 0.01f, 5.0f),
                PrimitiveType.Quad => new Vector3(0.5f, 0.5f, 0.01f),
#endif
                _ => new Vector3(0.5f, 0.5f, 0.5f),
            };

            Transform t = primitive.transform;
            for (int sx = -1; sx <= 1; sx += 2)
            for (int sy = -1; sy <= 1; sy += 2)
            for (int sz = -1; sz <= 1; sz += 2)
            {
                Vector3 localCorner = new Vector3(half.x * sx, half.y * sy, half.z * sz);
                Vector3 pickupLocal = pickupTransform.InverseTransformPoint(t.TransformPoint(localCorner));
                if (!initialized)
                {
                    bounds = new Bounds(pickupLocal, Vector3.zero);
                    initialized = true;
                }
                else
                {
                    bounds.Encapsulate(pickupLocal);
                }
            }
        }

        return initialized ? bounds : new Bounds(Vector3.zero, Vector3.one * 0.25f);
    }

    private bool TryValidateProxyPickup(LabPlayer labPlayer, out Player exiledPlayer, out Pickup pickup)
    {
        exiledPlayer = ToExiled(labPlayer);
        pickup = Pickup;

        if (pickingUpViaProxy || !isCoinProxyPickup || pickup is null || labPlayer?.ReferenceHub == null)
            return false;

        if (exiledPlayer == null || !exiledPlayer.IsSafePlayer() || !exiledPlayer.IsAlive || exiledPlayer.IsCuffed)
            return false;

        // SCP 役職はアイテムを拾えない。Tutorial 等の人間系・アイテム保持可能役職は許可する。
        if (exiledPlayer.Role.Team == Team.SCPs)
            return false;

        if (!CanInventoryAcceptBaseType(exiledPlayer))
            return false;

        var startingArgs = new PlayerPickingUpItemEventArgs(labPlayer.ReferenceHub, pickup.Base);
        Invoke(() => OnPickupStarting(startingArgs), nameof(OnPickupStarting));
        if (!startingArgs.IsAllowed)
            return false;

        DispatchOwned(
            labPlayer,
            owned => owned.OnOwnerPickupStarting(startingArgs),
            nameof(OnOwnerPickupStarting));

        return startingArgs.IsAllowed;
    }

    private bool CanInventoryAcceptBaseType(Player player)
    {
        if (!InventoryItemLoader.TryGetItem(BaseType, out ItemBase template))
            return !player.IsInventoryFull;

        if (template.Category == ItemCategory.Armor)
        {
            foreach (ItemBase held in player.ReferenceHub.inventory.UserInventory.Items.Values)
            {
                if (held is BodyArmor)
                    return false;
            }

            return true;
        }

        if (player.IsInventoryFull)
            return false;

        if (IgnoreCategoryLimits || template.Category == ItemCategory.None || !template.CountsTowardsCategoryLimit)
            return true;

        sbyte limit = InventoryLimits.GetCategoryLimit(template.Category, player.ReferenceHub);
        int effectiveLimit = Math.Abs((int)limit);
        if (effectiveLimit == 0)
            return false;

        int heldInCategory = 0;
        foreach (ItemBase held in player.ReferenceHub.inventory.UserInventory.Items.Values)
        {
            if (held != null && held.Category == template.Category && held.CountsTowardsCategoryLimit)
                heldInCategory++;
        }

        return heldInCategory < effectiveLimit;
    }

    private void CompleteProxyPickup(LabPlayer labPlayer)
    {
        if (!TryValidateProxyPickup(labPlayer, out Player exiledPlayer, out Pickup proxyPickup))
            return;

        pickingUpViaProxy = true;
        try
        {
            if (exiledPlayer.AddItem(BaseType) is not { } addedItem)
                return;

            if (Item.Get(addedItem.Base) is not { } wrapper)
            {
                exiledPlayer.RemoveItem(addedItem);
                return;
            }

            StopPickupUprightWatcher();
            DetachPickupLight();
            DetachPickupInteractable();
            DetachPickupSchematic();

            Rebind(wrapper.Serial);
            proxyPickup.Destroy();

            ApplyItemCustomization(wrapper, initialize: false);
            if (wrapper.Base is BodyArmor armor)
            {
                var armorArgs = new PlayerPickedUpArmorEventArgs(labPlayer.ReferenceHub, armor);
                Invoke(() => OnArmorPickupCompleted(armorArgs), nameof(OnArmorPickupCompleted));
            }
            else
            {
                var pickedArgs = new PlayerPickedUpItemEventArgs(labPlayer.ReferenceHub, wrapper.Base);
                Invoke(() => OnPickupCompleted(pickedArgs), nameof(OnPickupCompleted));
            }

            ShowItemHint(labPlayer, PickupHint, PickupHintDuration);
        }
        finally
        {
            pickingUpViaProxy = false;
        }
    }

    /// <summary>
    /// 万一プレイヤーがスキマティック越しに親の Coin を直接拾った場合も、
    /// インベントリ内の Coin を本来の <see cref="BaseType"/> へ無縫に差し替えて通常取得へ合流させます。
    /// </summary>
    private void ConvertPickedUpCoinProxy(Item coinItem, LabPlayer labPlayer)
    {
        if (pickingUpViaProxy) return;

        pickingUpViaProxy = true;
        try
        {
            StopPickupUprightWatcher();
            DetachPickupLight();
            DetachPickupInteractable();
            DetachPickupSchematic();
            isCoinProxyPickup = false;

            Player exiledPlayer = ToExiled(labPlayer);
            if (exiledPlayer == null || !exiledPlayer.IsSafePlayer())
                return;

            ushort coinSerial = coinItem.Serial;
            if (ExiledItem.Get(coinSerial) is { } heldCoin)
                exiledPlayer.RemoveItem(heldCoin);

            if (exiledPlayer.AddItem(BaseType) is not { } addedItem)
            {
                Release();
                return;
            }

            if (Item.Get(addedItem.Base) is not { } wrapper)
            {
                exiledPlayer.RemoveItem(addedItem);
                Release();
                return;
            }

            Rebind(wrapper.Serial);
            ApplyItemCustomization(wrapper, initialize: false);

            if (wrapper.Base is BodyArmor armor)
            {
                var armorArgs = new PlayerPickedUpArmorEventArgs(labPlayer.ReferenceHub, armor);
                Invoke(() => OnArmorPickupCompleted(armorArgs), nameof(OnArmorPickupCompleted));
            }
            else
            {
                var pickedArgs = new PlayerPickedUpItemEventArgs(labPlayer.ReferenceHub, wrapper.Base);
                Invoke(() => OnPickupCompleted(pickedArgs), nameof(OnPickupCompleted));
            }

            ShowItemHint(labPlayer, PickupHint, PickupHintDuration);
        }
        finally
        {
            pickingUpViaProxy = false;
        }
    }

    /// <summary>拾得・選択のヒントを出します。文言が空なら何もしません。</summary>
    private void ShowItemHint(LabPlayer player, string text, float duration)
    {
        if (ToExiled(player) is not { } target || string.IsNullOrEmpty(text)) return;

        target.ShowHint(text, duration);
    }

    // CustomHybrid がモード定義へ基底フックを中継するための内部 shim。
    internal void SetHybridContext(
        ushort serial,
        Action destroyAction = null,
        Action refreshPickupSchematicAction = null)
    {
        hybridContextSerial = serial;
        hybridDestroyAction = destroyAction;
        hybridRefreshPickupSchematicAction = refreshPickupSchematicAction;
    }

    internal void Rebind(ushort serial)
    {
        if (serial == 0) return;
        if (trackedSerial == serial) return;

        if (trackedSerial != 0)
        {
            StopPickupUprightWatcher();
            DetachPickupLight();
            DetachPickupInteractable();
            DetachPickupSchematic();
            BySerial.Remove(trackedSerial);
            trackedSerial = 0;
            isCoinProxyPickup = false;
        }

        Attach(serial);
    }

    internal void CallOnTrackingStarted() => StartTracking();
    internal void CallOnTrackingStopped() => StopTracking();
    internal void CallOnPickupSpawned(Pickup pickup) => OnPickupSpawned(pickup);
    internal void CallOnPickupDestroyed(PickupDestroyedEventArgs ev) => OnPickupDestroyed(ev);
    internal void CallOnPickupStarting(PlayerPickingUpItemEventArgs ev) => OnPickupStarting(ev);
    internal void CallOnArmorPickupStarting(PlayerPickingUpArmorEventArgs ev) => OnArmorPickupStarting(ev);
    internal void CallOnCandyPickupStarting(PlayerPickingUpScp330EventArgs ev) => OnCandyPickupStarting(ev);
    internal void CallOnOwnerPickupStarting(PlayerPickingUpItemEventArgs ev) => OnOwnerPickupStarting(ev);
    internal void CallOnPickupCompleted(PlayerPickedUpItemEventArgs ev) => OnPickupCompleted(ev);
    internal void CallOnArmorPickupCompleted(PlayerPickedUpArmorEventArgs ev) => OnArmorPickupCompleted(ev);
    internal void CallOnCandyPickupCompleted(PlayerPickedUpScp330EventArgs ev) => OnCandyPickupCompleted(ev);
    internal void CallOnDropStarting(PlayerDroppingItemEventArgs ev) => OnDropStarting(ev);
    internal void CallOnDropCompleted(PlayerDroppedItemEventArgs ev) => OnDropCompleted(ev);
    internal void CallOnSelected(PlayerChangedItemEventArgs ev) => OnSelected(ev);
    internal void CallOnDeselected(PlayerChangedItemEventArgs ev) => OnDeselected(ev);
    internal void CallOnUseStarting(PlayerUsingItemEventArgs ev) => OnUseStarting(ev);
    internal void CallOnUseEffectsApplying(PlayerItemUsageEffectsApplyingEventArgs ev) => OnUseEffectsApplying(ev);
    internal void CallOnUseCompleted(PlayerUsedItemEventArgs ev) => OnUseCompleted(ev);
    internal void CallOnUseCancelling(PlayerCancellingUsingItemEventArgs ev) => OnUseCancelling(ev);
    internal void CallOnUseCancelled(PlayerCancelledUsingItemEventArgs ev) => OnUseCancelled(ev);
    internal void CallOnShotStarting(PlayerShootingWeaponEventArgs ev) => OnShotStarting(ev);
    internal void CallOnShotCompleted(PlayerShotWeaponEventArgs ev) => OnShotCompleted(ev);
    internal void CallOnDryFireStarting(PlayerDryFiringWeaponEventArgs ev) => OnDryFireStarting(ev);
    internal void CallOnDryFireCompleted(PlayerDryFiredWeaponEventArgs ev) => OnDryFireCompleted(ev);
    internal void CallOnReloadStarting(PlayerReloadingWeaponEventArgs ev) => OnReloadStarting(ev);
    internal void CallOnReloadCompleted(PlayerReloadedWeaponEventArgs ev) => OnReloadCompleted(ev);
    internal void CallOnAttachmentsChanging(PlayerChangingAttachmentsEventArgs ev) => OnAttachmentsChanging(ev);
    internal void CallOnAttachmentsChanged(PlayerChangedAttachmentsEventArgs ev) => OnAttachmentsChanged(ev);
    internal void CallOnHurtingPlayer(PlayerHurtingEventArgs ev) => OnHurtingPlayer(ev);
    internal void CallOnOwnerHurting(PlayerHurtingEventArgs ev) => OnOwnerHurting(ev);
    internal void CallOnOwnerDying(PlayerDyingEventArgs ev) => OnOwnerDying(ev);
    internal void CallOnProjectileThrowStarting(PlayerThrowingProjectileEventArgs ev) => OnProjectileThrowStarting(ev);
    internal void CallOnProjectileThrown(PlayerThrewProjectileEventArgs ev) => OnProjectileThrown(ev);
    internal void CallOnKeycardInspectionStarting(PlayerInspectingKeycardEventArgs ev) => OnKeycardInspectionStarting(ev);
    internal void CallOnKeycardInspected(PlayerInspectedKeycardEventArgs ev) => OnKeycardInspected(ev);
    internal void CallOnScp914ProcessingPickup(Scp914ProcessingPickupEventArgs ev) => OnScp914ProcessingPickup(ev);
    internal void CallOnScp914ProcessingInventoryItem(Scp914ProcessingInventoryItemEventArgs ev) => OnScp914ProcessingInventoryItem(ev);
    internal void CallCustomize(Item item) => Customize(item);
    internal void CallCustomizeNewItem(Item item) => CustomizeNewItem(item);
    internal void CallCustomize(Pickup pickup) => Customize(pickup);
    internal Pickup CallCreatePickup(Vector3 position, Quaternion rotation, Vector3 scale) => CreatePickup(position, rotation, scale);
    internal object CallOnCaptureState(Item item) => OnCaptureState(item);
    internal void CallOnRestoreState(Item item, object state) => OnRestoreState(item, state);
    internal void CallOnModeActivated(Item item) => OnModeActivated(item);
    internal string CallPickupHint() => PickupHint;
    internal string CallSelectedHint() => SelectedHint;
    internal float CallPickupHintDuration() => PickupHintDuration;
    internal float CallSelectedHintDuration() => SelectedHintDuration;
    internal bool CallPickupLightEnabled() => PickupLightEnabled;
    internal Color CallPickupLightColor() => PickupLightColor;
    internal float CallPickupLightIntensity() => PickupLightIntensity;
    internal float CallPickupLightRange() => PickupLightRange;
    internal LightShadows CallPickupLightShadowType() => PickupLightShadowType;
    internal string CallPickupSchematicName() => PickupSchematicName;
    internal Vector3 CallPickupSchematicScale() => PickupSchematicScale;
    internal Vector3 CallPickupSchematicOffset() => PickupSchematicOffset;
    internal Quaternion CallPickupSchematicRotationOffset() => PickupSchematicRotationOffset;
    internal bool CallUseSchematicPickupProxy() => UseSchematicPickupProxy;
    internal bool CallUseSchematicPickupInteractable() => UseSchematicPickupInteractable;
    internal bool CallForcePickupUprightOnLanding() => ForcePickupUprightOnLanding;
    internal float? CallPickupDuration() => PickupDuration;
    internal Vector3? CallPickupInteractableSizeOverride() => PickupInteractableSizeOverride;
    internal Vector3 CallPickupInteractableOffset() => PickupInteractableOffset;
    internal float CallPickupInteractablePadding() => PickupInteractablePadding;

    private void Attach(ushort serial)
    {
        trackedSerial = serial;

        // 同じシリアルを別のカスタムアイテムが持っていたら明け渡す。
        if (BySerial.TryGetValue(serial, out CustomItem previous) && !ReferenceEquals(previous, this))
            previous.Release();

        BySerial[serial] = this;

        RegisterGlobalEvents();
        Invoke(StartTracking, nameof(OnTrackingStarted));
    }

    private void StartTracking()
    {
        bool registering = !eventsRegistered;
        try
        {
            if (registering)
            {
                // 部分的に購読して例外になった場合も解除する。
                eventsRegistered = true;
                RegisterEvents();
            }

            OnTrackingStarted();
        }
        catch
        {
            if (registering)
            {
                eventsRegistered = false;
                Invoke(UnregisterEvents, nameof(UnregisterEvents));
            }

            throw;
        }
    }

    private void StopTracking()
    {
        try
        {
            OnTrackingStopped();
        }
        finally
        {
            if (eventsRegistered)
            {
                eventsRegistered = false;
                Invoke(UnregisterEvents, nameof(UnregisterEvents));
            }
        }
    }

    private void Invoke(Action action, string name)
    {
        try
        {
            action();
        }
        catch (Exception exception)
        {
            Log.Error($"[Slafight] {GetType().Name}.{name} で例外が発生しました: {exception}");
        }
    }

    private void ApplyItemCustomization(Item item, bool initialize)
    {
        try
        {
            if (initialize)
                CustomizeNewItem(item);
            else
                Customize(item);
        }
        catch (Exception exception)
        {
            Log.Error($"[Slafight] {GetType().Name}.{(initialize ? nameof(CustomizeNewItem) : nameof(Customize))} で例外が発生しました: {exception}");
        }
    }

    private void ApplyPickupCustomization(Pickup pickup)
    {
        try
        {
            Customize(pickup);
        }
        catch (Exception exception)
        {
            Log.Error($"[Slafight] {GetType().Name}.{nameof(Customize)}(Pickup) で例外が発生しました: {exception}");
        }
    }

    private void HandlePickedUp(Item item, LabPlayer player, Action completed, string callbackName)
    {
        StopPickupUprightWatcher();
        DetachPickupLight();
        DetachPickupInteractable();
        DetachPickupSchematic();
        isCoinProxyPickup = false;
        ApplyItemCustomization(item, initialize: false);
        Invoke(completed, callbackName);
        ShowItemHint(player, PickupHint, PickupHintDuration);
    }

    private static void RegisterGlobalEvents()
    {
        if (globalEventsRegistered) return;

        globalEventsRegistered = true;

        // 拾得は種類ごとに別イベント。PickedUpItem だけではアーマーとキャンディを取りこぼす。
        PlayerEvents.PickingUpItem += OnAnyPickingUp;
        PlayerEvents.PickingUpArmor += OnAnyPickingUpArmor;
        PlayerEvents.PickingUpScp330 += OnAnyPickingUpScp330;
        PlayerEvents.PickedUpItem += OnAnyPickedUp;
        PlayerEvents.PickedUpArmor += OnAnyPickedUpArmor;
        PlayerEvents.PickedUpScp330 += OnAnyPickedUpScp330;
        PlayerEvents.DroppingItem += OnAnyDropping;
        PlayerEvents.DroppedItem += OnAnyDropped;
        PlayerEvents.ThrewItem += OnAnyThrewItem;
        PlayerEvents.ChangedItem += OnAnyChangedItem;
        PlayerEvents.UsingItem += OnAnyUsingItem;
        PlayerEvents.ItemUsageEffectsApplying += OnAnyUsageEffectsApplying;
        PlayerEvents.UsedItem += OnAnyUsedItem;
        PlayerEvents.CancellingUsingItem += OnAnyCancellingUse;
        PlayerEvents.CancelledUsingItem += OnAnyCancelledUse;
        PlayerEvents.ShootingWeapon += OnAnyShootingWeapon;
        PlayerEvents.ShotWeapon += OnAnyShotWeapon;
        PlayerEvents.DryFiringWeapon += OnAnyDryFiringWeapon;
        PlayerEvents.DryFiredWeapon += OnAnyDryFiredWeapon;
        PlayerEvents.ReloadingWeapon += OnAnyReloadingWeapon;
        PlayerEvents.ReloadedWeapon += OnAnyReloadedWeapon;
        PlayerEvents.ChangingAttachments += OnAnyChangingAttachments;
        PlayerEvents.ChangedAttachments += OnAnyChangedAttachments;
        PlayerEvents.Hurting += OnAnyHurting;
        PlayerEvents.Dying += OnAnyDying;
        PlayerEvents.ThrowingProjectile += OnAnyThrowingProjectile;
        PlayerEvents.ThrewProjectile += OnAnyThrewProjectile;
        PlayerEvents.InspectingKeycard += OnAnyInspectingKeycard;
        PlayerEvents.InspectedKeycard += OnAnyInspectedKeycard;
        Scp914Events.ProcessingPickup += OnAnyScp914ProcessingPickup;
        Scp914Events.ProcessingInventoryItem += OnAnyScp914ProcessingInventoryItem;
        PlayerEvents.SearchingToy += OnAnySearchingToy;
        PlayerEvents.SearchedToy += OnAnySearchedToy;
        PlayerEvents.InteractedToy += OnAnyInteractedToy;
        ServerEvents.PickupDestroyed += OnAnyPickupDestroyed;
        ServerEvents.RoundRestarted += OnRoundRestarted;
    }

    private static void UnregisterGlobalEvents()
    {
        if (!globalEventsRegistered) return;

        PlayerEvents.PickedUpItem -= OnAnyPickedUp;
        PlayerEvents.PickedUpArmor -= OnAnyPickedUpArmor;
        PlayerEvents.PickedUpScp330 -= OnAnyPickedUpScp330;
        PlayerEvents.PickingUpItem -= OnAnyPickingUp;
        PlayerEvents.PickingUpArmor -= OnAnyPickingUpArmor;
        PlayerEvents.PickingUpScp330 -= OnAnyPickingUpScp330;
        PlayerEvents.DroppingItem -= OnAnyDropping;
        PlayerEvents.DroppedItem -= OnAnyDropped;
        PlayerEvents.ThrewItem -= OnAnyThrewItem;
        PlayerEvents.ChangedItem -= OnAnyChangedItem;
        PlayerEvents.UsingItem -= OnAnyUsingItem;
        PlayerEvents.ItemUsageEffectsApplying -= OnAnyUsageEffectsApplying;
        PlayerEvents.UsedItem -= OnAnyUsedItem;
        PlayerEvents.CancellingUsingItem -= OnAnyCancellingUse;
        PlayerEvents.CancelledUsingItem -= OnAnyCancelledUse;
        PlayerEvents.ShootingWeapon -= OnAnyShootingWeapon;
        PlayerEvents.ShotWeapon -= OnAnyShotWeapon;
        PlayerEvents.DryFiringWeapon -= OnAnyDryFiringWeapon;
        PlayerEvents.DryFiredWeapon -= OnAnyDryFiredWeapon;
        PlayerEvents.ReloadingWeapon -= OnAnyReloadingWeapon;
        PlayerEvents.ReloadedWeapon -= OnAnyReloadedWeapon;
        PlayerEvents.ChangingAttachments -= OnAnyChangingAttachments;
        PlayerEvents.ChangedAttachments -= OnAnyChangedAttachments;
        PlayerEvents.Hurting -= OnAnyHurting;
        PlayerEvents.Dying -= OnAnyDying;
        PlayerEvents.ThrowingProjectile -= OnAnyThrowingProjectile;
        PlayerEvents.ThrewProjectile -= OnAnyThrewProjectile;
        PlayerEvents.InspectingKeycard -= OnAnyInspectingKeycard;
        PlayerEvents.InspectedKeycard -= OnAnyInspectedKeycard;
        Scp914Events.ProcessingPickup -= OnAnyScp914ProcessingPickup;
        Scp914Events.ProcessingInventoryItem -= OnAnyScp914ProcessingInventoryItem;
        PlayerEvents.SearchingToy -= OnAnySearchingToy;
        PlayerEvents.SearchedToy -= OnAnySearchedToy;
        PlayerEvents.InteractedToy -= OnAnyInteractedToy;
        ServerEvents.PickupDestroyed -= OnAnyPickupDestroyed;
        ServerEvents.RoundRestarted -= OnRoundRestarted;
        globalEventsRegistered = false;
    }

    private static void OnAnyPickingUp(PlayerPickingUpItemEventArgs ev)
    {
        if (Of(ev.Pickup) is { } custom)
        {
            if (custom.isCoinProxyPickup)
            {
                Player exiledPlayer = ToExiled(ev.Player);
                if (exiledPlayer == null || !custom.CanInventoryAcceptBaseType(exiledPlayer))
                {
                    ev.IsAllowed = false;
                    return;
                }
            }

            custom.Invoke(() => custom.OnPickupStarting(ev), nameof(OnPickupStarting));
        }

        DispatchOwned(ev.Player,
            item => item.OnOwnerPickupStarting(ev),
            nameof(OnOwnerPickupStarting));
    }

    private static void OnAnyPickingUpArmor(PlayerPickingUpArmorEventArgs ev)
    {
        if (Of(ev.BodyArmorPickup) is { } custom)
            custom.Invoke(() => custom.OnArmorPickupStarting(ev), nameof(OnArmorPickupStarting));
    }

    private static void OnAnyPickingUpScp330(PlayerPickingUpScp330EventArgs ev)
    {
        if (Of(ev.CandyPickup) is { } custom)
            custom.Invoke(() => custom.OnCandyPickupStarting(ev), nameof(OnCandyPickupStarting));
    }

    private static void OnAnyPickedUp(PlayerPickedUpItemEventArgs ev)
    {
        if (Of(ev.Item) is not { } custom)
            return;

        if (custom.isCoinProxyPickup && ev.Item.Type == ItemType.Coin && custom.BaseType != ItemType.Coin)
        {
            custom.ConvertPickedUpCoinProxy(ev.Item, ev.Player);
            return;
        }

        custom.HandlePickedUp(ev.Item, ev.Player, () => custom.OnPickupCompleted(ev), nameof(OnPickupCompleted));
    }

    // アーマーは PickedUpItem を通らず、専用イベントで来る。
    private static void OnAnyPickedUpArmor(PlayerPickedUpArmorEventArgs ev)
    {
        if (ev.BodyArmorItem is not { } armor) return;

        if (Of(armor.Serial) is { } custom)
            custom.HandlePickedUp(armor, ev.Player, () => custom.OnArmorPickupCompleted(ev), nameof(OnArmorPickupCompleted));
    }

    // SCP-330 のキャンディも専用イベント。
    private static void OnAnyPickedUpScp330(PlayerPickedUpScp330EventArgs ev)
    {
        if (Of(ev.CandyItem.Serial) is { } custom)
            custom.HandlePickedUp(ev.CandyItem, ev.Player, () => custom.OnCandyPickupCompleted(ev), nameof(OnCandyPickupCompleted));
    }

    private static void OnAnyDropping(PlayerDroppingItemEventArgs ev)
    {
        if (Of(ev.Item.Serial) is { } item)
            item.Invoke(() => item.OnDropStarting(ev), nameof(OnDropStarting));
    }

    private static void OnAnyDropped(PlayerDroppedItemEventArgs ev)
    {
        if (Of(ev.Pickup) is not { } custom)
            return;

        if (custom.UseSchematicPickupProxy && ev.Pickup.Type != ItemType.Coin)
        {
            // UserCode_CmdDropItem は DroppedItem の後に投擲速度を付与するため、
            // ev.Throw == true のときは ThrewItem 直後に差し替えて投擲初速・回転を丸ごと引き継ぐ。
            if (ev.Throw)
            {
                custom.pendingThrowProxyReplacement = true;
                ushort serial = ev.Pickup.Serial;
                ReferenceHub hub = ev.Player.ReferenceHub;
                Timing.CallDelayed(0f, () =>
                {
                    if (!custom.pendingThrowProxyReplacement || custom.Serial != serial)
                        return;

                    custom.pendingThrowProxyReplacement = false;
                    if (custom.Pickup is { } stillThere && stillThere.Type != ItemType.Coin)
                        custom.FinishDroppedCoinProxyReplacement(hub, stillThere, thrown: false);
                });
                return;
            }

            custom.FinishDroppedCoinProxyReplacement(ev.Player.ReferenceHub, ev.Pickup, thrown: false);
            return;
        }

        custom.PreparePickup(ev.Pickup, custom.UseSchematicPickupProxy);
        custom.Invoke(() => custom.OnDropCompleted(ev), nameof(OnDropCompleted));
        custom.AttachPickupVisuals();
    }

    private static void OnAnyThrewItem(PlayerThrewItemEventArgs ev)
    {
        if (Of(ev.Pickup) is not { } custom || !custom.pendingThrowProxyReplacement)
            return;

        custom.pendingThrowProxyReplacement = false;
        if (ev.Pickup.Type == ItemType.Coin)
            return;

        custom.FinishDroppedCoinProxyReplacement(ev.Player.ReferenceHub, ev.Pickup, thrown: true);
    }

    private void FinishDroppedCoinProxyReplacement(ReferenceHub dropperHub, Pickup originalPickup, bool thrown)
    {
        if (TryReplacePickupWithCoinProxy(originalPickup, out Pickup coinPickup))
        {
            var proxyEv = new PlayerDroppedItemEventArgs(dropperHub, coinPickup.Base, thrown);
            ApplyPickupCustomization(coinPickup);
            Invoke(() => OnDropCompleted(proxyEv), nameof(OnDropCompleted));
            AttachPickupVisuals();
            return;
        }

        PreparePickup(originalPickup, UseSchematicPickupProxy);
        var fallbackEv = new PlayerDroppedItemEventArgs(dropperHub, originalPickup.Base, thrown);
        Invoke(() => OnDropCompleted(fallbackEv), nameof(OnDropCompleted));
        AttachPickupVisuals();
    }

    private static void OnAnyChangedItem(PlayerChangedItemEventArgs ev)
    {
        if (Of(ev.OldItem) is { } unequipped)
            unequipped.Invoke(() => unequipped.OnDeselected(ev), nameof(OnDeselected));

        if (Of(ev.NewItem) is { } equipped)
        {
            equipped.Invoke(() => equipped.OnSelected(ev), nameof(OnSelected));
            equipped.ShowItemHint(ev.Player, equipped.SelectedHint, equipped.SelectedHintDuration);
        }
    }

    // 以下 4 つの ev.UsableItem / ev.FirearmItem は、そのイベントが発火した時点で
    // 必ず存在する。念のための null チェックは入れない。
    private static void OnAnyUsingItem(PlayerUsingItemEventArgs ev)
    {
        if (Of(ev.UsableItem.Serial) is { } custom)
            custom.Invoke(() => custom.OnUseStarting(ev), nameof(OnUseStarting));
    }

    private static void OnAnyUsageEffectsApplying(PlayerItemUsageEffectsApplyingEventArgs ev)
    {
        if (Of(ev.UsableItem.Serial) is { } custom)
            custom.Invoke(() => custom.OnUseEffectsApplying(ev), nameof(OnUseEffectsApplying));
    }

    private static void OnAnyUsedItem(PlayerUsedItemEventArgs ev)
    {
        if (Of(ev.UsableItem.Serial) is { } custom)
            custom.Invoke(() => custom.OnUseCompleted(ev), nameof(OnUseCompleted));
    }

    private static void OnAnyShootingWeapon(PlayerShootingWeaponEventArgs ev)
    {
        if (Of(ev.FirearmItem.Serial) is { } custom)
            custom.Invoke(() => custom.OnShotStarting(ev), nameof(OnShotStarting));
    }

    private static void OnAnyShotWeapon(PlayerShotWeaponEventArgs ev)
    {
        if (Of(ev.FirearmItem.Serial) is { } custom)
            custom.Invoke(() => custom.OnShotCompleted(ev), nameof(OnShotCompleted));
    }

    private static void OnAnyCancellingUse(PlayerCancellingUsingItemEventArgs ev)
    {
        if (Of(ev.UsableItem.Serial) is { } custom)
            custom.Invoke(() => custom.OnUseCancelling(ev), nameof(OnUseCancelling));
    }

    private static void OnAnyCancelledUse(PlayerCancelledUsingItemEventArgs ev)
    {
        if (Of(ev.UsableItem.Serial) is { } custom)
            custom.Invoke(() => custom.OnUseCancelled(ev), nameof(OnUseCancelled));
    }

    private static void OnAnyDryFiringWeapon(PlayerDryFiringWeaponEventArgs ev)
    {
        if (Of(ev.FirearmItem.Serial) is { } custom)
            custom.Invoke(() => custom.OnDryFireStarting(ev), nameof(OnDryFireStarting));
    }

    private static void OnAnyDryFiredWeapon(PlayerDryFiredWeaponEventArgs ev)
    {
        if (Of(ev.FirearmItem.Serial) is { } custom)
            custom.Invoke(() => custom.OnDryFireCompleted(ev), nameof(OnDryFireCompleted));
    }

    private static void OnAnyReloadingWeapon(PlayerReloadingWeaponEventArgs ev)
    {
        if (Of(ev.FirearmItem.Serial) is { } custom)
            custom.Invoke(() => custom.OnReloadStarting(ev), nameof(OnReloadStarting));
    }

    private static void OnAnyReloadedWeapon(PlayerReloadedWeaponEventArgs ev)
    {
        if (Of(ev.FirearmItem.Serial) is { } custom)
            custom.Invoke(() => custom.OnReloadCompleted(ev), nameof(OnReloadCompleted));
    }

    private static void OnAnyChangingAttachments(PlayerChangingAttachmentsEventArgs ev)
    {
        if (Of(ev.FirearmItem.Serial) is { } custom)
            custom.Invoke(() => custom.OnAttachmentsChanging(ev), nameof(OnAttachmentsChanging));
    }

    private static void OnAnyChangedAttachments(PlayerChangedAttachmentsEventArgs ev)
    {
        if (Of(ev.FirearmItem.Serial) is { } custom)
            custom.Invoke(() => custom.OnAttachmentsChanged(ev), nameof(OnAttachmentsChanged));
    }

    private static void OnAnyHurting(PlayerHurtingEventArgs ev)
    {
        if (ev.Attacker?.CurrentItem is { } item && Of(item.Serial) is { } custom)
            custom.Invoke(() => custom.OnHurtingPlayer(ev), nameof(OnHurtingPlayer));

        DispatchOwned(
            ev.Player,
            owned => owned.OnOwnerHurting(ev),
            nameof(OnOwnerHurting));
    }

    private static void OnAnyDying(PlayerDyingEventArgs ev)
    {
        foreach (Item item in ev.Player.Items)
        {
            if (item != null && Of(item.Serial) is { } custom)
                custom.Invoke(() => custom.OnOwnerDying(ev), nameof(OnOwnerDying));
        }
    }

    private static void OnAnyThrowingProjectile(PlayerThrowingProjectileEventArgs ev)
    {
        if (Of(ev.ThrowableItem.Serial) is { } custom)
            custom.Invoke(() => custom.OnProjectileThrowStarting(ev), nameof(OnProjectileThrowStarting));
    }

    private static void OnAnyThrewProjectile(PlayerThrewProjectileEventArgs ev)
    {
        if (Of(ev.ThrowableItem.Serial) is { } custom)
            custom.Invoke(() => custom.OnProjectileThrown(ev), nameof(OnProjectileThrown));
    }

    private static void OnAnyInspectingKeycard(PlayerInspectingKeycardEventArgs ev)
    {
        if (Of(ev.KeycardItem.Serial) is { } custom)
            custom.Invoke(() => custom.OnKeycardInspectionStarting(ev), nameof(OnKeycardInspectionStarting));
    }

    private static void OnAnyInspectedKeycard(PlayerInspectedKeycardEventArgs ev)
    {
        if (Of(ev.KeycardItem.Serial) is { } custom)
            custom.Invoke(() => custom.OnKeycardInspected(ev), nameof(OnKeycardInspected));
    }

    private static void OnAnyScp914ProcessingPickup(Scp914ProcessingPickupEventArgs ev)
    {
        if (Of(ev.Pickup) is { } custom)
            custom.Invoke(() => custom.OnScp914ProcessingPickup(ev), nameof(OnScp914ProcessingPickup));
    }

    private static void OnAnyScp914ProcessingInventoryItem(Scp914ProcessingInventoryItemEventArgs ev)
    {
        if (Of(ev.Item) is { } custom)
            custom.Invoke(() => custom.OnScp914ProcessingInventoryItem(ev), nameof(OnScp914ProcessingInventoryItem));
    }

    private static void OnAnySearchingToy(PlayerSearchingToyEventArgs ev)
    {
        if (ev.Interactable?.Base is not { } toyBase || !ByInteractable.TryGetValue(toyBase, out CustomItem custom))
            return;

        if (!custom.TryValidateProxyPickup(ev.Player, out _, out _))
            ev.IsAllowed = false;
    }

    private static void OnAnySearchedToy(PlayerSearchedToyEventArgs ev)
    {
        if (ev.Interactable?.Base is not { } toyBase || !ByInteractable.TryGetValue(toyBase, out CustomItem custom))
            return;

        custom.CompleteProxyPickup(ev.Player);
    }

    private static void OnAnyInteractedToy(PlayerInteractedToyEventArgs ev)
    {
        if (ev.Interactable?.Base is not { } toyBase || !ByInteractable.TryGetValue(toyBase, out CustomItem custom))
            return;

        custom.CompleteProxyPickup(ev.Player);
    }

    private static void OnAnyPickupDestroyed(PickupDestroyedEventArgs ev)
    {
        if (Of(ev.Pickup) is not { } custom)
            return;

        ushort serial = custom.Serial;
        custom.StopPickupUprightWatcher();
        custom.DetachPickupLight();
        custom.DetachPickupInteractable();
        custom.DetachPickupSchematic();
        custom.isCoinProxyPickup = false;
        custom.Invoke(() => custom.OnPickupDestroyed(ev), nameof(OnPickupDestroyed));

        if (custom.pickupStored)
            return;

        // 拾得遷移でも Pickup は破棄されるため、その場では Release しない。
        // 次フレームにも Item/Pickup のどちらも無ければ、PMER の複数回 Pickup 等で
        // 実体だけ消えた追跡を解放する。
        Timing.CallDelayed(0f, () =>
        {
            if (serial != 0 && ReferenceEquals(Of(serial), custom) &&
                !custom.pickupStored && custom.Item == null && custom.Pickup == null)
                custom.Release();
        });
    }

    private static void DispatchOwned(LabPlayer owner, Action<CustomItem> callback, string callbackName)
    {
        if (owner?.ReferenceHub == null)
            return;

        foreach (CustomItem custom in new List<CustomItem>(BySerial.Values))
        {
            if (custom.Owner?.ReferenceHub != owner.ReferenceHub)
                continue;

            custom.Invoke(() => callback(custom), callbackName);
        }
    }

    private static void OnRoundRestarted()
    {
        foreach (CustomItem custom in new List<CustomItem>(BySerial.Values))
        {
            custom.Release();
        }

        BySerial.Clear();
        ByInteractable.Clear();
    }
}
