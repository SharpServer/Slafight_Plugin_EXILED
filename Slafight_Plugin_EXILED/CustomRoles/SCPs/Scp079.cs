using System.Linq;
using Exiled.API.Enums;
using Exiled.API.Features;
using Exiled.Events.EventArgs.Map;
using Exiled.Events.EventArgs.Player;
using Slafight_Plugin_EXILED.Abilities;
using Slafight_Plugin_EXILED.API.Features;
using MapHandlers = Exiled.Events.Handlers.Map;
using PlayerHandlers = Exiled.Events.Handlers.Player;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Core.Structs;
using Slafight_Plugin_EXILED.CustomTeams;

namespace Slafight_Plugin_EXILED.CustomRoles.SCPs;

/// <summary>SCP-079の定型文通信表示を専用化したカスタム役職です。</summary>
public sealed class Scp079 : CustomRole
{
    public override string Name => "SCP-079";
    public override string CustomInfo => Name;
    public override string Description => "施設システムを通じ、周囲を混乱に陥れる。";
    public override string Objective => "施設中に混沌をもたらし、味方の勢力を支援せよ。";
    public override CustomTeam Team => CustomTeam.Get<ScpTeam>();
    public override RoleTypeId BaseRole => RoleTypeId.Scp079;

    /// <summary>
    /// SCP陣営では無効な定型文通信をこの役職だけ許可し、近接側の正体表記を隠します。
    /// </summary>
    public override CommunicationPolicy Communication =>
        CommunicationPolicy.Enabled(
            proximityPrefix: "???",
            isRadioAvailable: false,
            menuMode: CommunicationMenuMode.Text);
    private bool overridePending;

    protected override void RegisterEvents()
    {
        MapHandlers.GeneratorActivating += OnGeneratorActivating;
        PlayerHandlers.Dying += OnDying;
        base.RegisterEvents();
    }

    protected override void UnregisterEvents()
    {
        MapHandlers.GeneratorActivating -= OnGeneratorActivating;
        PlayerHandlers.Dying -= OnDying;
        base.UnregisterEvents();
    }

    protected override void OnSpawned()
    {
        if (Player.Role is Exiled.API.Features.Roles.Scp079Role role)
        {
            role.Level = 5;
            role.MaxEnergy = 1000f;
            role.Scp2176LostTime = 5f;
        }
    }

    protected override void OnRemoved() => AbilityBase.Revoke<AlphaWarheadOverrideAbility>(Player);

    private void OnGeneratorActivating(GeneratorActivatingEventArgs ev)
    {
        int lifeId = LifeId;
        RoundScope.Current.Delay(1f, () =>
        {
            if (!Check(Player) || LifeId != lifeId || overridePending || !AllGeneratorsEngaged()) return;
            overridePending = true;
            Player.ShowHint("<size=23><color=red>!!!!!発電機が全て起動されました!!!!!\n最終手段を確立しています・・・</color></size>");
            RoundScope.Current.Delay(60f, () =>
            {
                overridePending = false;
                if (!Check(Player) || LifeId != lifeId || !AllGeneratorsEngaged() || Warhead.IsInProgress || Warhead.IsDetonated || AlphaWarheadOverrideAbility.IsActivated) return;
                AbilityBase.Give<AlphaWarheadOverrideAbility>(Player);
                Player.ShowHint("<color=red><b>ALPHA WARHEAD OVERRIDEが使用可能になりました！</b></color>\nアビリティ使用キーを押して施設を破壊しましょう！");
            });
        });
    }

    private static bool AllGeneratorsEngaged() => Generator.List.Count > 0 && Generator.List.All(generator => generator.IsEngaged);

    private void OnDying(DyingEventArgs ev)
    {
        if (!IsMine(ev.Player)) return;
        if (AlphaWarheadOverrideAbility.IsActivated && ev.DamageHandler?.Type == DamageType.Warhead)
        {
            ev.IsAllowed = false;
            return;
        }
        if (ev.Attacker != null)
            CassieHelper.AnnounceTermination(ev, "SCP 0 7 9", $"<color={Team.Color}>{Name}</color>", true);
    }

}
