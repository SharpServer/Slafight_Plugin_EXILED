using System;
using System.Collections.Generic;
using Exiled.API.Features;
using Exiled.Events.EventArgs.Player;
using global::DisplayKit.Elements;
using global::DisplayKit.Enums;
using MEC;
using ProjectMER.Features.DisplayKit;
using ProjectMER.Patches;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;
using UnityEngine.UIElements;

using PlayerHandlers = Exiled.Events.Handlers.Player;
using ServerHandlers = Exiled.Events.Handlers.Server;

namespace Slafight_Plugin_EXILED.API.Features.DisplayKit;

/// <summary>
/// DisplayKit のレイヤー（<c>SortOrder</c>）定義です。値が大きいほど手前に描画されます。
/// </summary>
public enum DisplayLayer
{
    BackgroundFx = 10,
    Hud = 20,
    Interactive = 30,
    Toast = 40,

    /// <summary>役職紹介・勝利画面など、HUD ごと覆う全画面。</summary>
    Screen = 50,
}

/// <summary>
/// SCP:SL 15.0 バニラ画面に馴染む通知トーストのスタイル種別です。
/// </summary>
public enum ToastTheme
{
    /// <summary>推奨：Native × Diegetic 混合（極薄スモーク帯＋上端 1.5px アクセント＋大きめ視認文字）</summary>
    Hybrid,

    /// <summary>バニラ HUD 同化型（鋭角スレート帯＋上下ヘアライン）</summary>
    Native,

    /// <summary>画面没入型（背景無し・影付き字幕＋中央極細ディバイダ）</summary>
    Diegetic,

    /// <summary>財団端末型（1px 外周＋左端 3px ステータスバー＋モノスペース見出し）</summary>
    Terminal,
}

/// <summary>
/// Slafight 向けの <see cref="DisplayKit"/> セッション・スロット管理 API です。
/// ネットワーク安全化パッチと <c>.dkui.json</c> テンプレート基盤は ProjectMER 側へ統一し、
/// 本クラスは Slafight 固有のレイヤー管理・トースト通知・コード生成 UI の寿命管理を担います。
/// </summary>
public sealed class SlafightDisplayKit : EventHandlerBase
{
    private static readonly Dictionary<uint, PlayerSession> Sessions = new();
    private static int roundGeneration;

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
        base.UnregisterEvents();
    }

    protected override void OnDisposed()
    {
        ClearAllSessions();
        base.OnDisposed();
    }

    /// <summary>
    /// 指定プレイヤーへ名前付きスロットの <see cref="DisplayCanvas"/> を構築・表示します。
    /// 同名スロットが既にあれば安全に差し替えられます。
    /// </summary>
    public static DisplayCanvas? Mount(
        Player? player,
        string slotId,
        DisplayLayer layer,
        Action<DisplayCanvas> build,
        int sortOrderOffset = 0)
    {
        if (string.IsNullOrWhiteSpace(slotId) || build == null || !TryGetReadyTarget(player, out uint netId, out int connectionId))
            return null;

        PlayerSession session = GetOrCreateSession(netId, connectionId);

        DisplayCanvas canvas = UiBuilder.CreateRootCanvas((int)layer + sortOrderOffset);
        try
        {
            build(canvas);
            session.RemoveSlot(slotId);
            canvas.Spawn(connectionId);
            session.Slots[slotId] = new MountedSlot(canvas, layer);
            return canvas;
        }
        catch (Exception ex)
        {
            Log.Error($"[Slafight] [DisplayKit] スロット '{slotId}' の生成に失敗しました: {ex}");
            DestroyCanvasSafe(canvas);
            return null;
        }
    }

    /// <summary>
    /// ProjectMER の <c>DisplayKits</c> フォルダから <c>.dkui.json</c> テンプレートを読み込んでマウントします。
    /// </summary>
    public static DisplayKitLayoutInstance? MountTemplate(
        Player? player,
        string templateName,
        out string? error,
        string? slotId = null,
        IReadOnlyDictionary<string, string>? placeholders = null)
    {
        if (player == null || !player.IsSafePlayer())
        {
            error = "対象プレイヤーが無効です。";
            return null;
        }

        return DisplayKitLayoutManager.MountFileForPlayer(
            player.ReferenceHub,
            templateName,
            out error,
            slotId,
            placeholders);
    }

    /// <summary>ProjectMER 経由でマウント中の <c>.dkui.json</c> をディスクからホットリロードします。</summary>
    public static int ReloadTemplates(Player? player, string? filterName, out List<string> errors)
    {
        if (player == null || !player.IsSafePlayer())
        {
            errors = [];
            return 0;
        }

        return DisplayKitLayoutManager.ReloadForPlayer(player.ReferenceHub, filterName, out errors);
    }

    public static IReadOnlyList<string> ListTemplates() => DisplayKitLayoutManager.ListLayoutNames();

    public static DisplayCanvas? GetMounted(Player? player, string slotId)
    {
        if (player == null || string.IsNullOrWhiteSpace(slotId))
            return null;

        uint netId = player.GetNetId();
        return netId != 0 &&
               Sessions.TryGetValue(netId, out PlayerSession session) &&
               session.Slots.TryGetValue(slotId, out MountedSlot mounted)
            ? mounted.Canvas
            : null;
    }

    public static bool Unmount(Player? player, string slotId)
    {
        if (player == null || string.IsNullOrWhiteSpace(slotId))
            return false;

        uint netId = player.GetNetId();
        return netId != 0 &&
               Sessions.TryGetValue(netId, out PlayerSession session) &&
               session.RemoveSlot(slotId);
    }

    public static void ClearLayer(Player? player, DisplayLayer layer)
    {
        if (player == null)
            return;

        uint netId = player.GetNetId();
        if (netId != 0 && Sessions.TryGetValue(netId, out PlayerSession session))
            session.RemoveLayer(layer);
    }

    public static void ClearPlayer(Player? player)
    {
        if (player == null)
            return;

        uint netId = player.GetNetId();
        if (netId != 0)
            RemoveSession(netId);

        if (player.IsSafePlayer())
            DisplayKitLayoutManager.ClearPlayer(player.ReferenceHub);
    }

    public static IReadOnlyCollection<string> GetSlotIds(Player? player)
    {
        if (player == null)
            return [];

        var list = new List<string>();
        uint netId = player.GetNetId();
        if (netId != 0 && Sessions.TryGetValue(netId, out PlayerSession session))
            list.AddRange(session.Slots.Keys);

        if (player.IsSafePlayer())
        {
            foreach (string merSlot in DisplayKitLayoutManager.GetPlayerSlotIds(player.ReferenceHub))
                list.Add("[MER] " + merSlot);
        }

        return list;
    }

    /// <summary>
    /// 従来の素朴な <c>Player.ShowHint</c> を置き換える、SCP:SL ネイティブ調の通知トーストを表示します。
    /// 指定秒数後に自動消滅し、同一スロットへの再呼び出し時はタイマーを差し替えます。
    /// </summary>
    public static void ShowToast(
        Player? player,
        string title,
        string body,
        float duration = 4f,
        ToastTheme theme = ToastTheme.Hybrid,
        Color? accentColor = null,
        string slotId = "toast.primary")
    {
        if (theme == ToastTheme.Hybrid)
        {
            HudBackend.ShowToast(
                player,
                new ToastHudPayload(title, body, duration, accentColor ?? UiColors.UnitBlue),
                slotSuffix: slotId);
            return;
        }

        if (!TryGetReadyTarget(player, out uint netId, out _))
            return;

        Color accent = accentColor ?? UiColors.UnitBlue;
        int currentRound = roundGeneration;

        DisplayCanvas? canvas = Mount(player, slotId, DisplayLayer.Toast, root =>
        {
            BuildToastCard(root, title, body, theme, accent);
        });

        if (canvas == null || !Sessions.TryGetValue(netId, out PlayerSession session))
            return;

        int token = session.NextToastToken(slotId);
        if (duration <= 0f)
            return;

        Timing.CallDelayed(duration, () =>
        {
            if (currentRound != roundGeneration)
                return;

            if (!Sessions.TryGetValue(netId, out PlayerSession liveSession))
                return;

            if (!liveSession.IsCurrentToastToken(slotId, token))
                return;

            liveSession.RemoveSlot(slotId);
        });
    }

    /// <summary>SCP:SL 15.0 の暗部スレート＆硬質ラインに合わせたトーストレイアウトを構築します。</summary>
    internal static void BuildToastCard(DisplayCanvas root, string title, string body, ToastTheme theme, Color accent)
    {
        DisplayElement anchor = root.AddAnchoredBox(UiAnchor.BottomCenter, marginX: 0f, marginY: 176f);

        switch (theme)
        {
            case ToastTheme.Hybrid:
            {
                // Native×Diegetic 混合：極薄スモーク帯＋上端 1.5px アクセント＋視認性の高い 22px 見出し
                DisplayElement strip = anchor.AddColumn(Align.Center)
                    .Background(new Color(0.048f, 0.064f, 0.080f, 0.56f))
                    .HorizontalRuleBorders(1.5f, accent.WithAlpha(0.75f), 1f, UiColors.SteelSubtle)
                    .Padding(11f, 30f, 12f, 30f)
                    .MinMaxWidth(440f, 740f);

                strip.AddLabel(title, 22f, UiColors.InkPrimary, FontType.RobotoBold, FontStyle.Bold, TextAnchor.UpperCenter, wrap: false)
                    .WithShadow(0f, 1.5f, 3f);

                if (!string.IsNullOrWhiteSpace(body))
                    strip.AddLabel(body, 17.5f, UiColors.InkSecondary, FontType.Default, align: TextAnchor.UpperCenter)
                        .WithMargin(top: 5f)
                        .WithShadow(0f, 1.5f, 3f);
                break;
            }

            case ToastTheme.Native:
            {
                // バニラ HUD に馴染む鋭角スレート帯（丸角・バッジ無し）
                DisplayElement strip = anchor.AddColumn(Align.Center)
                    .Background(UiColors.PlateSlate)
                    .Border(1f, UiColors.SteelHairline)
                    .HorizontalRuleBorders(2f, accent.WithAlpha(0.80f), 1f, UiColors.SteelHairline)
                    .Padding(11f, 28f, 12f, 28f)
                    .MinMaxWidth(440f, 740f);

                strip.AddLabel(title, 21.5f, UiColors.InkPrimary, FontType.RobotoBold, FontStyle.Bold, TextAnchor.UpperCenter, wrap: false)
                    .WithShadow();

                if (!string.IsNullOrWhiteSpace(body))
                    strip.AddLabel(body, 17f, UiColors.InkSecondary, FontType.Default, align: TextAnchor.UpperCenter)
                        .WithMargin(top: 5f)
                        .WithShadow();
                break;
            }

            case ToastTheme.Diegetic:
            {
                // 背景を完全に省いた FPS 字幕・ブリーフィング風（視界を遮らない）
                DisplayElement col = anchor.AddColumn(Align.Center)
                    .MinMaxWidth(420f, 760f);

                col.AddLabel(title, 23f, UiColors.InkPrimary, FontType.RobotoBold, FontStyle.Bold, TextAnchor.UpperCenter, wrap: false)
                    .WithShadow(0f, 2f, 4f);

                DisplayElement rule = col.AddElement()
                    .Background(accent.WithAlpha(0.80f))
                    .SizePx(240f, 1.5f)
                    .Margin(6f, 0f, 6f, 0f);
                _ = rule;

                if (!string.IsNullOrWhiteSpace(body))
                    col.AddLabel(body, 18f, UiColors.InkSecondary, FontType.Default, align: TextAnchor.UpperCenter)
                        .WithShadow(0f, 2f, 4f);
                break;
            }

            case ToastTheme.Terminal:
            {
                // 財団施設端末・CASSIE 通報帯（1px 外周＋左 3px 状態バー＋モノスペース見出し）
                DisplayElement panel = anchor.AddColumn(Align.FlexStart)
                    .Background(UiColors.PlateTerminal)
                    .Border(1f, UiColors.SteelHairline)
                    .LeftAccentBorder(3f, accent)
                    .Padding(10f, 24f, 11f, 20f)
                    .MinMaxWidth(460f, 740f);

                panel.AddLabel(title, 20f, UiColors.InkPrimary, FontType.RobotoMonoBold, FontStyle.Bold, wrap: false)
                    .WithLetterSpacing(0.5f);

                if (!string.IsNullOrWhiteSpace(body))
                {
                    panel.AddDivider(UiColors.SteelSubtle, height: 1f, verticalMargin: 7f);
                    panel.AddLabel(body, 17f, UiColors.InkSecondary, FontType.Default);
                }

                break;
            }
        }
    }

    private static bool TryGetReadyTarget(Player? player, out uint netId, out int connectionId)
    {
        netId = 0;
        connectionId = 0;

        if (player == null || !player.IsSafePlayer())
            return false;

        ReferenceHub hub = player.ReferenceHub;
        if (!DisplayKitSafetyPatch.IsDisplayKitReadyHub(hub))
            return false;

        netId = player.GetNetId();
        if (netId == 0)
            return false;

        connectionId = hub.connectionToClient.connectionId;
        return true;
    }

    private static PlayerSession GetOrCreateSession(uint netId, int connectionId)
    {
        if (Sessions.TryGetValue(netId, out PlayerSession existing))
        {
            if (existing.ConnectionId == connectionId)
                return existing;

            existing.DisposeAll();
            Sessions.Remove(netId);
        }

        var created = new PlayerSession(connectionId);
        Sessions[netId] = created;
        return created;
    }

    private static void RemoveSession(uint netId)
    {
        if (!Sessions.TryGetValue(netId, out PlayerSession session))
            return;

        Sessions.Remove(netId);
        session.DisposeAll();
    }

    private static void ClearAllSessions()
    {
        roundGeneration++;
        foreach (PlayerSession session in new List<PlayerSession>(Sessions.Values))
            session.DisposeAll();

        Sessions.Clear();
    }

    private static void DestroyCanvasSafe(DisplayCanvas? canvas)
    {
        if (canvas == null)
            return;

        try
        {
            canvas.Destroy();
        }
        catch (Exception ex)
        {
            Log.Debug($"[Slafight] [DisplayKit] Canvas 破棄時の例外を無視しました: {ex.Message}");
        }
    }

    private static void OnPlayerLeft(LeftEventArgs ev)
    {
        if (ev?.Player == null)
            return;

        uint netId = ev.Player.GetNetId();
        if (netId != 0)
            RemoveSession(netId);
    }

    private static void OnRestartingRound()
    {
        ClearAllSessions();
    }

    private readonly struct MountedSlot
    {
        public MountedSlot(DisplayCanvas canvas, DisplayLayer layer)
        {
            Canvas = canvas;
            Layer = layer;
        }

        public DisplayCanvas Canvas { get; }
        public DisplayLayer Layer { get; }
    }

    private sealed class PlayerSession
    {
        public PlayerSession(int connectionId) => ConnectionId = connectionId;

        public int ConnectionId { get; }
        public Dictionary<string, MountedSlot> Slots { get; } = new(StringComparer.Ordinal);
        private Dictionary<string, int> ToastTokens { get; } = new(StringComparer.Ordinal);

        public int NextToastToken(string slotId)
        {
            int next = ToastTokens.TryGetValue(slotId, out int current) ? current + 1 : 1;
            ToastTokens[slotId] = next;
            return next;
        }

        public bool IsCurrentToastToken(string slotId, int token) =>
            ToastTokens.TryGetValue(slotId, out int current) && current == token;

        public bool RemoveSlot(string slotId)
        {
            ToastTokens.Remove(slotId);
            if (!Slots.TryGetValue(slotId, out MountedSlot mounted))
                return false;

            Slots.Remove(slotId);
            DestroyCanvasSafe(mounted.Canvas);
            return true;
        }

        public void RemoveLayer(DisplayLayer layer)
        {
            List<string>? toRemove = null;
            foreach (KeyValuePair<string, MountedSlot> pair in Slots)
            {
                if (pair.Value.Layer != layer)
                    continue;

                toRemove ??= [];
                toRemove.Add(pair.Key);
            }

            if (toRemove == null)
                return;

            foreach (string slotId in toRemove)
                RemoveSlot(slotId);
        }

        public void DisposeAll()
        {
            foreach (MountedSlot mounted in new List<MountedSlot>(Slots.Values))
                DestroyCanvasSafe(mounted.Canvas);

            Slots.Clear();
            ToastTokens.Clear();
        }
    }
}
