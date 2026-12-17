using System;
using Exiled.API.Features;
using Interactables.Interobjects.DoorUtils;

namespace Slafight_Plugin_EXILED.API.Features;

/// <summary><see cref="CustomElevator"/> の作成時の設定です。どれも省略できます。</summary>
public sealed class ElevatorSettings
{
    /// <summary>標準かごが上下に抜ける距離。</summary>
    public const float DefaultShaftHeight = 20f;

    public ElevatorStyle Style { get; set; }

    public ElevatorTravel Travel { get; set; }

    /// <summary>
    /// <see cref="ElevatorTravel.Shaft"/> で、出発階から上下へ抜ける最大の距離です。0 以下なら <see cref="DefaultShaftHeight"/>。
    /// 天井や床があれば、その手前までになります。
    /// </summary>
    public float ShaftHeight { get; set; }

    /// <summary>最初にかごがいる階番号です（1 から）。自動で戻る先でもあります。</summary>
    public int StartStop { get; set; } = 1;

    /// <summary>止まってからこの秒数で <see cref="StartStop"/> へ戻ります。0 なら戻りません。</summary>
    public float AutoReturnDelay { get; set; }

    /// <summary>止まるたびにこの秒数だけ待って次の階へ動き続けます。0 なら自動では動きません。</summary>
    public float AutoCycleDelay { get; set; }

    public bool IsLocked { get; set; }

    /// <summary>パネルの操作に必要な権限です。</summary>
    public DoorPermissionFlags RequiredPermissions { get; set; }

    /// <summary>true なら <see cref="RequiredPermissions"/> のすべて、false ならどれか 1 つを要求します。</summary>
    public bool RequireAllPermissions { get; set; }

    internal DoorPermissionsPolicy PermissionsPolicy => new(RequiredPermissions, RequireAllPermissions);
}

/// <summary><see cref="CustomElevator.Departing"/> の引数です。</summary>
public sealed class ElevatorDepartingEventArgs : EventArgs
{
    internal ElevatorDepartingEventArgs(CustomElevator elevator, CustomElevator.Stop from, CustomElevator.Stop to, Player player)
    {
        Elevator = elevator;
        From = from;
        To = to;
        Player = player;
    }

    public CustomElevator Elevator { get; }

    public CustomElevator.Stop From { get; }

    public CustomElevator.Stop To { get; }

    /// <summary>動かした人です。API や自動運転なら null です。</summary>
    public Player Player { get; }

    public bool IsAllowed { get; set; } = true;
}
