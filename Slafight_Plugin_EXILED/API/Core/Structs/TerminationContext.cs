using Exiled.API.Enums;
using Exiled.API.Features;
using Slafight_Plugin_EXILED.API.Features;

namespace Slafight_Plugin_EXILED.API.Core.Structs;

/// <summary>終了放送の死因を決めるための、確定した死亡の情報です。</summary>
/// <param name="Player">死んだプレイヤー。役職はまだ外れていません。</param>
/// <param name="Attacker">倒した相手。自爆・環境死・退出済みなら null。</param>
/// <param name="Type">死因の種類。</param>
/// <param name="Cause"><see cref="CassieHelper.Kill"/> で指定された死因。指定が無ければ null。</param>
public readonly record struct TerminationContext(
    Player Player,
    Player Attacker,
    DamageType Type,
    TerminationCause? Cause);
