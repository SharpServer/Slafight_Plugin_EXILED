using System;
using CustomPlayerEffects;
using Exiled.API.Enums;
using Exiled.API.Features;
using MEC;
using Slafight_Plugin_EXILED.API.Constants;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.Extensions;

namespace Slafight_Plugin_EXILED.CustomMaps.Features;

/// <summary>
/// プレイヤーを Pocket Dimension へ引き込む共通処理です。
/// </summary>
/// <remarks>
/// 陥没穴と虚空落下のどちらもここを通し、効果音・無敵時間・無敵の戻しを 1 か所にまとめています。
/// <see cref="EffectType.PocketCorroding"/> はバニラの SCP-106 捕獲と同じで、付与した瞬間に
/// Pocket Dimension へ転送され、以降は脱出するまで腐蝕ダメージが続きます。
/// </remarks>
internal static class PocketPull
{
    /// <summary>転落ダメージや虚空での即死を避けるため、転送の瞬間だけ無敵にする時間。</summary>
    private const float GodModeGraceSeconds = 0.25f;

    private const string SoundPurpose = "pocket_pull";
    private const float SoundMaxDistance = 12f;

    /// <summary>
    /// 落下音を鳴らして Pocket Dimension へ送ります。送れなかった場合は false。
    /// </summary>
    /// <param name="player">対象。</param>
    /// <param name="hint">表示するヒント。null なら表示しません。</param>
    /// <param name="hintDuration">ヒントの表示秒数。</param>
    public static bool Send(Player player, string hint = null, float hintDuration = 4f)
    {
        if (player is null || !player.IsSafePlayer() || !player.IsAlive || player.IsNPC)
            return false;

        // 既に Pocket 内や腐蝕中なら、ダメージ処理を二重に走らせない。
        if (player.Zone is ZoneType.Pocket || player.IsEffectActive<PocketCorroding>())
            return false;

        // PocketCorroding は FPC 役職でしか転送しない。CurrentRole 未確定も弾く。
        if (!player.HasInitializedRole())
            return false;

        uint netId = player.GetNetId();
        if (netId == 0)
            return false;

        bool wasGodMode = player.IsGodModeEnabled;

        // 転送直後に転落ダメージで死なないよう、効果を付ける瞬間だけ無敵にする。
        player.IsGodModeEnabled = true;
        PlaySound(player);

        if (!player.EnableEffect<PocketCorroding>())
        {
            // 効果を付けられなかったときは、落下中の相手を無敵のまま放置しない。
            player.IsGodModeEnabled = wasGodMode;
            return false;
        }

        if (!string.IsNullOrWhiteSpace(hint))
            player.ShowHint(hint, hintDuration);

        // 転送の合間に役職が変わっていても、自分で付けた無敵だけは同じ接続のうちに戻す。
        Timing.CallDelayed(GodModeGraceSeconds, () =>
        {
            Player current = Player.Get(netId);
            if (current?.ReferenceHub == null) return;

            current.IsGodModeEnabled = wasGodMode;
        });

        return true;
    }

    private static void PlaySound(Player player)
    {
        try
        {
            PlayerSpeakerManager.Play(
                player,
                AudioPaths.System.SinkholeFall,
                SoundPurpose,
                isSpatial: true,
                maxDistance: SoundMaxDistance);
        }
        catch (Exception exception)
        {
            Log.Warn($"[PocketPull] 落下音の再生に失敗しました: {exception.Message}");
        }
    }
}
