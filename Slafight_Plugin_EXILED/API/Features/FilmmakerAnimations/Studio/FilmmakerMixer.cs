using System;
using AudioPooling;
using InventorySystem.Items.Firearms.Modules;
using Mirror;
using PlayerRoles.FirstPersonControl;
using UnityEngine;

namespace Slafight_Plugin_EXILED.API.Features.FilmmakerAnimations;

/// <summary>
/// 見ている人に聞こえる銃声と曲の大きさを、場面ごとに決める音響卓です。
/// </summary>
/// <remarks>
/// 銃声はクライアントが距離だけで音量を決めるので、カメラからの距離で指定の大きさになるよう届く範囲を送り替えます。
/// また曲 (<c>SpeakerToy</c>) は Weapons チャンネルの音が鳴るたびにゲーム側のミキサーで下げられます。
/// 1 以下の銃声は別チャンネルで送って曲を下げさせず、1 を超えたときだけ本来の Weapons で曲を押しのけて前に出します。
/// </remarks>
internal sealed class FilmmakerMixer(FilmmakerScenePlayer owner)
{
    /// <summary>これより小さい銃声は送らない。</summary>
    private const float Silence = 0.02f;

    private const float MaxRange = 3000f;

    private Level sfx = Level.Unset;
    private Level music = Level.Unset;

    private struct Level
    {
        public static readonly Level Unset = new() { From = 1f, To = 1f };

        public float From;
        public float To;
        public float Start;
        public float Duration;
        public bool IsSet;

        public readonly float At(float time)
            => Duration <= 0f || time >= Start + Duration ? To : time <= Start ? From : Mathf.Lerp(From, To, (time - Start) / Duration);

        public void MoveTo(float time, float value, float duration)
            => this = new Level { From = At(time), To = Mathf.Max(0f, value), Start = time, Duration = duration, IsSet = true };
    }

    /// <summary>効果音を絞り切っているか。足音も止める。</summary>
    public bool IsSfxSilent => sfx.IsSet && sfx.At(owner.CurrentTime) < Silence;

    public void Reset() => sfx = music = Level.Unset;

    /// <param name="bus"><c>music</c> なら曲、それ以外は効果音。</param>
    public void Set(string bus, float time, float value, float duration)
    {
        if (string.Equals(bus?.Trim(), "music", StringComparison.OrdinalIgnoreCase))
            music.MoveTo(time, value, duration);
        else
            sfx.MoveTo(time, value, duration);
    }

    public float MusicAt(float time) => music.At(time);

    /// <summary>アクターの銃の音を見ている人ごとに調整して送ります。普段どおりでよければ false。</summary>
    public bool TrySendGunSound(AudioModule module, FilmmakerActorDriver shooter, int clip, MixerChannel channel, float range, float pitch)
    {
        if (!sfx.IsSet && shooter.IsAudible)
            return false;

        float gain = shooter.IsAudible ? sfx.At(owner.CurrentTime) : 0f;
        Vector3 origin = shooter.Npc.Position;
        float distance = (origin - owner.Camera.EyePosition).magnitude;
        float mixedRange = MixRange(range, distance, gain);
        MixerChannel mixedChannel = gain <= 1f ? MixerChannel.NoDucking : channel;

        foreach (ReferenceHub receiver in ReferenceHub.AllHubs)
        {
            if (receiver == module.Firearm.Owner || receiver.isLocalPlayer || (receiver.IsDummy && !owner.IsViewer(receiver)))
                continue;

            bool watching = owner.IsViewer(receiver);
            if (watching && gain < Silence)
                continue;

            float reach = (watching ? mixedRange : range) + 20f;
            if (receiver.roleManager.CurrentRole is IFpcRole role && (role.FpcModule.Position - origin).sqrMagnitude > reach * reach)
                continue;

            module.SendRpc(receiver, (NetworkWriter writer) =>
                module.ServerSend(writer, clip, pitch, watching ? mixedChannel : channel, watching ? mixedRange : range, origin, shooterVisible: true));
        }

        return true;
    }

    /// <summary>距離 <paramref name="distance"/> で本来の <paramref name="gain"/> 倍に聞こえる「届く範囲」。</summary>
    private static float MixRange(float range, float distance, float gain)
    {
        AnimationCurve falloff = AudioSourcePoolManager.GetFalloffCurve(FalloffType.Exponential);
        if (falloff == null || distance < 0.05f || range <= 0f)
            return range;

        float wanted = Mathf.Min(0.97f, falloff.Evaluate(Mathf.Clamp01(distance / range)) * gain);
        float low = 0f;
        float high = 1f;
        for (int i = 0; i < 16; i++)
        {
            float middle = (low + high) * 0.5f;
            if (falloff.Evaluate(middle) > wanted)
                low = middle;
            else
                high = middle;
        }

        return Mathf.Clamp(distance / Mathf.Max(0.001f, high), 0.1f, MaxRange);
    }
}
