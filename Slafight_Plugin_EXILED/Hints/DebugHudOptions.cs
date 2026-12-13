#nullable enable
using System;
using Exiled.API.Features;

namespace Slafight_Plugin_EXILED.Hints;

/// <summary>デバッグ表示に並べる項目です。</summary>
[Flags]
public enum DebugHudSection
{
    None = 0,
    Role = 1 << 0,
    Position = 1 << 1,
    Round = 1 << 2,
    Warhead = 1 << 3,
    Item = 1 << 4,
    Inventory = 1 << 5,
    Armor = 1 << 6,
    Effects = 1 << 7,
    All = Role | Position | Round | Warhead | Item | Inventory | Armor | Effects,
}

/// <summary>
/// ユーザーごとに保存するデバッグ HUD の表示設定です。
/// </summary>
public readonly record struct DebugHudOptions(int X, int Y, int TextSize, bool Compact, DebugHudSection Sections)
{
    public static readonly DebugHudOptions Default = new(-350, 345, 18, false, DebugHudSection.All);

    internal bool IsValid() => X is >= -1200 and <= 1200 && Y is >= 0 and <= 1080 &&
        TextSize is >= 10 and <= 40 && (Sections & ~DebugHudSection.All) == 0;

    public bool Shows(DebugHudSection section) => (Sections & section) != 0;

    public static DebugHudOptions Of(Player? player) => DebugHudPreferences.Get(player?.UserId);
}
