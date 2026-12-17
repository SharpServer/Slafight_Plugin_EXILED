using System;
using System.Collections.Generic;
using System.Linq;
using Exiled.API.Features;
using global::DisplayKit.Elements;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.API.Features.DisplayKit;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;

namespace Slafight_Plugin_EXILED.API.Core.Features;

/// <summary>勝利画面に出す 1 項目です。どちらもリッチテキストが使えます。</summary>
public readonly record struct VictoryFact(string Label, string Value);

/// <summary>
/// ラウンド終了時に全員へ出す勝利画面の内容です。バニラの「The round has finished!」の画面を置き換えます。
/// </summary>
/// <remarks>
/// 見た目は <see cref="Theme"/> が決めます。<see cref="Create"/> で標準の戦績を埋めたものを作り、必要な所だけ足し引きしてください。
/// </remarks>
public sealed class VictoryScreen
{
    private const string SlotId = "screen.victory";

    /// <summary>ラウンド再開が遅れても、画面を先に消さないための余裕です。</summary>
    internal const float HoldSeconds = 10f;

    /// <summary>タイトルの上に出す小さな見出しです。</summary>
    public string Header { get; set; } = "ラウンド終了!";

    /// <summary>勝者を告げる大きな文字です。英数字はバニラと同じ書体になります。</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>勝者の色です。</summary>
    public Color Color { get; set; } = Color.white;

    /// <summary>決着の状況を伝える文章です。</summary>
    public string Message { get; set; } = string.Empty;

    /// <summary>画面の見た目です。</summary>
    public VictoryTheme Theme { get; set; } = VictoryThemes.Default;

    /// <summary>戦況の数字です。</summary>
    public List<VictoryFact> Facts { get; } = [];

    /// <summary>MVP などの表彰です。</summary>
    public List<VictoryFact> Honors { get; } = [];

    /// <summary>生き残った勝者です。</summary>
    public List<VictoryFact> Survivors { get; } = [];

    /// <summary>見ている人ごとに変わる項目です。</summary>
    public Func<Player, IEnumerable<VictoryFact>> PersonalFacts { get; set; } =
        viewer => [new VictoryFact("あなたのキル", KillCounter.GetRoundKills(viewer).ToString())];

    /// <summary>鳴らす音の ServerContents 基準のパスです。バニラに合わせて既定は無音です。</summary>
    public string Sound { get; set; }

    /// <summary>音量です。</summary>
    public float Volume { get; set; } = 0.35f;

    /// <summary>
    /// 陣営の名前と色、このラウンドの戦績を埋めた勝利画面を作ります。
    /// </summary>
    public static VictoryScreen Create(CustomTeam winner)
    {
        VictoryScreen screen = new()
        {
            Title = winner.VictoryTitle,
            Color = winner.Color.FromHex(),
        };

        RoundSummary.SumInfo_ClassList start = RoundSummary.singleton.classlistStart;
        TimeSpan elapsed = Round.ElapsedTime;

        screen.AddFact("作戦時間", $"{(int)elapsed.TotalMinutes}分{elapsed.Seconds:00}秒");

        if (start.class_ds > 0)
            screen.AddFact("Dクラス脱出", $"{RoundSummary.EscapedClassD}/{start.class_ds}");

        if (start.scientists > 0)
            screen.AddFact("科学者脱出", $"{RoundSummary.EscapedScientists}/{start.scientists}");

        if (start.scps_except_zombies > 0)
            screen.AddFact("SCP終了", $"{Mathf.Max(0, start.scps_except_zombies - RoundSummary.SurvivingSCPs)}/{start.scps_except_zombies}");

        screen.AddFact("死亡者", $"{RoundSummary.Kills}人");
        screen.AddFact("Alpha Warhead", Warhead.IsDetonated ? "起爆" : "未使用");

        // 退出した人の記録は残っていないので、居る人の中から選ぶ。
        Player mvp = Player.List
            .Where(player => player.IsSafePlayer() && KillCounter.GetRoundKills(player) > 0)
            .OrderByDescending(KillCounter.GetRoundKills)
            .FirstOrDefault();

        if (mvp is not null)
            screen.AddHonor("MVP", $"{mvp.Nickname} ({KillCounter.GetRoundKills(mvp)}キル)");

        foreach (Player survivor in Player.List.Where(player => player.IsSafePlayer() && player.IsAlive && winner.IsRosterMember(player)))
            screen.Survivors.Add(new VictoryFact(survivor.Nickname, CustomRole.Of(survivor)?.Name ?? survivor.Role.Name));

        return screen;
    }

    /// <summary>戦況の数字を足します。</summary>
    public VictoryScreen AddFact(string label, string value)
    {
        Facts.Add(new VictoryFact(label, value));
        return this;
    }

    /// <summary>表彰を足します。</summary>
    public VictoryScreen AddHonor(string label, string value)
    {
        Honors.Add(new VictoryFact(label, value));
        return this;
    }

    /// <summary>全員に出します。</summary>
    /// <param name="seconds">ラウンド再開までの秒数です。カウントダウンと暗転に使います。</param>
    public void ShowAll(float seconds)
    {
        foreach (Player player in Player.List.Where(candidate => candidate.IsSafePlayer()))
            Show(player, seconds);
    }

    /// <summary>1 人に出します。</summary>
    /// <inheritdoc cref="ShowAll"/>
    public bool Show(Player viewer, float seconds)
    {
        RoleIntroScreen.Hide(viewer);

        bool shown = TimedScreen.Show(viewer, SlotId, (root, timeline) => Build(
            new VictoryStage(root, timeline, this, PersonalFacts(viewer), seconds, viewer.ReferenceHub.aspectRatioSync.AspectRatio)));

        if (!shown)
            return false;

        if (Sound is { Length: > 0 })
        {
            SpeakerApi.Play(
                Sound,
                $"Victory_{viewer.GetNetId()}",
                Vector3.zero,
                destroyOnEnd: true,
                maxDistance: 99999f,
                loadClip: false,
                volume: Volume,
                listeners: listener => listener == viewer);
        }

        return true;
    }

    /// <summary>出している勝利画面を消します。</summary>
    public static bool Hide(Player viewer) => TimedScreen.Hide(viewer, SlotId);

    internal static void Build(VictoryStage stage)
    {
        stage.Screen.Theme.Build(stage);

        // バニラの暗転はこの画面より奥に出るので、最後の 1 秒は自分で暗くする。
        DisplayElement curtain = stage.AddFullScreen(Color.black);
        stage.Timeline.Opacity(curtain, (stage.Seconds - 1f, 0f), (stage.Seconds, 1f), (stage.Seconds + HoldSeconds, 1f));
    }
}
