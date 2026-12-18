using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Exiled.API.Enums;
using Exiled.API.Features;
using Exiled.API.Features.Roles;
using Exiled.Events.EventArgs.Player;
using GameCore;
using HintServiceMeow.Core.Models.Hints;
using HintServiceMeow.Core.Utilities;
using MEC;
using Mirror;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Constants;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Enums;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.API.Features.FilmmakerAnimations;
using Slafight_Plugin_EXILED.API.Structs;
using Slafight_Plugin_EXILED.Animations.Lobby;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;
using VoiceChat;

using PlayerHandlers = Exiled.Events.Handlers.Player;
using ServerHandlers = Exiled.Events.Handlers.Server;

namespace Slafight_Plugin_EXILED.Handlers;

/// <summary>
/// WaitingForPlayers 中に参加者を Tutorial（Noclip・無敵・不可視）でスポーンさせ、
/// 待機用カメラアニメーションをループ再生します。ロビー独自の BGM は鳴らしません (音はアニメーション側のシーンに任せる)。
/// バニラの StartRound 待機人数表示もネットワーク非表示化します。
/// </summary>
public sealed class WaitingForPlayersLobbyHandler : EventHandlerBase
{
    private const string LobbyChatOwner = "Slafight.LobbyChat";
    private static readonly HashSet<uint> LobbyChatDisabled = [];
    private const float WatcherGuardInterval = 0.5f;

    /// <summary>
    /// 待機中にループ再生するアニメーション名です。
    /// <see cref="FilmmakerAnimation"/> のクラス名、または <c>animations/&lt;name&gt;.json</c> のファイル名を指定できます。
    /// </summary>
    public static string ActiveAnimationName { get; set; } = LoadSavedAnimationName();

    private static readonly HashSet<uint> LobbyTutorialNetIds = [];
    private static readonly HashSet<uint> PendingRoundStartNetIds = [];
    private static readonly HashSet<uint> HiddenStartRoundNetIds = [];
    private static readonly List<CoroutineHandle> PendingCoroutines = [];

    private static CoroutineHandle guardCoroutine;
    private static FilmmakerScenePlayer activeLobbyScenePlayer;
    private static bool lobbyActive;
    private static bool scenePreflightWarned;

    internal static bool HasPendingRoundStart => PendingRoundStartNetIds.Count > 0;

    /// <summary>
    /// ラウンド開始直前にロビー Tutorial から解放され、まだ初期役職を受け取っていないプレイヤーか。
    /// </summary>
    internal static bool IsPendingRoundStart(Player player)
        => player.IsSafePlayer()
           && CustomRole.Of(player) is null
           && player.Role.Type is RoleTypeId.Tutorial or RoleTypeId.None or RoleTypeId.Spectator
           && PendingRoundStartNetIds.Contains(player.GetNetId());

    /// <summary>
    /// 現在ロビー待機演出中のプレイヤーか。
    /// </summary>
    public static bool IsInLobbyAnimation(Player player)
        => player.IsSafePlayer() && LobbyTutorialNetIds.Contains(player.GetNetId());

    /// <summary>
    /// 再生中の待機アニメーション名を切り替え、ロビー内の全員へ即座に反映します。
    /// </summary>
    public static bool TrySwitchAnimation(string animationName, out string response)
    {
        if (string.IsNullOrWhiteSpace(animationName))
        {
            response = "アニメーション名が空です。";
            return false;
        }

        bool isScene = FilmmakerSceneStorage.Exists(animationName);
        if (!isScene && !FilmmakerAnimation.TryResolve(animationName, out _, out string resolveError))
        {
            response = resolveError;
            return false;
        }

        ActiveAnimationName = animationName;
        SaveActiveAnimationName(animationName);

        int restarted = 0;
        if (lobbyActive)
        {
            StopLobbyScenePlayer();

            if (isScene && FilmmakerSceneStorage.TryLoad(animationName, out FilmmakerScene scene, out _))
            {
                List<Player> lobbyPlayers = [.. Player.List.Where(IsInLobbyAnimation)];
                foreach (Player p in lobbyPlayers)
                    FilmmakerAnimationPlayer.Stop(p);

                WarnScenePreflight(scene);
                activeLobbyScenePlayer = FilmmakerScenePlayer.Start(scene, lobbyPlayers, loop: true, lockMovement: true, autoPlay: true);
                restarted = lobbyPlayers.Count;
            }
            else
            {
                foreach (Player player in Player.List)
                {
                    if (!IsInLobbyAnimation(player))
                        continue;

                    if (TryPlayLobbyAnimation(player))
                        restarted++;
                }
            }
        }

        response = $"待機アニメーションを '{animationName}' に設定しました (再適用: {restarted} 人)。";
        return true;
    }

    public override void RegisterEvents()
    {
        ServerHandlers.WaitingForPlayers += OnWaitingForPlayers;
        ServerHandlers.RestartingRound += OnRestartingRound;
        PlayerHandlers.Verified += OnVerified;
        PlayerHandlers.Left += OnLeft;
        PlayerHandlers.Hurting += OnHurting;
        PlayerHandlers.DroppingItem += OnDroppingItem;

        base.RegisterEvents();
    }

    public override void UnregisterEvents()
    {
        PlayerHandlers.DroppingItem -= OnDroppingItem;
        PlayerHandlers.Hurting -= OnHurting;
        PlayerHandlers.Left -= OnLeft;
        PlayerHandlers.Verified -= OnVerified;
        ServerHandlers.RestartingRound -= OnRestartingRound;
        ServerHandlers.WaitingForPlayers -= OnWaitingForPlayers;

        CleanupAll();

        base.UnregisterEvents();
    }

    /// <summary>
    /// ラウンド開始時にロビー演出を停止し、初期役職抽選へ安全に引き渡します。
    /// </summary>
    internal static void ReleaseForRoundStart()
    {
        StopLobbyChat();
        StopGuardLoop();
        KillPendingCoroutines();
        StopLobbyScenePlayer();
        RestoreStartRoundForHiddenClients();
        PendingRoundStartNetIds.Clear();

        foreach (uint netId in LobbyTutorialNetIds.ToArray())
        {
            Player player = Player.List.FirstOrDefault(p => p.IsSafePlayer() && p.GetNetId() == netId);
            if (player is null)
                continue;

            RestoreLobbyState(player);
            PendingRoundStartNetIds.Add(netId);
        }

        LobbyTutorialNetIds.Clear();
    }

    /// <summary>
    /// 初期役職の割り当て完了後に一時候補セットを片付けます。
    /// </summary>
    internal static void ClearPendingRoundStart()
    {
        PendingRoundStartNetIds.Clear();
    }

    private static void StopLobbyChat()
    {
        lobbyActive = false;
        VoiceRoutingApi.Unregister(LobbyChatOwner);
        LobbyChatDisabled.Clear();
        IntercomApi.ReleaseAllOverrides(LobbyChatOwner);
    }

    internal static bool TrySetLobbyChat(Player player, bool? requested, out bool enabled)
    {
        enabled = false;
        if (!lobbyActive || !Round.IsLobby || !IsInLobbyAnimation(player))
            return false;

        uint id = player.GetNetId();
        enabled = requested ?? LobbyChatDisabled.Contains(id);
        if (enabled)
            LobbyChatDisabled.Remove(id);
        else
            LobbyChatDisabled.Add(id);

        IntercomApi.SetOverride(player, enabled, LobbyChatOwner);
        return true;
    }

    private static VoiceRouteDecision? RouteLobbyChat(VoiceRouteContext context)
    {
        if (!lobbyActive || !Round.IsLobby)
            return null;

        // OFF 時は近距離の通常音声も止める。自分への折り返しやミュートの迂回も防ぐ。
        uint sender = context.Sender.GetNetId();
        uint receiver = context.Receiver.GetNetId();
        if (LobbyChatDisabled.Contains(sender) || LobbyChatDisabled.Contains(receiver))
            return VoiceRouteDecision.Block();
        if (!LobbyTutorialNetIds.Contains(sender))
            return null;
        if (sender == receiver || !LobbyTutorialNetIds.Contains(receiver) || !NetGuards.IsReadyClient(context.Receiver) ||
            context.Sender.IsMuted || context.Sender.IsIntercomMuted)
            return VoiceRouteDecision.Block();

        // 通常はゲーム側の Intercom に任せる。放送室の初期化前だけ同じチャンネルに直接送る。
        return context.NativeChannel == VoiceChatChannel.Intercom
            ? null
            : VoiceRouteDecision.Direct(VoiceChatChannel.Intercom);
    }

    private static void OnWaitingForPlayers()
    {
        CleanupAll();
        scenePreflightWarned = false;
        lobbyActive = true;
        VoiceRoutingApi.Register(new VoiceRouteRule(LobbyChatOwner, RouteLobbyChat, priority: 200));

        HideStartRoundBannerGlobally();
        guardCoroutine = Timing.RunCoroutine(GuardLobbyWatchersLoop());

        // ラウンド再開直後に既に接続済みの実プレイヤーも Tutorial ロビーへ移す。
        // FilmmakerAnimationPlayer の WaitingForPlayers -> StopAll より後で走るよう少し待つ。
        Track(Timing.CallDelayed(0.25f, () =>
        {
            if (!lobbyActive || !Round.IsLobby)
                return;

            HideStartRoundBannerGlobally();

            foreach (Player player in Player.List)
            {
                if (CanEnterLobby(player))
                    EnterLobby(player);
            }
        }));
    }

    private static void OnRestartingRound()
    {
        CleanupAll();
    }

    private static void OnVerified(VerifiedEventArgs ev)
    {
        if (!lobbyActive || !Round.IsLobby || !CanEnterLobby(ev.Player))
            return;

        uint netId = ev.Player.GetNetId();
        Track(Timing.CallDelayed(0.25f, () =>
        {
            if (!lobbyActive || !Round.IsLobby)
                return;

            Player player = Player.List.FirstOrDefault(p => p.IsSafePlayer() && p.GetNetId() == netId);
            if (CanEnterLobby(player))
                EnterLobby(player);
        }));
    }

    private static void OnLeft(LeftEventArgs ev)
    {
        if (ev.Player is null)
            return;

        uint netId = ev.Player.GetNetId();
        LobbyChatDisabled.Remove(netId);
        if (lobbyActive) IntercomApi.ReleaseOverride(ev.Player, LobbyChatOwner);
        activeLobbyScenePlayer?.RemoveViewer(ev.Player);
        LobbyTutorialNetIds.Remove(netId);
        PendingRoundStartNetIds.Remove(netId);
        HiddenStartRoundNetIds.Remove(netId);
    }

    private static void OnHurting(HurtingEventArgs ev)
    {
        if (!lobbyActive)
            return;

        if (IsInLobbyAnimation(ev.Player) || IsInLobbyAnimation(ev.Attacker))
            ev.IsAllowed = false;
    }

    private static void OnDroppingItem(DroppingItemEventArgs ev)
    {
        if (lobbyActive && IsInLobbyAnimation(ev.Player))
            ev.IsAllowed = false;
    }

    private static bool CanEnterLobby(Player player)
        => player.IsSafePlayer()
           && !player.IsNPC
           && player.IsVerified
           && !player.IsOverwatchEnabled
           && player.Role.Type is RoleTypeId.None or RoleTypeId.Spectator or RoleTypeId.Tutorial;

    private static void EnterLobby(Player player)
    {
        if (!CanEnterLobby(player))
            return;

        uint netId = player.GetNetId();
        if (netId == 0)
            return;

        HideStartRoundForPlayer(player);

        if (player.Role.Type != RoleTypeId.Tutorial)
            player.Role.Set(RoleTypeId.Tutorial, SpawnReason.ForceClass, RoleSpawnFlags.None);

        if (player.Role.Type != RoleTypeId.Tutorial)
            return;

        player.ClearInventory();
        ApplyLobbyWatcherState(player);
        LobbyTutorialNetIds.Add(netId);

        // Tutorial の FPC モジュール初期化を待ってから Noclip 再適用とループ再生を開始する。
        Track(Timing.CallDelayed(0.15f, () =>
        {
            if (!lobbyActive || !Round.IsLobby)
                return;

            Player target = Player.List.FirstOrDefault(p => p.IsSafePlayer() && p.GetNetId() == netId);
            if (target is null || !LobbyTutorialNetIds.Contains(netId) || target.Role.Type != RoleTypeId.Tutorial)
                return;

            HideStartRoundForPlayer(target);
            ApplyLobbyWatcherState(target);
            TryPlayLobbyAnimation(target);
        }));
    }

    private static void ApplyLobbyWatcherState(Player player)
    {
        if (!player.IsSafePlayer())
            return;

        if (!player.IsGodModeEnabled)
            player.IsGodModeEnabled = true;

        if (!player.IsNoclipEnabled)
            player.IsNoclipEnabled = true;

        if (player.Role is FpcRole { IsInvisible: false })
            PlayerVisibilitySyncProvider.SetInvisible(player, true);

        if (!LobbyChatDisabled.Contains(player.GetNetId()) && !IntercomApi.HasOverride(player, LobbyChatOwner))
            IntercomApi.GrantOverride(player, LobbyChatOwner);

        StripNonLobbyHints(player);
    }

    /// <summary>
    /// ロビー中は Debug・ServerInfo・LobbyInfo 以外の HSM ヒントをすべて非表示に保ちます。
    /// </summary>
    private static void StripNonLobbyHints(Player player)
    {
        if (!NetGuards.IsReadyClient(player))
            return;

        try
        {
            PlayerDisplay display = PlayerDisplay.Get(player.ReferenceHub);
            if (display == null)
                return;

            List<AbstractHint> toRemove = null;
            foreach (AbstractHint hint in display.GetHints())
            {
                if (hint == null)
                    continue;

                if (string.Equals(hint.Id, HudConstId.PlayerHUD_ServerInfo, StringComparison.Ordinal) ||
                    string.Equals(hint.Id, HudConstId.LobbyInfo, StringComparison.Ordinal) ||
                    string.Equals(hint.Id, HudConstId.PlayerHUD_Debug, StringComparison.Ordinal))
                    continue;

                toRemove ??= [];
                toRemove.Add(hint);
            }

            if (toRemove is { Count: > 0 })
                display.RemoveHint(toRemove);
        }
        catch (Exception exception)
        {
            Log.Debug($"[WaitingLobby] ヒント整理で例外: {exception.Message}");
        }
    }

    private static IEnumerator<float> GuardLobbyWatchersLoop()
    {
        while (lobbyActive && Round.IsLobby)
        {
            yield return Timing.WaitForSeconds(WatcherGuardInterval);

            if (!lobbyActive || !Round.IsLobby)
                yield break;

            foreach (uint netId in LobbyTutorialNetIds.ToArray())
            {
                Player player = Player.List.FirstOrDefault(p => p.IsSafePlayer() && p.GetNetId() == netId);
                if (player is null)
                {
                    LobbyTutorialNetIds.Remove(netId);
                    continue;
                }

                if (!HiddenStartRoundNetIds.Contains(netId))
                    HideStartRoundForPlayer(player);

                ApplyLobbyWatcherState(player);
            }
        }
    }

    /// <summary>
    /// バニラの待機画面プレイヤー人数表示（StartRound）を非表示にします。
    /// サーバー側の <see cref="RoundStart"/> シングルトンは壊さず、クライアント側のみネットワーク破棄します。
    /// </summary>
    private static void HideStartRoundBannerGlobally()
    {
        GameObject startRound = GameObject.Find("StartRound");
        if (startRound != null)
        {
            startRound.transform.localScale = Vector3.zero;

            // RoundStart コンポーネントを持たない独立オブジェクトならそのままネットワーク破棄できる。
            if (startRound.GetComponent<RoundStart>() == null &&
                startRound.TryGetComponent(out NetworkIdentity standaloneId) &&
                standaloneId.netId != 0)
            {
                NetworkServer.Destroy(startRound);
                return;
            }
        }

        foreach (Player player in Player.List)
            HideStartRoundForPlayer(player);
    }

    private static void HideStartRoundForPlayer(Player player)
    {
        if (!NetGuards.IsReadyClient(player))
            return;

        bool hidAny = false;
        foreach (NetworkIdentity identity in ResolveStartRoundIdentities())
        {
            if (identity == null || identity.netId == 0)
                continue;

            try
            {
                NetworkServer.HideForConnection(identity, player.Connection);
                hidAny = true;
            }
            catch (Exception exception)
            {
                Log.Debug($"[WaitingLobby] StartRound 非表示送信に失敗: {exception.Message}");
            }
        }

        if (hidAny)
            HiddenStartRoundNetIds.Add(player.GetNetId());
    }

    private static void RestoreStartRoundForHiddenClients()
    {
        if (HiddenStartRoundNetIds.Count == 0)
            return;

        List<NetworkIdentity> identities = ResolveStartRoundIdentities();
        if (identities.Count > 0)
        {
            foreach (uint netId in HiddenStartRoundNetIds.ToArray())
            {
                Player player = Player.List.FirstOrDefault(p => p.IsSafePlayer() && p.GetNetId() == netId);
                if (!NetGuards.IsReadyClient(player))
                    continue;

                foreach (NetworkIdentity identity in identities)
                {
                    if (identity == null || identity.netId == 0)
                        continue;

                    try
                    {
                        NetworkServer.SendSpawnMessage(identity, player.Connection);
                    }
                    catch (Exception exception)
                    {
                        Log.Debug($"[WaitingLobby] StartRound 復元に失敗: {exception.Message}");
                    }
                }
            }
        }

        HiddenStartRoundNetIds.Clear();
    }

    private static List<NetworkIdentity> ResolveStartRoundIdentities()
    {
        List<NetworkIdentity> result = [];

        if (RoundStart.singleton != null && RoundStart.singleton.netIdentity != null)
            result.Add(RoundStart.singleton.netIdentity);

        GameObject startRound = GameObject.Find("StartRound");
        if (startRound != null &&
            startRound.TryGetComponent(out NetworkIdentity goIdentity) &&
            !result.Contains(goIdentity))
        {
            result.Add(goIdentity);
        }

        return result;
    }

    private static void WarnScenePreflight(FilmmakerScene scene)
    {
        if (scenePreflightWarned) return;
        scene.Normalize();
        var problematic = scene.RoomRefs.Select(r => (r.Id, FilmmakerRoomResolver.Resolve(scene, r.Id).Status))
            .Where(r => r.Status == "skipped" || r.Status == "approximate").Select(r => $"{r.Id}:{r.Status}").ToArray();
        var missing = scene.Audio.Select(a => a.ClipPath).Where(p => !string.IsNullOrWhiteSpace(p)).Distinct()
            .Where(p => SpeakerApi.GetClipDuration(p) <= 0f && !SpeakerApi.TryLoadClip(p)).ToArray();
        if (problematic.Length == 0 && missing.Length == 0) return;
        scenePreflightWarned = true;
        Log.Warn($"[WaitingLobby] Scene preflight: rooms [{string.Join(", ", problematic)}], missing clips [{string.Join(", ", missing)}]");
    }

    private static bool TryPlayLobbyAnimation(Player player)
    {
        if (FilmmakerSceneStorage.Exists(ActiveAnimationName))
        {
            FilmmakerAnimationPlayer.Stop(player);
            if (activeLobbyScenePlayer == null || activeLobbyScenePlayer.IsDisposed)
            {
                if (!FilmmakerSceneStorage.TryLoad(ActiveAnimationName, out FilmmakerScene scene, out string loadErr))
                {
                    Log.Warn($"[WaitingLobby] シーン '{ActiveAnimationName}' の読み込みに失敗しました: {loadErr}");
                    return false;
                }

                WarnScenePreflight(scene);
                activeLobbyScenePlayer = FilmmakerScenePlayer.Start(scene, [player], loop: true, lockMovement: true, autoPlay: true);
            }
            else
            {
                activeLobbyScenePlayer.AddViewer(player);
            }

            return true;
        }

        FilmmakerPlaybackOptions options = new()
        {
            Mode = FilmmakerPlaybackMode.Absolute,
            Loop = true,
            LockMovement = true,
            InvokeActions = false,
        };

        if (FilmmakerAnimationPlayer.TryPlay(player, ActiveAnimationName, options, out string error))
            return true;

        Log.Warn($"[WaitingLobby] '{ActiveAnimationName}' の再生に失敗しました ({player.Nickname}): {error}");
        return false;
    }

    private static void StopLobbyScenePlayer()
    {
        activeLobbyScenePlayer?.Dispose();
        activeLobbyScenePlayer = null;
    }

    private static void RestoreLobbyState(Player player)
    {
        FilmmakerAnimationPlayer.Stop(player);
        player.IsNoclipEnabled = false;
        player.IsGodModeEnabled = false;
        PlayerVisibilitySyncProvider.SetInvisible(player, false);
    }

    private static void CleanupAll()
    {
        StopLobbyChat();
        StopGuardLoop();
        KillPendingCoroutines();
        StopLobbyScenePlayer();
        HiddenStartRoundNetIds.Clear();

        foreach (uint netId in LobbyTutorialNetIds.ToArray())
        {
            Player player = Player.List.FirstOrDefault(p => p.IsSafePlayer() && p.GetNetId() == netId);
            if (player is not null)
                RestoreLobbyState(player);
        }

        LobbyTutorialNetIds.Clear();
        PendingRoundStartNetIds.Clear();
    }

    private static void StopGuardLoop()
    {
        if (guardCoroutine.IsRunning)
            Timing.KillCoroutines(guardCoroutine);

        guardCoroutine = default;
    }

    private static void Track(CoroutineHandle handle)
    {
        PendingCoroutines.Add(handle);
    }

    private static string LoadSavedAnimationName()
    {
        try
        {
            string filePath = ServerContents.LobbyAnimationStatePath;
            if (File.Exists(filePath))
            {
                string saved = File.ReadAllText(filePath).Trim();
                if (!string.IsNullOrWhiteSpace(saved))
                    return saved;
            }
        }
        catch (Exception exception)
        {
            Log.Debug($"[WaitingLobby] 保存済み待機アニメーション名の読込に失敗: {exception.Message}");
        }

        return nameof(WaitingLobbyAnimation);
    }

    private static void SaveActiveAnimationName(string animationName)
    {
        try
        {
            Directory.CreateDirectory(ServerContents.State);
            string filePath = ServerContents.LobbyAnimationStatePath;
            File.WriteAllText(filePath, animationName.Trim());
        }
        catch (Exception exception)
        {
            Log.Warn($"[WaitingLobby] 待機アニメーション名の保存に失敗: {exception.Message}");
        }
    }

    private static void KillPendingCoroutines()
    {
        foreach (CoroutineHandle handle in PendingCoroutines)
        {
            if (handle.IsRunning)
                Timing.KillCoroutines(handle);
        }

        PendingCoroutines.Clear();
    }
}
