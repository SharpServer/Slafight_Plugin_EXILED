#nullable enable
using System.Collections.Generic;
using Exiled.API.Features;
using global::DisplayKit.Elements;
using global::DisplayKit.Enums;
using HintServiceMeow.Core.Enum;
using HintServiceMeow.Core.Extension;
using HintServiceMeow.Core.Models.Hints;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.API.Features.DisplayKit;
using UnityEngine;
using UnityEngine.UIElements;

namespace Slafight_Plugin_EXILED.CustomRoles.SCPs;

/// <summary>
/// SCP-173 を見ている人の画面下に出す、目の乾きの細いゲージです。上の 3 つの印は、いま目を開けて見ている人数です。
/// </summary>
public sealed class Scp173EyeGauge
{
    private const float BottomMargin = 286f; // インタラクト表示 (340px) とトースト (176px) の間
    private const float Width = 132f;
    private const float FadePerSecond = 5f;

    private static readonly HashSet<string> Taught = [];

    private readonly Player viewer;
    private readonly string slotId;
    private readonly DisplayElement[] marks = new DisplayElement[Scp173Gaze.HoldCount];

    private DisplayElement? panel;
    private DisplayElement? fill;
    private bool constructed;
    private float opacity;
    private (float Width, Color Color, int Open, bool Held, float Opacity)? shown;

    public Scp173EyeGauge(Player viewer, uint statueId)
    {
        this.viewer = viewer;
        slotId = $"scp173.eyes.{statueId}";

        DisplayCanvas? canvas = SlafightDisplayKit.Mount(viewer, slotId, DisplayLayer.Hud, Build);
        if (canvas != null)
            canvas.OnPlayerCanvasConstructed += _ => constructed = true;
    }

    public void Update(float moisture, int open, int count, bool watching, float elapsed)
    {
        // DisplayKit は、クライアントが画面を作り終える前の変更を捨てる。
        if (!constructed || panel == null || fill == null)
            return;

        opacity = Mathf.MoveTowards(opacity, watching ? 1f : 0f, elapsed * FadePerSecond);

        bool held = count >= Scp173Gaze.HoldCount;
        Color color = moisture > Scp173Gaze.CatchesBelow ? UiColors.InkPrimary
            : moisture > 0.2f ? UiColors.AlertAmber
            : UiColors.AlertCrimson;
        var next = (Mathf.Round(moisture * Width), color, open, held, opacity);
        if (next == shown)
            return;

        shown = next;
        panel.Display.Opacity = opacity;
        fill.Size.Width = Length.Pixels(next.Item1);
        fill.Background.Color = color;

        for (int i = 0; i < marks.Length; i++)
            marks[i].Background.Color = i >= open ? UiColors.TrackEmpty : held ? UiColors.StatusSage : UiColors.InkPrimary;

        if (count == 2)
            TeachKey();
    }

    public void Dispose() => SlafightDisplayKit.Unmount(viewer, slotId);

    private void Build(DisplayCanvas root)
    {
        panel = root.AddAnchoredBox(UiAnchor.BottomCenter, marginX: 0f, marginY: BottomMargin)
            .AddColumn(Align.Center)
            .Opacity(0f);

        DisplayElement row = panel.AddRow();
        for (int i = 0; i < marks.Length; i++)
            marks[i] = row.AddElement().SizePx(14f, 3f).Margin(0f, 3f, 6f, 3f).Background(UiColors.TrackEmpty);

        DisplayElement track = panel.AddElement().SizePx(Width, 3f).Background(UiColors.TrackEmpty);
        track.Align.AlignItems = Align.Center;
        fill = track.AddElement().SizePx(Width, 3f).Background(UiColors.InkPrimary);

        panel.AddLabel("瞬き", 14f, UiColors.InkSecondary, FontType.Default, wrap: false)
            .WithMargin(top: 5f)
            .WithShadow();
    }

    /// <summary>2 人で見ているときだけ手動の瞬きが効くので、その場面で一度だけ教えます。</summary>
    private void TeachKey()
    {
        if (!Taught.Add(viewer.UserId))
            return;

        ServerSpecificUserSettings.KeybindHintContent hint = ServerSpecificUserSettings.BuildKeybindUsageHint(
            viewer,
            ServerSpecifics.BlinkKeybindSettingId,
            "瞬きできます。2人なら、黄色くなる前に交互に瞬きすれば SCP-173 を止められます");

        viewer.GetPlayerDisplay().ShowHint(
            new HintServiceMeow.Core.Models.Hints.Hint
            {
                Alignment = HintAlignment.Center,
                YCoordinate = 700,
                FontSize = 22,
                Text = hint.Text,
                Parameters = hint.Parameters,
            },
            6f);
    }
}
