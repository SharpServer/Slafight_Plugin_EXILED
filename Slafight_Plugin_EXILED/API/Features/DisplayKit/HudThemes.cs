using System;
using System.Collections.Generic;
using global::DisplayKit.Elements;
using global::DisplayKit.Enums;
using UnityEngine;
using UnityEngine.UIElements;

namespace Slafight_Plugin_EXILED.API.Features.DisplayKit;

/// <summary>
/// Slafight 標準の 5 つの SCP:SL ネイティブ HUD テーマ定義です。
/// いずれも丸角カード・ネオン色・汎用 SaaS バッジを排し、1920x1080 実機サイズ感とバニラ UI 非干渉を満たします。
/// </summary>
public static class BuiltInHudThemes
{
    public static IHudTheme Hybrid { get; } = new ConfigurableScpHudTheme(ThemeSpec.Hybrid);
    public static IHudTheme Diegetic { get; } = new ConfigurableScpHudTheme(ThemeSpec.Diegetic);
    public static IHudTheme Slate { get; } = new ConfigurableScpHudTheme(ThemeSpec.Slate);
    public static IHudTheme Terminal { get; } = new ConfigurableScpHudTheme(ThemeSpec.Terminal);
    public static IHudTheme Cinematic { get; } = new ConfigurableScpHudTheme(ThemeSpec.Cinematic);

    public static IHudTheme[] All { get; } = [Hybrid, Diegetic, Slate, Terminal, Cinematic];

    private enum SurfaceKind
    {
        None,
        LightScrim,
        VanillaSlate,
        HorizontalRules,
        CinematicWash,
    }

    private sealed class ThemeSpec
    {
        public string Id { get; init; } = "hybrid";
        public string DisplayName { get; init; } = "Hybrid";
        public string Description { get; init; } = string.Empty;

        public SurfaceKind RoleSurface { get; init; }
        public SurfaceKind SquadSurface { get; init; }
        public SurfaceKind EventSurface { get; init; }
        public SurfaceKind CommSurface { get; init; }
        public SurfaceKind InteractSurface { get; init; }
        public SurfaceKind AbilitySurface { get; init; }
        public SurfaceKind ToastSurface { get; init; }

        public Color SurfaceColor { get; init; }
        public Color BorderColor { get; init; }
        public Color AccentFallback { get; init; }
        public Color SecondaryText { get; init; }
        public FontType HeaderFont { get; init; }
        public float LetterSpacing { get; init; }
        public float AccentWidth { get; init; }
        public float SlideDistance { get; init; }
        public float SlideDuration { get; init; }
        public bool ShowKeycapBox { get; init; }
        public bool TerminalPrefixes { get; init; }

        public static readonly ThemeSpec Hybrid = new()
        {
            Id = "hybrid",
            DisplayName = "Hybrid (Native × Diegetic)",
            Description = "推奨標準。必要箇所のみ極薄スモーク＋陣営ライン、周辺は無枠タイポで視界と可読性を両立。",
            RoleSurface = SurfaceKind.LightScrim,
            SquadSurface = SurfaceKind.None,
            EventSurface = SurfaceKind.None,
            CommSurface = SurfaceKind.LightScrim,
            InteractSurface = SurfaceKind.None,
            AbilitySurface = SurfaceKind.LightScrim,
            ToastSurface = SurfaceKind.HorizontalRules,
            SurfaceColor = new Color(0.055f, 0.072f, 0.090f, 0.46f),
            BorderColor = UiColors.SteelHairline,
            AccentFallback = UiColors.UnitBlue,
            SecondaryText = UiColors.InkSecondary,
            HeaderFont = FontType.RobotoBold,
            LetterSpacing = 0.7f,
            AccentWidth = 3f,
            SlideDistance = 24f,
            SlideDuration = 0.26f,
            ShowKeycapBox = true,
            TerminalPrefixes = false,
        };

        public static readonly ThemeSpec Diegetic = new()
        {
            Id = "diegetic",
            DisplayName = "Diegetic (極小・視界最優先)",
            Description = "背景板を排し、濃いシャドウと極細ラインのみで画面へ溶け込ませる没入重視スタイル。",
            RoleSurface = SurfaceKind.None,
            SquadSurface = SurfaceKind.None,
            EventSurface = SurfaceKind.None,
            CommSurface = SurfaceKind.None,
            InteractSurface = SurfaceKind.None,
            AbilitySurface = SurfaceKind.None,
            ToastSurface = SurfaceKind.None,
            SurfaceColor = new Color(0f, 0f, 0f, 0f),
            BorderColor = UiColors.SteelSubtle,
            AccentFallback = UiColors.UnitBlue,
            SecondaryText = UiColors.InkSecondary,
            HeaderFont = FontType.RobotoBold,
            LetterSpacing = 0.9f,
            AccentWidth = 2f,
            SlideDistance = 18f,
            SlideDuration = 0.22f,
            ShowKeycapBox = false,
            TerminalPrefixes = false,
        };

        public static readonly ThemeSpec Slate = new()
        {
            Id = "slate",
            DisplayName = "Slate (バニラ HP バー完全同化)",
            Description = "左下 100 HP バーと完全同一のスレート板＋1px 鋼枠で全ゾーンを統一した純正拡張風。",
            RoleSurface = SurfaceKind.VanillaSlate,
            SquadSurface = SurfaceKind.VanillaSlate,
            EventSurface = SurfaceKind.VanillaSlate,
            CommSurface = SurfaceKind.VanillaSlate,
            InteractSurface = SurfaceKind.None,
            AbilitySurface = SurfaceKind.VanillaSlate,
            ToastSurface = SurfaceKind.VanillaSlate,
            SurfaceColor = UiColors.PlateSlate,
            BorderColor = UiColors.SteelHairline,
            AccentFallback = UiColors.UnitBlue,
            SecondaryText = UiColors.InkSecondary,
            HeaderFont = FontType.RobotoBold,
            LetterSpacing = 0.5f,
            AccentWidth = 3f,
            SlideDistance = 22f,
            SlideDuration = 0.25f,
            ShowKeycapBox = true,
            TerminalPrefixes = false,
        };

        public static readonly ThemeSpec Terminal = new()
        {
            Id = "terminal",
            DisplayName = "Terminal (財団計器 / CCTV)",
            Description = "モノスペース基調＋上下 1px ヘアライン＋産業アンバー基調の施設監視端末テイスト。",
            RoleSurface = SurfaceKind.HorizontalRules,
            SquadSurface = SurfaceKind.HorizontalRules,
            EventSurface = SurfaceKind.HorizontalRules,
            CommSurface = SurfaceKind.HorizontalRules,
            InteractSurface = SurfaceKind.HorizontalRules,
            AbilitySurface = SurfaceKind.HorizontalRules,
            ToastSurface = SurfaceKind.VanillaSlate,
            SurfaceColor = UiColors.PlateTerminal,
            BorderColor = UiColors.SteelHairline,
            AccentFallback = UiColors.AlertAmber,
            SecondaryText = UiColors.InkSecondary,
            HeaderFont = FontType.RobotoMonoBold,
            LetterSpacing = 1.0f,
            AccentWidth = 3f,
            SlideDistance = 16f,
            SlideDuration = 0.20f,
            ShowKeycapBox = true,
            TerminalPrefixes = true,
        };

        public static readonly ThemeSpec Cinematic = new()
        {
            Id = "cinematic",
            DisplayName = "Cinematic (ブリーフィング演出)",
            Description = "広い余白・ワイドトラッキング・長めのスライド入場でロール演出と通知が映える構成。",
            RoleSurface = SurfaceKind.CinematicWash,
            SquadSurface = SurfaceKind.None,
            EventSurface = SurfaceKind.None,
            CommSurface = SurfaceKind.CinematicWash,
            InteractSurface = SurfaceKind.None,
            AbilitySurface = SurfaceKind.CinematicWash,
            ToastSurface = SurfaceKind.CinematicWash,
            SurfaceColor = new Color(0.035f, 0.045f, 0.058f, 0.62f),
            BorderColor = new Color(0.75f, 0.82f, 0.90f, 0.24f),
            AccentFallback = new Color(0.68f, 0.80f, 0.92f, 1.0f),
            SecondaryText = new Color(0.72f, 0.78f, 0.84f, 1.0f),
            HeaderFont = FontType.RobotoMedium,
            LetterSpacing = 1.6f,
            AccentWidth = 2f,
            SlideDistance = 36f,
            SlideDuration = 0.36f,
            ShowKeycapBox = true,
            TerminalPrefixes = false,
        };
    }

    private sealed class ConfigurableScpHudTheme : IHudTheme
    {
        private readonly ThemeSpec spec;

        // バニラ 15.0 非干渉セーフ座標（1920x1080 実測基準）
        private const float RoleLeft = 28f;
        private const float RoleBottom = 116f;    // HP + AHP/スタミナ帯（18〜104px）の上
        private const float RoleMinWidth = 360f;
        private const float RoleWrapWidth = 540f; // 目標・固有情報はここで折り返す。枠自体は見出しに合わせてこれより伸びる
        private const float RolePadH = 15f;
        private const float SquadRight = 270f;    // 右端 ECHO-07 / 部隊リスト（18〜245px）の左隣
        private const float SquadTop = 22f;
        private const float EventLeft = 28f;
        private const float EventTop = 42f;       // Ping（0 ms）の下
        private const float CommLeft = 28f;
        private const float AbilityRight = 28f;
        private const float AbilityBottom = 108f; // 右下バニラ武器／弾薬枠（18〜86px）の上
        private const float InteractBottom = 340f;
        private const float ToastBottom = 176f;
        private const float FooterBottom = 14f;

        public ConfigurableScpHudTheme(ThemeSpec spec) => this.spec = spec;

        public string Id => spec.Id;
        public string DisplayName => spec.DisplayName;
        public string Description => spec.Description;

        // ==================== ROLE ====================

        public HudSlotVisuals BuildRole(DisplayCanvas root, RoleHudState state)
        {
            DisplayElement anchor = root.AddAnchoredBox(UiAnchor.BottomLeft, marginX: RoleLeft, marginY: RoleBottom);
            Color accent = state.AccentColor.a > 0.01f ? state.AccentColor : spec.AccentFallback;

            DisplayElement container = anchor.AddColumn()
                .MinMaxWidth(RoleMinWidth);
            DisplayElement? accentEl = ApplySurface(container, spec.RoleSurface, accent, accentOnRight: false, padV: 8f, padH: RolePadH);

            if (spec.RoleSurface == SurfaceKind.None)
            {
                // Diegetic: 上段タイトル＋極細アンダーライン＋目標
                DisplayElement topRow = container.AddRow(Align.Center);
                topRow.AddLabel(state.RoleText, 23f, UiColors.InkPrimary, spec.HeaderFont, FontStyle.Bold, wrap: false)
                    .WithLetterSpacing(spec.LetterSpacing * 0.5f)
                    .WithShadow(0f, 2f, 4f);

                if (!string.IsNullOrWhiteSpace(state.TeamText))
                {
                    topRow.AddLabel("  /  ", 16f, UiColors.InkMuted, FontType.RobotoMonoRegular, wrap: false).WithShadow();
                    topRow.AddLabel(state.TeamText, 18f, spec.SecondaryText, FontType.Default, wrap: false).WithShadow(0f, 2f, 4f);
                }

                accentEl = container.AddElement()
                    .SizePx(290f, 1.5f)
                    .Background(accent.WithAlpha(0.75f))
                    .Margin(5f, 0f, 5f, 0f);
            }
            else if (spec.TerminalPrefixes)
            {
                DisplayElement r1 = container.AddRow(Align.Center);
                r1.AddLabel("ROLE", 14f, UiColors.InkMuted, FontType.RobotoMonoRegular, wrap: false).WithMargin(right: 12f);
                r1.AddLabel(state.RoleText, 20f, UiColors.InkPrimary, spec.HeaderFont, FontStyle.Bold, wrap: false).WithShadow();
                if (!string.IsNullOrWhiteSpace(state.TeamText))
                    r1.AddLabel("  //  " + state.TeamText, 16.5f, spec.SecondaryText, FontType.Default, wrap: false).WithShadow();
            }
            else
            {
                DisplayElement header = container.AddRow(Align.Center, spec.RoleSurface == SurfaceKind.VanillaSlate ? Justify.SpaceBetween : Justify.FlexStart);
                header.AddLabel(state.RoleText, 22f, UiColors.InkPrimary, spec.HeaderFont, FontStyle.Bold, wrap: false)
                    .WithLetterSpacing(spec.LetterSpacing * 0.4f)
                    .WithShadow(0f, 1.5f, 3f);

                if (!string.IsNullOrWhiteSpace(state.TeamText))
                {
                    if (spec.RoleSurface != SurfaceKind.VanillaSlate)
                        header.AddLabel("  //  ", 15.5f, UiColors.InkMuted, FontType.RobotoMonoRegular, wrap: false).WithShadow();
                    header.AddLabel(state.TeamText, 17.5f, spec.SecondaryText, FontType.Default, wrap: false)
                        .WithMargin(left: spec.RoleSurface == SurfaceKind.VanillaSlate ? 14f : 0f)
                        .WithShadow(0f, 1.5f, 3f);
                }

                if (spec.RoleSurface == SurfaceKind.VanillaSlate || spec.RoleSurface == SurfaceKind.CinematicWash)
                    container.AddDivider(UiColors.SteelSubtle, 1f, 5f);
            }

            float bodyMaxWidth = spec.RoleSurface == SurfaceKind.None
                ? RoleWrapWidth
                : RoleWrapWidth - RolePadH * 2f - spec.AccentWidth;
            DisplayElement body = container.AddColumn().MinMaxWidth(maxPx: bodyMaxWidth);

            if (!string.IsNullOrWhiteSpace(state.ObjectiveText))
            {
                if (spec.TerminalPrefixes)
                {
                    DisplayElement r2 = body.AddRow(Align.Center);
                    r2.Margin(3f, 0f, 0f, 0f);
                    r2.AddLabel("OBJ ", 14f, UiColors.InkMuted, FontType.RobotoMonoRegular, wrap: false).WithMargin(right: 12f);
                    r2.AddLabel(state.ObjectiveText, 17f, UiColors.InkPrimary, FontType.Default).WithShadow();
                }
                else
                {
                    body.AddLabel(state.ObjectiveText, 17.5f, UiColors.InkPrimary, FontType.Default)
                        .WithMargin(top: 4f)
                        .WithShadow(0f, 1.5f, 3f);
                }
            }

            if (!string.IsNullOrWhiteSpace(state.SpecificText))
            {
                body.AddLabel(state.SpecificText, 16f, spec.SecondaryText, FontType.Default)
                    .WithMargin(top: 5f)
                    .WithShadow(0f, 1.5f, 3f);
            }

            return new HudSlotVisuals(
                motionRoot: container,
                accentElement: accentEl,
                entranceOffsetX: -spec.SlideDistance,
                entranceOffsetY: 0f,
                entranceDuration: spec.SlideDuration);
        }

        // ==================== SQUAD（右上・ECHO-07 左隣）====================

        public HudSlotVisuals BuildSquad(DisplayCanvas root, SquadHudState state)
        {
            if (state.Roster.Count > 0)
                return BuildRoster(root, state.Roster);

            DisplayElement anchor = root.AddAnchoredBox(UiAnchor.TopRight, marginX: SquadRight, marginY: SquadTop);
            DisplayElement col = anchor.AddColumn(Align.FlexEnd).MinMaxWidth(240f);

            DisplayElement? accentEl = null;
            if (spec.SquadSurface == SurfaceKind.None)
            {
                if (spec.Id == "hybrid" || spec.Id == "cinematic")
                {
                    col.RightAccentBorder(2f, spec.BorderColor).Padding(2f, 12f, 2f, 0f);
                }
            }
            else
            {
                accentEl = ApplySurface(col, spec.SquadSurface, spec.AccentFallback, accentOnRight: true, padV: 7f, padH: 13f);
            }

            if (!string.IsNullOrWhiteSpace(state.Header))
            {
                col.AddLabel(state.Header, 15.5f, spec.AccentFallback, spec.HeaderFont, FontStyle.Bold, TextAnchor.MiddleRight, wrap: false)
                    .WithLetterSpacing(spec.LetterSpacing * 0.5f)
                    .WithShadow(0f, 1.5f, 3f);
            }

            for (int i = 0; i < state.Lines.Count; i++)
            {
                string line = state.Lines[i];
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                col.AddLabel(line, 16.5f, UiColors.InkPrimary, FontType.Default, align: TextAnchor.MiddleRight, wrap: false)
                    .WithMargin(top: i == 0 ? 4f : 2.5f)
                    .WithShadow(0f, 1.5f, 3f);
            }

            return new HudSlotVisuals(
                motionRoot: col,
                accentElement: accentEl,
                entranceOffsetX: spec.SlideDistance * 0.7f,
                entranceOffsetY: 0f,
                entranceDuration: spec.SlideDuration * 0.85f);
        }

        // ==================== ROSTER（右上・味方一覧）====================

        private const float RosterWidth = 252f;
        private const float RosterPadding = 12f;

        private HudSlotVisuals BuildRoster(DisplayCanvas root, IReadOnlyList<RosterSection> sections)
        {
            DisplayElement anchor = root.AddAnchoredBox(UiAnchor.TopRight, marginX: SquadRight, marginY: SquadTop);
            DisplayElement stack = anchor.AddColumn();

            foreach (RosterSection section in sections)
            {
                Color accent = ColorUtility.TryParseHtmlString(section.Color, out Color parsed) ? parsed : spec.AccentFallback;

                // 空や照明の色に文字が溶けないよう、背景板を持たないテーマでも薄い下地を敷く。
                DisplayElement card = stack.AddColumn()
                    .WidthPx(RosterWidth)
                    .Margin(0f, 0f, 6f, 0f)
                    .Background(UiColors.PlateSlate.WithAlpha(Mathf.Max(spec.SurfaceColor.a, 0.58f)))
                    .Padding(7f, RosterPadding)
                    .RightAccentBorder(spec.AccentWidth, accent);

                DisplayElement header = card.AddRow(Align.Center, Justify.SpaceBetween);
                header.AddLabel(section.Title, 15f, Color.Lerp(accent, Color.white, 0.35f), spec.HeaderFont, FontStyle.Bold, wrap: false)
                    .WithLetterSpacing(spec.LetterSpacing * 0.5f)
                    .WithShadow();

                int count = section.Entries.Count + section.HiddenCount;
                header.AddLabel(count > 0 ? $"味方 {count}" : "味方なし", 12.5f, spec.SecondaryText, wrap: false).WithShadow();

                foreach (RosterEntry entry in section.Entries)
                    AddRosterEntry(card, entry);

                if (section.HiddenCount > 0)
                    card.AddLabel($"他 {section.HiddenCount} 名", 12.5f, spec.SecondaryText, align: TextAnchor.MiddleRight, wrap: false)
                        .WithMargin(top: 5f);

                if (section.Footer.Count == 0) continue;

                card.AddDivider(UiColors.SteelSubtle, verticalMargin: 7f);

                foreach (string line in section.Footer)
                    card.AddLabel(line, 13f, spec.SecondaryText, wrap: false).WithShadow();
            }

            return new HudSlotVisuals(
                motionRoot: stack,
                entranceOffsetX: spec.SlideDistance * 0.7f,
                entranceOffsetY: 0f,
                entranceDuration: spec.SlideDuration * 0.85f);
        }

        private void AddRosterEntry(DisplayElement card, RosterEntry entry)
        {
            float barWidth = RosterWidth - RosterPadding * 2f - spec.AccentWidth;
            Color health = entry.Bar01 > 0.5f ? UiColors.StatusSage : entry.Bar01 > 0.25f ? UiColors.AlertAmber : UiColors.AlertCrimson;

            DisplayElement row = card.AddRow(Align.Center, Justify.SpaceBetween).Margin(7f, 0f, 3f, 0f);
            row.AddLabel(entry.Name, 15f, UiColors.InkPrimary, fontStyle: FontStyle.Bold, wrap: false).WithShadow();

            DisplayElement values = row.AddRow(Align.Center, Justify.FlexEnd);
            values.AddLabel(entry.Value, 14f, UiColors.InkPrimary, FontType.RobotoMonoRegular, wrap: false).WithShadow();

            if (entry.Shield.Length > 0)
                values.AddLabel(entry.Shield, 12.5f, UiColors.UnitBlue, FontType.RobotoMonoRegular, wrap: false).WithMargin(left: 4f).WithShadow();

            // 距離の桁が変わっても体力の位置が揺れないよう、幅を固定する。
            values.AddColumn(Align.FlexEnd).WidthPx(46f)
                .AddLabel(entry.Distance, 12.5f, spec.SecondaryText, FontType.RobotoMonoRegular, wrap: false).WithShadow();

            if (entry.Shield01 is { } shield)
            {
                card.AddProgressBar(shield, UiColors.UnitBlue, barWidth, 2f);
                card.AddElement().HeightPx(1f);
            }

            card.AddProgressBar(entry.Bar01, health, barWidth, 4f);
        }

        // ==================== EVENT（左上・Ping の下）====================

        public HudSlotVisuals BuildEvent(DisplayCanvas root, EventHudState state)
        {
            DisplayElement anchor = root.AddAnchoredBox(UiAnchor.TopLeft, marginX: EventLeft, marginY: EventTop);
            Color tickColor = state.IsEmergency ? UiColors.AlertCrimson : (spec.Id == "terminal" ? UiColors.AlertAmber : spec.AccentFallback);

            DisplayElement row = anchor.AddRow(Align.Center);
            if (spec.EventSurface != SurfaceKind.None)
                ApplySurface(row, spec.EventSurface, tickColor, accentOnRight: false, padV: 6f, padH: 13f);

            DisplayElement? tick = null;
            if (spec.EventSurface == SurfaceKind.None && spec.Id != "diegetic")
            {
                tick = row.AddElement()
                    .SizePx(spec.AccentWidth, 36f)
                    .Background(tickColor)
                    .Margin(0f, 11f, 0f, 0f);
            }

            DisplayElement col = row.AddColumn();
            if (spec.Id == "diegetic")
            {
                col.AddLabel($"//  {state.Label}  :  {state.EventText}", 16.5f, state.IsEmergency ? UiColors.AlertCrimson : spec.SecondaryText, FontType.RobotoMonoRegular, wrap: false)
                    .WithShadow(0f, 2f, 4f);
            }
            else
            {
                col.AddLabel(state.Label, 13f, UiColors.InkMuted, FontType.RobotoMonoRegular, wrap: false)
                    .WithLetterSpacing(spec.LetterSpacing)
                    .WithShadow();
                col.AddLabel(state.EventText, 18.5f, state.IsEmergency ? UiColors.AlertCrimson : UiColors.InkPrimary, FontType.Default, wrap: false)
                    .WithMargin(top: 1f)
                    .WithShadow(0f, 1.5f, 3f);
            }

            return new HudSlotVisuals(
                motionRoot: row,
                accentElement: tick,
                entranceOffsetX: -spec.SlideDistance * 0.75f,
                entranceOffsetY: 0f,
                entranceDuration: spec.SlideDuration);
        }

        // ==================== COMM（左中・無線ログ）====================

        public HudSlotVisuals BuildComm(DisplayCanvas root, CommHudState state)
        {
            DisplayElement anchor = root.AddAnchoredBox(UiAnchor.MiddleLeft, marginX: CommLeft);
            DisplayElement col = anchor.AddColumn().MinMaxWidth(320f, 540f);
            DisplayElement? accentEl = ApplySurface(col, spec.CommSurface, spec.AccentFallback, accentOnRight: false, padV: 7f, padH: 13f);

            string headerText = spec.TerminalPrefixes ? $"RADIO // {state.Header}" : state.Header;
            col.AddLabel(headerText, 14f, spec.AccentFallback, FontType.RobotoMonoBold, FontStyle.Bold, wrap: false)
                .WithLetterSpacing(spec.LetterSpacing * 0.6f)
                .WithShadow();

            if (state.Lines.Count == 0)
            {
                col.AddLabel("待機中", 15f, UiColors.InkMuted, FontType.Default, wrap: false)
                    .WithMargin(top: 3f)
                    .WithShadow();
            }
            else
            {
                for (int i = 0; i < state.Lines.Count; i++)
                {
                    Color lineCol = i == 0 ? UiColors.InkPrimary : spec.SecondaryText;
                    col.AddLabel(state.Lines[i], 16.5f, lineCol, FontType.Default)
                        .WithMargin(top: i == 0 ? 4f : 2.5f)
                        .WithShadow(0f, 1.5f, 3f);
                }
            }

            return new HudSlotVisuals(
                motionRoot: col,
                accentElement: accentEl,
                entranceOffsetX: -14f,
                entranceOffsetY: 0f,
                entranceDuration: 0.22f);
        }

        // ==================== INTERACT（中央レティクル下）====================

        public HudSlotVisuals BuildInteract(DisplayCanvas root, InteractHudState state)
        {
            DisplayElement anchor = root.AddAnchoredBox(UiAnchor.BottomCenter, marginX: 0f, marginY: InteractBottom);
            DisplayElement container = anchor.AddColumn(Align.Center);

            if (spec.InteractSurface != SurfaceKind.None)
                ApplySurface(container, spec.InteractSurface, spec.AccentFallback, accentOnRight: false, padV: 7f, padH: 18f);

            DisplayElement row = container.AddRow(Align.Center);
            if (spec.ShowKeycapBox)
            {
                row.AddKeycap(state.KeyLabel, 34f, spec.Id == "terminal" ? spec.AccentFallback : UiColors.SteelBright)
                    .Margin(0f, 12f, 0f, 0f);
                row.AddLabel(state.ActionText, 21f, UiColors.InkPrimary, FontType.Default, wrap: false)
                    .WithShadow(0f, 2f, 4f);
            }
            else
            {
                row.AddLabel($"[{state.KeyLabel}]  {state.ActionText}", 21f, UiColors.InkPrimary, spec.HeaderFont, FontStyle.Bold, TextAnchor.UpperCenter, wrap: false)
                    .WithShadow(0f, 2f, 4f);
            }

            if (!string.IsNullOrWhiteSpace(state.SubText))
            {
                container.AddLabel(state.SubText, 15.5f, spec.SecondaryText, FontType.Default, align: TextAnchor.UpperCenter, wrap: false)
                    .WithMargin(top: 4f)
                    .WithShadow(0f, 1.5f, 3f);
            }

            return new HudSlotVisuals(
                motionRoot: container,
                entranceOffsetX: 0f,
                entranceOffsetY: 8f,
                entranceDuration: 0.16f);
        }

        // ==================== ABILITY（右下・バニラ武器枠の上）====================

        public HudSlotVisuals BuildAbility(DisplayCanvas root, AbilityHudState state)
        {
            DisplayElement anchor = root.AddAnchoredBox(UiAnchor.BottomRight, marginX: AbilityRight, marginY: AbilityBottom);
            DisplayElement col = anchor.AddColumn(Align.FlexEnd).MinMaxWidth(260f);
            DisplayElement? activeFill = null;
            DisplayElement? activeAccent = null;

            for (int i = 0; i < state.Slots.Count; i++)
            {
                AbilitySlotState slot = state.Slots[i];
                Color slotAccent = slot.IsDepleted
                    ? UiColors.AlertCrimson
                    : slot.IsReady
                        ? (slot.IsActive ? spec.AccentFallback : UiColors.StatusSage)
                        : UiColors.AlertAmber;

                DisplayElement rowBox = col.AddColumn(Align.FlexEnd)
                    .Margin(0f, 0f, 6f, 0f);

                if (spec.AbilitySurface == SurfaceKind.None)
                {
                    rowBox.Padding(2f, 0f, 2f, 0f);
                }
                else
                {
                    ApplySurface(rowBox, spec.AbilitySurface, slot.IsActive ? slotAccent : UiColors.SteelSubtle, accentOnRight: true, padV: 6f, padH: 13f);
                }

                DisplayElement topLine = rowBox.AddRow(Align.Center, Justify.FlexEnd);
                string title = string.IsNullOrWhiteSpace(slot.OptionName)
                    ? slot.Name
                    : $"{slot.Name} [{slot.OptionName}]";

                topLine.AddLabel(title, slot.IsActive ? 18f : 16f, slot.IsActive ? UiColors.InkPrimary : spec.SecondaryText, FontType.Default, slot.IsActive ? FontStyle.Bold : FontStyle.Normal, wrap: false)
                    .WithShadow(0f, 1.5f, 3f);
                topLine.AddLabel($"  {slot.StateLabel}", 15f, slotAccent, FontType.RobotoMonoBold, FontStyle.Bold, wrap: false)
                    .WithShadow();
                if (!string.IsNullOrWhiteSpace(slot.UsesLabel))
                    topLine.AddLabel($" ({slot.UsesLabel})", 14f, UiColors.InkMuted, FontType.RobotoMonoRegular, wrap: false);

                DisplayElement fill = rowBox.AddProgressBar(slot.Charge01, slotAccent, widthPx: slot.IsActive ? 220f : 170f, heightPx: slot.IsActive ? 3.5f : 2.5f);
                fill.Parent?.Spacing.SetTopMargin(5f);

                if (slot.IsActive)
                {
                    activeFill = fill;
                    activeAccent = rowBox;
                }
            }

            if (!string.IsNullOrWhiteSpace(state.ControlsHint))
            {
                col.AddLabel(state.ControlsHint, 13.5f, UiColors.InkMuted, FontType.RobotoMonoRegular, align: TextAnchor.MiddleRight, wrap: false)
                    .WithMargin(top: 2f)
                    .WithShadow();
            }

            return new HudSlotVisuals(
                motionRoot: col,
                accentElement: activeAccent,
                progressFill: activeFill,
                entranceOffsetX: spec.SlideDistance * 0.7f,
                entranceOffsetY: 0f,
                entranceDuration: spec.SlideDuration * 0.85f);
        }

        // ==================== FOOTER（最下部中央）====================

        public HudSlotVisuals BuildFooter(DisplayCanvas root, FooterHudState state)
        {
            DisplayElement anchor = root.AddAnchoredBox(UiAnchor.BottomCenter, marginX: 0f, marginY: FooterBottom);
            DisplayElement col = anchor.AddColumn(Align.Center);

            if (!string.IsNullOrWhiteSpace(state.LobbyInfoText))
            {
                col.AddLabel(state.LobbyInfoText, 15f, UiColors.InkPrimary.WithAlpha(0.88f), FontType.Default, align: TextAnchor.MiddleCenter, wrap: false)
                    .WithMargin(bottom: 4f)
                    .WithShadow(0f, 1.5f, 3f, UiColors.ShadowStrong);
            }

            if (!string.IsNullOrWhiteSpace(state.Text))
            {
                string displayText = spec.Id == "terminal" ? $"—  {state.Text}  —" : state.Text;
                float alpha = spec.Id == "diegetic" ? 0.44f : 0.56f;

                col.AddLabel(displayText, 14.5f, UiColors.InkWatermark.WithAlpha(alpha), FontType.RobotoMonoRegular, align: TextAnchor.MiddleCenter, wrap: false)
                    .WithLetterSpacing(spec.LetterSpacing + 0.8f)
                    .WithShadow(0f, 1.5f, 3f, UiColors.ShadowSoft);
            }

            return new HudSlotVisuals(col);
        }

        // ==================== TOAST（中央下・カウントダウンバー付き）====================

        public HudSlotVisuals BuildToast(DisplayCanvas root, ToastHudPayload toast)
        {
            DisplayElement anchor = root.AddAnchoredBox(UiAnchor.BottomCenter, marginX: 0f, marginY: ToastBottom);
            Color accent = toast.Accent;

            DisplayElement card = anchor.AddColumn(spec.Id == "terminal" ? Align.FlexStart : Align.Center)
                .MinMaxWidth(440f, 760f);

            if (spec.ToastSurface == SurfaceKind.None)
            {
                // Diegetic: 背景無し＋中央カウントダウン細線
                card.AddLabel(toast.Title, 23f, UiColors.InkPrimary, spec.HeaderFont, FontStyle.Bold, TextAnchor.UpperCenter, wrap: false)
                    .WithLetterSpacing(spec.LetterSpacing * 0.5f)
                    .WithShadow(0f, 2f, 4f);

                DisplayElement barTrack = card.AddElement()
                    .SizePx(260f, 2f)
                    .Background(UiColors.TrackEmpty)
                    .Margin(6f, 0f, 6f, 0f);
                DisplayElement timerFill = barTrack.AddElement().Background(accent.WithAlpha(0.85f));
                timerFill.Size.Width = Length.Percent(100f);
                timerFill.Size.Height = Length.Percent(100f);

                if (!string.IsNullOrWhiteSpace(toast.Body))
                    card.AddLabel(toast.Body, 18f, spec.SecondaryText, FontType.Default, align: TextAnchor.UpperCenter)
                        .WithShadow(0f, 2f, 4f);

                return new HudSlotVisuals(card, timerBar: timerFill, entranceOffsetY: 14f, entranceDuration: 0.24f);
            }

            // 背景帯付きスタイル（上端に 100%→0% で縮むカウントダウンヘアラインを内蔵）
            card.Background(spec.SurfaceColor);
            if (spec.ToastSurface == SurfaceKind.VanillaSlate)
            {
                card.Border(1f, spec.BorderColor);
                if (spec.Id == "terminal")
                    card.LeftAccentBorder(3f, accent);
            }
            else
            {
                card.HorizontalRuleBorders(0f, Color.clear, 1f, UiColors.SteelSubtle);
            }

            // 上端カウントダウンバー
            DisplayElement topTrack = card.AddElement().HeightPx(2f).Background(UiColors.TrackEmpty);
            topTrack.Size.Width = Length.Percent(100f);
            DisplayElement topTimer = topTrack.AddElement().Background(accent.WithAlpha(0.85f));
            topTimer.Size.Width = Length.Percent(100f);
            topTimer.Size.Height = Length.Percent(100f);

            DisplayElement inner = card.AddColumn(spec.Id == "terminal" ? Align.FlexStart : Align.Center)
                .Padding(11f, 30f, 12f, 30f);

            TextAnchor textAlign = spec.Id == "terminal" ? TextAnchor.UpperLeft : TextAnchor.UpperCenter;
            inner.AddLabel(toast.Title, 22f, UiColors.InkPrimary, spec.HeaderFont, FontStyle.Bold, textAlign, wrap: false)
                .WithLetterSpacing(spec.LetterSpacing * 0.5f)
                .WithShadow(0f, 1.5f, 3f);

            if (!string.IsNullOrWhiteSpace(toast.Body))
                inner.AddLabel(toast.Body, 17.5f, spec.SecondaryText, FontType.Default, align: textAlign)
                    .WithMargin(top: 5f)
                    .WithShadow(0f, 1.5f, 3f);

            return new HudSlotVisuals(card, timerBar: topTimer, entranceOffsetY: 16f, entranceDuration: spec.SlideDuration);
        }

        // ==================== 共通サーフェスヘルパー ====================

        private DisplayElement? ApplySurface(
            DisplayElement el,
            SurfaceKind kind,
            Color accent,
            bool accentOnRight,
            float padV,
            float padH)
        {
            switch (kind)
            {
                case SurfaceKind.None:
                    return null;

                case SurfaceKind.LightScrim:
                case SurfaceKind.CinematicWash:
                    el.Background(spec.SurfaceColor).Padding(padV, padH);
                    if (accentOnRight) el.RightAccentBorder(spec.AccentWidth, accent);
                    else el.LeftAccentBorder(spec.AccentWidth, accent);
                    return el;

                case SurfaceKind.VanillaSlate:
                    el.Background(spec.SurfaceColor)
                        .Border(1f, spec.BorderColor)
                        .Padding(padV, padH);
                    if (accentOnRight) el.RightAccentBorder(spec.AccentWidth, accent);
                    else el.LeftAccentBorder(spec.AccentWidth, accent);
                    return el;

                case SurfaceKind.HorizontalRules:
                    el.Background(spec.SurfaceColor)
                        .HorizontalRuleBorders(1f, spec.BorderColor, 1f, UiColors.SteelSubtle)
                        .Padding(padV, padH);
                    if (accentOnRight) el.RightAccentBorder(spec.AccentWidth, accent);
                    else el.LeftAccentBorder(spec.AccentWidth, accent);
                    return el;

                default:
                    return null;
            }
        }
    }
}

internal static class SpacingInternalExtensions
{
    public static void SetTopMargin(this global::DisplayKit.Data.SpacingData spacing, float px)
    {
        spacing.MarginTop = Length.Pixels(px);
    }
}
