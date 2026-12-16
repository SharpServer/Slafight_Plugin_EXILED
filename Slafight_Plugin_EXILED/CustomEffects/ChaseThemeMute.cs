using CustomPlayerEffects;
using RemoteAdmin.Interfaces;
using Slafight_Plugin_EXILED.API.Features;

namespace Slafight_Plugin_EXILED.CustomEffects;

/// <summary>
/// 付いている間、そのプレイヤーだけ SCP のチェイス曲 (と遭遇時のスティンガー) が鳴らなくなります。
/// </summary>
/// <remarks>
/// 移動・射撃・SCP 側の能力には影響しません。仕組みは <see cref="ChaseThemeMuter"/> を参照してください。
/// 鳴っている途中で付けた場合は、バニラの保持時間 (最大 5 秒) をかけて消えます。
/// SCP-096 の標的になっている間の曲と遭遇音も消えます (標的であること自体は変わりません)。
/// </remarks>
public class ChaseThemeMute : CustomEffectBase, ICustomDisplayName
{
    private uint _netId;

    public bool CanBeDisplayed => true;
    public string DisplayName => "Chase Theme Mute";
    public override EffectClassification Classification => EffectClassification.Technical;

    protected override void RegisterEvents()
    {
        _netId = Hub.netId;
        ChaseThemeMuter.Mute(_netId);

        base.RegisterEvents();
    }

    protected override void UnregisterEvents()
    {
        ChaseThemeMuter.Unmute(_netId);

        base.UnregisterEvents();
    }
}
