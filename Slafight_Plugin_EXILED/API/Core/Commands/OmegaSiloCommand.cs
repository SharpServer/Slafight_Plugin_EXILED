using System;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.CustomMaps.Features.Rooms;

namespace Slafight_Plugin_EXILED.API.Core.Commands;

/// <summary>
/// OMEGA WARHEAD サイロの認証状態確認および操作を行う運営コマンドです。
/// </summary>
public sealed class OmegaSiloCommand : CommandBase
{
    public override Type Parent => typeof(RootCommand);

    public override string Command => "omega";

    public override string[] Aliases => ["omegasilo", "silo"];

    public override string Usage => "omega <status|set a|set b|authorize|opencover|arm|preview [秒] [nokill]|cancel|reset>";

    public override string Description => "OMEGA WARHEAD サイロの認証状態・カバー・起爆シーケンスを確認・操作します。";

    protected override bool OnExecute(out string response)
    {
        OmegaSiloController? controller = OmegaSiloController.Instance;
        if (controller == null)
        {
            response = "OmegaSiloController が初期化されていません。";
            return false;
        }

        if (!TryGetArgument(0, out string action))
        {
            response = controller.GetStatusReport() + $"\n使い方: slc {Usage}";
            return true;
        }

        switch (action.ToLowerInvariant())
        {
            case "status":
            case "st":
                response = controller.GetStatusReport();
                return true;

            case "set":
                if (!TryGetArgument(1, out string side))
                {
                    response = "使い方: slc omega set <a|b|both>";
                    return false;
                }

                return side.ToLowerInvariant() switch
                {
                    "a" => controller.TryAdminSetSlot(sideA: true, out response),
                    "b" => controller.TryAdminSetSlot(sideA: false, out response),
                    "both" or "all" => controller.TryAdminAuthorize(out response),
                    _ => InvalidUsage("使い方: slc omega set <a|b|both>", out response),
                };

            case "a":
                return controller.TryAdminSetSlot(sideA: true, out response);

            case "b":
                return controller.TryAdminSetSlot(sideA: false, out response);

            case "authorize":
            case "auth":
            case "both":
                return controller.TryAdminAuthorize(out response);

            case "opencover":
            case "cover":
            case "open":
                return controller.TryAdminOpenCover(out response);

            case "arm":
            case "start":
                return controller.TryAdminArm(out response);

            case "preview":
            case "test":
                return ExecutePreview(controller, out response);

            case "cancel":
            case "stop":
                return controller.TryAdminCancel(out response);

            case "reset":
                return controller.TryAdminReset(out response);

            default:
                return InvalidUsage($"使い方: slc {Usage}", out response);
        }
    }

    private bool ExecutePreview(OmegaSiloController controller, out string response)
    {
        float seconds = 35f;
        bool suppressKill = false;

        for (int i = 1; i < Arguments.Count; i++)
        {
            if (!TryGetArgument(i, out string token))
                continue;

            if (string.Equals(token, "nokill", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(token, "safe", StringComparison.OrdinalIgnoreCase))
            {
                suppressKill = true;
            }
            else if (TryGetFloat(i, out float parsed))
            {
                seconds = parsed;
            }
            else
            {
                response = "使い方: slc omega preview [秒数(5〜160、既定35)] [nokill]";
                return false;
            }
        }

        return controller.TryAdminPreview(seconds, suppressKill, out response);
    }

    private static bool InvalidUsage(string usage, out string response)
    {
        response = usage;
        return false;
    }
}
