using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Exiled.API.Features;
using ProjectMER.Features.DisplayKit;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features.DisplayKit;
using Slafight_Plugin_EXILED.CustomTeams;
using Slafight_Plugin_EXILED.Extensions;
using Slafight_Plugin_EXILED.Hints;

namespace Slafight_Plugin_EXILED.API.Core.Commands;

/// <summary>
/// 統合 DisplayKit HUD バックエンドのテーマ切替・ProjectMER テンプレート差し替え・アニメーションデモ・
/// 部位別プレビューを操作する運営コマンドです。
/// </summary>
public sealed class DisplayKitCommand : CommandBase
{
    public override Type Parent => typeof(RootCommand);
    public override string Command => "dk";
    public override string[] Aliases => ["displaykit", "hud", "hudpreview"];
    public override string Permission => DebugCommand.PermissionNode;
    public override string Description => "DisplayKit HUD のライブテーマ切替・アニメーション確認・ProjectMER テンプレート差し替えを行います。";
    public override string Usage => "dk <theme|anim|bind|backend|preset|zone|toast|intro|victory|load|reload|list|diag|status|clear> ...";

    private const string HelpText =
        "=== Slafight 統合 DisplayKit HUD バックエンド (slc dk) ===\n" +
        "ライブテーマ: hybrid / diegetic / slate / terminal / cinematic\n" +
        "  slc dk theme [id] [all]            : ライブ HUD のテーマ一覧／即時切替（all で全プレイヤー既定変更）\n" +
        "  slc dk anim [role|toast|interact|event|comm|ability|all]\n" +
        "                                     : マイクロアニメーション（スライド・ポップ・カウントダウン・パルス等）を実機再生\n" +
        "  slc dk bind <zone> <name|reset>    : 指定ライブゾーンを Unity/ProjectMER の .dkui.json へ差し替え\n" +
        "  slc dk backend <displaykit|hsm>    : ライブ HUD バックエンドを DisplayKit ↔ 旧 HSM で切替\n" +
        "  slc dk toast [theme] [秒数|vanilla]: アニメ付きトースト通知テスト（vanilla で ShowHint 同時発火）\n" +
        "  slc dk intro <役職>                : 役職紹介画面のプレビュー（役職は変えない。off で消す）\n" +
        "  slc dk victory [見た目] [陣営] [all]: 勝利画面のプレビュー（ラウンドは終わらない。off で消す）\n" +
        "  slc dk list / load <name> / reload : ProjectMER DisplayKits の .dkui.json 一覧・読込・ホットリロード\n" +
        "  slc dk preset <hybrid|native|diegetic|terminal> : ショーケース一括表示\n" +
        "  slc dk zone <zone> <style|off>     : ショーケース部位別比較\n" +
        "  slc dk diag / status / clear       : フォント診断・スロット確認・プレビュー消去";

    protected override bool OnExecute(out string response)
    {
        if (!Sender.IsSafePlayer() || !Sender.IsVerified)
        {
            response = "ゲーム内の RA から実行してください。";
            return false;
        }

        if (Arguments.Count == 0 || !TryGetArgument(0, out string sub))
        {
            response = HelpText;
            return true;
        }

        switch (sub.ToLowerInvariant())
        {
            case "help":
                response = HelpText;
                return true;

            case "theme":
            case "themes":
                return HandleTheme(out response);

            case "anim":
            case "animation":
            case "demo":
                return HandleAnim(out response);

            case "bind":
                return HandleBind(out response);

            case "backend":
            case "mode":
                return HandleBackend(out response);

            case "clear":
                HudDesignShowcase.ClearAllPreviews(Sender);
                SlafightDisplayKit.ClearLayer(Sender, DisplayLayer.Toast);
                DisplayKitLayoutManager.ClearPlayer(Sender.ReferenceHub);
                response = "DisplayKit プレビューと手動ロード済みレイアウトを消去しました（ライブ HUD は維持）。";
                return true;

            case "diag":
                HudDesignShowcase.ClearAllPreviews(Sender);
                HudDesignShowcase.MountDiagnostic(Sender);
                response = "DisplayKit 診断画面を表示しました。消すには 'slc dk clear'。";
                return true;

            case "list":
                return HandleList(out response);

            case "load":
                return HandleLoad(out response);

            case "reload":
                return HandleReload(out response);

            case "status":
                return HandleStatus(out response);

            case "preset":
                return HandlePreset(out response);

            case "zone":
                return HandleZone(out response);

            case "toast":
                return HandleToast(out response);

            case "intro":
                return HandleIntro(out response);

            case "victory":
            case "win":
                return HandleVictory(out response);

            default:
                response = HelpText;
                return false;
        }
    }

    private bool HandleTheme(out string response)
    {
        if (!TryGetArgument(1, out string themeId))
        {
            IHudTheme current = HudBackend.GetThemeFor(Sender);
            var sb = new StringBuilder();
            sb.AppendLine($"現在のライブ HUD テーマ: {current.Id} (サーバー既定: {HudBackend.DefaultThemeId}, Backend: {(HudBackend.UseDisplayKitPrimary ? "DisplayKit" : "HSM")})");
            sb.AppendLine("利用可能なテーマ:");
            foreach (IHudTheme t in HudBackend.RegisteredThemes)
                sb.AppendLine($"  - {t.Id,-10} : {t.DisplayName} — {t.Description}");
            sb.Append("切替例: slc dk theme slate   /   全員適用: slc dk theme cinematic all");
            response = sb.ToString();
            return true;
        }

        bool applyAll = TryGetArgument(2, out string scope) &&
                        (scope.Equals("all", StringComparison.OrdinalIgnoreCase) ||
                         scope.Equals("default", StringComparison.OrdinalIgnoreCase));

        bool ok = applyAll
            ? HudBackend.SetDefaultTheme(themeId)
            : HudBackend.SetPlayerTheme(Sender, themeId);

        if (!ok)
        {
            response = $"テーマ '{themeId}' は未登録です。'slc dk theme' で一覧を確認してください。";
            return false;
        }

        IHudTheme applied = HudBackend.GetThemeFor(Sender);
        response = applyAll
            ? $"サーバー既定 HUD テーマを '{applied.DisplayName}' ({applied.Id}) へ切り替えました。"
            : $"あなたのライブ HUD テーマを '{applied.DisplayName}' ({applied.Id}) へ切り替えました。";
        return true;
    }

    private bool HandleAnim(out string response)
    {
        string target = TryGetArgument(1, out string arg) ? arg : "all";
        HudBackend.PlayAnimationDemo(Sender, target);
        response = $"マイクロアニメーションデモ '{target}' を再生しました（現在テーマ: {HudBackend.GetThemeFor(Sender).Id}）。";
        return true;
    }

    private bool HandleBind(out string response)
    {
        if (!TryGetArgument(1, out string zoneArg) || !TryGetArgument(2, out string templateArg))
        {
            response = "使い方: slc dk bind <role|squad|event|interact|footer> <テンプレート名|reset>";
            return false;
        }

        if (!TryParseZone(zoneArg, out HudZone zone))
        {
            response = "ゾーン名が不正です: role / squad / event / comm / interact / footer";
            return false;
        }

        if (templateArg.Equals("reset", StringComparison.OrdinalIgnoreCase) ||
            templateArg.Equals("off", StringComparison.OrdinalIgnoreCase))
        {
            bool cleared = HudBackend.ClearZoneTemplate(Sender, zone);
            response = cleared
                ? $"ゾーン '{zone}' のテンプレート差し替えを解除し、現在のテーマへ戻しました。"
                : $"ゾーン '{zone}' に差し替えテンプレートは設定されていません。";
            return true;
        }

        if (!HudBackend.SetZoneTemplate(Sender, zone, templateArg, out string? error))
        {
            response = error ?? "テンプレートのバインドに失敗しました。";
            return false;
        }

        response = $"ライブゾーン '{zone}' を ProjectMER テンプレート '{templateArg}' へ差し替えました。";
        return true;
    }

    private bool HandleBackend(out string response)
    {
        if (!TryGetArgument(1, out string modeArg))
        {
            response = $"現在のライブ HUD バックエンド: {(HudBackend.UseDisplayKitPrimary ? "displaykit" : "hsm")} (切替: slc dk backend <displaykit|hsm>)";
            return true;
        }

        bool useDk;
        if (modeArg.Equals("displaykit", StringComparison.OrdinalIgnoreCase) ||
            modeArg.Equals("dk", StringComparison.OrdinalIgnoreCase))
        {
            useDk = true;
        }
        else if (modeArg.Equals("hsm", StringComparison.OrdinalIgnoreCase) ||
                 modeArg.Equals("legacy", StringComparison.OrdinalIgnoreCase))
        {
            useDk = false;
        }
        else
        {
            response = "バックエンドは displaykit または hsm を指定してください。";
            return false;
        }

        HudBackend.SetDisplayKitPrimary(useDk);
        PlayerHUD.Instance?.ResyncAllPlayersForBackendSwitch();
        response = $"ライブ HUD バックエンドを '{(useDk ? "DisplayKit" : "HSM (Legacy)")}' へ切り替え、全プレイヤーを再同期しました。";
        return true;
    }

    private bool HandleStatus(out string response)
    {
        IReadOnlyCollection<string> slots = SlafightDisplayKit.GetSlotIds(Sender);
        var sb = new StringBuilder();
        sb.AppendLine($"Backend: {(HudBackend.UseDisplayKitPrimary ? "DisplayKit" : "HSM")}  |  Theme: {HudBackend.GetThemeFor(Sender).Id} (Default: {HudBackend.DefaultThemeId})");
        sb.AppendLine($"表示中の DisplayKit スロット ({slots.Count}):");
        foreach (string id in slots)
            sb.AppendLine("  - " + id);
        response = sb.ToString().TrimEnd();
        return true;
    }

    private bool HandleList(out string response)
    {
        IReadOnlyList<string> names = SlafightDisplayKit.ListTemplates();
        if (names.Count == 0)
        {
            response = $"ProjectMER DisplayKits フォルダに .dkui.json がありません ({DisplayKitLayoutManager.DisplayKitsDir})";
            return true;
        }

        var sb = new StringBuilder();
        sb.AppendLine($"ProjectMER DisplayKits ({names.Count}) [{DisplayKitLayoutManager.DisplayKitsDir}]:");
        foreach (string n in names)
            sb.AppendLine("  - " + n);
        response = sb.ToString().TrimEnd();
        return true;
    }

    private bool HandleLoad(out string response)
    {
        if (!TryGetArgument(1, out string name))
        {
            response = "テンプレート名を指定してください: slc dk load <name> [slot]";
            return false;
        }

        string? slot = TryGetArgument(2, out string slotArg) ? slotArg : null;
        DisplayKitLayoutInstance? inst = SlafightDisplayKit.MountTemplate(Sender, name, out string? error, slot);
        if (inst == null)
        {
            response = error ?? "テンプレートのマウントに失敗しました。";
            return false;
        }

        response = $"ProjectMER テンプレート '{name}' をスロット '{inst.SlotId}' に表示しました。";
        return true;
    }

    private bool HandleReload(out string response)
    {
        string? filter = TryGetArgument(1, out string arg) ? arg : null;
        int count = SlafightDisplayKit.ReloadTemplates(Sender, filter, out List<string> errors);
        var sb = new StringBuilder();
        sb.Append($"ProjectMER テンプレートを {count} 件ホットリロードしました。");
        foreach (string err in errors)
            sb.AppendLine().Append("  [ERR] ").Append(err);
        response = sb.ToString();
        return errors.Count == 0;
    }

    private bool HandlePreset(out string response)
    {
        if (!TryGetArgument(1, out string styleArg) || !TryParseStyle(styleArg, out HudDesignStyle style))
        {
            response = "スタイルを指定してください: hybrid / native / diegetic / terminal";
            return false;
        }

        bool includeMenu = TryGetArgument(2, out string opt) && opt.Equals("menu", StringComparison.OrdinalIgnoreCase);
        HudDesignShowcase.MountPreset(Sender, style, includeMenu);
        response = $"DisplayKit ショーケース '{style}' を表示しました。消すには 'slc dk clear'。";
        return true;
    }

    private bool HandleZone(out string response)
    {
        if (!TryGetArgument(1, out string zoneArg) || !TryGetArgument(2, out string styleArg))
        {
            response = "使い方: slc dk zone <role|squad|event|comm|interact|toast|menu|footer|all> <hybrid|native|diegetic|terminal|off>";
            return false;
        }

        bool isOff = styleArg.Equals("off", StringComparison.OrdinalIgnoreCase) ||
                     styleArg.Equals("clear", StringComparison.OrdinalIgnoreCase);

        if (zoneArg.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            if (isOff)
            {
                HudDesignShowcase.ClearAllPreviews(Sender);
                response = "全ゾーンのプレビューを消去しました。";
                return true;
            }

            if (!TryParseStyle(styleArg, out HudDesignStyle allStyle))
            {
                response = "スタイルは hybrid / native / diegetic / terminal / off のいずれかを指定してください。";
                return false;
            }

            HudDesignShowcase.MountPreset(Sender, allStyle, includeMenu: true);
            response = $"全ゾーン（menu 含む）を '{allStyle}' で表示しました。";
            return true;
        }

        if (!TryParseZone(zoneArg, out HudZone zone))
        {
            response = "ゾーン名が不正です: role / squad / event / comm / interact / toast / menu / footer / all";
            return false;
        }

        if (isOff)
        {
            HudDesignShowcase.UnmountZone(Sender, zone);
            response = $"ゾーン '{zone}' のプレビューを消去しました。";
            return true;
        }

        if (!TryParseStyle(styleArg, out HudDesignStyle style))
        {
            response = "スタイルは hybrid / native / diegetic / terminal / off のいずれかを指定してください。";
            return false;
        }

        HudDesignShowcase.MountZone(Sender, zone, style);
        response = $"ゾーン '{zone}' を '{style}' スタイルに変更しました。";
        return true;
    }

    private bool HandleToast(out string response)
    {
        float duration = 4.5f;
        bool alsoVanillaHint = false;

        if (TryGetArgument(1, out string arg1))
        {
            if (arg1.Equals("vanilla", StringComparison.OrdinalIgnoreCase))
            {
                alsoVanillaHint = true;
            }
            else if (float.TryParse(arg1, out float d1) && d1 > 0f)
            {
                duration = d1;
            }
            else if (HudBackend.TryGetTheme(arg1, out _))
            {
                HudBackend.SetPlayerTheme(Sender, arg1);
            }
        }

        if (TryGetArgument(2, out string arg2))
        {
            if (arg2.Equals("vanilla", StringComparison.OrdinalIgnoreCase))
                alsoVanillaHint = true;
            else if (float.TryParse(arg2, out float d2) && d2 > 0f)
                duration = d2;
        }

        IHudTheme activeTheme = HudBackend.GetThemeFor(Sender);
        HudBackend.ShowToast(Sender, new ToastHudPayload(
            $"[{activeTheme.Id.ToUpperInvariant()}] 収容プロトコル更新",
            alsoVanillaHint
                ? "バニラ Player.ShowHint と同時表示中 — 点滅や競合が無いことを確認してください。"
                : "スライドイン・残り時間バー・フェードアウト付きの DisplayKit 通知です。",
            duration: duration,
            accent: UiColors.UnitBlue));

        if (alsoVanillaHint)
            Sender.ShowHint("<size=22>[Vanilla ShowHint] 同時表示テスト（非競合確認）</size>", duration);

        response = $"テーマ '{activeTheme.Id}' のアニメ付きトーストを {duration:0.#} 秒表示しました{(alsoVanillaHint ? "（バニラ ShowHint 同時発火）" : string.Empty)}。";
        return true;
    }

    private bool HandleIntro(out string response)
    {
        if (!TryGetArgument(1, out string name))
        {
            response = "使い方: slc dk intro <役職|off>\n" + CoreCatalog.Names<CustomRole>();
            return false;
        }

        if (name.Equals("off", StringComparison.OrdinalIgnoreCase))
        {
            RoleIntroScreen.Hide(Sender);
            response = "役職紹介画面を消しました。";
            return true;
        }

        if (!CoreCatalog.TryResolve<CustomRole>(name, out Type type, out response))
            return false;

        if (CoreCatalog.Probe<CustomRole>(type)?.Intro is not { } intro)
        {
            response = $"{type.Name} はバニラの紹介画面をそのまま使う役職です。";
            return false;
        }

        bool shown = RoleIntroScreen.Show(Sender, intro);
        response = shown ? $"{type.Name} の役職紹介画面を表示しました。" : "画面を表示できませんでした。";
        return shown;
    }

    private bool HandleVictory(out string response)
    {
        const float previewSeconds = 12f;

        VictoryTheme theme = null;
        CustomTeam team = null;
        bool forAll = false;

        for (int i = 1; TryGetArgument(i, out string argument); i++)
        {
            if (argument.Equals("off", StringComparison.OrdinalIgnoreCase))
            {
                foreach (Player player in Player.List)
                    VictoryScreen.Hide(player);

                response = "勝利画面を消しました。";
                return true;
            }

            if (argument.Equals("all", StringComparison.OrdinalIgnoreCase))
                forAll = true;
            else if (VictoryThemes.Find(argument) is { } found)
                theme = found;
            else if (CoreCatalog.TryResolve<CustomTeam>(argument, out Type type, out _))
                team = CustomTeam.Get(type);
            else
            {
                response = $"'{argument}' は見た目でも陣営でもありません。\n" +
                           string.Join("\n", VictoryThemes.All.Select(entry => $"  {entry.Id,-10} : {entry.Description}")) +
                           $"\n陣営:\n{CoreCatalog.Names<CustomTeam>()}";
                return false;
            }
        }

        team ??= CustomTeam.Get<FifthistTeam>();
        VictoryScreen screen = team.CreateVictoryScreen() ?? VictoryScreen.Create(team);
        if (theme is not null)
            screen.Theme = theme;

        if (forAll)
            screen.ShowAll(previewSeconds);
        else
            screen.Show(Sender, previewSeconds);

        response = $"{team.Name} の勝利画面を '{screen.Theme.Id}' で表示しました。{previewSeconds + VictoryScreen.HoldSeconds:0} 秒後か 'slc dk victory off' で消えます。";
        return true;
    }

    private static bool TryParseStyle(string raw, out HudDesignStyle style)
    {
        switch (raw.ToLowerInvariant())
        {
            case "hybrid":
            case "h":
            case "mix":
                style = HudDesignStyle.Hybrid;
                return true;

            case "native":
            case "n":
            case "vanilla":
            case "slate":
                style = HudDesignStyle.Native;
                return true;

            case "diegetic":
            case "d":
            case "clean":
                style = HudDesignStyle.Diegetic;
                return true;

            case "terminal":
            case "t":
            case "cctv":
                style = HudDesignStyle.Terminal;
                return true;

            default:
                style = default;
                return false;
        }
    }

    private static bool TryParseZone(string raw, out HudZone zone)
    {
        switch (raw.ToLowerInvariant())
        {
            case "role": zone = HudZone.Role; return true;
            case "squad": zone = HudZone.Squad; return true;
            case "event": zone = HudZone.Event; return true;
            case "comm":
            case "comms": zone = HudZone.Comm; return true;
            case "interact":
            case "hint": zone = HudZone.Interact; return true;
            case "toast": zone = HudZone.Toast; return true;
            case "menu":
            case "ability": zone = HudZone.Menu; return true;
            case "footer": zone = HudZone.Footer; return true;
            default:
                zone = default;
                return false;
        }
    }
}
