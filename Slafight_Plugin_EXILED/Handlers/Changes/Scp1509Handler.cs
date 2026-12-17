using System;
using System.Collections.Generic;
using Exiled.API.Enums;
using Exiled.API.Features;
using Exiled.Events.EventArgs.Scp1509;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.CustomRoles.Fifthists;
using Slafight_Plugin_EXILED.CustomRoles.FoundationForces.MTFs.Epsilon11;
using Slafight_Plugin_EXILED.CustomRoles.SCPs;
using Slafight_Plugin_EXILED.CustomTeams;
using Slafight_Plugin_EXILED.Extensions;

using Scp1509Handlers = Exiled.Events.Handlers.Scp1509;

namespace Slafight_Plugin_EXILED.Handlers.Changes;

/// <summary>
/// SCP-1509 による蘇生後、蘇生対象を術者の陣営に応じた役職へ変換します。
/// </summary>
public sealed class Scp1509Handler : EventHandlerBase
{
    private const float ConversionDelaySeconds = 0.1f;

    /// <summary>
    /// 陣営ごとの蘇生先役職テーブルです。null はバニラ蘇生のまま変換をスキップします。
    /// </summary>
    private static readonly IReadOnlyDictionary<Type, Action<Player>> TeamResurrectionMap =
        new Dictionary<Type, Action<Player>>
        {
            [typeof(ScpTeam)] = target => CustomRole.Spawn<Zombified>(target, RoleSpawnFlags.None),
            [typeof(FoundationTeam)] = target => CustomRole.Spawn<NtfPrivate>(target, RoleSpawnFlags.None),
            [typeof(GuardTeam)] = target => SetVanillaRoleKeepPosition(target, RoleTypeId.FacilityGuard),
            [typeof(ScientistTeam)] = target => SetVanillaRoleKeepPosition(target, RoleTypeId.Scientist),
            [typeof(ClassDTeam)] = target => SetVanillaRoleKeepPosition(target, RoleTypeId.ClassD),
            [typeof(ChaosTeam)] = target => SetVanillaRoleKeepPosition(target, RoleTypeId.ChaosConscript),
            [typeof(FifthistTeam)] = target => CustomRole.Spawn<FifthistConvert>(target, RoleSpawnFlags.None),
            [typeof(GocTeam)] = null, // GoC 役職未実装のためバニラ蘇生のまま維持
        };

    /// <inheritdoc />
    public override void RegisterEvents()
    {
        Scp1509Handlers.Resurrecting += OnResurrecting;
        base.RegisterEvents();
    }

    /// <inheritdoc />
    public override void UnregisterEvents()
    {
        Scp1509Handlers.Resurrecting -= OnResurrecting;
        base.UnregisterEvents();
    }

    private static void OnResurrecting(ResurrectingEventArgs ev)
    {
        if (!ev.IsAllowed)
            return;

        Player caster = ev.Player;
        Player target = ev.Target;
        if (!caster.IsSafePlayer() || !target.IsSafePlayer())
            return;

        uint targetNetId = target.GetNetId();
        if (targetNetId == 0)
            return;

        int preResurrectLifeId = target.LifeIdentifier;
        CustomTeam casterTeam = CustomTeam.Of(caster);
        Type casterCustomRole = CustomRole.Of(caster)?.GetType();
        RoleTypeId casterVanillaRole = caster.Role.Type;

        // バニラ側の蘇生完了を待ってから現在位置を維持したまま変換する。
        RoundScope.Current.Delay(ConversionDelaySeconds, () =>
        {
            if (!target.IsSafePlayer() ||
                target.GetNetId() != targetNetId ||
                !target.IsAlive ||
                target.LifeIdentifier == preResurrectLifeId ||
                CustomRole.Of(target) is not null)
            {
                return;
            }

            if (casterTeam is not null && TeamResurrectionMap.TryGetValue(casterTeam.GetType(), out Action<Player> convert))
            {
                convert?.Invoke(target);
                return;
            }

            if (casterCustomRole is not null)
            {
                CustomRole.Spawn(casterCustomRole, target, RoleSpawnFlags.None);
                return;
            }

            if (casterVanillaRole is not (RoleTypeId.None or RoleTypeId.Spectator or RoleTypeId.Overwatch or RoleTypeId.Filmmaker))
                SetVanillaRoleKeepPosition(target, casterVanillaRole);
        });
    }

    private static void SetVanillaRoleKeepPosition(Player target, RoleTypeId role)
    {
        target.Role.Set(role, SpawnReason.ForceClass, RoleSpawnFlags.None);
    }
}
