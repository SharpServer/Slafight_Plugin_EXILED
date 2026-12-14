using System;
using Exiled.API.Features;
using global::DisplayKit.Elements;
using global::DisplayKit.Enums;
using UnityEngine;
using UnityEngine.UIElements;

namespace Slafight_Plugin_EXILED.API.Features.DisplayKit;

/// <summary>
/// SCP:SL 15.0 のバニラ HUD 設計言語に馴染むスタイル方向性です。
/// </summary>
public enum HudDesignStyle
{
    /// <summary>推奨：Native × Diegetic 混合（必要な要素だけ薄板＋キートップ、周辺は視界優先の無枠タイポ）</summary>
    Hybrid,

    /// <summary>バニラ同化（左下 100 HP スレート板・右上部隊表記の延長として自然に溶け込む）</summary>
    Native,

    /// <summary>画面没入（背景板を極力排し、影と細線だけで FPS の視界を最優先）</summary>
    Diegetic,

    /// <summary>財団計器（CCTV / 施設端末風の極細 1px 枠＋モノスペース整列）</summary>
    Terminal,
}

/// <summary>
/// 個別にデザインを比較・組み合わせできる HUD ゾーンです。
/// </summary>
public enum HudZone
{
    Role,
    Squad,
    Event,
    Comm,
    Interact,
    Toast,
    Menu,
    Footer,
}

/// <summary>
/// 1920x1080 実機視認性（バニラ HUD と同等スケール）とバニラ UI 非干渉レイアウトに調整した
/// 部位別 HUD デザインショーケースです。
/// </summary>
public static class HudDesignShowcase
{
    private const string SlotPrefix = "showcase.";
    private const string DiagSlot = "showcase.diagnostic";

    // バニラ UI セーフ位置（1920x1080 実測基準）
    // - 左下 HP/AHP/Stamina 帯は bottom: 18〜104px を占有 -> Role は bottom: 116px に配置
    // - 右上 ECHO-07 / 部隊一覧は right: 18〜235px を占有 -> Squad は right: 270px に左寄せ配置
    // - 左上 Ping(0 ms) は top: 4〜26px を占有 -> Event は top: 42px に配置
    private const float RoleLeftPx = 28f;
    private const float RoleBottomPx = 116f;
    private const float SquadRightPx = 270f;
    private const float SquadTopPx = 22f;
    private const float EventLeftPx = 28f;
    private const float EventTopPx = 42f;
    private const float CommLeftPx = 28f;
    private const float MenuRightPx = 28f;
    private const float InteractBottomPx = 340f;
    private const float FooterBottomPx = 14f;

    public static string GetSlotId(HudZone zone) => SlotPrefix + zone.ToString().ToLowerInvariant();

    public static void MountPreset(Player player, HudDesignStyle style, bool includeMenu = false)
    {
        SlafightDisplayKit.Unmount(player, DiagSlot);
        MountZone(player, HudZone.Role, style);
        MountZone(player, HudZone.Squad, style);
        MountZone(player, HudZone.Event, style);
        MountZone(player, HudZone.Comm, style);
        MountZone(player, HudZone.Interact, style);
        MountZone(player, HudZone.Toast, style);
        MountZone(player, HudZone.Footer, style);
        if (includeMenu)
            MountZone(player, HudZone.Menu, style);
        else
            SlafightDisplayKit.Unmount(player, GetSlotId(HudZone.Menu));
    }

    public static void MountZone(Player player, HudZone zone, HudDesignStyle style)
    {
        DisplayLayer layer = zone switch
        {
            HudZone.Toast => DisplayLayer.Toast,
            HudZone.Menu => DisplayLayer.Interactive,
            _ => DisplayLayer.Hud,
        };

        SlafightDisplayKit.Mount(player, GetSlotId(zone), layer, root =>
        {
            switch (zone)
            {
                case HudZone.Role: BuildRoleZone(root, style); break;
                case HudZone.Squad: BuildSquadZone(root, style); break;
                case HudZone.Event: BuildEventZone(root, style); break;
                case HudZone.Comm: BuildCommZone(root, style); break;
                case HudZone.Interact: BuildInteractZone(root, style); break;
                case HudZone.Toast: BuildToastZone(root, style); break;
                case HudZone.Menu: BuildMenuZone(root, style); break;
                case HudZone.Footer: BuildFooterZone(root, style); break;
            }
        });
    }

    public static void UnmountZone(Player player, HudZone zone) =>
        SlafightDisplayKit.Unmount(player, GetSlotId(zone));

    public static void ClearAllPreviews(Player player)
    {
        SlafightDisplayKit.Unmount(player, DiagSlot);
        foreach (HudZone zone in (HudZone[])Enum.GetValues(typeof(HudZone)))
            SlafightDisplayKit.Unmount(player, GetSlotId(zone));
    }

    /// <summary>Phase 0 実機診断：日本語グリフ・FontType・RichText・四隅アンカー・文字サイズ感。</summary>
    public static void MountDiagnostic(Player player)
    {
        SlafightDisplayKit.Mount(player, DiagSlot, DisplayLayer.Interactive, root =>
        {
            root.AddAnchoredBox(UiAnchor.TopLeft, 14f, 14f)
                .AddLabel("TL (14,14)", 15f, UiColors.UnitBlue, FontType.RobotoMonoRegular, wrap: false).WithShadow();
            root.AddAnchoredBox(UiAnchor.TopRight, 14f, 14f)
                .AddLabel("TR (14,14)", 15f, UiColors.UnitBlue, FontType.RobotoMonoRegular, wrap: false).WithShadow();
            root.AddAnchoredBox(UiAnchor.BottomLeft, 14f, 14f)
                .AddLabel("BL (14,14)", 15f, UiColors.UnitBlue, FontType.RobotoMonoRegular, wrap: false).WithShadow();
            root.AddAnchoredBox(UiAnchor.BottomRight, 14f, 14f)
                .AddLabel("BR (14,14)", 15f, UiColors.UnitBlue, FontType.RobotoMonoRegular, wrap: false).WithShadow();

            DisplayElement center = root.AddAnchoredBox(UiAnchor.MiddleCenter);
            DisplayElement panel = center.AddColumn()
                .Background(UiColors.PlateTerminal)
                .Border(1f, UiColors.SteelHairline)
                .LeftAccentBorder(3f, UiColors.UnitBlue)
                .Padding(16f, 24f)
                .MinMaxWidth(680f, 820f);

            panel.AddLabel("DISPLAYKIT DIAGNOSTIC  //  15.0", 20f, UiColors.InkPrimary, FontType.RobotoMonoBold, FontStyle.Bold, wrap: false)
                .WithLetterSpacing(0.8f);
            panel.AddDivider(UiColors.SteelHairline, 1f, 10f);

            AddFontRow(panel, "Default", FontType.Default);
            AddFontRow(panel, "LiberationSans", FontType.LiberationSans);
            AddFontRow(panel, "RobotoRegular", FontType.RobotoRegular);
            AddFontRow(panel, "RobotoBold", FontType.RobotoBold);
            AddFontRow(panel, "RobotoMonoRegular", FontType.RobotoMonoRegular);
            AddFontRow(panel, "RobotoMonoBold", FontType.RobotoMonoBold);

            panel.AddDivider(UiColors.SteelSubtle, 1f, 10f);
            panel.AddLabel("RichText: <b>太字</b>  <i>斜体</i>  <color=#7DAAD8>部隊青</color>  <color=#C9973A>警戒琥珀</color>", 19f, UiColors.InkPrimary, FontType.Default);
            panel.AddLabel("消去: slc dk clear   |   推奨表示: slc dk preset hybrid", 15f, UiColors.InkMuted, FontType.RobotoMonoRegular)
                .WithMargin(top: 8f);
        });
    }

    private static void AddFontRow(DisplayElement parent, string name, FontType font)
    {
        DisplayElement row = parent.AddRow();
        row.Margin(3f, 0f, 3f, 0f);
        row.AddLabel(name.PadRight(18), 15f, UiColors.InkMuted, FontType.RobotoMonoRegular, wrap: false);
        row.AddLabel("警備員 / SCP-035 覚醒 — ABC 0123", 19f, UiColors.InkPrimary, font, wrap: false);
    }

    // ==================== 1. ROLE（左下・バニラ HP/AHP/Stamina 帯の上）====================

    private static void BuildRoleZone(DisplayCanvas root, HudDesignStyle style)
    {
        DisplayElement anchor = root.AddAnchoredBox(UiAnchor.BottomLeft, marginX: RoleLeftPx, marginY: RoleBottomPx);

        switch (style)
        {
            case HudDesignStyle.Hybrid:
            {
                // Native×Diegetic 混合：囲い箱は置かず、左 3px 陣営バー＋極薄スモークの最小帯でくっきり見せる
                DisplayElement block = anchor.AddColumn()
                    .Background(new Color(0.055f, 0.072f, 0.090f, 0.44f))
                    .LeftAccentBorder(3f, UiColors.UnitBlue)
                    .Padding(7f, 16f, 8f, 13f)
                    .MinMaxWidth(360f, 520f);

                DisplayElement header = block.AddRow(Align.Center);
                header.AddLabel("FACILITY GUARD", 22f, UiColors.UnitBlue, FontType.RobotoBold, FontStyle.Bold, wrap: false)
                    .WithShadow(0f, 1.5f, 3f);
                header.AddLabel("  //  ", 16f, UiColors.InkMuted, FontType.RobotoMonoRegular, wrap: false)
                    .WithShadow();
                header.AddLabel("警備員", 18f, UiColors.InkPrimary, FontType.Default, wrap: false)
                    .WithShadow();

                block.AddLabel("研究員を救出し、施設の秩序を守護せよ。", 17.5f, UiColors.InkPrimary, FontType.Default)
                    .WithMargin(top: 4f)
                    .WithShadow(0f, 1.5f, 3f);
                break;
            }

            case HudDesignStyle.Native:
            {
                // バニラ HP バーと同素材のスレート板（HP/AHP/Stamina に被らない高さ）
                DisplayElement plate = anchor.AddColumn()
                    .MinMaxWidth(380f, 500f)
                    .Background(UiColors.PlateSlate)
                    .Border(1f, UiColors.SteelHairline)
                    .LeftAccentBorder(3f, UiColors.UnitBlue)
                    .Padding(9f, 14f, 10f, 14f);

                DisplayElement header = plate.AddRow(Align.Center, Justify.SpaceBetween);
                header.AddLabel("FACILITY GUARD", 21f, UiColors.InkPrimary, FontType.RobotoBold, FontStyle.Bold, wrap: false)
                    .WithShadow();
                header.AddLabel("警備員", 17f, UiColors.UnitBlue, FontType.Default, wrap: false)
                    .WithShadow();

                plate.AddDivider(UiColors.SteelSubtle, height: 1f, verticalMargin: 6f);
                plate.AddLabel("研究員を救出し、施設の秩序を守護せよ。", 17f, UiColors.InkSecondary, FontType.Default)
                    .WithShadow();
                break;
            }

            case HudDesignStyle.Diegetic:
            {
                // 完全無枠・影と 1.5px アンダーラインのみ
                DisplayElement top = anchor.AddRow(Align.Center);
                top.AddLabel("FACILITY GUARD", 23f, UiColors.UnitBlue, FontType.RobotoBold, FontStyle.Bold, wrap: false)
                    .WithShadow(0f, 2f, 4f);
                top.AddLabel("  /  ", 17f, UiColors.InkMuted, FontType.RobotoMonoRegular, wrap: false)
                    .WithShadow();
                top.AddLabel("警備員", 18.5f, UiColors.InkSecondary, FontType.Default, wrap: false)
                    .WithShadow(0f, 2f, 4f);

                anchor.AddElement()
                    .SizePx(290f, 1.5f)
                    .Background(UiColors.UnitBlue.WithAlpha(0.65f))
                    .Margin(5f, 0f, 5f, 0f);

                anchor.AddLabel("研究員を救出し、施設の秩序を守護せよ。", 18.5f, UiColors.InkPrimary, FontType.Default)
                    .WithShadow(0f, 2f, 4f);
                break;
            }

            case HudDesignStyle.Terminal:
            {
                DisplayElement box = anchor.AddColumn()
                    .MinMaxWidth(400f, 540f)
                    .Background(UiColors.PlateDim)
                    .HorizontalRuleBorders(1f, UiColors.SteelHairline, 1f, UiColors.SteelSubtle)
                    .Padding(8f, 14f, 9f, 14f);

                AddTerminalKv(box, "ROLE", "FACILITY GUARD  //  警備員", UiColors.UnitBlue);
                AddTerminalKv(box, "OBJ ", "研究員を救出し、施設の秩序を守護せよ。", UiColors.InkPrimary);
                break;
            }
        }
    }

    private static void AddTerminalKv(DisplayElement parent, string key, string value, Color valueColor)
    {
        DisplayElement row = parent.AddRow(Align.Center);
        row.Margin(2f, 0f, 2f, 0f);
        row.AddLabel(key, 15f, UiColors.InkMuted, FontType.RobotoMonoRegular, wrap: false).WithMargin(right: 12f);
        row.AddLabel(value, 17.5f, valueColor, FontType.Default, wrap: false).WithShadow();
    }

    // ==================== 2. SQUAD（右上・バニラ部隊表記から左へオフセット）====================

    private static void BuildSquadZone(DisplayCanvas root, HudDesignStyle style)
    {
        // バニラ右端の ECHO-07 / 部隊リストと被らないよう right: 270px へ左寄せ配置
        DisplayElement anchor = root.AddAnchoredBox(UiAnchor.TopRight, marginX: SquadRightPx, marginY: SquadTopPx);

        switch (style)
        {
            case HudDesignStyle.Hybrid:
            {
                // 無枠・右揃え＋右端 2px 細線＋見やすい 17.5px 隊員表記と 70x4px HP ティック
                DisplayElement col = anchor.AddColumn(Align.FlexEnd)
                    .RightAccentBorder(2f, UiColors.SteelHairline)
                    .Padding(2f, 12f, 2f, 0f);

                col.AddLabel("部隊  //  3 名活動中", 14.5f, UiColors.UnitBlue, FontType.Default, FontStyle.Bold, TextAnchor.MiddleRight, wrap: false)
                    .WithShadow(0f, 1.5f, 3f);

                AddSquadLine(col, "ALPHA-01  SGT", 1.00f, UiColors.UnitBlue, withBar: true);
                AddSquadLine(col, "ALPHA-02  PVT", 0.68f, UiColors.UnitBlue, withBar: true);
                AddSquadLine(col, "ALPHA-03  PVT", 0.24f, UiColors.AlertAmber, withBar: true);
                break;
            }

            case HudDesignStyle.Native:
            {
                anchor.AddLabel("SQUAD  //  3 ACTIVE", 14f, UiColors.InkMuted, FontType.RobotoMonoRegular, align: TextAnchor.MiddleRight, wrap: false)
                    .WithLetterSpacing(0.8f)
                    .WithShadow(0f, 1.5f, 3f);

                AddSquadLine(anchor, "ALPHA-01  SGT", 1.00f, UiColors.UnitBlue, withBar: true);
                AddSquadLine(anchor, "ALPHA-02  PVT", 0.68f, UiColors.UnitBlue, withBar: true);
                AddSquadLine(anchor, "ALPHA-03  PVT", 0.24f, UiColors.AlertAmber, withBar: true);
                break;
            }

            case HudDesignStyle.Diegetic:
            {
                DisplayElement col = anchor.AddColumn(Align.FlexEnd);
                col.AddLabel("— 部隊 —", 15f, UiColors.InkSecondary, FontType.Default, align: TextAnchor.MiddleRight, wrap: false).WithShadow(0f, 2f, 4f);
                col.AddLabel("ALPHA-01  100%", 17.5f, UiColors.InkPrimary, FontType.RobotoMonoRegular, align: TextAnchor.MiddleRight, wrap: false).WithMargin(top: 4f).WithShadow(0f, 2f, 4f);
                col.AddLabel("ALPHA-02   68%", 17.5f, UiColors.InkSecondary, FontType.RobotoMonoRegular, align: TextAnchor.MiddleRight, wrap: false).WithMargin(top: 3f).WithShadow(0f, 2f, 4f);
                col.AddLabel("ALPHA-03   24%", 17.5f, UiColors.AlertAmber, FontType.RobotoMonoRegular, align: TextAnchor.MiddleRight, wrap: false).WithMargin(top: 3f).WithShadow(0f, 2f, 4f);
                break;
            }

            case HudDesignStyle.Terminal:
            {
                DisplayElement panel = anchor.AddColumn(Align.FlexEnd)
                    .Background(UiColors.PlateDim)
                    .Border(1f, UiColors.SteelSubtle)
                    .Padding(8f, 13f, 9f, 14f);

                panel.AddLabel("UNIT ROSTER [03]", 14f, UiColors.UnitBlue, FontType.RobotoMonoBold, FontStyle.Bold, TextAnchor.MiddleRight, wrap: false);
                panel.AddDivider(UiColors.SteelSubtle, 1f, 6f);
                AddSquadLine(panel, "ALPHA-01  12m", 1.00f, UiColors.StatusSage, withBar: true);
                AddSquadLine(panel, "ALPHA-02  18m", 0.68f, UiColors.UnitBlue, withBar: true);
                AddSquadLine(panel, "ALPHA-03  42m", 0.24f, UiColors.AlertAmber, withBar: true);
                break;
            }
        }
    }

    private static void AddSquadLine(DisplayElement parent, string label, float hp01, Color barColor, bool withBar)
    {
        DisplayElement row = parent.AddRow(Align.Center, Justify.FlexEnd);
        row.Margin(5f, 0f, 0f, 0f);
        row.AddLabel(label, 17f, hp01 < 0.35f ? UiColors.AlertAmber : UiColors.InkPrimary, FontType.RobotoMonoRegular, align: TextAnchor.MiddleRight, wrap: false)
            .WithShadow(0f, 1.5f, 3f);
        if (withBar)
            row.AddProgressBar(hp01, barColor, widthPx: 70f, heightPx: 4f).Margin(0f, 0f, 0f, 10f);
    }

    // ==================== 3. EVENT（左上・Ping の下）====================

    private static void BuildEventZone(DisplayCanvas root, HudDesignStyle style)
    {
        DisplayElement anchor = root.AddAnchoredBox(UiAnchor.TopLeft, marginX: EventLeftPx, marginY: EventTopPx);

        switch (style)
        {
            case HudDesignStyle.Hybrid:
            case HudDesignStyle.Native:
            {
                // 左 3px ティックのみ・無枠で静かに施設状態を示す
                DisplayElement row = anchor.AddRow(Align.Center);
                row.AddElement().SizePx(3f, 36f).Background(UiColors.AlertAmber).Margin(0f, 11f, 0f, 0f);
                DisplayElement col = row.AddColumn();
                col.AddLabel("FACILITY STATUS", 13f, UiColors.InkMuted, FontType.RobotoMonoRegular, wrap: false)
                    .WithLetterSpacing(1.0f)
                    .WithShadow();
                col.AddLabel("通常運用 — 異常イベントなし", 18.5f, UiColors.InkPrimary, FontType.Default, wrap: false)
                    .WithMargin(top: 1f)
                    .WithShadow(0f, 1.5f, 3f);
                break;
            }

            case HudDesignStyle.Diegetic:
            {
                anchor.AddLabel("//  SITE-02  :  通常運用", 16.5f, UiColors.InkSecondary, FontType.RobotoMonoRegular, wrap: false)
                    .WithShadow(0f, 2f, 4f);
                break;
            }

            case HudDesignStyle.Terminal:
            {
                DisplayElement strip = anchor.AddRow(Align.Center)
                    .Background(UiColors.PlateDim)
                    .Border(1f, UiColors.SteelSubtle)
                    .LeftAccentBorder(3f, UiColors.AlertAmber)
                    .Padding(6f, 14f, 6f, 12f);
                strip.AddLabel("STATUS", 13.5f, UiColors.InkMuted, FontType.RobotoMonoRegular, wrap: false).WithMargin(right: 10f);
                strip.AddLabel("通常運用 — 異常なし", 17f, UiColors.InkPrimary, FontType.Default, wrap: false);
                break;
            }
        }
    }

    // ==================== 4. COMM（左中・無線トランスクリプト）====================

    private static void BuildCommZone(DisplayCanvas root, HudDesignStyle style)
    {
        DisplayElement anchor = root.AddAnchoredBox(UiAnchor.MiddleLeft, marginX: CommLeftPx);

        switch (style)
        {
            case HudDesignStyle.Hybrid:
            {
                // 極薄スモーク＋左 2px 鋼線で明るい EZ 壁でも確実に読める無線ログ
                DisplayElement col = anchor.AddColumn()
                    .Background(new Color(0.045f, 0.060f, 0.075f, 0.36f))
                    .LeftAccentBorder(2f, UiColors.UnitBlue.WithAlpha(0.75f))
                    .Padding(7f, 14f, 8f, 12f)
                    .MinMaxWidth(340f, 520f);

                col.AddLabel("CH-01  通信ログ", 13.5f, UiColors.UnitBlue, FontType.RobotoMonoBold, FontStyle.Bold, wrap: false)
                    .WithLetterSpacing(0.6f)
                    .WithShadow();
                col.AddLabel("司令部: HCZ 西側で未確認個体を検知。", 17.5f, UiColors.InkPrimary, FontType.Default)
                    .WithMargin(top: 4f)
                    .WithShadow(0f, 1.5f, 3f);
                col.AddLabel("ALPHA-02: 了解、重収容区画へ移動中。", 17f, UiColors.InkSecondary, FontType.Default)
                    .WithMargin(top: 3f)
                    .WithShadow(0f, 1.5f, 3f);
                break;
            }

            case HudDesignStyle.Native:
            {
                DisplayElement col = anchor.AddColumn()
                    .LeftAccentBorder(2f, UiColors.SteelHairline)
                    .Padding(0f, 0f, 0f, 12f)
                    .MinMaxWidth(340f, 520f);

                col.AddLabel("CH-01  FOUNDATION COMMS", 13.5f, UiColors.UnitBlue, FontType.RobotoMonoRegular, wrap: false)
                    .WithLetterSpacing(0.8f)
                    .WithShadow();
                col.AddLabel("司令部: HCZ 西側で未確認個体を検知。", 17.5f, UiColors.InkPrimary, FontType.Default)
                    .WithMargin(top: 4f)
                    .WithShadow(0f, 1.5f, 3f);
                col.AddLabel("ALPHA-02: 了解、重収容区画へ移動中。", 17f, UiColors.InkSecondary, FontType.Default)
                    .WithMargin(top: 3f)
                    .WithShadow(0f, 1.5f, 3f);
                break;
            }

            case HudDesignStyle.Diegetic:
            {
                DisplayElement col = anchor.AddColumn().MinMaxWidth(340f, 520f);
                col.AddLabel("[CH-01] 司令部: HCZ 西側で未確認個体を検知。", 17.5f, UiColors.InkPrimary, FontType.Default)
                    .WithShadow(0f, 2f, 4f);
                col.AddLabel("[CH-01] ALPHA-02: 了解、重収容区画へ移動中。", 17f, UiColors.InkSecondary, FontType.Default)
                    .WithMargin(top: 3f)
                    .WithShadow(0f, 2f, 4f);
                break;
            }

            case HudDesignStyle.Terminal:
            {
                DisplayElement box = anchor.AddColumn()
                    .Background(UiColors.PlateDim)
                    .HorizontalRuleBorders(1f, UiColors.SteelSubtle, 1f, UiColors.SteelSubtle)
                    .Padding(8f, 14f, 9f, 14f)
                    .MinMaxWidth(390f, 540f);

                box.AddLabel("RADIO LOG  //  442.80 MHz", 13.5f, UiColors.InkMuted, FontType.RobotoMonoRegular, wrap: false);
                box.AddLabel("04:11  司令部 > HCZ 西側で未確認個体を検知", 16.5f, UiColors.InkPrimary, FontType.RobotoMonoRegular)
                    .WithMargin(top: 4f);
                box.AddLabel("04:12  ALPHA-02 > 了解、重収容区画へ移動中", 16.5f, UiColors.InkSecondary, FontType.RobotoMonoRegular)
                    .WithMargin(top: 3f);
                break;
            }
        }
    }

    // ==================== 5. INTERACT（中央レティクル下）====================

    private static void BuildInteractZone(DisplayCanvas root, HudDesignStyle style)
    {
        DisplayElement anchor = root.AddAnchoredBox(UiAnchor.BottomCenter, marginX: 0f, marginY: InteractBottomPx);

        switch (style)
        {
            case HudDesignStyle.Hybrid:
            case HudDesignStyle.Native:
            {
                // Native な鋭角 [E] キートップ（34px）＋ Diegetic な無枠テキスト
                DisplayElement row = anchor.AddRow(Align.Center);
                row.AddKeycap("E", 34f).Margin(0f, 12f, 0f, 0f);
                row.AddLabel("地下リフトを呼び出す", 21.5f, UiColors.InkPrimary, FontType.Default, wrap: false)
                    .WithShadow(0f, 2f, 4f);
                anchor.AddLabel("権限レベル: 警備以上", 15.5f, UiColors.InkSecondary, FontType.Default, align: TextAnchor.UpperCenter, wrap: false)
                    .WithMargin(top: 4f)
                    .WithShadow(0f, 1.5f, 3f);
                break;
            }

            case HudDesignStyle.Diegetic:
            {
                anchor.AddLabel("[E]  地下リフトを呼び出す", 21f, UiColors.InkPrimary, FontType.RobotoBold, FontStyle.Bold, TextAnchor.UpperCenter, wrap: false)
                    .WithShadow(0f, 2f, 4f);
                anchor.AddLabel("警備権限が必要", 15f, UiColors.InkMuted, FontType.Default, align: TextAnchor.UpperCenter, wrap: false)
                    .WithMargin(top: 3f)
                    .WithShadow();
                break;
            }

            case HudDesignStyle.Terminal:
            {
                DisplayElement bar = anchor.AddRow(Align.Center)
                    .Background(UiColors.PlateDim)
                    .HorizontalRuleBorders(1f, UiColors.SteelHairline, 1f, UiColors.SteelHairline)
                    .Padding(8f, 18f);
                bar.AddKeycap("E", 32f, UiColors.UnitBlue).Margin(0f, 12f, 0f, 0f);
                DisplayElement col = bar.AddColumn();
                col.AddLabel("地下リフトを呼び出す", 19f, UiColors.InkPrimary, FontType.Default, wrap: false);
                col.AddLabel("REQ // SECURITY CLEARANCE", 13.5f, UiColors.InkMuted, FontType.RobotoMonoRegular, wrap: false);
                break;
            }
        }
    }

    // ==================== 6. TOAST（ShowHint 代替）====================

    private static void BuildToastZone(DisplayCanvas root, HudDesignStyle style)
    {
        ToastTheme theme = style switch
        {
            HudDesignStyle.Hybrid => ToastTheme.Hybrid,
            HudDesignStyle.Native => ToastTheme.Native,
            HudDesignStyle.Diegetic => ToastTheme.Diegetic,
            HudDesignStyle.Terminal => ToastTheme.Terminal,
            _ => ToastTheme.Hybrid,
        };

        SlafightDisplayKit.BuildToastCard(
            root,
            "SCP-173 を再収容しました",
            "機動部隊による収容手順が正常に完了しました。",
            theme,
            UiColors.UnitBlue);
    }

    // ==================== 7. MENU（右中・アビリティ／操作スロット）====================

    private static void BuildMenuZone(DisplayCanvas root, HudDesignStyle style)
    {
        DisplayElement anchor = root.AddAnchoredBox(UiAnchor.MiddleRight, marginX: MenuRightPx);

        switch (style)
        {
            case HudDesignStyle.Hybrid:
            case HudDesignStyle.Native:
            {
                AddAbilityStrip(anchor, "F", "タクティカル・スキャン", 1.0f, UiColors.UnitBlue, ready: true);
                AddAbilityStrip(anchor, "G", "無線暗号化切替", 0.45f, UiColors.AlertAmber, ready: false);
                AddAbilityStrip(anchor, "H", "緊急ビーコン", 0.0f, UiColors.InkMuted, ready: false);
                break;
            }

            case HudDesignStyle.Diegetic:
            {
                AddAbilityTextOnly(anchor, "F", "タクティカル・スキャン", "READY", UiColors.UnitBlue);
                AddAbilityTextOnly(anchor, "G", "無線暗号化切替", "12s", UiColors.AlertAmber);
                AddAbilityTextOnly(anchor, "H", "緊急ビーコン", "LOCKED", UiColors.InkMuted);
                break;
            }

            case HudDesignStyle.Terminal:
            {
                DisplayElement rack = anchor.AddColumn(Align.FlexEnd)
                    .Background(UiColors.PlateDim)
                    .Border(1f, UiColors.SteelSubtle)
                    .Padding(10f, 14f);
                rack.AddLabel("ABILITIES", 13.5f, UiColors.InkMuted, FontType.RobotoMonoRegular, align: TextAnchor.MiddleRight, wrap: false);
                rack.AddDivider(UiColors.SteelSubtle, 1f, 6f);
                AddAbilityTextOnly(rack, "F", "スキャン", "100%", UiColors.UnitBlue);
                AddAbilityTextOnly(rack, "G", "暗号化", " 45%", UiColors.AlertAmber);
                AddAbilityTextOnly(rack, "H", "ビーコン", "  0%", UiColors.InkMuted);
                break;
            }
        }
    }

    private static void AddAbilityStrip(DisplayElement parent, string key, string label, float charge01, Color accent, bool ready)
    {
        DisplayElement slot = parent.AddColumn(Align.FlexEnd)
            .Background(new Color(0.051f, 0.067f, 0.082f, 0.48f))
            .RightAccentBorder(3f, ready ? accent : UiColors.SteelSubtle)
            .Padding(6f, 12f, 6f, 14f)
            .Margin(0f, 0f, 7f, 0f);

        DisplayElement row = slot.AddRow(Align.Center, Justify.FlexEnd);
        row.AddLabel(label, 17.5f, ready ? UiColors.InkPrimary : UiColors.InkSecondary, FontType.Default, wrap: false).WithShadow();
        row.AddLabel($"  [{key}]", 16.5f, ready ? accent : UiColors.InkMuted, FontType.RobotoMonoBold, FontStyle.Bold, wrap: false);
        slot.AddProgressBar(charge01, accent, widthPx: 190f, heightPx: 3f).Margin(5f, 0f, 0f, 0f);
    }

    private static void AddAbilityTextOnly(DisplayElement parent, string key, string label, string state, Color stateColor)
    {
        DisplayElement row = parent.AddRow(Align.Center, Justify.FlexEnd);
        row.Margin(3f, 0f, 3f, 0f);
        row.AddLabel(label, 17f, UiColors.InkPrimary, FontType.Default, wrap: false).WithMargin(right: 10f).WithShadow(0f, 1.5f, 3f);
        row.AddLabel(state, 15.5f, stateColor, FontType.RobotoMonoRegular, wrap: false).WithMargin(right: 8f).WithShadow();
        row.AddLabel($"[{key}]", 16f, UiColors.InkSecondary, FontType.RobotoMonoBold, FontStyle.Bold, wrap: false).WithShadow();
    }

    // ==================== 8. FOOTER（最下部・極小透かし）====================

    private static void BuildFooterZone(DisplayCanvas root, HudDesignStyle style)
    {
        DisplayElement anchor = root.AddAnchoredBox(UiAnchor.BottomCenter, marginX: 0f, marginY: FooterBottomPx);

        switch (style)
        {
            case HudDesignStyle.Hybrid:
            case HudDesignStyle.Native:
                anchor.AddLabel("SHARP SERVER  //  BETA", 14.5f, UiColors.InkWatermark, FontType.RobotoMonoRegular, align: TextAnchor.MiddleCenter, wrap: false)
                    .WithLetterSpacing(1.8f)
                    .WithShadow(0f, 1.5f, 3f, UiColors.ShadowSoft);
                break;

            case HudDesignStyle.Diegetic:
                anchor.AddLabel("SHARP SERVER", 14f, UiColors.InkWatermark.WithAlpha(0.45f), FontType.RobotoMonoRegular, align: TextAnchor.MiddleCenter, wrap: false)
                    .WithLetterSpacing(2.2f);
                break;

            case HudDesignStyle.Terminal:
                anchor.AddLabel("—  SHARP SERVER  //  SITE-02  —", 14.5f, UiColors.InkMuted, FontType.RobotoMonoRegular, align: TextAnchor.MiddleCenter, wrap: false)
                    .WithLetterSpacing(1.4f)
                    .WithShadow(0f, 1.5f, 3f, UiColors.ShadowSoft);
                break;
        }
    }
}
