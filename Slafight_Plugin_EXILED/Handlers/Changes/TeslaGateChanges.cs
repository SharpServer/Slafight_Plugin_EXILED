using Exiled.Events.EventArgs.Scp079;
using LabApi.Events.Arguments.PlayerEvents;
using LabApi.Events.Arguments.Scp079Events;
using Slafight_Plugin_EXILED.API.Core.Enums;
using Slafight_Plugin_EXILED.API.Core.Features;

using Scp079Handlers = Exiled.Events.Handlers.Scp079;

namespace Slafight_Plugin_EXILED.Handlers.Changes;

/// <summary>
/// SCP-079 の再収容手順が終わると、財団がテスラゲートを止めます。
/// </summary>
public sealed class TeslaGateChanges : EventHandlerBase
{
    /// <summary>過負荷のカウントダウンが流れ終わるまでの秒数です。</summary>
    private const float RecoveryDelay = 25f;

    private bool isShutDown;

    /// <inheritdoc />
    public override HandlerLifetime Lifetime => HandlerLifetime.Round;

    /// <inheritdoc />
    public override void RegisterEvents()
    {
        Scp079Handlers.Recontaining += OnRecontaining;
        base.RegisterEvents();
    }

    /// <inheritdoc />
    public override void UnregisterEvents()
    {
        Scp079Handlers.Recontaining -= OnRecontaining;
        base.UnregisterEvents();
    }

    /// <inheritdoc />
    public override void OnPlayerTriggeringTesla(PlayerTriggeringTeslaEventArgs ev)
    {
        if (isShutDown)
            ev.IsAllowed = false;
    }

    /// <inheritdoc />
    public override void OnScp079UsingTesla(Scp079UsingTeslaEventArgs ev)
    {
        if (isShutDown)
            ev.IsAllowed = false;
    }

    private void OnRecontaining(RecontainingEventArgs ev)
    {
        if (ev.IsAllowed)
            RoundScope.Current.Delay(RecoveryDelay, ShutDown);
    }

    private void ShutDown()
    {
        isShutDown = true;
        Exiled.API.Features.Cassie.MessageTranslated(
            "Attention All personnel . All Facility Control System is now full operative . Disabled Tesla Gates for MtfUnit Operation .",
            "全職員に通達。全ての施設制御システムの制御を取り戻しました。<split>全テスラゲートを機動部隊の作戦の為に無効化しました。");
    }
}
