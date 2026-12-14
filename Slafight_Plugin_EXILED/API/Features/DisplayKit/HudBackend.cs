using System;
using System.Collections.Generic;
using Exiled.API.Features;
using Exiled.Events.EventArgs.Player;
using global::DisplayKit.Elements;
using MEC;
using ProjectMER.Features.DisplayKit;
using ProjectMER.Patches;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;

using PlayerHandlers = Exiled.Events.Handlers.Player;
using ServerHandlers = Exiled.Events.Handlers.Server;

namespace Slafight_Plugin_EXILED.API.Features.DisplayKit;

/// <summary>
/// Slafight の全 HUD 描画を統合管理する差し替え可能バックエンドフレームワークです。
/// <para>
/// ゲームプレイ側（<c>PlayerHUD</c> / <c>InteractableHints</c> / <c>CommunicationApi</c> 等）は
/// 型付き状態 DTO だけを投入し、見た目（<see cref="IHudTheme"/> または Unity / ProjectMER 製
/// <c>.dkui.json</c> テンプレート）とマイクロアニメーションは本バックエンドが一元適用します。
/// </para>
/// </summary>
public sealed class HudBackend : EventHandlerBase
{
    private const string LiveSlotPrefix = "live.";

    private static readonly Dictionary<string, IHudTheme> Themes = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<uint, PlayerHudSession> Sessions = new();
    private static int roundGeneration;

    static HudBackend()
    {
        foreach (IHudTheme theme in BuiltInHudThemes.All)
            Themes[theme.Id] = theme;
    }

    /// <summary>
    /// <c>true</c> のとき、<c>PlayerHUD</c> / <c>InteractableHints</c> / <c>CommunicationApi</c> は
    /// 公式 DisplayKit（<see cref="HudBackend"/>）で描画し、重複する HSM ヒントを抑止します。
    /// </summary>
    public static bool UseDisplayKitPrimary { get; set; } = true;

    /// <summary>サーバー既定の HUD テーマ ID です。</summary>
    public static string DefaultThemeId { get; private set; } = BuiltInHudThemes.Hybrid.Id;

    public static IReadOnlyCollection<IHudTheme> RegisteredThemes => Themes.Values;

    public override void RegisterEvents()
    {
        PlayerHandlers.Left += OnPlayerLeft;
        ServerHandlers.RestartingRound += OnRestartingRound;
        base.RegisterEvents();
    }

    public override void UnregisterEvents()
    {
        PlayerHandlers.Left -= OnPlayerLeft;
        ServerHandlers.RestartingRound -= OnRestartingRound;
        ClearAll();
        base.UnregisterEvents();
    }

    protected override void OnDisposed()
    {
        ClearAll();
        base.OnDisposed();
    }

    // ==================== テーマ・テンプレート差し替え API ====================

    /// <summary>カスタム <see cref="IHudTheme"/> を登録します（既存 ID は上書き）。</summary>
    public static void RegisterTheme(IHudTheme theme)
    {
        if (theme == null || string.IsNullOrWhiteSpace(theme.Id))
            return;

        Themes[theme.Id] = theme;
    }

    public static bool TryGetTheme(string id, out IHudTheme theme) =>
        Themes.TryGetValue(id ?? string.Empty, out theme);

    public static IHudTheme GetThemeFor(Player? player)
    {
        if (player != null)
        {
            uint netId = player.GetNetId();
            if (netId != 0 &&
                Sessions.TryGetValue(netId, out PlayerHudSession session) &&
                !string.IsNullOrEmpty(session.ThemeIdOverride) &&
                Themes.TryGetValue(session.ThemeIdOverride!, out IHudTheme custom))
            {
                return custom;
            }
        }

        return Themes.TryGetValue(DefaultThemeId, out IHudTheme def) ? def : BuiltInHudThemes.Hybrid;
    }

    /// <summary>サーバー既定テーマを切り替え、個別上書きしていない全プレイヤーの HUD を即時再描画します。</summary>
    public static bool SetDefaultTheme(string themeId)
    {
        if (!Themes.TryGetValue(themeId, out IHudTheme theme))
            return false;

        DefaultThemeId = theme.Id;
        foreach (Player p in Player.List)
        {
            if (p == null || !p.IsSafePlayer())
                continue;

            uint netId = p.GetNetId();
            if (netId != 0 && Sessions.TryGetValue(netId, out PlayerHudSession s) && !string.IsNullOrEmpty(s.ThemeIdOverride))
                continue;

            RefreshAllZones(p, animateEntrance: true);
        }

        return true;
    }

    /// <summary>特定プレイヤーの HUD テーマを即座に差し替えます。</summary>
    public static bool SetPlayerTheme(Player? player, string themeId)
    {
        if (!TryGetSession(player, create: true, out PlayerHudSession session) ||
            !Themes.TryGetValue(themeId, out IHudTheme theme))
            return false;

        session.ThemeIdOverride = theme.Id;
        RefreshAllZones(player!, animateEntrance: true);
        return true;
    }

    /// <summary>
    /// 指定ゾーンのレンダラーを Unity / ProjectMER の <c>.dkui.json</c> テンプレートへ差し替えます。
    /// ライブのゲームプレイデータがそのまま該当テンプレート内の <c>id</c> / <c>{placeholder}</c> に流し込まれます。
    /// </summary>
    public static bool SetZoneTemplate(Player? player, HudZone zone, string templateName, out string? error)
    {
        if (!TryGetSession(player, create: true, out PlayerHudSession session))
        {
            error = "対象プレイヤーが ReadyClient ではありません。";
            return false;
        }

        DisplayKitDocument? doc = DisplayKitLayoutManager.LoadDocument(templateName, out error);
        if (doc == null)
            return false;

        session.ZoneTemplateOverrides[zone] = templateName;
        RefreshZone(player!, session, zone, animateEntrance: true);
        return true;
    }

    public static bool ClearZoneTemplate(Player? player, HudZone zone)
    {
        if (!TryGetSession(player, create: false, out PlayerHudSession session))
            return false;

        bool removed = session.ZoneTemplateOverrides.Remove(zone);
        if (removed && player != null)
        {
            DisplayKitLayoutManager.UnmountForPlayer(player.ReferenceHub, LiveSlot(zone));
            RefreshZone(player, session, zone, animateEntrance: true);
        }

        return removed;
    }

    /// <summary>DisplayKit プライマリ ↔ 旧 HSM モードをライブ切替します。</summary>
    public static void SetDisplayKitPrimary(bool enabled)
    {
        if (UseDisplayKitPrimary == enabled)
            return;

        UseDisplayKitPrimary = enabled;
        if (!enabled)
        {
            ClearAllLiveCanvases();
        }
        else
        {
            foreach (Player p in Player.List)
            {
                if (p != null && p.IsSafePlayer())
                    RefreshAllZones(p, animateEntrance: true);
            }
        }
    }

    // ==================== ライブ状態更新エントリ ====================

    public static void SetRole(Player? player, RoleHudState state)
    {
        if (!TryGetSession(player, create: true, out PlayerHudSession session))
            return;

        RoleHudState? prev = session.Role;
        if (state.Equals(prev))
            return;

        bool majorChange = state.IsMajorIdentityChanged(prev);
        session.Role = state;
        if (UseDisplayKitPrimary)
            RenderRole(player!, session, animate: majorChange);
    }

    public static void SetSquad(Player? player, SquadHudState state)
    {
        if (!TryGetSession(player, create: true, out PlayerHudSession session))
            return;

        SquadHudState? prev = session.Squad;
        if (state.Equals(prev))
            return;

        bool firstShow = prev == null || !prev.IsVisible;
        session.Squad = state;
        if (UseDisplayKitPrimary)
            RenderSquad(player!, session, animate: firstShow);
    }

    public static void SetEvent(Player? player, EventHudState state)
    {
        if (!TryGetSession(player, create: true, out PlayerHudSession session))
            return;

        EventHudState? prev = session.Event;
        if (state.Equals(prev))
            return;

        bool changedText = prev == null || !string.Equals(prev.EventText, state.EventText, StringComparison.Ordinal);
        session.Event = state;
        if (UseDisplayKitPrimary)
            RenderEvent(player!, session, animate: changedText);
    }

    public static void SetComm(Player? player, CommHudState state)
    {
        if (!TryGetSession(player, create: true, out PlayerHudSession session))
            return;

        CommHudState? prev = session.Comm;
        if (state.Equals(prev))
            return;

        bool newArrival = state.HasNewTopLineComparedTo(prev);
        session.Comm = state;
        if (UseDisplayKitPrimary)
            RenderComm(player!, session, animate: newArrival);
    }

    public static void SetInteract(Player? player, InteractHudState state)
    {
        if (!TryGetSession(player, create: true, out PlayerHudSession session))
            return;

        InteractHudState? prev = session.Interact;
        if (state.Equals(prev))
            return;

        bool wasVisible = prev != null && prev.IsVisible;
        session.Interact = state;
        if (UseDisplayKitPrimary)
            RenderInteract(player!, session, wasVisible);
    }

    public static void SetAbility(Player? player, AbilityHudState state)
    {
        if (!TryGetSession(player, create: true, out PlayerHudSession session))
            return;

        AbilityHudState? prev = session.Ability;
        if (state.Equals(prev))
            return;

        bool major = prev == null || !prev.IsVisible || prev.ActiveIndex != state.ActiveIndex || prev.Slots.Count != state.Slots.Count;
        float prevCharge = GetActiveCharge(prev);
        bool becameReady = prev != null && prev.IsVisible && !IsActiveReady(prev) && IsActiveReady(state);

        session.Ability = state;
        if (UseDisplayKitPrimary)
            RenderAbility(player!, session, animateEntrance: major, prevCharge01: prevCharge, becameReady: becameReady);
    }

    public static void SetFooter(Player? player, FooterHudState state)
    {
        if (!TryGetSession(player, create: true, out PlayerHudSession session))
            return;

        if (state.Equals(session.Footer))
            return;

        session.Footer = state;
        if (UseDisplayKitPrimary)
            RenderFooter(player!, session);
    }

    /// <summary>アニメーション（スライドイン＋カウントダウンバー縮小＋フェードアウト）付きのライブ通知を表示します。</summary>
    public static void ShowToast(Player? player, ToastHudPayload payload, string slotSuffix = "primary")
    {
        if (!TryGetSession(player, create: true, out PlayerHudSession session))
            return;

        string slotId = LiveSlotPrefix + "toast." + slotSuffix;
        string animBase = AnimKey(session.NetId, slotId);
        DisplayKitAnimator.CancelPrefix(animBase);

        IHudTheme theme = GetThemeFor(player);
        HudSlotVisuals visuals = default;
        int currentRound = roundGeneration;

        DisplayCanvas? canvas = SlafightDisplayKit.Mount(player, slotId, DisplayLayer.Toast, root =>
        {
            visuals = theme.BuildToast(root, payload);
        });

        if (canvas == null)
            return;

        int token = session.NextToastToken(slotId);
        if (visuals.MotionRoot != null)
        {
            DisplayKitAnimator.SlideFadeIn(
                animBase + ".in",
                visuals.MotionRoot,
                visuals.EntranceOffsetX,
                visuals.EntranceOffsetY,
                visuals.EntranceDuration);
        }

        if (visuals.TimerBar != null && payload.Duration > 0.25f)
            DisplayKitAnimator.AnimateCountdownBar(animBase + ".timer", visuals.TimerBar, payload.Duration);

        if (payload.Duration <= 0f)
            return;

        float fadeDuration = 0.22f;
        float waitBeforeFade = Mathf.Max(0.1f, payload.Duration - fadeDuration);
        uint targetNetId = session.NetId;

        Timing.CallDelayed(waitBeforeFade, () =>
        {
            if (currentRound != roundGeneration ||
                !Sessions.TryGetValue(targetNetId, out PlayerHudSession live) ||
                !live.IsCurrentToastToken(slotId, token))
                return;

            if (visuals.MotionRoot != null)
            {
                DisplayKitAnimator.FadeOutAndRun(animBase + ".out", visuals.MotionRoot, -8f, fadeDuration, () =>
                {
                    if (currentRound == roundGeneration &&
                        Sessions.TryGetValue(targetNetId, out PlayerHudSession after) &&
                        after.IsCurrentToastToken(slotId, token))
                    {
                        SlafightDisplayKit.Unmount(player, slotId);
                    }
                });
            }
            else
            {
                SlafightDisplayKit.Unmount(player, slotId);
            }
        });
    }

    /// <summary>各種マイクロアニメーションを即座に体感できるインタラクティブデモを再生します。</summary>
    public static void PlayAnimationDemo(Player player, string target)
    {
        if (!TryGetSession(player, create: true, out PlayerHudSession session))
            return;

        string t = (target ?? "all").ToLowerInvariant();
        if (t is "all" or "role")
        {
            session.Role = new RoleHudState(
                "MTF-E11 SERGEANT",
                "機動部隊 九尾の狐",
                "収容違反 SCP を再収容し、残存研究員を脱出させよ。",
                "装甲状態: 良好  |  無線接続: 正常",
                UiColors.UnitBlue);
            RenderRole(player, session, animate: true);
        }

        if (t is "all" or "event")
        {
            session.Event = new EventHudState("ALERT // CONTAINMENT", "重収容区画 警報発令中", isEmergency: true);
            RenderEvent(player, session, animate: true);
        }

        if (t is "all" or "comm")
        {
            session.Comm = new CommHudState("CH-01  通信ログ", [
                "[無線] 司令部: 目標確認、全隊突入を開始せよ。",
                "[近接] ALPHA-02: 了解、第 2 ゲート確保完了。",
            ]);
            RenderComm(player, session, animate: true);
        }

        if (t is "all" or "interact")
        {
            session.Interact = new InteractHudState("E", "地下リフトを呼び出す", "権限レベル: 警備以上");
            RenderInteract(player, session, wasVisible: false);
            Timing.CallDelayed(3.2f, () =>
            {
                if (player != null && player.IsSafePlayer())
                    SetInteract(player, InteractHudState.Hidden);
            });
        }

        if (t is "all" or "ability")
        {
            session.Ability = new AbilityHudState(
                [
                    new AbilitySlotState("タクティカル展開", "スモーク", "CD 4s", "2", 0.35f, false, false, true),
                    new AbilitySlotState("緊急応急処置", "", "READY", "1", 1.0f, true, false, false),
                ],
                0,
                "[F] 使用  /  [G] 切替");
            RenderAbility(player, session, animateEntrance: true, prevCharge01: 0.05f, becameReady: false);

            Timing.CallDelayed(1.2f, () =>
            {
                if (player == null || !player.IsSafePlayer() || !Sessions.TryGetValue(session.NetId, out PlayerHudSession live))
                    return;

                live.Ability = new AbilityHudState(
                    [
                        new AbilitySlotState("タクティカル展開", "スモーク", "READY", "2", 1.0f, true, false, true),
                        new AbilitySlotState("緊急応急処置", "", "READY", "1", 1.0f, true, false, false),
                    ],
                    0,
                    "[F] 使用  /  [G] 切替");
                RenderAbility(player, live, animateEntrance: false, prevCharge01: 0.35f, becameReady: true);
            });
        }

        if (t is "all" or "toast")
        {
            ShowToast(player, new ToastHudPayload(
                "SCP-173 を再収容しました",
                "カウントダウンバーとスライド・フェード演出のライブ確認中。",
                duration: 4.5f,
                accent: UiColors.UnitBlue));
        }
    }

    public static void ClearPlayerLiveHud(Player? player)
    {
        if (player == null)
            return;

        uint netId = player.GetNetId();
        if (netId == 0)
            return;

        DisplayKitAnimator.CancelPrefix($"p:{netId}:");
        foreach (HudZone zone in (HudZone[])Enum.GetValues(typeof(HudZone)))
        {
            string slot = LiveSlot(zone);
            SlafightDisplayKit.Unmount(player, slot);
            if (player.IsSafePlayer())
                DisplayKitLayoutManager.UnmountForPlayer(player.ReferenceHub, slot);
        }

        SlafightDisplayKit.ClearLayer(player, DisplayLayer.Toast);
    }

    public static void RefreshAllZones(Player player, bool animateEntrance = false)
    {
        if (!TryGetSession(player, create: false, out PlayerHudSession session))
            return;

        foreach (HudZone zone in (HudZone[])Enum.GetValues(typeof(HudZone)))
            RefreshZone(player, session, zone, animateEntrance);
    }

    // ==================== 内部レンダリング ====================

    private static void RefreshZone(Player player, PlayerHudSession session, HudZone zone, bool animateEntrance)
    {
        switch (zone)
        {
            case HudZone.Role: RenderRole(player, session, animateEntrance); break;
            case HudZone.Squad: RenderSquad(player, session, animateEntrance); break;
            case HudZone.Event: RenderEvent(player, session, animateEntrance); break;
            case HudZone.Comm: RenderComm(player, session, animateEntrance); break;
            case HudZone.Interact: RenderInteract(player, session, wasVisible: !animateEntrance); break;
            case HudZone.Menu: RenderAbility(player, session, animateEntrance, GetActiveCharge(session.Ability), false); break;
            case HudZone.Footer: RenderFooter(player, session); break;
        }
    }

    private static void RenderRole(Player player, PlayerHudSession session, bool animate)
    {
        string slot = LiveSlot(HudZone.Role);
        string anim = AnimKey(session.NetId, slot);
        DisplayKitAnimator.CancelPrefix(anim);

        RoleHudState? state = session.Role;
        if (state == null || !state.IsVisible)
        {
            UnmountSlot(player, slot);
            return;
        }

        if (TryRenderBoundTemplate(player, session, HudZone.Role, slot, new Dictionary<string, string>
            {
                ["role"] = state.RoleText,
                ["team"] = state.TeamText,
                ["objective"] = state.ObjectiveText,
                ["specific"] = state.SpecificText,
            }, out DisplayKitLayoutInstance? tpl))
        {
            tpl!.SetText("role_name", state.RoleText);
            tpl.SetText("role_team", state.TeamText);
            tpl.SetText("role_objective", state.ObjectiveText);
            if (animate)
                DisplayKitAnimator.SlideFadeIn(anim + ".in", tpl.GetElement("role_plate") ?? tpl.GetElement("role_block") ?? tpl.Canvas, -24f, 0f, 0.28f);
            return;
        }

        IHudTheme theme = GetThemeFor(player);
        HudSlotVisuals v = default;
        SlafightDisplayKit.Mount(player, slot, DisplayLayer.Hud, root => v = theme.BuildRole(root, state));

        if (animate && v.MotionRoot != null)
            DisplayKitAnimator.SlideFadeIn(anim + ".in", v.MotionRoot, v.EntranceOffsetX, v.EntranceOffsetY, v.EntranceDuration);
    }

    private static void RenderSquad(Player player, PlayerHudSession session, bool animate)
    {
        string slot = LiveSlot(HudZone.Squad);
        string anim = AnimKey(session.NetId, slot);
        DisplayKitAnimator.CancelPrefix(anim);

        SquadHudState? state = session.Squad;
        if (state == null || !state.IsVisible)
        {
            UnmountSlot(player, slot);
            return;
        }

        if (TryRenderBoundTemplate(player, session, HudZone.Squad, slot, new Dictionary<string, string>
            {
                ["header"] = state.Header,
            }, out DisplayKitLayoutInstance? tpl))
        {
            tpl!.SetText("squad_header", state.Header);
            if (animate)
                DisplayKitAnimator.SlideFadeIn(anim + ".in", tpl.GetElement("squad_block") ?? tpl.Canvas, 18f, 0f, 0.24f);
            return;
        }

        IHudTheme theme = GetThemeFor(player);
        HudSlotVisuals v = default;
        SlafightDisplayKit.Mount(player, slot, DisplayLayer.Hud, root => v = theme.BuildSquad(root, state));

        if (animate && v.MotionRoot != null)
            DisplayKitAnimator.SlideFadeIn(anim + ".in", v.MotionRoot, v.EntranceOffsetX, v.EntranceOffsetY, v.EntranceDuration);
    }

    private static void RenderEvent(Player player, PlayerHudSession session, bool animate)
    {
        string slot = LiveSlot(HudZone.Event);
        string anim = AnimKey(session.NetId, slot);
        DisplayKitAnimator.CancelPrefix(anim);

        EventHudState? state = session.Event;
        if (state == null || !state.IsVisible)
        {
            UnmountSlot(player, slot);
            return;
        }

        if (TryRenderBoundTemplate(player, session, HudZone.Event, slot, new Dictionary<string, string>
            {
                ["label"] = state.Label,
                ["event"] = state.EventText,
            }, out DisplayKitLayoutInstance? tpl))
        {
            tpl!.SetText("event_label", state.Label);
            tpl.SetText("event_value", state.EventText);
            if (animate)
                DisplayKitAnimator.SlideFadeIn(anim + ".in", tpl.GetElement("event_block") ?? tpl.Canvas, -18f, 0f, 0.24f);
            if (state.IsEmergency)
                DisplayKitAnimator.StartPulse(anim + ".pulse", tpl.GetElement("event_tick"), 0.32f, 1.0f, 1.4f);
            return;
        }

        IHudTheme theme = GetThemeFor(player);
        HudSlotVisuals v = default;
        SlafightDisplayKit.Mount(player, slot, DisplayLayer.Hud, root => v = theme.BuildEvent(root, state));

        if (animate && v.MotionRoot != null)
            DisplayKitAnimator.SlideFadeIn(anim + ".in", v.MotionRoot, v.EntranceOffsetX, v.EntranceOffsetY, v.EntranceDuration);

        if (state.IsEmergency && v.AccentElement != null)
            DisplayKitAnimator.StartPulse(anim + ".pulse", v.AccentElement, 0.30f, 1.0f, 1.35f);
    }

    private static void RenderComm(Player player, PlayerHudSession session, bool animate)
    {
        string slot = LiveSlot(HudZone.Comm);
        string anim = AnimKey(session.NetId, slot);
        DisplayKitAnimator.CancelPrefix(anim);

        CommHudState? state = session.Comm;
        if (state == null || !state.IsVisible)
        {
            UnmountSlot(player, slot);
            return;
        }

        IHudTheme theme = GetThemeFor(player);
        HudSlotVisuals v = default;
        SlafightDisplayKit.Mount(player, slot, DisplayLayer.Hud, root => v = theme.BuildComm(root, state));

        if (animate && v.MotionRoot != null)
            DisplayKitAnimator.SlideFadeIn(anim + ".in", v.MotionRoot, v.EntranceOffsetX, v.EntranceOffsetY, v.EntranceDuration);
    }

    private static void RenderInteract(Player player, PlayerHudSession session, bool wasVisible)
    {
        string slot = LiveSlot(HudZone.Interact);
        string anim = AnimKey(session.NetId, slot);
        DisplayKitAnimator.CancelPrefix(anim);

        InteractHudState? state = session.Interact;
        if (state == null || !state.IsVisible)
        {
            if (wasVisible && session.LastInteractMotionRoot != null)
            {
                DisplayElement rootToFade = session.LastInteractMotionRoot;
                session.LastInteractMotionRoot = null;
                DisplayKitAnimator.FadeOutAndRun(anim + ".out", rootToFade, 6f, 0.12f, () =>
                {
                    if (session.Interact == null || !session.Interact.IsVisible)
                        UnmountSlot(player, slot);
                });
            }
            else
            {
                session.LastInteractMotionRoot = null;
                UnmountSlot(player, slot);
            }

            return;
        }

        if (TryRenderBoundTemplate(player, session, HudZone.Interact, slot, new Dictionary<string, string>
            {
                ["key"] = state.KeyLabel,
                ["action"] = state.ActionText,
                ["sub"] = state.SubText,
            }, out DisplayKitLayoutInstance? tpl))
        {
            tpl!.SetText("interact_key", state.KeyLabel);
            tpl.SetText("interact_action", state.ActionText);
            tpl.SetText("interact_sub", state.SubText);
            DisplayElement? rootEl = tpl.GetElement("interact_row") ?? tpl.GetElement("interact_anchor");
            session.LastInteractMotionRoot = rootEl;
            if (!wasVisible && rootEl != null)
                DisplayKitAnimator.PopIn(anim + ".pop", rootEl);
            return;
        }

        IHudTheme theme = GetThemeFor(player);
        HudSlotVisuals v = default;
        SlafightDisplayKit.Mount(player, slot, DisplayLayer.Interactive, root => v = theme.BuildInteract(root, state));
        session.LastInteractMotionRoot = v.MotionRoot;

        if (!wasVisible && v.MotionRoot != null)
            DisplayKitAnimator.PopIn(anim + ".pop", v.MotionRoot, startScale: 0.94f, fromOffsetY: 8f, duration: 0.15f);
    }

    private static void RenderAbility(
        Player player,
        PlayerHudSession session,
        bool animateEntrance,
        float prevCharge01,
        bool becameReady)
    {
        string slot = LiveSlot(HudZone.Menu);
        string anim = AnimKey(session.NetId, slot);
        DisplayKitAnimator.CancelPrefix(anim);

        AbilityHudState? state = session.Ability;
        if (state == null || !state.IsVisible)
        {
            UnmountSlot(player, slot);
            return;
        }

        IHudTheme theme = GetThemeFor(player);
        HudSlotVisuals v = default;
        SlafightDisplayKit.Mount(player, slot, DisplayLayer.Interactive, root => v = theme.BuildAbility(root, state));

        if (animateEntrance && v.MotionRoot != null)
            DisplayKitAnimator.SlideFadeIn(anim + ".in", v.MotionRoot, v.EntranceOffsetX, v.EntranceOffsetY, v.EntranceDuration);

        float newCharge01 = GetActiveCharge(state);
        if (v.ProgressFill != null && Mathf.Abs(prevCharge01 - newCharge01) >= 0.02f)
            DisplayKitAnimator.AnimateWidthPercent(anim + ".bar", v.ProgressFill, prevCharge01 * 100f, newCharge01 * 100f, 0.28f);

        if (becameReady && v.AccentElement != null)
        {
            Color rest = v.AccentElement.Background.Color.value;
            DisplayKitAnimator.FlashAccent(anim + ".ready", v.AccentElement, UiColors.UnitBlue.WithAlpha(0.45f), rest, 0.45f);
        }
    }

    private static void RenderFooter(Player player, PlayerHudSession session)
    {
        string slot = LiveSlot(HudZone.Footer);
        FooterHudState? state = session.Footer;
        if (state == null || !state.IsVisible)
        {
            UnmountSlot(player, slot);
            return;
        }

        if (TryRenderBoundTemplate(player, session, HudZone.Footer, slot, new Dictionary<string, string>
            {
                ["footer"] = state.Text,
                ["lobby_info"] = state.LobbyInfoText,
            }, out DisplayKitLayoutInstance? tpl))
        {
            tpl!.SetText("footer_text", state.Text);
            tpl.SetText("footer_lobby_info", state.LobbyInfoText);
            return;
        }

        IHudTheme theme = GetThemeFor(player);
        SlafightDisplayKit.Mount(player, slot, DisplayLayer.BackgroundFx, root => theme.BuildFooter(root, state));
    }

    private static bool TryRenderBoundTemplate(
        Player player,
        PlayerHudSession session,
        HudZone zone,
        string slotId,
        IReadOnlyDictionary<string, string> placeholders,
        out DisplayKitLayoutInstance? instance)
    {
        instance = null;
        if (!session.ZoneTemplateOverrides.TryGetValue(zone, out string templateName))
            return false;

        SlafightDisplayKit.Unmount(player, slotId);
        instance = DisplayKitLayoutManager.MountFileForPlayer(
            player.ReferenceHub,
            templateName,
            out _,
            slotId,
            placeholders);
        return instance != null;
    }

    private static void UnmountSlot(Player player, string slotId)
    {
        SlafightDisplayKit.Unmount(player, slotId);
        if (player.IsSafePlayer())
            DisplayKitLayoutManager.UnmountForPlayer(player.ReferenceHub, slotId);
    }

    private static string LiveSlot(HudZone zone) => LiveSlotPrefix + zone.ToString().ToLowerInvariant();
    private static string AnimKey(uint netId, string slot) => $"p:{netId}:{slot}";

    private static float GetActiveCharge(AbilityHudState? state)
    {
        if (state == null || !state.IsVisible || state.Slots.Count == 0)
            return 0f;
        int idx = Mathf.Clamp(state.ActiveIndex, 0, state.Slots.Count - 1);
        return state.Slots[idx].Charge01;
    }

    private static bool IsActiveReady(AbilityHudState? state)
    {
        if (state == null || !state.IsVisible || state.Slots.Count == 0)
            return false;
        int idx = Mathf.Clamp(state.ActiveIndex, 0, state.Slots.Count - 1);
        return state.Slots[idx].IsReady;
    }

    private static bool TryGetSession(Player? player, bool create, out PlayerHudSession session)
    {
        session = null!;
        if (player == null || !player.IsSafePlayer() || !DisplayKitSafetyPatch.IsDisplayKitReadyHub(player.ReferenceHub))
            return false;

        uint netId = player.GetNetId();
        if (netId == 0)
            return false;

        if (Sessions.TryGetValue(netId, out PlayerHudSession existing))
        {
            session = existing;
            return true;
        }

        if (!create)
            return false;

        session = new PlayerHudSession(netId);
        Sessions[netId] = session;
        return true;
    }

    private static void ClearAllLiveCanvases()
    {
        DisplayKitAnimator.CancelAll();
        foreach (Player p in Player.List)
        {
            if (p != null && p.IsSafePlayer())
                ClearPlayerLiveHud(p);
        }
    }

    private static void ClearAll()
    {
        roundGeneration++;
        DisplayKitAnimator.CancelAll();
        Sessions.Clear();
    }

    private static void OnPlayerLeft(LeftEventArgs ev)
    {
        if (ev?.Player == null)
            return;

        uint netId = ev.Player.GetNetId();
        if (netId == 0)
            return;

        DisplayKitAnimator.CancelPrefix($"p:{netId}:");
        Sessions.Remove(netId);
    }

    private static void OnRestartingRound() => ClearAll();

    private sealed class PlayerHudSession
    {
        public PlayerHudSession(uint netId) => NetId = netId;

        public uint NetId { get; }
        public string? ThemeIdOverride { get; set; }
        public Dictionary<HudZone, string> ZoneTemplateOverrides { get; } = new();

        public RoleHudState? Role { get; set; }
        public SquadHudState? Squad { get; set; }
        public EventHudState? Event { get; set; }
        public CommHudState? Comm { get; set; }
        public InteractHudState? Interact { get; set; }
        public AbilityHudState? Ability { get; set; }
        public FooterHudState? Footer { get; set; }
        public DisplayElement? LastInteractMotionRoot { get; set; }

        private readonly Dictionary<string, int> toastTokens = new(StringComparer.Ordinal);

        public int NextToastToken(string slotId)
        {
            int next = toastTokens.TryGetValue(slotId, out int cur) ? cur + 1 : 1;
            toastTokens[slotId] = next;
            return next;
        }

        public bool IsCurrentToastToken(string slotId, int token) =>
            toastTokens.TryGetValue(slotId, out int cur) && cur == token;
    }
}
