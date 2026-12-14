using global::DisplayKit.Elements;

namespace Slafight_Plugin_EXILED.API.Features.DisplayKit;

/// <summary>
/// 各 HUD テーマが 1 スロットを構築した際に返す操作ハンドル束です。
/// <see cref="HudBackend"/> がこのハンドルへ自動でスライド／フェード／カウントダウン／パルス等のモーションを適用します。
/// </summary>
public readonly struct HudSlotVisuals
{
    public HudSlotVisuals(
        DisplayElement? motionRoot,
        DisplayElement? accentElement = null,
        DisplayElement? progressFill = null,
        DisplayElement? timerBar = null,
        float entranceOffsetX = 0f,
        float entranceOffsetY = 0f,
        float entranceDuration = 0.26f)
    {
        MotionRoot = motionRoot;
        AccentElement = accentElement;
        ProgressFill = progressFill;
        TimerBar = timerBar;
        EntranceOffsetX = entranceOffsetX;
        EntranceOffsetY = entranceOffsetY;
        EntranceDuration = entranceDuration;
    }

    /// <summary>入場・退場アニメーション（Translate / Opacity / Scale）を適用するルート要素。</summary>
    public DisplayElement? MotionRoot { get; }

    /// <summary>非常時パルスや Ready フラッシュを適用するアクセント要素（縦棒・ライン等）。</summary>
    public DisplayElement? AccentElement { get; }

    /// <summary>滑らかに補間する進捗バーの塗り要素（アビリティ CD・ゲージ等）。</summary>
    public DisplayElement? ProgressFill { get; }

    /// <summary>時間経過で 100% → 0% に縮むカウントダウンバー（トースト等）。</summary>
    public DisplayElement? TimerBar { get; }

    public float EntranceOffsetX { get; }
    public float EntranceOffsetY { get; }
    public float EntranceDuration { get; }
}

/// <summary>
/// 差し替え可能な HUD テーマの共通コントラクトです。
/// 新しい見た目を追加したい場合はこのインターフェースを実装して <see cref="HudBackend.RegisterTheme"/> するだけで
/// 全プレイヤー・全ゾーンへライブ切替できます。
/// </summary>
public interface IHudTheme
{
    string Id { get; }
    string DisplayName { get; }
    string Description { get; }

    HudSlotVisuals BuildRole(DisplayCanvas root, RoleHudState state);
    HudSlotVisuals BuildSquad(DisplayCanvas root, SquadHudState state);
    HudSlotVisuals BuildEvent(DisplayCanvas root, EventHudState state);
    HudSlotVisuals BuildComm(DisplayCanvas root, CommHudState state);
    HudSlotVisuals BuildInteract(DisplayCanvas root, InteractHudState state);
    HudSlotVisuals BuildAbility(DisplayCanvas root, AbilityHudState state);
    HudSlotVisuals BuildFooter(DisplayCanvas root, FooterHudState state);
    HudSlotVisuals BuildToast(DisplayCanvas root, ToastHudPayload toast);
}
