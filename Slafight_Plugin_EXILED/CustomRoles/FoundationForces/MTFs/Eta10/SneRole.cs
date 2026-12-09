using Exiled.Events.EventArgs.Player;
using Slafight_Plugin_EXILED.API.Core.Extensions;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.CustomRoles.SCPs;
using Slafight_Plugin_EXILED.CustomTeams;
using UnityEngine;

using PlayerHandlers = Exiled.Events.Handlers.Player;

namespace Slafight_Plugin_EXILED.CustomRoles.FoundationForces.MTFs.Eta10;

/// <summary>
/// 機動部隊 Eta-10 "See No Evil" の共通基底です。
/// 第五教会および SCP-3005 からの被ダメージを 23% 軽減する対反ミーム訓練耐性を備えます。
/// </summary>
public abstract class SneRole : CustomRole
{
    private const float FifthistDamageTakenMultiplier = 0.77f;

    public override CustomTeam Team => CustomTeam.Get<FoundationTeam>();
    public override string HudLabel => $"<color=#FF1493>{Name}</color>";
    public override string CustomInfo => $"<color=#FF1493>{Name}</color>";
    public override Vector3? SpawnPosition => PositionProvider.GetNtfSpawnPosition();

    protected override void RegisterEvents()
    {
        PlayerHandlers.Hurting += OnHurting;
        base.RegisterEvents();
    }

    protected override void UnregisterEvents()
    {
        PlayerHandlers.Hurting -= OnHurting;
        base.UnregisterEvents();
    }

    private void OnHurting(HurtingEventArgs ev)
    {
        if (!ev.IsAllowed || !IsMine(ev.Player) || ev.Attacker is null)
            return;

        if (ev.Attacker.IsInTeam<FifthistTeam>() || Is<Scp3005>(ev.Attacker))
            ev.Amount *= FifthistDamageTakenMultiplier;
    }
}
