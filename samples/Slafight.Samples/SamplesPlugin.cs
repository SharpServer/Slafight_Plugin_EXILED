using System;
using System.ComponentModel;
using System.Reflection;
using Exiled.API.Enums;
using Exiled.API.Features;
using Exiled.API.Interfaces;
using Slafight_Plugin_EXILED.API.Core.Features;

namespace Slafight.Samples;

/// <summary>
/// Slafight の Core API を外部プラグインから使う見本です。
/// 本体とは別の DLL として読み込み、このアセンブリの型を本体の自動登録へ載せます。
/// </summary>
public sealed class SamplesPlugin : Plugin<SamplesConfig>
{
    public override string Name => "Slafight.Samples";

    public override string Author => "org.sharp-server.jp.scpsl";

    public override string Prefix => "slafight_samples";

    public override Version Version => new(1, 0, 0);

    /// <summary>本体より後に有効化します。</summary>
    public override PluginPriority Priority => PluginPriority.Lowest;

    public override void OnEnabled()
    {
        // EventHandlerBase は登録が要る。CustomRole・CustomItem・SpawnSet・CustomTeam・GameMode は
        // AppDomain 全体から型を探すので、DLL が読み込まれていれば本体が見つける。
        EventHandlerRegistry.RegisterAssembly(Assembly.GetExecutingAssembly());

        base.OnEnabled();
    }

    public override void OnDisabled()
    {
        Assembly assembly = Assembly.GetExecutingAssembly();

        // 本体を残したままこのプラグインだけ外すときの後始末。
        GameMode.StopAssembly(assembly);
        CustomRole.RemoveAssembly(assembly);
        CustomItem.ReleaseAssembly(assembly);
        EventHandlerRegistry.UnregisterAssembly(assembly);

        base.OnDisabled();
    }
}

/// <summary>
/// <see cref="SamplesPlugin"/> の設定です。
/// </summary>
public sealed class SamplesConfig : IConfig
{
    [Description("見本プラグインを有効にするかどうか")]
    public bool IsEnabled { get; set; } = true;

    [Description("デバッグログを出すかどうか")]
    public bool Debug { get; set; } = false;
}
