using System.Collections.Generic;
using System.Linq;
using Exiled.API.Features;
using Interactables.Interobjects.DoorUtils;
using MEC;
using ProjectMER.Features.Objects;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.API.Interface;
using UnityEngine;

namespace Slafight_Plugin_EXILED.CustomMaps.ObjectPrefabs;

/// <summary>
/// エレベーターの 1 つの階です。<see cref="Lift"/> が同じマーカー同士が 1 台のエレベーターになります。
/// 位置は出入口の中心の床、前方向はかごから廊下へ出る向きです。
/// </summary>
/// <remarks>
/// <see cref="Style"/> など 1 台全体の設定は、どれか 1 つの階に書けば足ります。複数に書いたときは階番号の小さい方を使います。
/// </remarks>
public sealed class ElevatorStop : ObjectPrefab, IObjectPrefabMarkerReceiver
{
    /// <summary>エレベーターの名前です。別の Schematic やマップに置いた階とも繋がります。</summary>
    public string Lift { get; set; } = "main";

    /// <summary>true にすると、同じ Schematic の中だけで繋がります。同じ Schematic を何個も置くとき用です。</summary>
    public bool Local { get; set; }

    /// <summary>ボタンやコマンドで使う階の名前です。空でも階番号で呼べます。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>この階の番号を決めます。0 なら、空いた番号に低い順で入ります。</summary>
    public int Order { get; set; }

    /// <summary>この階の外扉です。</summary>
    public ElevatorDoorStyle Door { get; set; }

    /// <summary>この階には止まらなくします。</summary>
    public bool Locked { get; set; }

    /// <summary>最初にかごがいる階にします。</summary>
    public bool Start { get; set; }

    /// <summary>かごの種類（1 台全体）。</summary>
    public ElevatorStyle Style { get; set; }

    /// <summary>動き方（1 台全体）。</summary>
    public ElevatorTravel Travel { get; set; }

    /// <summary>上下に抜ける最大の距離（1 台全体）。0 なら 20m。天井や床があれば、その手前までになります。</summary>
    public float ShaftHeight { get; set; }

    /// <summary>この秒数使われなければ <see cref="Start"/> の階へ戻ります（1 台全体）。</summary>
    public float AutoReturn { get; set; }

    /// <summary>止まるたびにこの秒数だけ待って、自動で動き続けます（1 台全体）。</summary>
    public float AutoCycle { get; set; }

    /// <summary>パネルの操作に必要な権限（1 台全体）。</summary>
    public DoorPermissionFlags Permissions { get; set; }

    /// <summary><see cref="Permissions"/> をすべて要求します。</summary>
    public bool RequireAll { get; set; }

    public override bool FollowMarkerTransform => false;

    protected override float SetupDelay => 0f;

    internal SchematicObjectPrefabObject Marker { get; private set; }

    /// <summary>このマーカーが属するエレベーターです。組み立て前や失敗時は null です。</summary>
    public CustomElevator Elevator => ElevatorAuthoring.Find(Lift, Local, Marker);

    public void BindMarker(SchematicObjectPrefabObject marker) => Marker = marker;

    public override void SyncManagedObjects()
    {
        base.SyncManagedObjects();
        ElevatorAuthoring.MarkDirty(this);
    }

    protected override void OnSetup() => ElevatorAuthoring.Add(this);

    protected override void OnDestroy() => ElevatorAuthoring.Remove(this, keepElevator: false);

    protected override void OnRoundRestarting() => ElevatorAuthoring.Remove(this, keepElevator: true);

    /// <summary>親の Schematic ごと動かされたときに追従します。</summary>
    internal void FollowMarker()
    {
        if (Marker == null)
            return;

        Transform source = Marker.transform;
        if (source.position != Position)
            Position = source.position;
        if (source.rotation != Rotation)
            Rotation = source.rotation;
    }
}

/// <summary>置かれた <see cref="ElevatorStop"/> を名前ごとに集めて、<see cref="CustomElevator"/> を組み立てます。</summary>
internal static class ElevatorAuthoring
{
    private const float PollInterval = 0.1f;

    /// <summary>階が出揃うのを待つ秒数。マップの読み込み中は階が 1 つずつ届く。</summary>
    private const float BuildDelay = 0.4f;

    private static readonly Dictionary<string, Group> Groups = new(System.StringComparer.OrdinalIgnoreCase);
    private static CoroutineHandle worker;

    public static void Add(ElevatorStop stop)
    {
        string key = GetKey(stop.Lift, stop.Local, stop.Marker);
        if (!Groups.TryGetValue(key, out Group group))
            Groups[key] = group = new Group();

        group.Stops.Add(stop);
        group.DirtySince = Time.time;
        if (!worker.IsRunning)
            worker = Timing.RunCoroutine(Work());
    }

    public static void Remove(ElevatorStop stop, bool keepElevator)
    {
        foreach (Group group in Groups.Values)
        {
            if (!group.Stops.Remove(stop))
                continue;

            if (keepElevator)
                group.Elevator = null;
            group.DirtySince = Time.time;
        }
    }

    public static void MarkDirty(ElevatorStop stop)
    {
        Group current = Groups.Values.FirstOrDefault(group => group.Stops.Contains(stop));
        if (current == null)
            return;

        // 名前が変わったら別のエレベーターへ移る。
        if (!Groups.TryGetValue(GetKey(stop.Lift, stop.Local, stop.Marker), out Group wanted) || wanted != current)
        {
            Remove(stop, keepElevator: false);
            Add(stop);
            return;
        }

        current.DirtySince = Time.time;
    }

    public static CustomElevator Find(string lift, bool local, SchematicObjectPrefabObject marker)
        => Groups.TryGetValue(GetKey(lift, local, marker), out Group group) && group.Elevator is { IsDestroyed: false } elevator
            ? elevator
            : local ? null : CustomElevator.Get(lift);

    /// <summary>ボタンなどから見たエレベーター。同じ Schematic 内の <c>Local</c> を先に探します。</summary>
    public static CustomElevator FindFrom(string lift, SchematicObjectPrefabObject marker)
        => Find(lift, local: true, marker) ?? Find(lift, local: false, marker);

    /// <summary>指定した Schematic の中に、そのエレベーターの階があるかどうか。</summary>
    public static bool HasStopIn(CustomElevator elevator, SchematicObject schematic)
        => Groups.Values.Any(group => group.Elevator == elevator && group.Stops.Any(stop => stop.Marker != null && stop.Marker.Schematic == schematic));

    private static string GetKey(string lift, bool local, SchematicObjectPrefabObject marker)
    {
        string name = string.IsNullOrWhiteSpace(lift) ? "main" : lift.Trim();
        return local && marker != null && marker.Schematic != null ? $"{name}@{marker.Schematic.GetEntityId()}" : name;
    }

    private static IEnumerator<float> Work()
    {
        while (Groups.Count > 0)
        {
            yield return Timing.WaitForSeconds(PollInterval);

            foreach (KeyValuePair<string, Group> entry in Groups.ToArray())
            {
                Group group = entry.Value;
                foreach (ElevatorStop stop in group.Stops.ToArray())
                    stop.FollowMarker();

                if (group.DirtySince is not { } since)
                    continue;

                try
                {
                    // ドラッグ中は位置だけをその場で追わせ、組み直しは手が止まってからにする。
                    if (group.TryMove())
                        group.DirtySince = null;
                    else if (Time.time - since >= BuildDelay)
                    {
                        group.DirtySince = null;
                        group.Rebuild(entry.Key);
                    }
                }
                catch (System.Exception exception)
                {
                    group.DirtySince = null;
                    Log.Error($"[ElevatorStop] エレベーター '{entry.Key}' を組み立てられませんでした: {exception.Message}");
                }

                if (group.Stops.Count == 0 && group.DirtySince == null)
                    Groups.Remove(entry.Key);
            }
        }

        worker = default;
    }

    private sealed class Group
    {
        private string signature;
        private List<ElevatorStop> built = [];

        public readonly List<ElevatorStop> Stops = [];
        public float? DirtySince;
        public CustomElevator Elevator;

        /// <summary>位置以外が変わっていなければ、今のエレベーターの階を動かすだけで済ませます。</summary>
        public bool TryMove()
        {
            if (Elevator is not { IsDestroyed: false } || Stops.Count != built.Count || GetSignature(built) != signature)
                return false;

            for (int i = 0; i < built.Count; i++)
            {
                CustomElevator.Stop stop = Elevator.Stops[i];
                if (stop.Position != built[i].Position || stop.Rotation != built[i].Rotation)
                    stop.MoveTo(built[i].Position, built[i].Rotation);
            }

            return true;
        }

        public void Rebuild(string key)
        {
            Elevator?.Destroy();
            Elevator = null;
            built = Sort();
            signature = GetSignature(built);
            if (built.Count == 0)
                return;

            Elevator = CustomElevator.Create(key, BuildSettings(), built.Select(stop =>
                new CustomElevator.Stop(stop.Position, stop.Rotation, stop.Name, stop.Door) { IsLocked = stop.Locked }));
        }

        private List<ElevatorStop> Sort()
        {
            List<ElevatorStop> sorted = [.. Stops.Where(stop => stop.Order <= 0).OrderBy(stop => stop.Position.y)];
            foreach (ElevatorStop stop in Stops.Where(stop => stop.Order > 0).OrderBy(stop => stop.Order))
                sorted.Insert(Mathf.Min(stop.Order - 1, sorted.Count), stop);
            return sorted;
        }

        private ElevatorSettings BuildSettings() => new()
        {
            Style = First(stop => stop.Style),
            Travel = First(stop => stop.Travel),
            ShaftHeight = First(stop => stop.ShaftHeight),
            AutoReturnDelay = First(stop => stop.AutoReturn),
            AutoCycleDelay = First(stop => stop.AutoCycle),
            RequiredPermissions = First(stop => stop.Permissions),
            RequireAllPermissions = First(stop => stop.RequireAll),
            StartStop = Mathf.Max(0, built.FindIndex(stop => stop.Start)) + 1,
        };

        private T First<T>(System.Func<ElevatorStop, T> select)
            => built.Select(select).FirstOrDefault(value => !EqualityComparer<T>.Default.Equals(value, default));

        private static string GetSignature(List<ElevatorStop> stops) => string.Join("|", stops.Select(stop =>
            $"{stop.Name},{stop.Order},{stop.Door},{stop.Locked},{stop.Start},{stop.Style},{stop.Travel},{stop.ShaftHeight}," +
            $"{stop.AutoReturn},{stop.AutoCycle},{stop.Permissions},{stop.RequireAll}"));
    }
}
