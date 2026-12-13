using CustomPlayerEffects;
using RemoteAdmin.Interfaces;
using Slafight_Plugin_EXILED.API.Features;

namespace Slafight_Plugin_EXILED.CustomEffects;

/// <summary>
/// SCP-610 に感染している状態です。感染中は朦朧とし、被ダメージが軽減されます。
/// 死亡・役職変更で自動的に外れ、SCP-500 で治療できます。
/// </summary>
public class Scp610Infection : CustomEffectBase, ICustomDisplayName
{
    private const byte DamageReductionIntensity = 60;

    public bool CanBeDisplayed => true;
    public string DisplayName => "SCP-610 Infection";
    public override EffectClassification Classification => EffectClassification.Negative;

    public override void Enabled()
    {
        base.Enabled();
        Player?.EnableEffect<Concussed>(byte.MaxValue);
        Player?.EnableEffect<DamageReduction>(DamageReductionIntensity);
    }

    public override void Disabled()
    {
        Player?.DisableEffect<Concussed>();
        Player?.DisableEffect<DamageReduction>();
        base.Disabled();
    }
}
