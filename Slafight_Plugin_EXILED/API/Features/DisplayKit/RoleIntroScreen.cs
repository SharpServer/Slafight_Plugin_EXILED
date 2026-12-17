using System.Collections.Generic;
using global::DisplayKit.Elements;
using global::DisplayKit.Enums;
using Exiled.API.Features;
using MEC;
using PlayerRoles.FirstPersonControl.Spawnpoints.SpawnSequences.NtfHelicopter;
using Slafight_Plugin_EXILED.API.Core.Structs;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;
using UnityEngine.UIElements;

namespace Slafight_Plugin_EXILED.API.Features.DisplayKit;

/// <summary>
/// バニラの役職紹介 (<c>StartScreen</c>) と同じ配置・同じ時間割で、<see cref="RoleIntro"/> を出します。
/// </summary>
/// <remarks>
/// 位置・文字サイズ・時間割は、SCP:SL 15.0 クライアントの Facility シーンにある <c>Player Canvas/Blackplate</c> の値です。
/// 消え方は、クライアント設定「Role Intro Animation」が Fast のときのものです。
/// </remarks>
public static class RoleIntroScreen
{
    private const string SlotId = "screen.role_intro";

    // バニラの座標は 1920x1080 の中心が原点で、上が正。
    private const float HeaderOffset = 211f;
    private const float NameOffset = 76.5f;
    private const float DescriptionTop = 42.4f;

    /// <summary>バニラは 1077。日本語は語の途中で折れて句点だけが残りやすいので、広めに取る。</summary>
    private const float DescriptionWidth = 1400f;

    /// <summary>見出しと役職名がはっきり見えている秒数です。以後はバニラの設定「Fast」と同じ速さで消える。</summary>
    private const float TitleHold = 2f;

    /// <summary>説明が見えている秒数です。バニラは役職名と一緒に消えるが、独自役職の説明は初めて読む人が多いので少し残す。</summary>
    private const float DescriptionHold = 4f;

    /// <summary>黒背景が明けるまでの秒数です。文字が広がりきる前に、もう周りが見えている。</summary>
    private const float BlackoutFade = 0.2f;

    /// <summary>ヘリから降りた人だけ、バニラの紹介を片付け終えるまで黒背景を保つ秒数です。</summary>
    private const float RappellingBlackout = 0.25f;

    /// <summary>
    /// 役職紹介を出します。相手が画面を受け取れないときは false です。
    /// </summary>
    public static bool Show(Player player, RoleIntro intro) =>
        TimedScreen.Show(player, SlotId, (root, timeline) => Build(root, timeline, intro), () => PlayBell(player, intro));

    /// <summary>
    /// ヘリからの降下が終わるのを待って役職紹介を出します。
    /// </summary>
    /// <remarks>
    /// 降下が終わるとクライアントは自分で <c>StartScreen.Show</c> を呼び、土台役職の紹介とベルを出す。サーバーからは止められない。
    /// こちらの黒背景で隠しているあいだに、本人の役職を紹介なしで送り直して片付けさせる。
    /// 降下の終わりより先に届くと片付かないので、すぐには送らない。
    /// </remarks>
    public static IEnumerator<float> ShowAfterRappelling(Player player, Rappelling rappelling, RoleIntro intro)
    {
        while (rappelling != null && rappelling.IsEnabled)
            yield return Timing.WaitForOneFrame;

        if (!TimedScreen.Show(player, SlotId, (root, timeline) => Build(root, timeline, intro, RappellingBlackout)))
            yield break;

        yield return Timing.WaitForSeconds(RappellingBlackout * 0.8f);
        player.SetAppearance(player.Role.Type, [player], showIntroScreen: false);
    }

    /// <summary>出している役職紹介を、音ごと止めます。</summary>
    public static void Hide(Player player)
    {
        if (TimedScreen.Hide(player, SlotId))
            SpeakerApi.TryDestroy(SpeakerName(player));
    }

    internal static void Build(DisplayCanvas root, ScreenTimeline timeline, RoleIntro intro, float blackout = 0f)
    {
        DisplayElement blackplate = root.AddAnchoredBox(UiAnchor.MiddleCenter).Background(Color.black);
        timeline.Opacity(blackplate, (blackout, 1f), (blackout + BlackoutFade, 0f));

        DisplayElement info = AddCenterLine(root);
        timeline
            .Animate(
                t =>
                {
                    float scale = t * (1f + t - t * t);
                    info.Transform.Scale = new Scale(new Vector2(scale, scale));
                },
                0.01f,
                (0f, 0f),
                (0.3f, 1f))
            .Opacity(info, (0f, 0f), (0.2f, 1f), (TitleHold, 1f), (2.79f, 0.19f), (5.31f, 0.18f), (6.49f, 0f));

        List<DisplayElement> outlines = [];
        AddTitle(info, intro.Header, Color.white, HeaderOffset, maxFontSize: 55f, maxHeight: 101f, outlines);
        AddTitle(info, intro.Name, intro.Color.ReadableOnDark(), NameOffset, maxFontSize: 150f, maxHeight: 203f, outlines);

        foreach (DisplayElement outline in outlines)
            timeline.Opacity(outline, (TitleHold, 1f), (TitleHold + 0.2f, 0f));

        if (string.IsNullOrWhiteSpace(intro.Description))
            return;

        DisplayElement description = AddCentered(AddCenterLine(root), DescriptionTop);
        description.AddLabel(intro.Description, 28f, Color.white, FontType.RobotoBold, align: TextAnchor.UpperCenter)
            .WithWidth(DescriptionWidth)
            .WithShadow(0f, 1f, 2f);
        timeline.Opacity(description, (0.9f, 0f), (1.5f, 1f), (DescriptionHold, 1f), (DescriptionHold + 0.8f, 0f));
    }

    /// <summary>画面中央に置く、幅だけの要素です。文字の位置と拡大の軸になります。</summary>
    private static DisplayElement AddCenterLine(DisplayCanvas root)
    {
        DisplayElement line = root.AddElement();
        line.Position.Position = Position.Absolute;
        line.Position.Top = Length.Percent(50f);
        line.Position.Left = Length.Pixels(0f);
        line.Position.Right = Length.Pixels(0f);
        line.HeightPx(0f);
        return line;
    }

    private static void AddTitle(
        DisplayElement info, string text, Color color, float offset, float maxFontSize, float maxHeight, List<DisplayElement> outlines)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;

        DisplayElement line = AddCentered(info, -offset - maxHeight / 2f);
        line.HeightPx(maxHeight);
        line.AddVanillaTitle(text, color, maxFontSize, maxHeight: maxHeight, outlines: outlines);
    }

    private static DisplayElement AddCentered(DisplayElement info, float top)
    {
        DisplayElement line = info.AddColumn(Align.Center, Justify.Center);
        line.Position.Position = Position.Absolute;
        line.Position.Top = Length.Pixels(top);
        line.Position.Left = Length.Pixels(0f);
        line.Position.Right = Length.Pixels(0f);
        return line;
    }

    /// <remarks>
    /// クライアントは、カメラから <c>MaxDistance</c> より離れたスピーカーの音を、2D でも届いた端から捨てる。
    /// スポーン直後はカメラがまだ前の場所にいて鐘の山場が消えるので、どこにいても届く距離にする。
    /// </remarks>
    private static void PlayBell(Player player, RoleIntro intro)
    {
        if (intro.Sound is not { Length: > 0 })
            return;

        SpeakerApi.TryDestroy(SpeakerName(player));
        SpeakerApi.Play(
            intro.Sound,
            SpeakerName(player),
            Vector3.zero,
            destroyOnEnd: true,
            maxDistance: 99999f,
            loadClip: false,
            volume: intro.Volume,
            listeners: listener => listener == player,
            lead: 0.3f);
    }

    private static string SpeakerName(Player player) => $"RoleIntro_{player.GetNetId()}";
}
