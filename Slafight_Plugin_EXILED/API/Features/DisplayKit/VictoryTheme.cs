using System.Collections.Generic;
using System.Linq;
using global::DisplayKit.Elements;
using global::DisplayKit.Enums;
using global::DisplayKit.Interfaces;
using Slafight_Plugin_EXILED.API.Core.Features;
using UnityEngine;
using UnityEngine.UIElements;

namespace Slafight_Plugin_EXILED.API.Features.DisplayKit;

/// <summary>
/// 勝利画面の見た目です。自作するときは継承して <see cref="Build"/> に要素を並べ、
/// <see cref="VictoryScreen.Theme"/> へ入れてください。
/// </summary>
public abstract class VictoryTheme
{
    /// <summary>コマンドで選ぶときの名前です。</summary>
    public abstract string Id { get; }

    /// <summary>どんな見た目かの説明です。</summary>
    public abstract string Description { get; }

    /// <summary>画面を組み立て、動きを <see cref="VictoryStage.Timeline"/> に並べます。座標の基準は 1920x1080 です。</summary>
    public abstract void Build(VictoryStage stage);
}

/// <summary>
/// 勝利画面を 1 人分組み立てるときの舞台です。
/// </summary>
/// <param name="aspectRatio">見る人の画面の横縦比です。</param>
public sealed class VictoryStage(
    DisplayCanvas root,
    ScreenTimeline timeline,
    VictoryScreen screen,
    IEnumerable<VictoryFact> personalFacts,
    float seconds,
    float aspectRatio = VictoryStage.DesignAspectRatio)
{
    private const float DesignAspectRatio = 1920f / 1080f;

    private DisplayElement content;

    /// <summary>画面全体です。塗りつぶしや、画面の端に付けるものに使います。</summary>
    public DisplayCanvas Root { get; } = root;

    /// <summary>画面の中央に置いた 1920x1080 の枠です。横長の画面では、縦に収まるように縮みます。</summary>
    public DisplayElement Content => content ??= CreateContent();

    /// <summary>動きの時間割です。0 秒が画面の出た瞬間です。</summary>
    public ScreenTimeline Timeline { get; } = timeline;

    /// <summary>出す内容です。</summary>
    public VictoryScreen Screen { get; } = screen;

    /// <summary>暗い背景の上で使う、勝者の色です。紺や黒の陣営でも読めるように明るさを保ちます。</summary>
    public Color Accent { get; } = screen.Color.ReadableOnDark();

    /// <summary>この画面を見る人だけの項目です。</summary>
    public IReadOnlyList<VictoryFact> PersonalFacts { get; } = [.. personalFacts ?? []];

    /// <summary>ラウンド再開までの秒数です。</summary>
    public float Seconds { get; } = seconds;

    /// <summary>画面全体を塗る要素を足します。</summary>
    public DisplayElement AddFullScreen(Color color) => Root.AddAnchoredBox(UiAnchor.MiddleCenter).Background(color);

    /// <summary><see cref="Content"/> の上端からの位置を決めて、横いっぱいの中央揃えの段を足します。</summary>
    public DisplayElement AddBand(float top)
    {
        DisplayElement band = Content.AddColumn(Align.Center);
        band.Position.Position = Position.Absolute;
        band.Position.Left = Length.Pixels(0f);
        band.Position.Right = Length.Pixels(0f);
        band.Position.Top = Length.Pixels(top);
        return band;
    }

    /// <summary>ラウンド再開までの残り秒数を、数字を減らしながら出します。</summary>
    public DisplayText AddCountdown(IDisplayElement parent, float fontSize, Color color, FontType font = FontType.RobotoRegular)
    {
        DisplayText label = parent.AddLabel(string.Empty, fontSize, color, font, align: TextAnchor.UpperCenter, wrap: false);
        Timeline.Animate(
            left => label.SetTextIfChanged($"次のラウンドまで {Mathf.CeilToInt(left)} 秒"),
            0.05f,
            (0f, Seconds),
            (Seconds, 0f));
        return label;
    }

    private DisplayElement CreateContent()
    {
        DisplayElement frame = Root.AddAnchoredBox(UiAnchor.MiddleCenter).AddElement().SizePx(1920f, 1080f);
        frame.Flex.Shrink = 0f;

        // 画面の幅はいつも 1920 になるので、16:9 より横長だと高さが 1080 に足りない。
        if (aspectRatio > DesignAspectRatio)
        {
            float fit = DesignAspectRatio / aspectRatio;
            frame.Transform.Scale = new Scale(new Vector2(fit, fit));
        }

        return frame;
    }
}

/// <summary>
/// 用意済みの勝利画面の見た目です。
/// </summary>
public static class VictoryThemes
{
    /// <summary>バニラそのままの配置。</summary>
    public static VictoryTheme Classic { get; } = new ClassicVictoryTheme();

    /// <summary>画面を横切る帯。</summary>
    public static VictoryTheme Banner { get; } = new BannerVictoryTheme();

    /// <summary>財団の事後報告書。</summary>
    public static VictoryTheme Report { get; } = new ReportVictoryTheme();

    /// <summary>戦況・表彰・生存者を並べた戦績表。</summary>
    public static VictoryTheme Scoreboard { get; } = new ScoreboardVictoryTheme();

    /// <summary>画面ごと陣営色に塗りつぶす占領。</summary>
    public static VictoryTheme Takeover { get; } = new TakeoverVictoryTheme();

    /// <summary>用意済みの見た目の一覧です。</summary>
    public static IReadOnlyList<VictoryTheme> All { get; } = [Classic, Banner, Report, Scoreboard, Takeover];

    /// <summary>陣営が指定しないときの見た目です。</summary>
    public static VictoryTheme Default => Classic;

    /// <summary>名前から引きます。無ければ null です。</summary>
    public static VictoryTheme Find(string id) =>
        All.FirstOrDefault(theme => string.Equals(theme.Id, id, System.StringComparison.OrdinalIgnoreCase));
}

/// <summary>バニラの勝利画面と同じ配置で、文字だけを並べます。</summary>
internal sealed class ClassicVictoryTheme : VictoryTheme
{
    private const string NumberColor = "#FF0000";

    public override string Id => "classic";

    public override string Description => "バニラの勝利画面と同じ配置";

    public override void Build(VictoryStage stage)
    {
        VictoryScreen screen = stage.Screen;

        DisplayElement backdrop = stage.AddFullScreen(new Color(0f, 0f, 0f, 0.5f));
        DisplayElement header = stage.AddBand(236f);
        header.AddLabel(screen.Header, 37.5f, Color.white, FontType.RobotoRegular, align: TextAnchor.MiddleCenter, wrap: false).WithShadow();

        DisplayElement title = stage.AddBand(296f).HeightPx(203f);
        title.Align.JustifyContent = Justify.Center;
        title.AddVanillaTitle(screen.Title, stage.Accent, outline: 3f);

        DisplayElement body = stage.AddBand(532f);
        AddLine(body, screen.Message);
        foreach (VictoryFact fact in screen.Facts.Concat(screen.Honors).Concat(stage.PersonalFacts))
            AddLine(body, $"{fact.Label}  <color={NumberColor}>{fact.Value}</color>");

        stage.AddCountdown(body, 24f, Color.white).WithMargin(top: 26f).WithShadow();

        foreach (DisplayElement element in new[] { backdrop, header, title, body })
            stage.Timeline.Opacity(element, (0f, 0f), (1f, 1f));
    }

    private static void AddLine(DisplayElement body, string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;

        body.AddLabel(text, 24f, Color.white, FontType.RobotoMedium, align: TextAnchor.UpperCenter)
            .WithWidth(1607f)
            .WithMargin(bottom: 12f)
            .WithShadow();
    }
}

/// <summary>左右へ走る帯に勝者を出し、その下に数字を 1 列に並べます。</summary>
internal sealed class BannerVictoryTheme : VictoryTheme
{
    public override string Id => "banner";

    public override string Description => "画面を横切る帯と、横 1 列の数字";

    public override void Build(VictoryStage stage)
    {
        VictoryScreen screen = stage.Screen;
        ScreenTimeline timeline = stage.Timeline;

        timeline.Opacity(stage.AddFullScreen(new Color(0f, 0f, 0f, 0.45f)), (0f, 0f), (0.5f, 1f));

        // 帯は画面の端まで届かせるので、枠ではなく画面に付ける。
        DisplayElement track = stage.Root.AddAnchoredBox(UiAnchor.MiddleCenter);
        track.Spacing.PaddingBottom = Length.Pixels(120f);
        DisplayElement band = track.AddColumn(Align.Center, Justify.Center)
            .Background(new Color(0.02f, 0.025f, 0.03f, 0.86f))
            .HeightPx(324f);
        band.Display.Overflow = Overflow.Hidden;
        band.HorizontalRuleBorders(4f, stage.Accent, 4f, stage.Accent);
        timeline.Grow(band, horizontal: true, 0.1f, 0.5f);

        DisplayText header = band.AddLabel(screen.Header, 26f, UiColors.InkSecondary, FontType.RobotoMedium, align: TextAnchor.MiddleCenter, wrap: false)
            .WithLetterSpacing(8f)
            .WithMargin(bottom: 14f);
        timeline.Enter(header, 0.45f);

        DisplayElement title = band.AddVanillaTitle(screen.Title, stage.Accent, maxFontSize: 140f, maxHeight: 150f);
        timeline.Enter(title, 0.4f, offsetX: -90f, duration: 0.5f);

        if (!string.IsNullOrWhiteSpace(screen.Message))
        {
            DisplayText message = band.AddLabel(screen.Message, 25f, UiColors.InkPrimary, FontType.RobotoRegular, align: TextAnchor.MiddleCenter)
                .WithWidth(1500f)
                .WithMargin(top: 16f);
            timeline.Enter(message, 0.7f);
        }

        DisplayElement facts = stage.AddBand(676f).AddRow(Align.Stretch, Justify.Center);
        float delay = 0.8f;
        bool first = true;
        foreach (VictoryFact fact in screen.Facts.Concat(stage.PersonalFacts))
        {
            DisplayElement cell = facts.AddColumn(Align.Center).Padding(4f, 34f);
            if (!first)
                cell.LeftAccentBorder(1f, UiColors.SteelHairline);

            cell.AddLabel(fact.Value, 38f, UiColors.InkPrimary, FontType.RobotoBold, FontStyle.Bold, TextAnchor.MiddleCenter, wrap: false)
                .WithHeight(56f)
                .WithShadow();
            cell.AddLabel(fact.Label, 19f, UiColors.InkSecondary, FontType.RobotoMedium, align: TextAnchor.MiddleCenter, wrap: false)
                .WithHeight(28f)
                .WithShadow();
            timeline.Enter(cell, delay, offsetY: 26f);
            delay += 0.07f;
            first = false;
        }

        DisplayElement footer = stage.AddBand(796f);
        foreach (VictoryFact honor in screen.Honors)
        {
            footer.AddLabel($"<color={ToHex(stage.Accent)}>{honor.Label}</color>   {honor.Value}", 28f, UiColors.InkPrimary, FontType.RobotoBold, align: TextAnchor.UpperCenter, wrap: false)
                .WithMargin(bottom: 8f)
                .WithShadow();
        }

        stage.AddCountdown(footer, 20f, UiColors.InkSecondary).WithMargin(top: 18f).WithShadow();
        timeline.Enter(footer, delay + 0.1f);
    }

    private static string ToHex(Color color) => "#" + ColorUtility.ToHtmlStringRGB(color);
}

/// <summary>左に報告書、右に判を押した財団の事後報告です。</summary>
internal sealed class ReportVictoryTheme : VictoryTheme
{
    private const float PanelWidth = 860f;
    private const int MaxSurvivors = 3;

    public override string Id => "report";

    public override string Description => "財団の事後報告書。1 行ずつ打ち出して判を押す";

    public override void Build(VictoryStage stage)
    {
        VictoryScreen screen = stage.Screen;
        ScreenTimeline timeline = stage.Timeline;

        timeline.Opacity(stage.AddFullScreen(new Color(0f, 0f, 0f, 0.5f)), (0f, 0f), (0.4f, 1f));

        DisplayElement panel = stage.Root.AddColumn()
            .Background(new Color(0.035f, 0.045f, 0.055f, 0.94f))
            .LeftAccentBorder(6f, stage.Accent)
            .Padding(54f, 60f);
        panel.Position.Position = Position.Absolute;
        panel.Position.Left = Length.Pixels(0f);
        panel.Position.Top = Length.Pixels(0f);
        panel.Position.Bottom = Length.Pixels(0f);
        panel.WidthPx(PanelWidth);
        timeline.Enter(panel, 0f, offsetX: -PanelWidth * 0.25f, duration: 0.45f);

        panel.AddLabel("SITE-02 // AFTER ACTION REPORT", 20f, UiColors.InkSecondary, FontType.RobotoMonoMedium, wrap: false).WithLetterSpacing(3f);
        panel.AddLabel(screen.Header, 20f, UiColors.InkMuted, FontType.RobotoMonoMedium, wrap: false).WithMargin(top: 4f);
        panel.AddDivider(UiColors.SteelHairline, height: 1f, verticalMargin: 22f);

        DisplayElement title = panel.AddRow().HeightPx(130f);
        title.AddVanillaTitle(screen.Title, stage.Accent, maxFontSize: 104f, maxWidth: PanelWidth - 126f, maxHeight: 130f);
        timeline.Enter(title, 0.4f, offsetX: -30f);

        if (!string.IsNullOrWhiteSpace(screen.Message))
        {
            DisplayText message = panel.AddLabel(screen.Message, 21f, UiColors.InkPrimary, FontType.RobotoRegular).WithMargin(top: 14f, bottom: 10f);
            timeline.Enter(message, 0.6f);
        }

        IEnumerable<VictoryFact> lines = screen.Facts.Concat(screen.Honors).Concat(stage.PersonalFacts);
        if (screen.Survivors.Count > 0)
        {
            string names = string.Join(" / ", screen.Survivors.Take(MaxSurvivors).Select(survivor => survivor.Label));
            lines = lines.Append(new VictoryFact(
                "生存者",
                screen.Survivors.Count > MaxSurvivors ? $"{names} ほか{screen.Survivors.Count - MaxSurvivors}人" : names));
        }

        float delay = 0.75f;
        foreach (VictoryFact fact in lines)
        {
            DisplayElement line = panel.AddRow(Align.Center, Justify.SpaceBetween)
                .Padding(11f, 2f)
                .HorizontalRuleBorders(0f, Color.clear, 1f, UiColors.SteelSubtle);
            line.AddLabel(fact.Label, 22f, UiColors.InkSecondary, FontType.RobotoMonoRegular, wrap: false);
            line.AddLabel(fact.Value, 22f, UiColors.InkPrimary, FontType.RobotoMonoBold, align: TextAnchor.UpperRight)
                .Size.MaxWidth = Length.Pixels(PanelWidth * 0.62f);
            timeline.Opacity(line, (delay, 0f), (delay + 0.04f, 1f));
            delay += 0.13f;
        }

        DisplayElement spacer = panel.AddElement();
        spacer.Flex.Grow = 1f;
        stage.AddCountdown(panel, 19f, UiColors.InkMuted, FontType.RobotoMonoRegular);

        // 判は画面の右側の中央に、少し傾けて押す。
        DisplayElement desk = stage.Root.AddColumn(Align.Center, Justify.Center);
        desk.Position.Position = Position.Absolute;
        desk.Position.Left = Length.Pixels(PanelWidth);
        desk.Position.Right = Length.Pixels(0f);
        desk.Position.Top = Length.Pixels(0f);
        desk.Position.Bottom = Length.Pixels(0f);

        DisplayElement stamp = desk.AddColumn(Align.Center, Justify.Center)
            .Border(9f, stage.Accent, radius: 10f)
            .Padding(30f, 46f);
        stamp.Transform.Rotate = new UnityEngine.UIElements.Rotate(Angle.Degrees(-8f));
        stamp.AddVanillaTitle("CASE CLOSED", stage.Accent, maxFontSize: 92f, outline: 0f);
        timeline.Slam(stamp, delay + 0.25f);
    }
}

/// <summary>戦況・表彰・生存者を 3 列に並べます。</summary>
internal sealed class ScoreboardVictoryTheme : VictoryTheme
{
    private const int MaxSurvivors = 9;
    private const float CardWidth = 500f;

    public override string Id => "scoreboard";

    public override string Description => "戦況・表彰・生存者の 3 列に並べた戦績表";

    public override void Build(VictoryStage stage)
    {
        VictoryScreen screen = stage.Screen;
        ScreenTimeline timeline = stage.Timeline;

        timeline.Opacity(stage.AddFullScreen(new Color(0.01f, 0.015f, 0.02f, 0.8f)), (0f, 0f), (0.5f, 1f));

        DisplayElement heading = stage.AddBand(96f);
        heading.AddLabel(screen.Header, 24f, UiColors.InkSecondary, FontType.RobotoMedium, align: TextAnchor.MiddleCenter, wrap: false).WithLetterSpacing(6f);
        DisplayElement title = heading.AddColumn(Align.Center, Justify.Center).HeightPx(150f);
        title.AddVanillaTitle(screen.Title, stage.Accent, maxFontSize: 124f, maxHeight: 150f);
        if (!string.IsNullOrWhiteSpace(screen.Message))
            heading.AddLabel(screen.Message, 24f, UiColors.InkPrimary, FontType.RobotoRegular, align: TextAnchor.MiddleCenter).WithWidth(1500f);
        timeline.Enter(heading, 0.2f, offsetY: -30f);

        DisplayElement columns = stage.AddBand(384f).AddRow(Align.Stretch, Justify.Center);
        List<VictoryFact> survivors = [.. screen.Survivors.Take(MaxSurvivors)];
        if (screen.Survivors.Count > MaxSurvivors)
            survivors.Add(new VictoryFact($"ほか {screen.Survivors.Count - MaxSurvivors} 人", string.Empty));

        AddCard(stage, columns, "戦況", screen.Facts, 0.45f);
        AddCard(stage, columns, "表彰", [.. screen.Honors, .. stage.PersonalFacts], 0.6f);
        AddCard(stage, columns, "生存者", survivors, 0.75f);

        DisplayElement footer = stage.AddBand(976f);
        stage.AddCountdown(footer, 20f, UiColors.InkSecondary);
        timeline.Enter(footer, 1.1f);
    }

    private static void AddCard(VictoryStage stage, DisplayElement columns, string heading, IReadOnlyList<VictoryFact> facts, float start)
    {
        if (facts.Count == 0)
            return;

        DisplayElement card = columns.AddColumn()
            .Background(new Color(0.05f, 0.062f, 0.075f, 0.92f))
            .HorizontalRuleBorders(3f, stage.Accent, 0f, Color.clear)
            .Padding(24f, 28f)
            .Margin(0f, 14f, 0f, 14f);
        card.WidthPx(CardWidth).Size.MinHeight = Length.Pixels(470f);
        stage.Timeline.Enter(card, start, offsetY: 44f);

        card.AddLabel(heading, 26f, UiColors.InkPrimary, FontType.RobotoBold, FontStyle.Bold, wrap: false).WithMargin(bottom: 12f);

        foreach (VictoryFact fact in facts)
        {
            DisplayElement line = card.AddRow(Align.Center, Justify.SpaceBetween)
                .Padding(8f, 0f)
                .HorizontalRuleBorders(1f, UiColors.SteelSubtle, 0f, Color.clear);
            line.AddLabel(fact.Label, 21f, UiColors.InkSecondary, FontType.RobotoRegular, wrap: false);
            line.AddLabel(fact.Value, 21f, UiColors.InkPrimary, FontType.RobotoBold, align: TextAnchor.UpperRight, wrap: false);
        }
    }
}

/// <summary>陣営色で画面を塗りつぶし、背景に勝者の名を流し続けます。</summary>
internal sealed class TakeoverVictoryTheme : VictoryTheme
{
    private const float DriftSpeed = 26f;

    public override string Id => "takeover";

    public override string Description => "陣営色で画面を塗りつぶす占領。敵対・異常勢力向け";

    public override void Build(VictoryStage stage)
    {
        VictoryScreen screen = stage.Screen;
        ScreenTimeline timeline = stage.Timeline;
        Color ink = screen.Color.Luminance() > 0.2f ? Color.black : Color.white;

        DisplayElement flood = stage.Root.AddElement().Background(screen.Color.WithAlpha(0.94f));
        flood.Position.Position = Position.Absolute;
        flood.Position.Left = Length.Pixels(0f);
        flood.Position.Top = Length.Pixels(0f);
        flood.Position.Bottom = Length.Pixels(0f);
        flood.Display.Overflow = Overflow.Hidden;
        timeline.Grow(flood, horizontal: true, 0f, 0.45f);

        string pattern = string.Join("   ", Enumerable.Repeat(screen.Title, 4));
        AddDrift(stage, flood, pattern, ink, -70f, 0f, -1f);
        AddDrift(stage, flood, pattern, ink, 330f, -900f, 1f);
        AddDrift(stage, flood, pattern, ink, 730f, -300f, -1f);

        DisplayElement header = stage.AddBand(292f);
        header.AddLabel(screen.Header, 30f, ink, FontType.RobotoBold, FontStyle.Bold, TextAnchor.MiddleCenter, wrap: false).WithLetterSpacing(10f);
        timeline.Enter(header, 0.5f);

        DisplayElement title = stage.AddBand(340f).HeightPx(240f);
        title.Align.JustifyContent = Justify.Center;
        title.AddVanillaTitle(screen.Title, ink, maxFontSize: 210f, maxHeight: 240f, outline: 0f);
        timeline.Slam(title, 0.35f, fromScale: 2.2f, duration: 0.22f);

        if (!string.IsNullOrWhiteSpace(screen.Message))
        {
            DisplayElement message = stage.AddBand(606f);
            message.AddLabel(screen.Message, 30f, ink, FontType.RobotoBold, align: TextAnchor.UpperCenter).WithWidth(1400f);
            timeline.Enter(message, 0.75f);
        }

        DisplayElement strip = stage.Root.AddRow(Align.Center, Justify.Center).Background(new Color(0f, 0f, 0f, 0.93f));
        strip.Position.Position = Position.Absolute;
        strip.Position.Left = Length.Pixels(0f);
        strip.Position.Right = Length.Pixels(0f);
        strip.Position.Bottom = Length.Pixels(96f);
        strip.HeightPx(124f);
        timeline.Enter(strip, 0.9f, offsetY: 60f);

        foreach (VictoryFact fact in screen.Facts.Concat(screen.Honors).Concat(stage.PersonalFacts))
        {
            DisplayElement cell = strip.AddColumn(Align.Center).Padding(0f, 26f);
            cell.AddLabel(fact.Value, 30f, Color.white, FontType.RobotoBold, FontStyle.Bold, TextAnchor.MiddleCenter, wrap: false).WithHeight(46f);
            cell.AddLabel(fact.Label, 18f, stage.Accent, FontType.RobotoMedium, align: TextAnchor.MiddleCenter, wrap: false).WithHeight(26f);
        }

        DisplayElement footer = stage.Root.AddColumn(Align.Center);
        footer.Position.Position = Position.Absolute;
        footer.Position.Left = Length.Pixels(0f);
        footer.Position.Right = Length.Pixels(0f);
        footer.Position.Bottom = Length.Pixels(40f);
        stage.AddCountdown(footer, 22f, ink, FontType.RobotoBold);
        timeline.Enter(footer, 1.1f);
    }

    /// <summary>背景の文字を 1 段、端まで流します。</summary>
    private static void AddDrift(VictoryStage stage, DisplayElement flood, string text, Color ink, float top, float left, float direction)
    {
        DisplayText label = flood.AddLabel(text, 300f, ink.WithAlpha(0.09f), FontType.RobotoBold, FontStyle.Bold, wrap: false);
        label.Position.Position = Position.Absolute;
        label.Position.Top = Length.Pixels(top);
        label.Position.Left = Length.Pixels(left);

        float distance = DriftSpeed * stage.Seconds * direction;
        stage.Timeline.Animate(
            offset => label.Transform.Translate = new Translate(Length.Pixels(offset), Length.Pixels(0f)),
            1.5f,
            (0f, 0f),
            (stage.Seconds, distance));
    }
}
