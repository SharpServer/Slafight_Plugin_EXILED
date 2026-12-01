using System;
using System.Linq;
using System.Text;
using Slafight_Plugin_EXILED.API.Core.Features;

namespace Slafight_Plugin_EXILED.API.Core.Commands;

/// <summary>
/// ゲームモードを一覧・起動・停止します。
/// </summary>
public sealed class ModeCommand : CommandBase
{
    public override Type Parent => typeof(RootCommand);

    public override string Command => "mode";

    public override string Usage => "mode [クラス名|stop|roll|next [クラス名|none|roll]]";

    public override string Description => "ゲームモードの一覧・起動・停止・次ラウンド予約。";

    protected override bool OnExecute(out string response)
    {
        if (!TryGetArgument(0, out string name))
        {
            response = BuildOverview();

            return true;
        }

        if (string.Equals(name, "stop", StringComparison.OrdinalIgnoreCase))
        {
            if (GameMode.Current is not { } running)
            {
                response = "走っているモードはありません。";

                return false;
            }

            GameMode.StopCurrent();
            response = $"'{running.Name}' を停止しました。";

            return true;
        }

        if (string.Equals(name, "roll", StringComparison.OrdinalIgnoreCase))
        {
            if (GameMode.Roll() is not { } rolled)
            {
                response = "起動できるモードがありません (重み 0 か条件未達)。";

                return false;
            }

            return Start(rolled, out response);
        }

        if (string.Equals(name, "next", StringComparison.OrdinalIgnoreCase))
            return ExecuteNext(out response);

        if (!CoreCatalog.TryResolve<GameMode>(name, out Type modeType, out string failure))
        {
            response = failure;

            return false;
        }

        return Start((GameMode)Activator.CreateInstance(modeType), out response);
    }

    private bool ExecuteNext(out string response)
    {
        if (!TryGetArgument(1, out string target))
        {
            response = $"次ラウンドのゲームモード: {GameMode.Next?.Name ?? "なし"}";

            return true;
        }

        if (string.Equals(target, "none", StringComparison.OrdinalIgnoreCase)
            || string.Equals(target, "clear", StringComparison.OrdinalIgnoreCase))
        {
            GameMode.SetNext(null);
            response = "次ラウンドのゲームモードを「なし」に設定しました。";

            return true;
        }

        if (string.Equals(target, "roll", StringComparison.OrdinalIgnoreCase))
        {
            if (GameMode.Roll() is not { } rolled)
            {
                response = "抽選できるモードがありません (重み 0 か条件未達)。";

                return false;
            }

            GameMode.SetNext(rolled);
            response = $"次ラウンドのゲームモードを '{rolled.Name}' に設定しました。";

            return true;
        }

        if (!CoreCatalog.TryResolve<GameMode>(target, out Type modeType, out string failure))
        {
            response = failure;

            return false;
        }

        GameMode nextMode = (GameMode)Activator.CreateInstance(modeType);
        GameMode.SetNext(nextMode);
        response = $"次ラウンドのゲームモードを '{nextMode.Name}' に予約しました。";

        return true;
    }

    private static bool Start(GameMode mode, out string response)
    {
        if (!mode.Start())
        {
            response = $"'{mode.Name}' を開始できませんでした。";

            return false;
        }

        response = $"'{mode.Name}' を開始しました。";

        return true;
    }

    private static string BuildOverview()
    {
        StringBuilder builder = new StringBuilder();
        var modes = GameMode.All();

        builder.AppendLine(CoreCatalog.Header(
            $"Game Modes (実行中: {GameMode.Current?.Name ?? "なし"} / 次: {GameMode.Next?.Name ?? "なし"})",
            modes.Count));

        foreach (GameMode mode in modes.OrderBy(mode => mode.GetType().Name, StringComparer.Ordinal))
        {
            builder.AppendLine($"  <b>{mode.GetType().Name}</b> — {mode.Name} [{FormatAvailability(mode)}]");
        }

        return builder.ToString().TrimEnd();
    }

    internal static string FormatAvailability(GameMode mode)
    {
        if (mode.Weight <= 0)
            return "手動のみ";

        StringBuilder status = new StringBuilder($"重み {mode.Weight}");

        if (!mode.IsAvailable)
        {
            status.Append(mode.MinimumPlayers > 0
                ? $" / 条件未達 (最小 {mode.MinimumPlayers} 人)"
                : " / 条件未達");
        }

        if (mode.IsOnCooldown)
            status.Append($" / CD 残り {mode.RemainingCooldownRounds} ラウンド");

        return status.ToString();
    }
}
