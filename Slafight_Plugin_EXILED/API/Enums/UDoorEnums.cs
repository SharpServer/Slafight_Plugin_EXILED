namespace Slafight_Plugin_EXILED.API.Enums;

/// <summary>Requested operation for a <see cref="CustomMaps.ObjectPrefabs.UsefulDoor"/>.</summary>
public enum UDoorAction
{
    Open,
    Close,
    Toggle,
}

/// <summary>Policy used by a door when an interaction does not provide an explicit action.</summary>
public enum UDoorActionPolicy
{
    Toggle,
    Open,
    Close,
}

/// <summary>Outcome of a door or button interaction.</summary>
public enum UDoorInteractionResult
{
    Success,
    Cancelled,
    Disabled,
    Locked,
    Transitioning,
    PermissionDenied,
    LimitReached,
    OneWay,
    AlreadyOpen,
    AlreadyClosed,
    NoTarget,
    NoChange,
    InvalidContext,
    Failed,
    IncorrectCode,
}

/// <summary>How a button dispatches to its target doors.</summary>
public enum UDoorButtonTargetMode
{
    All,
    First,
}
