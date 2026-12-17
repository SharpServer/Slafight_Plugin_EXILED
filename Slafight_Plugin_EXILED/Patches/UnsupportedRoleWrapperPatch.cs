using System;
using Exiled.API.Features.Roles;
using HarmonyLib;
using PlayerRoles;

namespace Slafight_Plugin_EXILED.Patches;

/// <summary>
/// EXILED 10.0.0-beta1 は SL 15.0 の <see cref="RoleTypeId.DrivableChaosCar"/> を包めず、
/// <c>Player.Role</c> や RA の forceclass が例外で止まる。EXILED が対応するまで、役職の種類だけを持つ包みで代わりに返す。
/// </summary>
/// <remarks>EXILED が包める役職には触らない。対応された時点で、この包みは使われなくなる。</remarks>
[HarmonyPatch(typeof(Role), "Create")]
internal static class UnsupportedRoleWrapperPatch
{
    [HarmonyFinalizer]
    private static Exception Finalizer(Exception __exception, PlayerRoleBase role, ref Role __result)
    {
        if (__exception is null || role == null)
            return __exception;

        __result = new UnsupportedRole(role);
        return null;
    }
}

/// <summary>EXILED がまだ知らない役職です。種類と陣営など、基底の情報だけを返します。</summary>
internal sealed class UnsupportedRole(PlayerRoleBase role) : Role(role)
{
    public override RoleTypeId Type => Base.RoleTypeId;
}
