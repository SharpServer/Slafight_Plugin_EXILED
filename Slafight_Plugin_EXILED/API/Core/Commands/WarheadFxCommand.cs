using System;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.CustomMaps.Features.Rooms;
using Slafight_Plugin_EXILED.CustomMaps.Features.Warhead;
using Slafight_Plugin_EXILED.Sequences;

namespace Slafight_Plugin_EXILED.API.Core.Commands;

/// <summary>
/// Alpha / OMEGA 核弾頭の起爆直前・起爆演出を短縮時間でプレビューする運営コマンドです。
/// </summary>
public sealed class WarheadFxCommand : CommandBase
{
    public override Type Parent => typeof(RootCommand);

    public override string Command => "warheadfx";

    public override string[] Aliases => ["wfx", "alphafx"];

    public override string Usage => "warheadfx <alpha [秒|live [秒]] | omega [秒] [nokill] | stop>";

    public override string Description => "Alpha / OMEGA Warhead の終盤演出を短縮時間でプレビュー・停止します。";

    protected override bool OnExecute(out string response)
    {
        if (!TryGetArgument(0, out string mode))
        {
            response = $"使い方: slc {Usage}";
            return false;
        }

        switch (mode.ToLowerInvariant())
        {
            case "alpha":
            case "a":
                return ExecuteAlpha(out response);

            case "omega":
            case "o":
                return ExecuteOmega(out response);

            case "stop":
            case "cancel":
            case "clear":
                return ExecuteStop(out response);

            default:
                response = $"使い方: slc {Usage}";
                return false;
        }
    }

    private bool ExecuteAlpha(out string response)
    {
        WarheadBoomEffectHandler? handler = WarheadBoomEffectHandler.Instance;
        if (handler == null)
        {
            response = "WarheadBoomEffectHandler が初期化されていません。";
            return false;
        }

        if (TryGetArgument(1, out string sub) &&
            (string.Equals(sub, "live", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(sub, "detonate", StringComparison.OrdinalIgnoreCase)))
        {
            float countdown = TryGetFloat(2, out float parsedLive) ? parsedLive : 12f;
            return handler.TryAdminPreviewLive(countdown, out response);
        }

        float duration = TryGetFloat(1, out float parsedDuration) ? parsedDuration : 10f;
        return handler.TryAdminPreviewDrama(duration, out response);
    }

    private bool ExecuteOmega(out string response)
    {
        OmegaSiloController? controller = OmegaSiloController.Instance;
        if (controller == null)
        {
            response = "OmegaSiloController が初期化されていません。";
            return false;
        }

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
                response = "使い方: slc warheadfx omega [秒数(5〜160、既定35)] [nokill]";
                return false;
            }
        }

        return controller.TryAdminPreview(seconds, suppressKill, out response);
    }

    private static bool ExecuteStop(out string response)
    {
        WarheadBoomEffectHandler.Instance?.StopPreviewOrActiveEffects();

        bool omegaCancelled = false;
        if (SequenceManager.CurrentSequence is OmegaWarheadSequence)
            omegaCancelled = SequenceManager.CancelCurrent();

        OmegaWarheadFxController.StopImmediate(destroyActiveSmoke: true);

        response = omegaCancelled
            ? "Alpha / OMEGA 核弾頭演出および作動中の OMEGA シーケンスを停止・清掃しました。"
            : "Alpha / OMEGA 核弾頭演出を停止・清掃しました。";
        return true;
    }
}
