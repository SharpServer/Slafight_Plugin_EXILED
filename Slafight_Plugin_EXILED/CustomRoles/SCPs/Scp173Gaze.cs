using System;
using System.Collections.Generic;
using System.Linq;
using Exiled.API.Features;
using Mirror;
using PlayerRoles.PlayableScps.Scp173;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.CustomRoles.Neutrals.Scientists;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;

using Scp173Role = Exiled.API.Features.Roles.Scp173Role;

namespace Slafight_Plugin_EXILED.CustomRoles.SCPs;

/// <summary>
/// SCP-173 を見ている人の目の乾きと瞬きです。SCP-173 1 体につき 1 つ作ります。
/// </summary>
/// <remarks>
/// 見ている間だけ目が乾き、乾き切ると瞬きします。目を閉じた人はバニラの観測者から外れ、全員が閉じた一瞬だけ SCP-173 が動けます。<br/>
/// 全員が閉じる時刻はバニラの <see cref="Scp173BlinkTimer"/> に書きます。ブリンクの可否も本人のクールダウン表示も、バニラのまま動きます。
/// </remarks>
public sealed class Scp173Gaze
{
    /// <summary>抑え込みが成立する人数です。この人数からは瞬きが重ならないように譲り合います。</summary>
    public const int HoldCount = 3;

    /// <summary>抑え込みに足りない人数のとき、目の残りがこれ以下だと相方の瞬きにつられます。</summary>
    public const float CatchesBelow = 0.5f;

    /// <summary>目が乾き切るまでの秒数です。見ている人が 1 人 / 2 人 / 3 人以上のとき。</summary>
    private static readonly float[] EyeSeconds = [3f, 5f, 7f];

    /// <summary>バニラの最短ブリンク間隔です。目の状態に関わらず、これより短くはしません。</summary>
    private const float BlinkCooldown = 3f;

    /// <summary>目を閉じている秒数です。バニラのブリンク演出が暗転から明け切るまでの長さに合わせています。</summary>
    private const float ClosedSeconds = 0.25f;

    /// <summary>目を開けてからブリンクを防げるようになるまでの秒数です。閉じたのを見てからキーを離しても間に合う長さにしています。</summary>
    private const float ReopenGrace = 0.35f;

    /// <summary>譲り合うときの間隔です。前の人がブリンクを防げる状態に戻るのを待ちます。</summary>
    private const float TurnInterval = ClosedSeconds + ReopenGrace;

    /// <summary>視線を外してから、見ている人数に数えなくなるまでの秒数です。</summary>
    private const float WatchLinger = 1f;

    /// <summary>視線を外してから、瞬きの対象でなくなるまでの秒数です。</summary>
    private const float ForgetAfter = 3f;

    /// <summary>視線を外しているとき、乾き切った目が戻るまでの秒数です。</summary>
    private const float RestSeconds = 1.5f;

    private const float ObserverStamina = 1.5f;

    private const double Never = 1e9;

    private readonly Player owner;
    private readonly Dictionary<uint, Watcher> watchers = [];

    private double lastTick = NetworkTime.time;
    private double cooldownStart;
    private double nextTurn;
    private Scp173ObserversTracker tracker;
    private Scp173BlinkTimer timer;
    private bool locked;

    public Scp173Gaze(Player owner) => this.owner = owner;

    /// <summary>いま見ている人数です。瞬きで目を閉じている人も数えます。</summary>
    public int Count { get; private set; }

    /// <summary>3 人以上に抑え込まれているかどうか。</summary>
    public bool IsHeld => Count >= HoldCount;

    public void Tick()
    {
        if (owner.Role is not Scp173Role statue)
            return;

        Bind(statue);

        double now = NetworkTime.time;
        float elapsed = (float)(now - lastTick);
        lastTick = now;

        Refresh(now);

        float eyeSeconds = EyeSeconds[Mathf.Clamp(Count, 1, HoldCount) - 1];
        float haste = statue.BreakneckActive ? 2f : 1f;
        double rested = cooldownStart + BlinkCooldown / haste;

        foreach (Watcher watcher in watchers.Values)
        {
            watcher.Endurance = eyeSeconds * watcher.Stamina / haste;
            watcher.Moisture = Mathf.Clamp01(watcher.Moisture +
                (watcher.IsSeeing ? -elapsed / watcher.Endurance : elapsed / RestSeconds));
        }

        if (IsHeld)
            TakeTurn(statue, now);
        else if (now >= rested) // SCP-173 がまだ飛べないうちに閉じても隙にならないので、飛べる時刻まで待つ。
            CloseDry(statue, now);

        Publish(now, rested, eyeSeconds);

        int open = watchers.Values.Count(watcher => watcher.Blocks(now));
        foreach (Watcher watcher in watchers.Values)
            watcher.Gauge.Update(watcher.Moisture, open, Count, now - watcher.LastSeen < WatchLinger, elapsed);
    }

    /// <summary>本人の操作で瞬きさせます。SCP-173 を見ていない人には何も起きません。</summary>
    public void Blink(Player player)
    {
        double now = NetworkTime.time;
        if (owner.Role is Scp173Role statue &&
            watchers.TryGetValue(player.GetNetId(), out Watcher watcher) &&
            now >= watcher.ClosedUntil + ReopenGrace)
            Close(statue, watcher, now);
    }

    /// <summary>目を閉じている人を、バニラの観測者に戻さないための判定です。</summary>
    public bool HasClosedEyes(Player player) =>
        watchers.TryGetValue(player.GetNetId(), out Watcher watcher) && NetworkTime.time < watcher.ClosedUntil;

    /// <summary>ブリンクした直後に呼びます。バニラの演出どおり、見ていた全員が瞬きしたものとして扱います。</summary>
    public void OnTeleported()
    {
        cooldownStart = NetworkTime.time;
        foreach (Watcher watcher in watchers.Values)
        {
            watcher.Moisture = 1f;

            // バニラが移動を見せずに飛ばすのは観測者にだけなので、目を閉じている人へは自分で送る。
            if (cooldownStart < watcher.ClosedUntil && owner.Role is Scp173Role statue)
                Darken(statue.TeleportAbility, watcher.Player);
        }
    }

    /// <summary>目の前で人が殺されたときの動揺です。</summary>
    public void OnKilled()
    {
        foreach (Watcher watcher in watchers.Values)
            watcher.Moisture *= 0.5f;
    }

    public void Dispose()
    {
        foreach (Watcher watcher in watchers.Values)
            watcher.Gauge.Dispose();

        watchers.Clear();
        Count = 0;

        if (tracker != null)
            tracker.OnObserversChanged -= OnObserversChanged;
    }

    /// <summary>演出の一時差し替えから戻ると、同じ役職でも実体が別になっていることがあります。</summary>
    private void Bind(Scp173Role statue)
    {
        if (ReferenceEquals(tracker, statue.ObserversTracker))
            return;

        if (tracker != null)
            tracker.OnObserversChanged -= OnObserversChanged;

        tracker = statue.ObserversTracker;
        timer = statue.BlinkTimer;
        locked = false;
        tracker.OnObserversChanged += OnObserversChanged;
    }

    /// <summary>人数が変わるたびにバニラが猶予を書き直すので、その直後に抑え込みへ書き戻します。</summary>
    private void OnObserversChanged(int previous, int current)
    {
        if (locked && current > 0)
            Lock();
    }

    private void Refresh(double now)
    {
        // バニラと同じく、見つかった瞬間にもブリンクの待ち時間が入る。
        if (watchers.Count == 0)
            cooldownStart = now;

        foreach (ReferenceHub hub in tracker.Observers)
        {
            if (!watchers.ContainsKey(hub.netId) && Player.Get(hub) is { } player)
                watchers[hub.netId] = new Watcher(player, owner.GetNetId());
        }

        foreach (KeyValuePair<uint, Watcher> entry in watchers.ToArray())
        {
            Watcher watcher = entry.Value;
            bool valid = watcher.Player.IsSafePlayer() && watcher.Player.IsAlive;

            watcher.IsSeeing = valid && tracker.Observers.Contains(watcher.Player.ReferenceHub);
            if (watcher.IsSeeing || now < watcher.ClosedUntil)
                watcher.LastSeen = now;

            if (valid && now - watcher.LastSeen < ForgetAfter)
                continue;

            watcher.Gauge.Dispose();
            watchers.Remove(entry.Key);
        }

        Count = watchers.Values.Count(watcher => now - watcher.LastSeen < WatchLinger);
    }

    /// <summary>
    /// 乾き切る時刻が重なる人を、1 人ずつ早めに瞬きさせてずらします。一度ずれれば、その後は乾き切ってから瞬きします。
    /// </summary>
    private void TakeTurn(Scp173Role statue, double now)
    {
        List<Watcher> open = OpenEyes(now);

        // 後ろに i 人並んでいるなら、その人数分の間隔を残して始めないと最後の人が間に合わない。
        if (now < nextTurn || open.Count < 2 || !open.Where((watcher, i) => watcher.SecondsLeft <= i * TurnInterval).Any())
            return;

        nextTurn = now + TurnInterval;
        Close(statue, open[0], now);
    }

    /// <summary>乾き切った人に目を閉じさせます。目の乾いてきた相方もつられて閉じます。</summary>
    private void CloseDry(Scp173Role statue, double now)
    {
        if (!watchers.Values.Any(watcher => watcher.IsSeeing && watcher.Moisture <= 0f))
            return;

        foreach (Watcher watcher in watchers.Values)
        {
            if (watcher.IsSeeing && watcher.Moisture <= CatchesBelow)
                Close(statue, watcher, now);
        }
    }

    /// <summary>ブリンクを防いでいる人を、先に乾き切る順に並べます。</summary>
    private List<Watcher> OpenEyes(double now) =>
        [.. watchers.Values.Where(watcher => watcher.Blocks(now)).OrderBy(watcher => watcher.SecondsLeft)];

    /// <summary>見ている全員が目を閉じるまでの秒数です。誰かがブリンクを防いでいるときだけ呼べます。</summary>
    private float SecondsUntilAllClosed(double now)
    {
        List<Watcher> open = OpenEyes(now);
        Watcher first = open[0];
        Watcher last = open[open.Count - 1];

        // 先の人につられずに済むなら、後の人が乾き切る頃には先の人がつられる側になっている。
        bool caught = last.Moisture - first.SecondsLeft / last.Endurance <= CatchesBelow;
        return caught ? first.SecondsLeft : last.SecondsLeft;
    }

    private static void Close(Scp173Role statue, Watcher watcher, double now)
    {
        watcher.ClosedUntil = now + ClosedSeconds;
        watcher.Moisture = 1f;
        watcher.IsSeeing = false;
        statue.ObserversTracker.CheckRemovedPlayer(watcher.Player.ReferenceHub);

        Darken(statue.TeleportAbility, watcher.Player);
    }

    /// <summary>「いまの位置へブリンクした」と 1 人にだけ伝えます。動いていなければ、バニラの瞬きの暗転だけが出ます。</summary>
    private static void Darken(Scp173TeleportAbility ability, Player player)
    {
        if (!NetGuards.IsReadyClient(player))
            return;

        Scp173TeleportAbility.CmdTeleportData previous = ability._cmdData;
        ability._cmdData = Scp173TeleportAbility.CmdTeleportData.WantsToTeleport;
        ability.ServerSendRpc(player.ReferenceHub);
        ability._cmdData = previous;
    }

    /// <summary>次にブリンクできる時刻をバニラのタイマーへ書きます。</summary>
    private void Publish(double now, double rested, float eyeSeconds)
    {
        // 誰も見ていない間はバニラに任せる。抑え込みの途中で全員が消えたときだけ解く。
        if (watchers.Count == 0 && !locked)
            return;

        if (!watchers.Values.Any(watcher => watcher.Blocks(now)))
        {
            // もう使えるなら触らない。書き直すと現在時刻を毎回送ることになる。
            double ready = Math.Max(rested, now);
            if (timer._initialStopTime + timer.TotalCooldown > ready)
                Write(ready - timer.TotalCooldown);

            return;
        }

        if (IsHeld)
        {
            if (!locked)
                Lock();

            return;
        }

        bool resized = !Mathf.Approximately(timer._totalCooldown, eyeSeconds);
        timer._totalCooldown = eyeSeconds;

        double start = Math.Max(rested, now + SecondsUntilAllClosed(now)) - timer.TotalCooldown;
        if (resized || Math.Abs(timer._initialStopTime - start) > 0.1)
            Write(start);
    }

    private void Write(double start)
    {
        if (locked)
        {
            locked = false;
            timer._endSustainTime = tracker.IsObserved ? -1.0 : NetworkTime.time + Scp173BlinkTimer.SustainTime;
        }

        timer._initialStopTime = start;
        timer.ServerSendRpc(toAll: true);
    }

    /// <summary>ブリンクを封じます。猶予も切れたことにするので、本人の画面からは残り秒数ごと消えます。</summary>
    private void Lock()
    {
        locked = true;
        timer._initialStopTime = Never;
        timer._endSustainTime = 0.0;
        timer.ServerSendRpc(toAll: true);
    }

    private sealed class Watcher(Player player, uint statueId)
    {
        public Player Player { get; } = player;
        public Scp173EyeGauge Gauge { get; } = new(player, statueId);

        /// <summary>SCP-173 の観察員だけは目が鍛えられています。</summary>
        public float Stamina { get; } = CustomRole.Is<ObjectObserver>(player) ? ObserverStamina : 1f;

        /// <summary>満タンから乾き切るまでの秒数です。見ている人数などで変わります。</summary>
        public float Endurance { get; set; } = 1f;

        public float Moisture { get; set; } = 1f;
        public float SecondsLeft => Moisture * Endurance;
        public bool IsSeeing { get; set; }
        public double LastSeen { get; set; }
        public double ClosedUntil { get; set; } = double.NegativeInfinity;

        /// <summary>この人の目がブリンクを防いでいるかどうか。</summary>
        public bool Blocks(double now) => IsSeeing && now >= ClosedUntil + ReopenGrace;
    }
}
