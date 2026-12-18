using System;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.Extensions;
using Slafight_Plugin_EXILED.Hints;

namespace Slafight_Plugin_EXILED.API.Core.Commands;

public sealed class DebugHudCommand : CommandBase
{
    public override Type Parent => typeof(RootCommand);
    public override string Command => "debughud";
    public override string Permission => DebugCommand.PermissionNode;
    public override string Description => "自分のデバッグ HUD の設定を表示・保存します。";
    public override string Usage => "debughud [x|y|size 数値 / compact|項目 on|off / reset]";

    private const string Help =
        "slc debughud x <-1200～1200> / y <0～1080> / size <10～40>\n" +
        "slc debughud <compact|role|position|round|warhead|item|inventory|armor|effects|all> <on|off>\n" +
        "slc debughud reset で初期化。HUD の表示切替は slc debug。";

    protected override bool OnExecute(out string response)
    {
        if (!Sender.IsSafePlayer() || !Sender.IsVerified || string.IsNullOrWhiteSpace(Sender.UserId))
        {
            response = "ゲーム内の RA から実行してください。";
            return false;
        }

        if (!DebugMode.IsEnabled(Sender))
        {
            response = "先に slc debug でデバッグ HUD を有効にしてください。";
            return false;
        }

        var options = DebugHudOptions.Of(Sender);
        if (Arguments.Count == 0 || (Arguments.Count == 1 && GetRemainder(0) == "help"))
        {
            response = Describe(options) + "\n" + Help;
            return true;
        }

        if (!TryUpdate(options, out var updated))
        {
            response = Help;
            return false;
        }

        if (!DebugHudPreferences.TrySave(Sender.UserId, updated))
        {
            response = "設定を保存できませんでした。サーバーログを確認してください。";
            return false;
        }

        response = "保存しました。 " + Describe(updated);
        return true;
    }

    private bool TryUpdate(DebugHudOptions current, out DebugHudOptions updated)
    {
        updated = DebugHudOptions.Default;
        if (!TryGetArgument(0, out var key)) return false;
        key = key.ToLowerInvariant();
        if (Arguments.Count == 1) return key == "reset";
        if (Arguments.Count != 2 || !TryGetArgument(1, out var value)) return false;

        if (key is "x" or "y" or "size")
        {
            if (!TryGetInt(1, out int number)) return false;
            updated = key switch
            {
                "x" => current with { X = number },
                "y" => current with { Y = number },
                _ => current with { TextSize = number },
            };
            return updated.IsValid();
        }

        bool enable = value.Equals("on", StringComparison.OrdinalIgnoreCase);
        if (!enable && !value.Equals("off", StringComparison.OrdinalIgnoreCase)) return false;
        if (key == "compact")
        {
            updated = current with { Compact = enable };
            return true;
        }

        if (!Enum.TryParse(key, true, out DebugHudSection section) || section == DebugHudSection.None ||
            !section.ToString().Equals(key, StringComparison.OrdinalIgnoreCase)) return false;

        updated = current with { Sections = enable ? current.Sections | section : current.Sections & ~section };
        return updated.IsValid();
    }

    private static string Describe(DebugHudOptions options) =>
        $"X={options.X} Y={options.Y} Size={options.TextSize} Compact={(options.Compact ? "ON" : "OFF")} 表示項目={options.Sections}";
}
