#nullable enable
using System;
using Exiled.API.Enums;
using Exiled.API.Features;
using PlayerRoles;
using PlayerRoles.FirstPersonControl;
using PlayerRoles.FirstPersonControl.Spawnpoints.SpawnSequences.NtfHelicopter;

namespace Slafight_Plugin_EXILED.API.Core.Features;

/// <summary>
/// ウェーブ割り当て中に <see cref="SpawnSystem"/> から <see cref="SpawnSet"/>・<see cref="CustomRole"/> へ
/// バニラ 15.0 の入場演出 (ヘリ降下・カオス車両・ミニウェーブ搬入) コンテキストを伝播するスコープです。
/// </summary>
internal sealed class WaveSpawnContext
{
    [ThreadStatic]
    private static WaveSpawnContext? current;

    internal WaveSpawnContext(
        SpawnReason reason,
        bool useVanillaIntro,
        bool playedVanillaIntro,
        bool isHelicopterIntro,
        bool suppressIntroScreen)
    {
        Reason = reason;
        UseVanillaIntro = useVanillaIntro;
        PlayedVanillaIntro = playedVanillaIntro;
        IsHelicopterIntro = isHelicopterIntro;
        SuppressIntroScreen = suppressIntroScreen;
    }

    /// <summary>現在実行中のウェーブ割り当てコンテキストです。ウェーブ外なら null。</summary>
    internal static WaveSpawnContext? Current => current;

    /// <summary><see cref="PlayerRoleManager.ServerSetRole"/> へ渡すスポーン理由です。</summary>
    internal SpawnReason Reason { get; }

    /// <summary>バニラの条件付きスポーン地点 (ヘリ・ミニウェーブ EV/バルクヘッド・カオス車両地点) を使うか。</summary>
    internal bool UseVanillaIntro { get; }

    /// <summary>既にバニラの車両/入場演出が再生済みか。true なら <see cref="SpawnSet.PlayVehicle"/> の重複再生を抑止します。</summary>
    internal bool PlayedVanillaIntro { get; }

    /// <summary>現在 NTF ヘリコプターの降下シーケンス中かどうか。</summary>
    internal bool IsHelicopterIntro { get; }

    /// <summary>バニラの <see cref="RoleSpawnFlags.ShowIntroScreen"/> を抑えるか (降下完了後に <see cref="Rappelling"/> 側が出すため)。</summary>
    internal bool SuppressIntroScreen { get; }

    /// <summary>バニラ役職割り当て時に渡す <see cref="RoleSpawnFlags"/> です。</summary>
    internal RoleSpawnFlags ResolveVanillaFlags()
    {
        RoleSpawnFlags flags = RoleSpawnFlags.All;
        if (SuppressIntroScreen)
            flags &= ~RoleSpawnFlags.ShowIntroScreen;

        return flags;
    }

    /// <summary>
    /// NTF ヘリ降下ウェーブで、NTF 以外の <see cref="IFpcRole"/> (例: FacilityGuard / Tutorial 基盤のカスタム役職) を
    /// ヘリの降下キューへ乗せます。既に降下登録済みなら何もしません。
    /// </summary>
    internal bool TryAttachToHelicopterIfNeeded(Player player)
    {
        if (!IsHelicopterIntro || player?.ReferenceHub is not { } hub)
            return false;

        HelicopterSequenceSpawner? spawner = HelicopterSequenceSpawner.Singleton;
        if (spawner == null || !HelicopterSequenceAnimator.IsAnimationPlaying)
            return false;

        if (player.TryGetEffect(out Rappelling rappelling) && rappelling.IsEnabled)
            return true;

        if (hub.roleManager?.CurrentRole is not IFpcRole)
            return false;

        if (spawner.IsReset)
            spawner.ServerStartSpawnSequence(Faction.FoundationStaff);

        hub.transform.position = spawner.Position;
        spawner.ServerRegisterSpawnedPlayer(hub.roleManager.CurrentRole);
        return true;
    }

    internal static IDisposable Push(WaveSpawnContext? context)
    {
        WaveSpawnContext? previous = current;
        current = context;
        return new Scope(previous);
    }

    private sealed class Scope(WaveSpawnContext? previous) : IDisposable
    {
        private bool disposed;

        public void Dispose()
        {
            if (disposed)
                return;

            disposed = true;
            current = previous;
        }
    }
}
