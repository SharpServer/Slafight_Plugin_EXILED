using System.Collections.Generic;
using Exiled.API.Features;
using Slafight_Plugin_EXILED.Extensions;

namespace Slafight_Plugin_EXILED.API.Core.Features;

/// <summary>
/// プレイヤーごとのデバッグ表示の状態です。退出とラウンド再開で消えます。
/// <see cref="PlayerScope"/> は役職が外れるたびに閉じるため、ここの寿命には使いません。
/// </summary>
public static class DebugMode
{
    private static readonly HashSet<uint> Enabled = [];

    /// <summary>
    /// このプレイヤーがデバッグ表示を出しているか。
    /// </summary>
    public static bool IsEnabled(Player player) =>
        player is not null && Enabled.Contains(player.GetNetId());

    /// <summary>
    /// 切り替えます。
    /// </summary>
    /// <returns>切り替えた結果。</returns>
    public static bool Toggle(Player player) => Set(player, !IsEnabled(player));

    /// <summary>
    /// 明示的に設定します。
    /// </summary>
    /// <returns>設定後の状態。</returns>
    public static bool Set(Player player, bool enabled)
    {
        if (player is null) return false;

        uint netId = player.GetNetId();

        if (netId == 0) return false;

        if (enabled)
            Enabled.Add(netId);
        else
            Enabled.Remove(netId);

        return enabled;
    }

    /// <summary>
    /// 退出したプレイヤーの状態を消します。
    /// </summary>
    public static void Remove(Player player) => Enabled.Remove(player.GetNetId());

    /// <summary>
    /// 全員ぶん消します。
    /// </summary>
    public static void ClearAll() => Enabled.Clear();
}
