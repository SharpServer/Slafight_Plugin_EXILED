using InventorySystem.Items;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Exiled.API.Enums;
using Exiled.API.Features;
using Exiled.Events.EventArgs.Player;
using LabApi.Events.Arguments.PlayerEvents;
using PlayerRoles;
using PlayerRoles.FirstPersonControl;
using PlayerRoles.FirstPersonControl.Spawnpoints.SpawnSequences.NtfHelicopter;
using PlayerRoles.PlayableScps.HumeShield;
using ProjectMER.Features;
using ProjectMER.Features.Objects;
using Slafight_Plugin_EXILED.API.Core.Interfaces;
using Slafight_Plugin_EXILED.API.Core.Extensions;
using Slafight_Plugin_EXILED.API.Core.Structs;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.API.Features.DisplayKit;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;

using PlayerHandlers = Exiled.Events.Handlers.Player;
using ServerHandlers = Exiled.Events.Handlers.Server;
using LabPlayerEvents = LabApi.Events.Handlers.PlayerEvents;

namespace Slafight_Plugin_EXILED.API.Core.Features;

/// <summary>
/// カスタム役職です。プレイヤー 1 人につき 1 インスタンス生成され、型そのものが識別子になります。
/// </summary>
public abstract class CustomRole : IPlayerOwn
{
    private static readonly Dictionary<uint, CustomRole> ActiveRoles = new Dictionary<uint, CustomRole>();

    private static readonly Dictionary<ItemType, ushort> EmptyAmmo = new Dictionary<ItemType, ushort>();

    private static bool globalEventsRegistered;
    private bool eventsRegistered;

    // ShowStatus の置き場。表示層は Status を読むだけなので、ここに持たせて構わない。
    private string status;
    private float statusExpiresAt;
    private bool ownsHumeShieldSettings;
    private bool ownsHumeShieldMaximum;

    /// <summary>
    /// この役職を持っているプレイヤーです。<see cref="Spawn(Player)"/> で設定されます。
    /// </summary>
    public Player Player { get; private set; }

    /// <summary>
    /// 持ち主を指す安定したキーです。
    /// </summary>
    public uint NetId { get; private set; }

    /// <summary>
    /// この役職が紐づくバニラ役職のライフ (<c>PlayerRoleBase.UniqueLifeIdentifier</c>) です。
    /// 同じ土台役職への付け直しでもライフは変わるので、役職セッションの同一性はこれで判定します。
    /// </summary>
    public int LifeId { get; private set; }

    /// <summary>
    /// このカスタム役職へ切り替わる直前のバニラ役職です。
    /// 改宗解除など、元の状態へ戻す必要がある役職が参照します。
    /// </summary>
    public RoleTypeId PreviousRole { get; private set; } = RoleTypeId.None;

    /// <summary>
    /// 表示名です。
    /// </summary>
    public abstract string Name { get; }

    /// <summary>
    /// 説明文です。既定のヒント表示で使われます。
    /// </summary>
    public virtual string Description => string.Empty;

    /// <summary>
    /// 所属チームです。勝利判定に使われます。インスタンスで指してください。
    /// </summary>
    public virtual CustomTeam Team => null;

    /// <summary>
    /// 土台になるバニラ役職です。
    /// </summary>
    public abstract RoleTypeId BaseRole { get; }

    /// <summary>
    /// 部隊システムでの役職優先度です。大きいほど上位で、0 ならバニラ役職の優先度を使います。
    /// </summary>
    /// <remarks>目安: 二等兵 1 / 軍曹・特殊 2 / 隊長 3。それより上位は 4 以上。</remarks>
    public virtual int ForceRolePower => 0;

    /// <summary>
    /// スポーン位置です。null ならバニラのスポーン地点を使います。
    /// </summary>
    public virtual Vector3? SpawnPosition => null;

    /// <summary>
    /// スポーン時の向きです。null なら触りません。
    /// </summary>
    public virtual Quaternion? SpawnRotation => null;

    /// <summary>
    /// 体の大きさです。null なら等倍のままです。役職が外れるときに等倍へ戻します。
    /// </summary>
    public virtual Vector3? Scale => null;

    /// <summary>
    /// 死亡時にラグドールの代わりに置く Schematic 名です。null ならラグドールのままです。
    /// </summary>
    public virtual string DeathSchematic => null;

    /// <summary>
    /// 最大 HP です。null ならバニラのままです。
    /// </summary>
    public virtual float? MaxHealth => null;

    /// <summary>
    /// スポーン時の体力です。既定は <see cref="MaxHealth"/> と同じ値です。
    /// </summary>
    public virtual float? Health => MaxHealth;

    /// <summary>
    /// ヒュームシールドの最大値です。null なら土台役職の設定を使います。
    /// </summary>
    public virtual float? MaxHumeShield => null;

    /// <summary>
    /// スポーン時のヒュームシールド値です。既定は <see cref="MaxHumeShield"/> (満タン) です。
    /// </summary>
    public virtual float? HumeShield => MaxHumeShield;

    /// <summary>
    /// ヒュームシールド回復速度の倍率です。土台に回復源がない役職では効きません。
    /// </summary>
    public virtual float HumeShieldRegenerationMultiplier => 1f;

    /// <summary>
    /// 支給アイテムです。1 つでも指定するとバニラの初期装備は付きません。
    /// </summary>
    public virtual IReadOnlyList<ItemType> Items => [];

    /// <summary>
    /// 支給するカスタムアイテムの型です。同じ型を複数並べれば、その個数だけ新規生成します。
    /// 文字列キーや ID ではなく <c>typeof(MyItem)</c> で指定してください。
    /// </summary>
    public virtual IReadOnlyList<Type> CustomItems => [];

    /// <summary>
    /// 支給する予備弾薬です。
    /// </summary>
    public virtual IReadOnlyDictionary<ItemType, ushort> Ammo => EmptyAmmo;

    /// <summary>
    /// スポーン時に付与する効果です。
    /// </summary>
    public virtual IReadOnlyList<RoleEffect> Effects => [];

    /// <summary>
    /// アイテムを拾えるか。false ならすべての拾得を止めます。
    /// </summary>
    public virtual bool CanPickUpItems => true;

    /// <summary>
    /// <see cref="CanPickUpItems"/> が true のときでも拾えないアイテムカテゴリです。
    /// </summary>
    public virtual IReadOnlyCollection<ItemCategory> BlockedPickupCategories => [];

    /// <summary>
    /// アイテムを捨てられるか。
    /// </summary>
    public virtual bool CanDropItems => true;

    /// <summary>
    /// スポーン時にロール紹介画面を表示するか。既定は <c>true</c> で、中身は <see cref="Intro"/> が決めます。
    /// 独自の演出・乗っ取りなどで紹介画面を出したくない役職だけ <c>false</c> に override してください。
    /// 増援車両演出に乗る場合は <see cref="WaveSpawnContext.IntroScreenFlag"/> が優先されます。
    /// </summary>
    protected virtual bool ShowIntro => true;

    /// <summary>
    /// ロール紹介画面の中身です。バニラの「YOU ARE / 土台役職の名前」の代わりに出ます。
    /// null にすると、バニラの紹介画面をそのまま出します。
    /// </summary>
    /// <remarks>一部だけ変えるときは <c>base.Intro with { Header = "..." }</c> と書けます。</remarks>
    public virtual RoleIntro Intro => RoleIntro.Create(Name, Team?.Color, Description);

    /// <summary>
    /// プレイヤーが設定した RP 名をネームプレートへ反映してよいか。運営役職などで名乗りを固定するときは false にします。
    /// </summary>
    public virtual bool AllowsRpName => true;

    /// <summary>
    /// この役職の声の扱い (近接ボイスの可否と独自の伝達経路) です。
    /// </summary>
    public virtual RoleVoiceSettings Voice => RoleVoiceSettings.None;

    /// <summary>
    /// この役職だけに適用する定型文通信の上書きです。既定は <see cref="Team"/> の設定を引き継ぎます。
    /// </summary>
    public virtual CommunicationPolicy Communication => CommunicationPolicy.Inherit();

    /// <summary>
    /// 終了したときに C.A.S.S.I.E が呼ぶ名前です。既定は <see cref="Name"/> が "SCP-035" 形式の役職だけが呼ばれます。
    /// </summary>
    /// <remarks>人間の役職を呼ばせたいときは <see cref="RoleCassie"/> を返し、放送させたくないときは null を返します。</remarks>
    public virtual RoleCassie Cassie => RoleCassie.FromScpName(Name);

    /// <summary>
    /// この役職の終了放送で読む死因です。既定は倒した相手や死因の種類から決めます。
    /// </summary>
    public virtual TerminationCause ResolveTermination(TerminationContext death) => TerminationCause.Resolve(death);

    /// <summary>
    /// ネームプレートに出す追加情報です。null なら変更しません。
    /// </summary>
    /// <remarks><see cref="CustomInfoDisplay"/> を通して表示します。</remarks>
    public virtual string CustomInfo => null;

    /// <summary>
    /// ネームプレートの組み立て方です。並び順や部隊名の扱いを変えたい役職だけ override します。
    /// </summary>
    public virtual CustomInfoDisplayOptions CustomInfoOptions => CustomInfoDisplayOptions.Default;

    /// <summary>
    /// HUD の役職欄に出す文字列です。既定はチーム色を巻いた <see cref="Name"/> です。
    /// </summary>
    public virtual string HudLabel => Team.Colorize(CustomSeason.Current.LocalizeScpText(Name));

    /// <summary>
    /// この役職で脱出したときの行き先です。null なら <see cref="CustomTeam.Escape"/> に任せます。
    /// </summary>
    public virtual SpawnSetRoleDefinition? Escape(EscapeContext escape) => null;

    /// <summary>
    /// HUD の陣営欄に出す文字列です。null ならチームが名乗るものを使います。
    /// 2 つの陣営にまたがる役職だけ override します。
    /// </summary>
    public virtual string TeamLabel => null;

    /// <summary>
    /// HUD の目的欄に出す文字列です。null なら陣営の既定を使います。
    /// </summary>
    public virtual string Objective => null;

    /// <summary>
    /// HUD の役職固有欄に出す状態です。null / 空なら何も出しません。
    /// </summary>
    /// <remarks>既定は <see cref="ShowStatus"/> の値を返します。毎秒読まれるので override 時は読むだけにしてください。</remarks>
    public virtual string Status => Time.time < statusExpiresAt ? status : null;

    /// <summary>
    /// このプレイヤーに紐づくコルーチン置き場です。役職が外れた時点でまとめて止まります。
    /// </summary>
    protected PlayerScope Scope => PlayerScope.Of(Player);

    /// <summary>
    /// 指定プレイヤーの現在のカスタム役職です。持っていなければ null。
    /// </summary>
    public static CustomRole Of(Player player)
    {
        if (player is null) return null;

        if (!ActiveRoles.TryGetValue(player.GetNetId(), out CustomRole role)) return null;

        // 役職が作り直された直後 (解除処理が走る前) に他のハンドラから古い役職が見えないようにする。
        return role.IsSessionOf(player) ? role : null;
    }

    /// <summary>
    /// 指定プレイヤーが T の役職かどうか。
    /// </summary>
    public static bool Is<T>(Player player) where T : CustomRole => Of(player) is T;

    /// <summary>
    /// 現在有効なカスタム役職の一覧です。
    /// </summary>
    public static IReadOnlyCollection<CustomRole> Active => ActiveRoles.Values;

    /// <summary>
    /// いま有効な <typeparamref name="T"/> の役職インスタンス (派生含む) のスナップショットです。
    /// </summary>
    public static IReadOnlyList<T> AllOf<T>() where T : CustomRole => [.. ActiveRoles.Values.OfType<T>()];

    /// <summary>
    /// <typeparamref name="T"/> の役職を持っているプレイヤーです。
    /// </summary>
    public static IReadOnlyList<Player> PlayersOf<T>() where T : CustomRole =>
        [.. AllOf<T>().Select(role => role.Player).Where(player => player.IsSafePlayer())];

    /// <summary>
    /// 指定したアセンブリで定義された役職だけを解除します。
    /// </summary>
    public static void RemoveAssembly(Assembly assembly)
    {
        if (assembly is null) return;

        foreach (KeyValuePair<uint, CustomRole> entry in new List<KeyValuePair<uint, CustomRole>>(ActiveRoles))
        {
            if (entry.Value.GetType().Assembly == assembly)
                RemoveInternal(entry.Key, entry.Value);
        }
    }

    /// <summary>
    /// 全役職を解除し、静的イベント購読を解除します。
    /// </summary>
    public static void Shutdown()
    {
        RemoveAll();

        UnregisterGlobalEvents();
    }

    /// <summary>
    /// 新しいインスタンスを作って付与します。呼び出しごとに別インスタンスになります。
    /// </summary>
    public static T Spawn<T>(Player player) where T : CustomRole, new() => Spawn<T>(player, null);

    /// <summary>装備とスポーン地点の適用を呼び出しごとに指定します。null は役職の既定動作です。</summary>
    public static T Spawn<T>(Player player, RoleSpawnFlags? flags) where T : CustomRole, new()
    {
        T role = new T();

        return role.Spawn(player, flags) ? role : null;
    }

    /// <summary>
    /// 実行時に決まった型の役職を付与します。スポーンセットや脱出規則など、
    /// 外部データではなく型を値として持ち回る経路で使います。
    /// </summary>
    public static CustomRole Spawn(Type type, Player player) => Spawn(type, player, null);

    /// <inheritdoc cref="Spawn{T}(Player, RoleSpawnFlags?)"/>
    public static CustomRole Spawn(Type type, Player player, RoleSpawnFlags? flags)
    {
        if (type is null || !typeof(CustomRole).IsAssignableFrom(type) || type.IsAbstract)
        {
            Log.Error($"[Slafight] {type?.FullName ?? "null"} はカスタム役職として生成できません。");

            return null;
        }

        try
        {
            CustomRole role = (CustomRole)Activator.CreateInstance(type);

            return role.Spawn(player, flags) ? role : null;
        }
        catch (Exception exception)
        {
            Log.Error($"[Slafight] カスタム役職 {type.FullName} の生成に失敗しました: {exception}");

            return null;
        }
    }

    /// <summary>
    /// このプレイヤーの役職を解除します。
    /// </summary>
    public static void Remove(Player player)
    {
        if (player is null) return;

        uint netId = player.GetNetId();

        if (ActiveRoles.TryGetValue(netId, out CustomRole role))
            RemoveInternal(netId, role);
    }

    /// <summary>
    /// この役職をプレイヤーに付与します。
    /// </summary>
    public bool Spawn(Player player) => Spawn(player, out _);

    /// <summary>
    /// この役職をプレイヤーに付与します。失敗したときは理由を返します。
    /// </summary>
    public bool Spawn(Player player, out string failure) => Spawn(player, null, out failure);

    /// <inheritdoc cref="Spawn{T}(Player, RoleSpawnFlags?)"/>
    public bool Spawn(Player player, RoleSpawnFlags? flags) => Spawn(player, flags, out _);

    /// <summary>スポーンオプションを指定して役職を付与し、失敗したときは理由を返します。</summary>
    public bool Spawn(Player player, RoleSpawnFlags? spawnFlags, out string failure)
    {
        failure = null;

        if (!player.IsSafePlayer())
        {
            failure = "対象が存在しません。";

            return false;
        }

        if (!player.IsNPC && !player.IsVerified)
        {
            failure = $"{player.Nickname} はまだ参加処理が終わっていません (認証待ち)。";

            return false;
        }

        uint netId = player.GetNetId();

        if (netId == 0)
        {
            failure = $"{player.Nickname} の netId が未割り当てです。";

            return false;
        }

        PreviousRole = player.Role.Type;

        // 以前の役職があれば先に片付ける。
        Remove(player);

        Player = player;
        NetId = netId;

        bool assignInventory = spawnFlags is null || (spawnFlags.Value & RoleSpawnFlags.AssignInventory) != 0;
        bool useSpawnpoint = spawnFlags is null || (spawnFlags.Value & RoleSpawnFlags.UseSpawnpoint) != 0;
        Vector3? retainedPosition = useSpawnpoint ? null : player.Position + Vector3.up * 0.1f;
        bool hasCustomItems = Items.Count != 0 || CustomItems.Count != 0;

        WaveSpawnContext waveCtx = WaveSpawnContext.Current;
        bool ridingVanillaIntro = useSpawnpoint && waveCtx?.CanBoard == true;

        RoleSpawnFlags flags = RoleSpawnFlags.None;

        if (assignInventory && !hasCustomItems)
            flags |= RoleSpawnFlags.AssignInventory;

        if (useSpawnpoint && (ridingVanillaIntro || !SpawnPosition.HasValue))
            flags |= RoleSpawnFlags.UseSpawnpoint;

        bool showIntro = ridingVanillaIntro
            ? waveCtx.IntroScreenFlag != 0
            : spawnFlags is { } explicitFlags
                ? (explicitFlags & RoleSpawnFlags.ShowIntroScreen) != 0
                : ShowIntro;

        // バニラが紹介画面を出すのは、歩ける役職だけ (SCP-079 は専用の起動演出に組み込まれている)。
        RoleIntro intro = BaseRole.TryGetRoleTemplate(out FpcStandardRoleBase _) ? Intro : null;

        if (showIntro && intro is null)
            flags |= RoleSpawnFlags.ShowIntroScreen;

        bool positionedByVehicle = false;

        if (ridingVanillaIntro)
            positionedByVehicle = waveCtx.SetRole(player, BaseRole, flags);
        else
        {
            SpawnReason reason = Handlers.FirstRolesHandler.IsAssigningFirstRoles
                ? SpawnReason.RoundStart
                : SpawnReason.ForceClass;
            player.Role.Set(BaseRole, reason, flags);
        }

        if (player.Role.Type != BaseRole)
        {
            // ServerSetRole は ChangingRole が拒否されると何もせずに戻る。
            // 役職が変わっていない = 誰かに止められた、というのがほぼ唯一の筋。
            failure =
                $"{BaseRole} への役職変更が拒否されました " +
                $"(現在: {player.Role.Type})。他のハンドラが ChangingRole を止めている可能性があります。";

            Player = null;
            NetId = 0;

            return false;
        }

        LifeId = player.LifeIdentifier;
        ActiveRoles[netId] = this;
        RegisterGlobalEvents();

        Apply(assignInventory, retainedPosition, positionedByVehicle);

        try
        {
            eventsRegistered = true;
            RegisterEvents();
        }
        catch (Exception exception)
        {
            failure = $"{GetType().Name} のイベント登録に失敗しました: {exception.Message}";
            Log.Error($"[Slafight] {failure}\n{exception}");
            RemoveInternal(netId, this);
            return false;
        }

        try
        {
            OnSpawned();

            if (player.TryGetEffect(out Rappelling rappelling) && rappelling.IsEnabled)
            {
                Scope.Track(MEC.Timing.RunCoroutine(intro is null
                    ? ShowHintAfterRappelling(rappelling)
                    : RoleIntroScreen.ShowAfterRappelling(player, rappelling, intro)));
            }
            else if (!showIntro || intro is null || !RoleIntroScreen.Show(player, intro))
            {
                ShowHint();
            }
        }
        catch (Exception exception)
        {
            Log.Error($"[Slafight] {GetType().Name} のスポーン処理で例外が発生しました: {exception}");
        }

        return true;
    }

    private IEnumerator<float> ShowHintAfterRappelling(Rappelling rappelling)
    {
        while (rappelling != null && rappelling.IsEnabled)
            yield return MEC.Timing.WaitForSeconds(0.25f);

        if (Check(Player))
            ShowHint();
    }

    /// <summary>役職付与後・OnSpawned の前に追加イベントを購読します。</summary>
    protected virtual void RegisterEvents() { }

    /// <summary>役職解除・退出・ラウンド再開時に追加イベントを解除します。Player はまだ参照できます。</summary>
    protected virtual void UnregisterEvents() { }

    /// <summary>
    /// 同じハブで、付与したときと同じライフ (または RoleHold による差し替え中) かどうか。
    /// </summary>
    private bool IsSessionOf(Player player)
    {
        ReferenceHub hub = player.ReferenceHub;

        if (hub == null || !ReferenceEquals(hub, Player?.ReferenceHub)) return false;

        return (hub.roleManager.CurrentRole is { } current && current.UniqueLifeIdentifier == LifeId) ||
               RoleHold.IsSwapping(player);
    }

    /// <summary>この役職インスタンスを現在持っているプレイヤーかを判定します。</summary>
    public bool Check(Player player) => player.IsSafePlayer() &&
        ReferenceEquals(player.ReferenceHub, Player?.ReferenceHub) && ReferenceEquals(Of(player), this);

    /// <summary>ReferenceHub からこの役職の持ち主を判定します。</summary>
    public bool Check(ReferenceHub hub) => hub != null && Check(Exiled.API.Features.Player.Get(hub));

    /// <summary>LabAPI プレイヤーからこの役職の持ち主を判定します。</summary>
    public bool Check(LabApi.Features.Wrappers.Player player) => player is not null && Check(player.ReferenceHub);

    /// <summary>
    /// スポーン完了後に呼ばれます。能力やループ処理はここで <see cref="Scope"/> に載せてください。
    /// </summary>
    protected virtual void OnSpawned()
    {
    }

    /// <summary>
    /// 役職が外れたときに呼ばれます。
    /// <see cref="Scope"/> に載せたものは自動で止まるので、ここに書く必要はありません。
    /// </summary>
    protected virtual void OnRemoved()
    {
    }

    /// <summary>
    /// スポーン時に説明を出しておく秒数です。
    /// </summary>
    protected virtual float HintDuration => 5f;

    /// <summary>
    /// 役職の説明を本人にヒントで見せます。
    /// </summary>
    protected virtual void ShowHint()
    {
        Player.ShowHint(
            $"<size=24>{Team.Colorize(Name)}\n{Description}</size>",
            HintDuration);
    }

    /// <summary>
    /// このイベントの対象が自分かどうか。
    /// </summary>
    protected bool IsMine(Player other) => other is not null && IsMine(other.ReferenceHub);

    /// <summary>
    /// ReferenceHub でも比べられるようにします。
    /// </summary>
    protected bool IsMine(ReferenceHub hub) =>
        Player is not null && ReferenceEquals(hub, Player.ReferenceHub);

    /// <summary>
    /// <see cref="Status"/> に一定時間だけ値を置きます。
    /// </summary>
    protected void ShowStatus(string text, float duration)
    {
        status = text;
        statusExpiresAt = Time.time + Mathf.Max(0f, duration);
    }

    /// <summary>
    /// ヒュームシールドの最大値を決めて満タンにします。
    /// </summary>
    protected void SetHumeShield(float max)
    {
        ownsHumeShieldSettings = true;
        ownsHumeShieldMaximum = true;
        Player.MaxHumeShield = max;
        Player.HumeShield = max;
    }

    /// <summary>
    /// ヒュームシールドの回復速度に倍率を掛けます。
    /// </summary>
    protected void BoostHumeShieldRegen(float multiplier)
    {
        ownsHumeShieldSettings = true;
        Player.CustomHumeShieldStat.ShieldRegenerationMultiplier *= multiplier;
    }

    /// <summary>
    /// スポーン記述を実際に反映します。
    /// </summary>
    private void Apply(bool assignInventory, Vector3? retainedPosition, bool skipPositionOverride = false)
    {
        if (!skipPositionOverride && (retainedPosition ?? SpawnPosition) is { } position)
            Player.Position = position;

        if (!skipPositionOverride && SpawnRotation is { } rotation)
            Player.Rotation = rotation;

        if (Scale is { } scale)
            Player.Scale = scale;

        if (MaxHealth is { } maxHealth)
            Player.MaxHealth = maxHealth;

        if (Health is { } health)
            Player.Health = Mathf.Clamp(health, 0f, Player.MaxHealth);

        ApplyHumeShieldSettings();

        if (assignInventory && (Items.Count > 0 || CustomItems.Count > 0))
        {
            Player.ClearInventory();

            foreach (ItemType item in Items)
            {
                Player.AddItem(item);
            }

            foreach (Type itemType in CustomItems)
            {
                CustomItem.Give(itemType, Player);
            }
        }

        if (assignInventory)
        {
            foreach (KeyValuePair<ItemType, ushort> ammo in Ammo)
            {
                Player.SetAmmo(ammo.Key, ammo.Value);
            }
        }

        foreach (RoleEffect effect in Effects)
        {
            effect.ApplyTo(Player);
        }

        if (CustomInfo is { } info)
            CustomInfoDisplay.Apply(Player, info, CustomInfoOptions);
    }

    private void ApplyHumeShieldSettings()
    {
        float? configuredMaximum = MaxHumeShield;
        float regenerationMultiplier = Mathf.Max(0f, HumeShieldRegenerationMultiplier);

        ownsHumeShieldMaximum = configuredMaximum.HasValue;
        ownsHumeShieldSettings = ownsHumeShieldMaximum ||
                                 !Mathf.Approximately(regenerationMultiplier, 1f);

        if (!ownsHumeShieldSettings)
            return;

        Player.HumeShieldRegenerationMultiplier = regenerationMultiplier;

        if (configuredMaximum is not { } maximum)
            return;

        maximum = Mathf.Max(0f, maximum);
        Player.MaxHumeShield = maximum;
        Player.HumeShield = Mathf.Clamp(HumeShield ?? maximum, 0f, maximum);
    }

    private void ReleaseHumeShieldSettings()
    {
        if (!ownsHumeShieldSettings || Player?.ReferenceHub is null)
            return;

        Player.HumeShieldRegenerationMultiplier = 1f;

        if (ownsHumeShieldMaximum)
        {
            Player.MaxHumeShield = float.MinValue;

            // 次の役職・所持品・効果が提供する通常上限へ戻す。プロバイダーがなければ 0 になる。
            IHumeShieldProvider.GetForHub(
                Player.ReferenceHub,
                out _,
                out float providerMaximum,
                out _,
                out _);
            Player.HumeShield = Mathf.Clamp(Player.HumeShield, 0f, providerMaximum);
        }

        ownsHumeShieldSettings = false;
        ownsHumeShieldMaximum = false;
    }

    private static void RemoveInternal(uint netId, CustomRole role)
    {
        ActiveRoles.Remove(netId);

        Player player = role.Player;

        if (role.eventsRegistered)
        {
            role.eventsRegistered = false;
            try
            {
                role.UnregisterEvents();
            }
            catch (Exception exception)
            {
                Log.Error($"[Slafight] {role.GetType().Name} の UnregisterEvents で例外が発生しました: {exception}");
            }
        }

        if (player is not null)
        {
            PlayerScope.Close(player);
            RoleIntroScreen.Hide(player);
        }

        // 基底が書き換えたバニラ状態は基底が戻す。
        // ここに書いていないもの (体力・所持品・効果) は役職変更時にゲーム側が作り直す。
        if (player.IsSafePlayer())
        {
            role.ReleaseHumeShieldSettings();

            if (role.Scale is not null)
                player.Scale = Vector3.one;

            if (role.CustomInfo is not null)
                CustomInfoDisplay.Clear(player);
        }

        try
        {
            role.OnRemoved();
        }
        catch (Exception exception)
        {
            Log.Error($"[Slafight] {role.GetType().Name} の OnRemoved で例外が発生しました: {exception}");
        }
    }

    private static void RemoveAll()
    {
        foreach (KeyValuePair<uint, CustomRole> entry in new List<KeyValuePair<uint, CustomRole>>(ActiveRoles))
        {
            RemoveInternal(entry.Key, entry.Value);
        }

        ActiveRoles.Clear();
    }

    private static void RegisterGlobalEvents()
    {
        if (globalEventsRegistered) return;

        globalEventsRegistered = true;

        LabPlayerEvents.ChangedRole += OnChangedRole;
        PlayerHandlers.Left += OnLeft;
        PlayerHandlers.SpawningRagdoll += OnSpawningRagdoll;
        PlayerHandlers.PickingUpItem += OnPickingUpItem;
        PlayerHandlers.DroppingItem += OnDroppingItem;
        ServerHandlers.RestartingRound += RemoveAll;
    }

    private static void UnregisterGlobalEvents()
    {
        if (!globalEventsRegistered) return;

        LabPlayerEvents.ChangedRole -= OnChangedRole;
        PlayerHandlers.Left -= OnLeft;
        PlayerHandlers.SpawningRagdoll -= OnSpawningRagdoll;
        PlayerHandlers.PickingUpItem -= OnPickingUpItem;
        PlayerHandlers.DroppingItem -= OnDroppingItem;
        ServerHandlers.RestartingRound -= RemoveAll;
        globalEventsRegistered = false;
    }

    /// <summary>LabApi の役職変更イベントを EXILED の <see cref="Player"/> に戻して処理します。</summary>
    private static void OnChangedRole(PlayerChangedRoleEventArgs ev)
    {
        if (ev.Player?.ReferenceHub is not { } hub || hub == null) return;
        if (Player.Get(hub) is not { } player) return;

        uint netId = player.GetNetId();

        if (!ActiveRoles.TryGetValue(netId, out CustomRole role)) return;

        int newLifeId = ev.NewRole != null ? ev.NewRole.UniqueLifeIdentifier : 0;

        // 演出の一時差し替えでは外さず、新しいライフへ引き継ぐ。
        if (RoleHold.IsSwapping(player))
        {
            role.LifeId = newLifeId;

            return;
        }

        // Spawn 自身の役職変更は登録前に済むので、ここに来るのは外からの付け直しだけ。
        // Tutorial → Tutorial のように役職の型が同じでも、ライフが変わればセッションは終わっている。
        if (role.LifeId != newLifeId)
            RemoveInternal(netId, role);
    }

    private static void OnLeft(LeftEventArgs ev) => Remove(ev.Player);

    /// <summary><see cref="CanPickUpItems"/> と <see cref="BlockedPickupCategories"/> を適用します。</summary>
    private static void OnPickingUpItem(PickingUpItemEventArgs ev)
    {
        if (!ev.IsAllowed || ev.Pickup is null || Of(ev.Player) is not { } role) return;

        if (role.CanPickUpItems && !role.BlockedPickupCategories.Contains(ev.Pickup.Category)) return;

        ev.IsAllowed = false;
        ev.Player.ShowHint("<size=18>あなたはこのアイテムを拾うことができません！</size>");
    }

    /// <summary><see cref="CanDropItems"/> を適用します。</summary>
    private static void OnDroppingItem(DroppingItemEventArgs ev)
    {
        if (!ev.IsAllowed || Of(ev.Player) is not { CanDropItems: false }) return;

        ev.IsAllowed = false;
        ev.Player.ShowHint("<size=18>あなたはこのアイテムを捨てることができません！</size>");
    }

    /// <summary>
    /// ラグドールは役職が外れる前に作られるので、死亡確定の合図としてここで死体モデルへ置き換えます。
    /// </summary>
    private static void OnSpawningRagdoll(SpawningRagdollEventArgs ev)
    {
        if (!ev.IsAllowed || Of(ev.Player)?.DeathSchematic is not { } schematicName) return;

        if (!ObjectSpawner.TrySpawnSchematic(schematicName, ev.Player.Position, ev.Player.Rotation, out SchematicObject model))
        {
            Log.Warn($"[Slafight] 死体モデル '{schematicName}' を生成できませんでした。");

            return;
        }

        ev.IsAllowed = false;
        RoundScope.Current.OnEnd(() =>
        {
            if (model != null)
                model.Destroy();
        });
    }
}
