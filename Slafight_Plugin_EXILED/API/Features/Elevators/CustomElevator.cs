using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AdminToys;
using Exiled.API.Features;
using Exiled.Events.EventArgs.Player;
using Interactables.Interobjects;
using Interactables.Interobjects.DoorUtils;
using LabApi.Events.Arguments.PlayerEvents;
using MEC;
using Mirror;
using PlayerRoles.FirstPersonControl;
using PlayerRoles.FirstPersonControl.Spawnpoints.SpawnSequences;
using Slafight_Plugin_EXILED.API.Core.Features;
using UnityEngine;
using LabPlayerEvents = LabApi.Events.Handlers.PlayerEvents;
using Object = UnityEngine.Object;

namespace Slafight_Plugin_EXILED.API.Features;

/// <summary>
/// 本家のかご・扉・音・乗員運搬をそのまま使い、好きな場所を好きな階数だけ結ぶエレベーターです。
/// </summary>
/// <remarks>
/// <code>
/// CustomElevator lift = CustomElevator.Create("main", ElevatorStyle.Nuke,
///     new CustomElevator.Stop(bottomDoorway, 90f, "B1"),
///     new CustomElevator.Stop(topDoorway, 90f, "1F"));
/// lift.Call("1F");
/// </code>
/// 階の位置は「出入口の中心の床」、向きは「かごから廊下へ出る方向」です。MER では <c>ElevatorStop</c> マーカーが同じ役割をします。
/// </remarks>
public sealed class CustomElevator
{
    /// <summary>クライアントのかごを動かさずに置いておくための、存在しない階番号。</summary>
    internal const int IdleLevel = byte.MaxValue;

    private const float TickInterval = 0.05f;
    private const float FirstRideDelay = 0.6f;
    private const float AlignedTolerance = 0.05f;
    private const float MinShaftTravel = 0.01f;
    private const float PingRetryInterval = 0.25f;
    private const float SnapTimeout = 12f;
    private const int RequiredPingAcks = 2;

    private static readonly Dictionary<string, CustomElevator> ById = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<NetworkIdentity, CustomElevator> ByIdentity = [];
    private static readonly Dictionary<NetworkIdentity, ElevatorGroup> Cabins = [];
    private static CoroutineHandle ticker;

    private readonly List<Stop> stops;
    private readonly List<PendingSnap> snaps = [];
    private readonly List<Transform> attachments = [];
    private readonly ElevatorPanel cabinPanel;
    private readonly bool diagonal;
    private readonly float ridesAllowedAt;
    private readonly NetworkIdentity identity;
    private (Stop Stop, Player Player, bool Force)? queued;
    private float idleSince;
    private int direction = 1;

    private CustomElevator(string id, ElevatorSettings settings, List<Stop> orderedStops)
    {
        Id = id;
        Settings = settings;
        Style = ElevatorCatalog.Resolve(settings.Style);
        stops = orderedStops;
        IsLocked = settings.IsLocked;
        diagonal = settings.Travel == ElevatorTravel.Seamless && NeedsDiagonalRails();

        AssignRails();
        foreach (Stop stop in stops)
            stop.ShowDoor();

        Current = StartStop;
        Chamber = SpawnChamber();
        identity = Chamber.netIdentity;
        cabinPanel = Chamber.GetComponentInChildren<ElevatorPanel>(true);
        Chamber.OnSequenceChanged += OnSequenceChanged;
        Current.SetDoorOpen(true);
        ridesAllowedAt = Time.time + FirstRideDelay;
        idleSince = Time.time;
    }

    /// <summary>出発の直前に呼ばれます。<see cref="ElevatorDepartingEventArgs.IsAllowed"/> を false にすると止められます。</summary>
    public event Action<ElevatorDepartingEventArgs> Departing;

    /// <summary>到着して扉が開き始めたときに呼ばれます。</summary>
    public event Action<CustomElevator, Stop> Arrived;

    /// <summary>
    /// エレベーターができたときに呼ばれます。MER のマーカーから組み上がったものも含むので、
    /// マップ側のエレベーターに処理を付けたいときはここで <see cref="Id"/> を見てください。
    /// </summary>
    public static event Action<CustomElevator> Created;

    /// <summary>今あるエレベーターの一覧です。</summary>
    public static IReadOnlyCollection<CustomElevator> List => [.. ById.Values];

    /// <summary>エレベーター関係の通信に割り込む必要があるかどうか。</summary>
    internal static bool IsActive => Cabins.Count > 0 || !ElevatorDoorPool.IsEmpty;

    public string Id { get; }

    /// <summary>作成時の設定です。作り直すときの雛形に使えます。</summary>
    public ElevatorSettings Settings { get; }

    public ElevatorStyle Style { get; }

    /// <summary>階の一覧です。<see cref="Stop.Number"/> は 1 から始まります。</summary>
    public IReadOnlyList<Stop> Stops => stops;

    /// <summary>最初にかごがいる階です。自動で戻る先でもあります。</summary>
    public Stop StartStop => stops[Mathf.Clamp(Settings.StartStop - 1, 0, stops.Count - 1)];

    /// <summary>今いる階、または移動中なら出発した階です。</summary>
    public Stop Current { get; private set; }

    /// <summary>移動中の行き先です。止まっていれば null です。</summary>
    public Stop Destination { get; private set; }

    public bool IsMoving => Destination != null;

    public bool IsDestroyed { get; private set; }

    /// <summary>true の間はパネルからも API からも動きません（<c>force</c> を除く）。</summary>
    public bool IsLocked { get; set; }

    /// <summary>本家のかごです。<see cref="Transform"/> の子に置いた Toy は一緒に動きます。</summary>
    public ElevatorChamber Chamber { get; }

    public Transform Cabin => Chamber.transform;

    /// <summary>かごの中で人を立たせるのに向いた位置です（中心と出入口の中間。貨物台の積み荷を避けられます）。</summary>
    public Vector3 BoardingPosition
    {
        get
        {
            Vector3 doorway = -ElevatorCatalog.GetCabinOffset(Style);
            return Cabin.TransformPoint(new Vector3(doorway.x * 0.5f, doorway.y, doorway.z * 0.5f)) + Vector3.up * 1.1f;
        }
    }

    /// <summary>かごの中にいるプレイヤーです。</summary>
    public IEnumerable<Player> Players => Player.List.Where(player => player.IsAlive && Contains(player.Position));

    /// <summary>階を並べるだけで作ります。書いた順に 1 階、2 階…となり、最初の階から始まります。</summary>
    public static CustomElevator Create(string id, ElevatorStyle style, params Stop[] stops)
        => Create(id, new ElevatorSettings { Style = style }, stops);

    /// <summary>細かい設定を付けて作ります。<paramref name="id"/> が空なら自動で付けます。</summary>
    /// <exception cref="ArgumentException">階が無い、または同じ <paramref name="id"/> が既にあるとき。</exception>
    public static CustomElevator Create(string id, ElevatorSettings settings, IEnumerable<Stop> stops)
    {
        if (!NetworkServer.active)
            throw new InvalidOperationException("エレベーターはサーバーの起動後に作ってください。");

        id = string.IsNullOrWhiteSpace(id) ? $"lift-{Guid.NewGuid().ToString("N")[..6]}" : id.Trim();
        if (ById.ContainsKey(id))
            throw new ArgumentException($"エレベーター '{id}' は既にあります。", nameof(id));

        List<Stop> ordered = [.. stops];
        if (ordered.Count == 0)
            throw new ArgumentException("階を 1 つ以上指定してください。", nameof(stops));
        if (ordered.Any(stop => stop.Elevator != null))
            throw new ArgumentException("他のエレベーターで使っている階は渡せません。", nameof(stops));

        settings ??= new ElevatorSettings();
        for (int i = 0; i < ordered.Count; i++)
            ordered[i].Bind(i + 1, ElevatorCatalog.Resolve(settings.Style), settings);

        CustomElevator elevator;
        try
        {
            elevator = new CustomElevator(id, settings, ordered);
        }
        catch
        {
            foreach (Stop stop in ordered)
                stop.Release();
            throw;
        }

        foreach (Stop stop in ordered)
            stop.Attach(elevator);

        ById[id] = elevator;
        if (!ticker.IsRunning)
            ticker = Timing.RunCoroutine(TickAll());

        if (Created is { } created)
            Guard(id, () => created(elevator));
        return elevator;
    }

    public static CustomElevator Get(string id) => TryGet(id, out CustomElevator elevator) ? elevator : null;

    public static bool TryGet(string id, out CustomElevator elevator)
    {
        elevator = null;
        return !string.IsNullOrWhiteSpace(id) && ById.TryGetValue(id.Trim(), out elevator);
    }

    public static bool TryGet(ElevatorChamber chamber, out CustomElevator elevator)
    {
        elevator = null;
        return chamber != null && TryGet(chamber.netIdentity, out elevator);
    }

    /// <summary>指定した位置をかごの中に含むエレベーターです。無ければ null です。</summary>
    public static CustomElevator GetAt(Vector3 position) => ById.Values.FirstOrDefault(elevator => elevator.Contains(position));

    public static void DestroyAll()
    {
        foreach (CustomElevator elevator in ById.Values.ToArray())
            elevator.Destroy();
    }

    /// <summary>
    /// 動かない置物のかごを湧かせます。扉は開いたままで、パネルを押しても何も起きません。
    /// </summary>
    /// <param name="position">出入口の中心の床。</param>
    /// <param name="rotation">かごから外へ出る向き。</param>
    public static ElevatorChamber SpawnProp(ElevatorStyle style, Vector3 position, Quaternion rotation)
    {
        ElevatorChamber chamber = Object.Instantiate(
            ElevatorCatalog.GetChamberPrefab(style),
            position + rotation * ElevatorCatalog.GetCabinOffset(style),
            rotation);
        PrepareProp(chamber);
        NetworkServer.Spawn(chamber.gameObject);
        return chamber;
    }

    /// <summary>
    /// 湧かせる前のかごを、本家のシャフトへ飛ばない置物にします。<see cref="NetworkServer.Spawn(GameObject, NetworkConnection)"/> より先に呼んでください。
    /// </summary>
    public static void PrepareProp(ElevatorChamber chamber)
    {
        ElevatorGroup group = ElevatorCatalog.GetRailPrefab(diagonal: false)._group;
        PrepareChamber(chamber, group, IdleLevel);
        Cabins[chamber.netIdentity] = group;
    }

    /// <summary>置物のかごを、消さずに動かします。</summary>
    public static void MoveProp(ElevatorChamber chamber, ElevatorStyle style, Vector3 position, Quaternion rotation)
    {
        chamber.transform.SetPositionAndRotation(position + rotation * ElevatorCatalog.GetCabinOffset(style), rotation);
        chamber._cachedBoundsUpToDate = false;
        ElevatorNetwork.PushPose(chamber.netIdentity);
    }

    /// <summary>置物のかごを消します。</summary>
    public static void DestroyProp(ElevatorChamber chamber)
    {
        if (ReferenceEquals(chamber, null))
            return;

        Cabins.Remove(chamber.netIdentity);
        if (chamber != null)
            NetworkServer.Destroy(chamber.gameObject);
    }

    /// <summary>かごをこの階へ動かします。</summary>
    /// <param name="player">操作した人。イベントに渡すだけなので省略できます。</param>
    /// <param name="force">ロックを無視します。</param>
    /// <returns>動き出したか、移動後に向かうよう予約できたら true。</returns>
    public bool Call(Stop stop, Player player = null, bool force = false)
    {
        if (IsDestroyed || stop == null || stop.Elevator != this || (!force && (IsLocked || stop.IsLocked)))
            return false;

        if (IsMoving || Time.time < ridesAllowedAt)
        {
            queued = (stop, player, force);
            return true;
        }

        return stop != Current && Depart(stop, player);
    }

    /// <summary>1 から始まる階番号で呼びます。</summary>
    public bool Call(int number, Player player = null, bool force = false) => Call(GetStop(number), player, force);

    /// <summary>階の名前・番号・<c>next</c> で呼びます。</summary>
    public bool Call(string stop, Player player = null, bool force = false) => Call(FindStop(stop), player, force);

    /// <summary>次の階へ動かします。端まで行くと折り返します。かご内パネルと同じ動きです。</summary>
    public bool CallNext(Player player = null, bool force = false) => Call(GetNextStop(), player, force);

    public Stop GetStop(int number) => number >= 1 && number <= stops.Count ? stops[number - 1] : null;

    /// <summary>階の名前・番号・<c>next</c> から階を探します。名前が優先です。</summary>
    public Stop FindStop(string text)
    {
        string key = text?.Trim() ?? string.Empty;
        if (key.Length == 0 || key.Equals("next", StringComparison.OrdinalIgnoreCase))
            return GetNextStop();

        return stops.FirstOrDefault(stop => stop.Name.Equals(key, StringComparison.OrdinalIgnoreCase)) ??
               (int.TryParse(key, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number) ? GetStop(number) : null);
    }

    /// <summary>指定した位置に一番近い階です。</summary>
    public Stop GetNearestStop(Vector3 position) => stops.OrderBy(stop => (stop.Position - position).sqrMagnitude).First();

    public bool Contains(Vector3 position) => !IsDestroyed && Chamber != null && Chamber.WorldspaceBounds.Contains(position);

    /// <summary>
    /// Toy や Schematic をかごに載せます。クライアント側でもかごの子になるので、移動中も通信なしでぴったり付いてきます。
    /// </summary>
    /// <remarks>最適化された Schematic は先に <c>RestoreOriginalState()</c> で通常の Toy に戻してください。</remarks>
    public void Attach(Transform child, bool worldPositionStays = true)
    {
        if (IsDestroyed || child == null)
            return;

        child.SetParent(Cabin, worldPositionStays);
        if (!attachments.Contains(child))
            attachments.Add(child);

        // MER は同期役のコンポーネントを止めていることがあるので、親の変更は確実に伝える。
        if (child.TryGetComponent(out AdminToyBase toy) && toy.netId != 0 && toy._previousParent != Cabin)
        {
            toy._previousParent = Cabin;
            toy.RpcChangeParent(Chamber.netId);
        }
    }

    /// <summary>エレベーターを消します。載せたものは消さずに、その場へ降ろします。</summary>
    public void Destroy()
    {
        if (IsDestroyed)
            return;

        IsDestroyed = true;
        ById.Remove(Id);
        ByIdentity.Remove(identity);
        Cabins.Remove(identity);
        Destination = null;
        queued = null;
        foreach (PendingSnap snap in snaps)
            snap.Cancel();
        snaps.Clear();

        foreach (Transform child in attachments)
        {
            if (child != null && Chamber != null && child.parent == Cabin)
                child.SetParent(null, true);
        }

        attachments.Clear();
        foreach (Stop stop in stops)
            stop.Release();

        if (Chamber == null)
            return;

        Chamber.OnSequenceChanged -= OnSequenceChanged;
        NetworkServer.Destroy(Chamber.gameObject);
    }

    public override string ToString() => $"{Id} ({Style}, {stops.Count} 階)";

    internal static bool TryGet(NetworkIdentity identity, out CustomElevator elevator) => ByIdentity.TryGetValue(identity, out elevator);

    internal static bool TryGetGroup(NetworkIdentity identity, out ElevatorGroup group) => Cabins.TryGetValue(identity, out group);

    internal static bool TryHandleCabinPress(ElevatorChamber chamber, ReferenceHub hub)
    {
        if (!Cabins.ContainsKey(chamber.netIdentity))
            return false;

        if (TryGet(chamber, out CustomElevator elevator))
            Guard(elevator.Id, () => elevator.HandlePress(hub, null));

        return true;
    }

    internal static bool TryHandleDoorPress(ElevatorDoor door, ReferenceHub hub)
    {
        if (!ElevatorDoorPool.TryGet(door, out PooledElevatorDoor pooled))
            return false;

        if (pooled.Owner is { } elevator)
            Guard(elevator.Id, () => elevator.HandlePress(hub, pooled.Stop));
        return true;
    }

    /// <summary>ラウンドの切り替わりで参照だけを手放します。実体はシーンと一緒に消えます。</summary>
    internal static void ResetRound()
    {
        Timing.KillCoroutines(ticker);
        ticker = default;
        foreach (CustomElevator elevator in ById.Values)
        {
            elevator.IsDestroyed = true;
            foreach (PendingSnap snap in elevator.snaps)
                snap.Cancel();
            elevator.snaps.Clear();
        }

        ById.Clear();
        ByIdentity.Clear();
        Cabins.Clear();
        ElevatorNetwork.ResetPings();
        ElevatorDoorPool.Reset();
        ElevatorPitGuard.Reset();
    }

    internal void ScheduleSnap(NetworkConnectionToClient connection)
    {
        if (connection == null)
            return;

        foreach (PendingSnap existing in snaps)
        {
            if (ReferenceEquals(existing.Connection, connection))
                existing.Cancel();
        }

        snaps.RemoveAll(snap => ReferenceEquals(snap.Connection, connection));
        snaps.Add(new PendingSnap(connection));
    }

    private static IEnumerator<float> TickAll()
    {
        while (true)
        {
            yield return Timing.WaitForSeconds(TickInterval);

            foreach (CustomElevator elevator in ById.Values.ToArray())
                Guard(elevator.Id, elevator.Tick);

            Guard("奈落の見張り", ElevatorPitGuard.Tick);
        }
    }

    /// <summary>
    /// 購読側の例外をここで止める。パネルの操作から外へ漏れると、Mirror が押した人を切断してしまう。
    /// </summary>
    private static void Guard(string id, Action action)
    {
        try
        {
            action();
        }
        catch (Exception exception)
        {
            Log.Error($"[CustomElevator] '{id}' の処理中に例外が出ました: {exception}");
        }
    }

    private static void PrepareChamber(ElevatorChamber chamber, ElevatorGroup group, int level)
    {
        // 放っておくと起動時に本家の階を選んで動き出す。
        chamber._randomInitialDestination = false;
        if (chamber.TryGetComponent(out ElevatorAutoReturn autoReturn))
            Object.DestroyImmediate(autoReturn);

        // ミニウェーブ用のかごは、動くと中の人を倒したり湧き位置として選ばれたりする。
        if (chamber.TryGetComponent(out ElevatorSpawnSequenceHandler spawnSequence))
        {
            spawnSequence.enabled = false;
            ElevatorSpawnSequenceHandler.List.Remove(spawnSequence);
        }

        chamber.AssignedGroup = group;
        chamber._syncDestinationLevel = (byte)level;
    }

    private ElevatorChamber SpawnChamber()
    {
        ElevatorChamber chamber = Object.Instantiate(ElevatorCatalog.GetChamberPrefab(Style), Current.CabinPosition, Current.Rotation);
        chamber.name = $"CustomElevator '{Id}'";
        PrepareChamber(chamber, Current.Rail.ClientGroup, Current.Rail.Level);
        chamber._assignedDoorsCache = BuildServerDoorList();
        chamber._lastSyncDestinationLevel = Current.Rail.Level;
        chamber.DestinationLevel = Current.Rail.Level;
        chamber.PreviousLevel = Current.Rail.Level;
        // 初期階を直接設定すると本家の StartSequence を通らない。
        // クライアントの SnapCabin と同じく、サーバーでも内扉を開けておく。
        chamber.SetInnerDoor(isOpen: true);

        ByIdentity[chamber.netIdentity] = this;
        Cabins[chamber.netIdentity] = Current.Rail.ClientGroup;
        NetworkServer.Spawn(chamber.gameObject);
        return chamber;
    }

    /// <summary>
    /// サーバーのかごに見せる階の一覧。番号はクライアントと揃え、他人の階の位置には自分の扉を入れておく
    /// （一斉ロックなどが本家や別のエレベーターへ及ばないようにするため）。
    /// </summary>
    private List<ElevatorDoor> BuildServerDoorList()
    {
        List<ElevatorDoor> doors = [.. Enumerable.Repeat(stops[0].Rail.Door, stops.Max(stop => stop.Rail.Level) + 1)];
        foreach (Stop stop in stops)
            doors[stop.Rail.Level] = stop.Rail.Door;
        return doors;
    }

    private bool NeedsDiagonalRails()
        => stops.Any(stop =>
        {
            Vector3 offset = stop.CabinPosition - stops[0].CabinPosition;
            return Mathf.Abs(offset.x) > AlignedTolerance || Mathf.Abs(offset.z) > AlignedTolerance;
        });

    /// <summary>
    /// 縦は低い階から、前後・斜めは高い階から番号を割り当てる。前者は上下の矢印を本家と揃えるため、
    /// 後者は潰れた扉の当たり判定を床より下へ逃がすため。
    /// </summary>
    private void AssignRails()
    {
        List<PooledElevatorDoor> rails = ElevatorDoorPool.RentRails(diagonal, stops.Count);
        IEnumerable<Stop> byHeight = diagonal
            ? stops.OrderByDescending(stop => stop.CabinPosition.y)
            : stops.OrderBy(stop => stop.CabinPosition.y);

        int index = 0;
        foreach (Stop stop in byHeight)
            stop.SetRail(rails[index++]);

        foreach (Stop stop in stops)
            stop.PlaceRail(GetShaftScale(stop.Rail.Door));
    }

    private bool Depart(Stop to, Player player)
    {
        var args = new ElevatorDepartingEventArgs(this, Current, to, player);
        Departing?.Invoke(args);
        if (!args.IsAllowed || IsDestroyed)
            return false;

        // 離れた階では、かごを出てから次のストリーミング更新まで座標の基準が間に合わない。
        WaypointChunkStreamer.EnsureCoverage(to.CabinPosition);
        direction = to.Number > Current.Number ? 1 : -1;
        ConfigureLeg(Current, to);
        Current.SetDoorOpen(false);
        Destination = to;
        Chamber.ServerSetDestination(to.Rail.Level, allowQueueing: false);
        return true;
    }

    /// <summary>
    /// 2 つの階の間を途切れず動ける配置なのに、途中で乗っている人がぶつかるなら、その相手を返します。
    /// その区間は <see cref="ElevatorTravel.Shaft"/> と同じ動きになります。
    /// </summary>
    internal bool TryGetObstacle(Stop from, Stop to, out Collider obstacle)
    {
        obstacle = null;
        return TryGetSeamlessScale(from, to, out _) && IsPathBlocked(from, to, out obstacle);
    }

    /// <summary>かごは両端の扉の「上端・下端」を通る。大きさを変えて、その通り道をこの区間に合わせる。</summary>
    private void ConfigureLeg(Stop from, Stop to)
    {
        if (TryGetSeamlessScale(from, to, out Vector3 scale) && !IsPathBlocked(from, to, out _))
        {
            from.PlaceRail(scale);
            to.PlaceRail(scale);
            return;
        }

        bool goingUp = from.Rail.Level < to.Rail.Level;
        from.PlaceRail(GetClearShaftScale(from, towardsTop: goingUp));
        to.PlaceRail(GetClearShaftScale(to, towardsTop: !goingUp));
    }

    private bool IsPathBlocked(Stop from, Stop to, out Collider obstacle)
    {
        Vector3 path = to.CabinPosition - from.CabinPosition;
        ElevatorClearance.Measure(this, from, path, out obstacle);
        if (obstacle == null)
            ElevatorClearance.Measure(this, to, -path, out obstacle);
        return obstacle != null;
    }

    private bool TryGetSeamlessScale(Stop from, Stop to, out Vector3 scale)
    {
        (Stop low, Stop high) = from.Rail.Level < to.Rail.Level ? (from, to) : (to, from);
        ElevatorDoor rail = low.Rail.Door;
        Vector3 span = rail._topPosition - rail._bottomPosition;
        Vector3 offset = Quaternion.Inverse(low.Rotation) * (high.CabinPosition - low.CabinPosition);
        scale = new Vector3(0f, offset.y / span.y, GetRailDepthScale(rail));

        if (Settings.Travel == ElevatorTravel.Shaft || Mathf.Abs(offset.x) > AlignedTolerance)
            return false;

        if (!diagonal)
            return Mathf.Abs(offset.z) <= AlignedTolerance;

        scale.z = offset.z / span.z;
        return Quaternion.Angle(low.Rotation, high.Rotation) < 1f;
    }

    private Vector3 GetShaftScale(ElevatorDoor rail)
    {
        float height = Settings.ShaftHeight > 0f ? Settings.ShaftHeight : ElevatorSettings.DefaultShaftHeight;
        float scale = height / (rail._topPosition.y - rail._targetPosition.y);
        return diagonal ? new Vector3(0f, -scale, 0f) : new Vector3(0f, scale, GetRailDepthScale(rail));
    }

    /// <summary>上下へ抜ける距離を、乗っている人が天井や床に当たる手前までに縮めます。</summary>
    private Vector3 GetClearShaftScale(Stop stop, bool towardsTop)
    {
        ElevatorDoor rail = stop.Rail.Door;
        Vector3 scale = GetShaftScale(rail);
        float path = scale.y * ((towardsTop ? rail._topPosition : rail._bottomPosition).y - rail._targetPosition.y);
        float clear = Mathf.Max(MinShaftTravel, ElevatorClearance.Measure(this, stop, Vector3.up * path, out _));
        scale.y *= clear / Mathf.Abs(path);
        return scale;
    }

    private float GetRailDepthScale(ElevatorDoor rail)
        => diagonal ? 0f : ElevatorCatalog.GetBackDepth(Style) / rail._targetPosition.z;

    private void OnSequenceChanged()
    {
        switch (Chamber.CurSequence)
        {
            case ElevatorChamber.ElevatorSequence.DoorOpening when Destination != null:
                // レール用の扉は見えないだけで音は鳴るので、かごが開けた分を送信前に戻す。
                Destination.Rail.Door.NetworkTargetState = false;
                Current = Destination;
                WaypointChunkStreamer.EnsureCoverage(Current.CabinPosition);
                Current.SetDoorOpen(true);
                if (Arrived is { } arrived)
                    Guard(Id, () => arrived(this, Current));
                break;

            case ElevatorChamber.ElevatorSequence.Ready:
                Destination = null;
                idleSince = Time.time;
                break;
        }
    }

    private void Tick()
    {
        if (Chamber == null)
        {
            Destroy();
            return;
        }

        AdvanceSnaps();
        if (IsMoving)
            return;

        if (Time.time < ridesAllowedAt)
            return;

        if (queued is { } request)
        {
            queued = null;
            if (request.Stop != Current && (request.Force || !IsLocked))
                Depart(request.Stop, request.Player);
            return;
        }

        bool cycles = Settings.AutoCycleDelay > 0f;
        float delay = cycles ? Settings.AutoCycleDelay : Settings.AutoReturnDelay;
        if (IsLocked || delay <= 0f || Time.time - idleSince < delay)
            return;

        // 断られても毎回は頼み直さず、同じ秒数だけ待つ。
        idleSince = Time.time;
        Call(cycles ? GetNextStop() : StartStop);
    }

    private void AdvanceSnaps()
    {
        for (int i = snaps.Count - 1; i >= 0; i--)
        {
            PendingSnap snap = snaps[i];
            if (!NetworkServer.connections.TryGetValue(snap.Connection.connectionId, out NetworkConnectionToClient live) ||
                !ReferenceEquals(live, snap.Connection))
            {
                snap.Cancel();
                snaps.RemoveAt(i);
                continue;
            }

            if (!identity.observers.TryGetValue(live.connectionId, out var observer) || !ReferenceEquals(observer, live))
            {
                snap.Cancel();
                snaps.RemoveAt(i);
                continue;
            }

            if (!ElevatorNetwork.IsReady(live))
                continue;

            if (!snap.Started)
            {
                snap.Started = true;
                snap.StartedAt = Time.time;
                snap.NextActionAt = Time.time;
            }

            if (snap.PongReceived)
            {
                snap.PongReceived = false;
                snap.PingToken = 0;
                snap.Acks++;
                snap.NextActionAt = Time.time;
            }

            if (snap.Acks >= RequiredPingAcks)
            {
                // 移動中に合わせ直すと乗客の視点まで飛ぶ。到着して止まってから今の階へ合わせる。
                if (IsMoving)
                    continue;

                // 認証待ちの間に移動した扉も、かごの経路を再計算する前に揃える。
                foreach (Stop stop in stops)
                {
                    ElevatorNetwork.PushPose(stop.Rail.Door.netIdentity, live);
                    if (stop.DoorObject != null)
                        ElevatorNetwork.PushPose(stop.DoorObject.netIdentity, live);
                }
                ElevatorNetwork.SnapCabin(Chamber, live);
                snaps.RemoveAt(i);
                continue;
            }

            if (Time.time - snap.StartedAt > SnapTimeout)
            {
                snap.Cancel();
                snaps.RemoveAt(i);
                continue;
            }

            if (Time.time < snap.NextActionAt)
                continue;

            if (snap.PingToken == 0)
            {
                snap.PingToken = ElevatorNetwork.SendPing(live, () =>
                {
                    snap.PongReceived = true;
                    snap.PingToken = 0;
                });
            }
            else
            {
                ElevatorNetwork.ResendPing(live, snap.PingToken);
            }

            snap.NextActionAt = Time.time + PingRetryInterval;
        }
    }

    /// <summary>今の進行方向で次に止まれる階。端なら折り返す。</summary>
    private Stop GetNextStop() => FindOpenStop(direction) ?? FindOpenStop(-direction);

    private Stop FindOpenStop(int step)
    {
        for (int number = Current.Number + step; GetStop(number) is { } stop; number += step)
        {
            if (!stop.IsLocked)
                return stop;
        }

        return null;
    }

    private void HandlePress(ReferenceHub hub, Stop outside)
    {
        Player player = Player.Get(hub);
        if (player == null || IsDestroyed)
            return;

        var exiledArgs = new InteractingElevatorEventArgs(player, Chamber, isCalledFromInside: outside == null);
        Exiled.Events.Handlers.Player.OnInteractingElevator(exiledArgs);
        if (!exiledArgs.IsAllowed)
            return;

        // 別の階からの呼び出しは、移動中でも予約として受け付ける。
        bool isCall = outside != null && outside != Current;
        ElevatorDoor door = outside?.Door?.Door ?? Current.Rail.Door;
        DoorAccessDenialReason? denial = GetDenial(player, door, isCall ? outside : null);
        ElevatorPanel panel = outside == null ? cabinPanel : door.GetComponentInChildren<ElevatorPanel>(true);

        var labArgs = new PlayerInteractingElevatorEventArgs(hub, Chamber, panel) { IsAllowed = denial == null && (isCall || !IsMoving) };
        LabPlayerEvents.OnInteractingElevator(labArgs);
        if (!labArgs.IsAllowed)
        {
            if (denial is { } reason)
                DoorAccessManager.Show(player, door, reason);
            return;
        }

        if (isCall ? Call(outside, player) : CallNext(player))
            LabPlayerEvents.OnInteractedElevator(new PlayerInteractedElevatorEventArgs(hub, Chamber, panel));
    }

    private DoorAccessDenialReason? GetDenial(Player player, ElevatorDoor door, Stop target)
    {
        // 核弾頭などゲーム側が掛けるロックは、本家と同じくパネルの付いた扉と今いる階のものを見る。
        DoorLockReason gameLocks = ((DoorLockReason)door.ActiveLocks | (DoorLockReason)Current.Rail.Door.ActiveLocks) & ~ElevatorDoorPool.RailLock;
        if (IsLocked || target is { IsLocked: true } || gameLocks != DoorLockReason.None)
            return DoorAccessDenialReason.Locked;

        DoorPermissionsPolicy policy = door.RequiredPermissions;
        return policy.CheckPermissions(player.ReferenceHub, door, out _) ? null : DoorAccessDenialReason.MissingPermissions;
    }

    private void OnStopMoved(Stop stop)
    {
        stop.PlaceRail(GetShaftScale(stop.Rail.Door));
        stop.PlaceDoor();
        if (stop != Current || IsMoving || Chamber == null)
            return;

        Transform cabin = Cabin;
        Vector3 oldPosition = cabin.position;
        Quaternion oldRotation = cabin.rotation;
        Vector3 newPosition = stop.CabinPosition;
        Quaternion newRotation = stop.Rotation;
        if (oldPosition == newPosition && oldRotation == newRotation)
            return;

        Vector3 deltaPosition = newPosition - oldPosition;
        Quaternion deltaRotation = newRotation * Quaternion.Inverse(oldRotation);
        cabin.SetPositionAndRotation(newPosition, newRotation);
        Chamber._cachedBoundsUpToDate = false;
        if (Chamber.Waypoint != null)
        {
            Chamber.Waypoint.OnMoved(deltaPosition, deltaRotation);
        }

        // 位置補正はかご基準の相対座標。受信側の基準を先に動かす。
        ElevatorNetwork.PushPose(identity);
        if (Chamber.Waypoint != null)
            CorrectRiderClients(deltaRotation);

        // SpawnMessage だけではクライアントの WorldspaceBounds が古いまま残る。
        foreach (NetworkConnectionToClient connection in identity.observers.Values)
            ScheduleSnap(connection);
    }

    /// <summary>
    /// 停止中の階を動かしたとき、乗っているクライアントには
    /// ウェイポイント移動分の位置と向きを直接届けて、旧姿勢との差分が逆回転にならないようにする。
    /// </summary>
    private void CorrectRiderClients(Quaternion deltaRotation)
    {
        float deltaYaw = deltaRotation.eulerAngles.y;
        foreach (var child in Chamber.Waypoint._children.ToArray())
        {
            if (child is not FirstPersonMovementModule module || module.Hub == null || module.Hub.isLocalPlayer || module.Hub.IsDummy)
                continue;

            if (!NetGuards.IsReadyClient(module.Hub) || !Contains(module.Position))
                continue;

            FpcMouseLook mouseLook = module.MouseLook;
            module.ServerOverridePosition(module.Position);
            if (mouseLook != null)
                module.ServerOverrideRotation(new Vector2(mouseLook.CurrentVertical, mouseLook.CurrentHorizontal + deltaYaw));
        }
    }

    /// <summary>エレベーターの 1 つの階です。</summary>
    public sealed class Stop
    {
        private Vector3 position;
        private Quaternion rotation;
        private ElevatorStyle style;
        private ElevatorSettings settings;

        /// <param name="position">出入口の中心の床。</param>
        /// <param name="rotation">かごから廊下へ出る向き。</param>
        /// <param name="name">呼び出しに使える名前。省略できます。</param>
        /// <param name="door">外扉の種類。</param>
        public Stop(Vector3 position, Quaternion rotation, string name = "", ElevatorDoorStyle door = ElevatorDoorStyle.Auto)
        {
            this.position = position;
            this.rotation = rotation;
            Name = name?.Trim() ?? string.Empty;
            DoorStyle = door;
        }

        /// <param name="yaw">かごから廊下へ出る向き（度）。</param>
        public Stop(Vector3 position, float yaw, string name = "", ElevatorDoorStyle door = ElevatorDoorStyle.Auto)
            : this(position, Quaternion.Euler(0f, yaw, 0f), name, door)
        {
        }

        public string Name { get; }

        /// <summary>1 から始まる階番号です。</summary>
        public int Number { get; private set; }

        public ElevatorDoorStyle DoorStyle { get; }

        public CustomElevator Elevator { get; private set; }

        /// <summary>true の階には呼べず、行き先にもなりません。</summary>
        public bool IsLocked { get; set; }

        public Vector3 Position => position;

        public Quaternion Rotation => rotation;

        /// <summary>かごがこの階に止まる位置です。</summary>
        public Vector3 CabinPosition => position + rotation * ElevatorCatalog.GetCabinOffset(style);

        /// <summary>外扉です。<see cref="ElevatorDoorStyle.None"/> なら null です。</summary>
        public ElevatorDoor DoorObject => Door?.Door;

        internal PooledElevatorDoor Rail { get; private set; }

        internal PooledElevatorDoor Door { get; private set; }

        /// <summary>部屋のローカル座標で階を作ります。部屋の向きが変わっても同じ場所になります。</summary>
        public static Stop InRoom(Room room, Vector3 localPosition, float localYaw, string name = "", ElevatorDoorStyle door = ElevatorDoorStyle.Auto)
        {
            if (room == null)
                throw new ArgumentNullException(nameof(room), "部屋がありません。このマップに生成されているか確認してください。");

            Transform transform = room.Transform;
            return new Stop(transform.TransformPoint(localPosition), transform.rotation * Quaternion.Euler(0f, localYaw, 0f), name, door);
        }

        /// <summary>階を動かします。かごが停まっていれば一緒に動きます。</summary>
        public void MoveTo(Vector3 newPosition, Quaternion newRotation)
        {
            position = newPosition;
            rotation = newRotation;
            if (Elevator is { IsDestroyed: false })
                Elevator.OnStopMoved(this);
        }

        public override string ToString() => Name.Length > 0 ? Name : $"{Number}階";

        internal void Bind(int number, ElevatorStyle elevatorStyle, ElevatorSettings elevatorSettings)
        {
            Number = number;
            style = elevatorStyle;
            settings = elevatorSettings;
        }

        internal void Attach(CustomElevator elevator)
        {
            Elevator = elevator;
            Rail.Owner = elevator;
            Rail.Stop = this;
            if (Door == null)
                return;

            Door.Owner = elevator;
            Door.Stop = this;
        }

        internal void SetRail(PooledElevatorDoor rail)
        {
            Rail = rail;
            rail.Door.RequiredPermissions = settings.PermissionsPolicy;
        }

        /// <summary>止まる位置を変えずに、レール用の扉の大きさだけを変えます。</summary>
        internal void PlaceRail(Vector3 scale)
            => Rail.SetPose(CabinPosition - rotation * Vector3.Scale(scale, Rail.Door._targetPosition), rotation, scale);

        internal void ShowDoor()
        {
            ElevatorDoorStyle resolved = ElevatorCatalog.Resolve(DoorStyle, style);
            if (resolved == ElevatorDoorStyle.None)
                return;

            Door = ElevatorDoorPool.RentDoor(resolved, position, rotation);
            Door.Door.RequiredPermissions = settings.PermissionsPolicy;
        }

        internal void PlaceDoor() => Door?.SetPose(position, rotation, Vector3.one);

        internal void SetDoorOpen(bool isOpen)
        {
            if (Door?.Door != null)
                Door.Door.NetworkTargetState = isOpen;
        }

        internal void Release()
        {
            ElevatorDoorPool.Return(Rail);
            ElevatorDoorPool.Return(Door);
            Rail = null;
            Door = null;
            Elevator = null;
        }
    }

    private sealed class PendingSnap(NetworkConnectionToClient connection)
    {
        public readonly NetworkConnectionToClient Connection = connection;
        public bool Started;
        public float StartedAt;
        public float NextActionAt;
        public int Acks;
        public double PingToken;
        public bool PongReceived;

        public void Cancel()
        {
            if (PingToken != 0)
                ElevatorNetwork.ForgetPing(PingToken);
            PingToken = 0;
            PongReceived = false;
        }
    }
}
