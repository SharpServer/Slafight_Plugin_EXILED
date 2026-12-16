using System.Collections.Generic;
using System.Threading.Tasks;
using Exiled.API.Features;
using MEC;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.API.Structs;
using UnityEngine;
using Light = Exiled.API.Features.Toys.Light;

namespace Slafight_Plugin_EXILED.CustomRoles.Specials;

public class DAISUKE : CustomRole
{
    private const string ThemeUrl = "https://www.youtube.com/watch?v=T9rMDOkPiRY";

    /// <summary>取得済みの曲。ウェーブで何人湧いてもダウンロードは 1 回で済ませ、失敗したときだけ取り直す。</summary>
    private static Task<float[]> _theme;

    public override string Name => "DAISUKE";
    public override RoleTypeId BaseRole => RoleTypeId.Tutorial;
    private Playback _playback;
    private Light _light;

    protected override void OnSpawned()
    {
        Scope.Track(Timing.RunCoroutine(PlayTheme()));

        _light = Light.Create(position: Player.Position);
        _light.Transform.SetParent(Player.Transform);
        _light.Color = Color.blue;
        _light.Intensity = 999;
        _light.Range = 55;
        base.OnSpawned();
    }

    private IEnumerator<float> PlayTheme()
    {
        if (_theme == null || _theme.IsFaulted)
            _theme = Task.Run(() => MediaProcessingApi.GetAudioSamplesFromUrl(ThemeUrl));

        Task<float[]> theme = _theme;
        while (!theme.IsCompleted)
            yield return Timing.WaitForOneFrame;

        if (theme.IsFaulted)
        {
            Log.Warn($"[DAISUKE] 曲の取得に失敗しました: {theme.Exception.GetBaseException().Message}");
            yield break;
        }

        _playback = SpeakerApi.PlaySamples($"DAISUKE_{Player.NetId}", theme.Result, Player.Position, Player.Transform,
            isSpatial: true, maxDistance: 5f, loop: true, destroyOnEnd: false);
    }

    protected override void OnRemoved()
    {
        _playback.Stop();

        // 退出時はプレイヤーと一緒に消えている。
        if (_light?.Base != null)
            _light.Destroy();

        _light = null;
        base.OnRemoved();
    }
}
