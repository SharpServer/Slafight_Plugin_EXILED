using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Slafight_Plugin_EXILED.API.Features.DisplayKit;

/// <summary>左下 Role / Team / Objective / 固有情報の描画状態。</summary>
public sealed class RoleHudState : IEquatable<RoleHudState>
{
    public static readonly RoleHudState Hidden = new(string.Empty, string.Empty, string.Empty, string.Empty, UiColors.UnitBlue, false);

    public RoleHudState(
        string roleText,
        string teamText,
        string objectiveText,
        string specificText,
        Color accentColor,
        bool isVisible = true)
    {
        RoleText = roleText ?? string.Empty;
        TeamText = teamText ?? string.Empty;
        ObjectiveText = objectiveText ?? string.Empty;
        SpecificText = specificText ?? string.Empty;
        AccentColor = accentColor;
        IsVisible = isVisible;
    }

    public string RoleText { get; }
    public string TeamText { get; }
    public string ObjectiveText { get; }
    public string SpecificText { get; }
    public Color AccentColor { get; }
    public bool IsVisible { get; }

    public bool IsMajorIdentityChanged(RoleHudState? previous) =>
        previous == null ||
        previous.IsVisible != IsVisible ||
        !string.Equals(previous.RoleText, RoleText, StringComparison.Ordinal) ||
        !string.Equals(previous.TeamText, TeamText, StringComparison.Ordinal);

    public bool Equals(RoleHudState? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;
        return IsVisible == other.IsVisible &&
               AccentColor == other.AccentColor &&
               string.Equals(RoleText, other.RoleText, StringComparison.Ordinal) &&
               string.Equals(TeamText, other.TeamText, StringComparison.Ordinal) &&
               string.Equals(ObjectiveText, other.ObjectiveText, StringComparison.Ordinal) &&
               string.Equals(SpecificText, other.SpecificText, StringComparison.Ordinal);
    }

    public override bool Equals(object? obj) => Equals(obj as RoleHudState);
    public override int GetHashCode() => HashCode.Combine(RoleText, TeamText, ObjectiveText, SpecificText, IsVisible);
}

/// <summary>味方一覧の 1 人分です。</summary>
/// <param name="Value">体力や階位の表示です。</param>
/// <param name="Shield">ヒュームシールドの表示です。無ければ空。</param>
/// <param name="Bar01">主バーの割合です。</param>
/// <param name="Shield01">シールドのバーの割合です。シールドを持たない役職は null。</param>
public sealed record RosterEntry(string Name, string Value, string Shield, string Distance, float Bar01, float? Shield01);

/// <summary>味方一覧の 1 陣営分です。</summary>
/// <param name="HiddenCount">載せきれなかった人数です。</param>
/// <param name="Footer">陣営の状況の行です。</param>
public sealed record RosterSection(string Title, string Color, IReadOnlyList<RosterEntry> Entries, int HiddenCount, IReadOnlyList<string> Footer)
{
    public bool Equals(RosterSection? other) =>
        other is not null && Title == other.Title && Color == other.Color && HiddenCount == other.HiddenCount &&
        Entries.SequenceEqual(other.Entries) && Footer.SequenceEqual(other.Footer);

    public override int GetHashCode() => HashCode.Combine(Title, Entries.Count, HiddenCount);
}

/// <summary>右上 部隊（ForceHud）と味方一覧（RosterHud）の描画状態。</summary>
public sealed class SquadHudState : IEquatable<SquadHudState>
{
    public static readonly SquadHudState Hidden = new(string.Empty, [], false);

    public SquadHudState(string header, IReadOnlyList<string> lines, bool isVisible = true)
    {
        Header = header ?? string.Empty;
        Lines = lines ?? [];
        IsVisible = isVisible && (Header.Length > 0 || Lines.Count > 0);
    }

    public SquadHudState(IReadOnlyList<RosterSection> roster)
        : this(roster.Count > 0 ? roster[0].Title : string.Empty, [])
    {
        Roster = roster;
    }

    /// <summary>味方一覧です。空なら <see cref="Lines"/> を部隊表示として描きます。</summary>
    public IReadOnlyList<RosterSection> Roster { get; } = [];

    public string Header { get; }
    public IReadOnlyList<string> Lines { get; }
    public bool IsVisible { get; }

    public bool Equals(SquadHudState? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;
        if (IsVisible != other.IsVisible || !string.Equals(Header, other.Header, StringComparison.Ordinal) || Lines.Count != other.Lines.Count || !Roster.SequenceEqual(other.Roster))
            return false;

        for (int i = 0; i < Lines.Count; i++)
        {
            if (!string.Equals(Lines[i], other.Lines[i], StringComparison.Ordinal))
                return false;
        }

        return true;
    }

    public override bool Equals(object? obj) => Equals(obj as SquadHudState);
    public override int GetHashCode() => HashCode.Combine(Header, Lines.Count, IsVisible);
}

/// <summary>左上 イベント／ゲームモード状態の描画状態。</summary>
public sealed class EventHudState : IEquatable<EventHudState>
{
    public static readonly EventHudState Hidden = new(string.Empty, string.Empty, false, false);

    public EventHudState(string label, string eventText, bool isEmergency = false, bool isVisible = true)
    {
        Label = string.IsNullOrWhiteSpace(label) ? "FACILITY STATUS" : label;
        EventText = eventText ?? string.Empty;
        IsEmergency = isEmergency;
        IsVisible = isVisible && EventText.Length > 0;
    }

    public string Label { get; }
    public string EventText { get; }
    public bool IsEmergency { get; }
    public bool IsVisible { get; }

    public bool Equals(EventHudState? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;
        return IsVisible == other.IsVisible &&
               IsEmergency == other.IsEmergency &&
               string.Equals(Label, other.Label, StringComparison.Ordinal) &&
               string.Equals(EventText, other.EventText, StringComparison.Ordinal);
    }

    public override bool Equals(object? obj) => Equals(obj as EventHudState);
    public override int GetHashCode() => HashCode.Combine(Label, EventText, IsEmergency, IsVisible);
}

/// <summary>左中 通信ログ（CommunicationApi）の描画状態。</summary>
public sealed class CommHudState : IEquatable<CommHudState>
{
    public static readonly CommHudState Hidden = new(string.Empty, [], false);

    public CommHudState(string header, IReadOnlyList<string> lines, bool isVisible = true)
    {
        Header = string.IsNullOrWhiteSpace(header) ? "通信" : header;
        Lines = lines ?? [];
        IsVisible = isVisible;
    }

    public string Header { get; }
    public IReadOnlyList<string> Lines { get; }
    public bool IsVisible { get; }

    public bool HasNewTopLineComparedTo(CommHudState? previous)
    {
        if (Lines.Count == 0) return false;
        if (previous == null || previous.Lines.Count == 0) return true;
        return !string.Equals(Lines[0], previous.Lines[0], StringComparison.Ordinal);
    }

    public bool Equals(CommHudState? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;
        if (IsVisible != other.IsVisible || !string.Equals(Header, other.Header, StringComparison.Ordinal) || Lines.Count != other.Lines.Count)
            return false;

        for (int i = 0; i < Lines.Count; i++)
        {
            if (!string.Equals(Lines[i], other.Lines[i], StringComparison.Ordinal))
                return false;
        }

        return true;
    }

    public override bool Equals(object? obj) => Equals(obj as CommHudState);
    public override int GetHashCode() => HashCode.Combine(Header, Lines.Count, IsVisible);
}

/// <summary>中央レティクル下 インタラクト（InteractableHints）の描画状態。</summary>
public sealed class InteractHudState : IEquatable<InteractHudState>
{
    public static readonly InteractHudState Hidden = new("E", string.Empty, string.Empty, false);

    public InteractHudState(string keyLabel, string actionText, string subText = "", bool isVisible = true)
    {
        KeyLabel = string.IsNullOrWhiteSpace(keyLabel) ? "E" : keyLabel;
        ActionText = actionText ?? string.Empty;
        SubText = subText ?? string.Empty;
        IsVisible = isVisible && ActionText.Length > 0;
    }

    public string KeyLabel { get; }
    public string ActionText { get; }
    public string SubText { get; }
    public bool IsVisible { get; }

    public bool Equals(InteractHudState? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;
        return IsVisible == other.IsVisible &&
               string.Equals(KeyLabel, other.KeyLabel, StringComparison.Ordinal) &&
               string.Equals(ActionText, other.ActionText, StringComparison.Ordinal) &&
               string.Equals(SubText, other.SubText, StringComparison.Ordinal);
    }

    public override bool Equals(object? obj) => Equals(obj as InteractHudState);
    public override int GetHashCode() => HashCode.Combine(KeyLabel, ActionText, SubText, IsVisible);
}

/// <summary>アビリティ 1 枠の状態。</summary>
public readonly struct AbilitySlotState : IEquatable<AbilitySlotState>
{
    public AbilitySlotState(
        string name,
        string optionName,
        string stateLabel,
        string usesLabel,
        float charge01,
        bool isReady,
        bool isDepleted,
        bool isActive)
    {
        Name = name ?? string.Empty;
        OptionName = optionName ?? string.Empty;
        StateLabel = stateLabel ?? string.Empty;
        UsesLabel = usesLabel ?? string.Empty;
        Charge01 = Mathf.Clamp01(charge01);
        IsReady = isReady;
        IsDepleted = isDepleted;
        IsActive = isActive;
    }

    public string Name { get; }
    public string OptionName { get; }
    public string StateLabel { get; }
    public string UsesLabel { get; }
    public float Charge01 { get; }
    public bool IsReady { get; }
    public bool IsDepleted { get; }
    public bool IsActive { get; }

    public bool Equals(AbilitySlotState other) =>
        IsReady == other.IsReady &&
        IsDepleted == other.IsDepleted &&
        IsActive == other.IsActive &&
        Mathf.Abs(Charge01 - other.Charge01) < 0.01f &&
        string.Equals(Name, other.Name, StringComparison.Ordinal) &&
        string.Equals(OptionName, other.OptionName, StringComparison.Ordinal) &&
        string.Equals(StateLabel, other.StateLabel, StringComparison.Ordinal) &&
        string.Equals(UsesLabel, other.UsesLabel, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is AbilitySlotState other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(Name, StateLabel, UsesLabel, IsReady, IsActive);
}

/// <summary>アビリティ（AbilityBase）の描画状態。</summary>
public sealed class AbilityHudState : IEquatable<AbilityHudState>
{
    public static readonly AbilityHudState Hidden = new([], 0, string.Empty, false);

    public AbilityHudState(IReadOnlyList<AbilitySlotState> slots, int activeIndex, string controlsHint, bool isVisible = true)
    {
        Slots = slots ?? [];
        ActiveIndex = activeIndex;
        ControlsHint = controlsHint ?? string.Empty;
        IsVisible = isVisible && Slots.Count > 0;
    }

    public IReadOnlyList<AbilitySlotState> Slots { get; }
    public int ActiveIndex { get; }
    public string ControlsHint { get; }
    public bool IsVisible { get; }

    public bool Equals(AbilityHudState? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;
        if (IsVisible != other.IsVisible ||
            ActiveIndex != other.ActiveIndex ||
            !string.Equals(ControlsHint, other.ControlsHint, StringComparison.Ordinal) ||
            Slots.Count != other.Slots.Count)
            return false;

        for (int i = 0; i < Slots.Count; i++)
        {
            if (!Slots[i].Equals(other.Slots[i]))
                return false;
        }

        return true;
    }

    public override bool Equals(object? obj) => Equals(obj as AbilityHudState);
    public override int GetHashCode() => HashCode.Combine(ActiveIndex, ControlsHint, Slots.Count, IsVisible);
}

/// <summary>最下部フッター（サーバー表記・ロビー待機情報）の描画状態。</summary>
public sealed class FooterHudState : IEquatable<FooterHudState>
{
    public static readonly FooterHudState Hidden = new(string.Empty, false);

    public FooterHudState(string text, bool isVisible = true, string? lobbyInfoText = null)
    {
        Text = text ?? string.Empty;
        LobbyInfoText = lobbyInfoText ?? string.Empty;
        IsVisible = isVisible && (Text.Length > 0 || LobbyInfoText.Length > 0);
    }

    public string Text { get; }
    public string LobbyInfoText { get; }
    public bool IsVisible { get; }

    public bool Equals(FooterHudState? other) =>
        other is not null &&
        IsVisible == other.IsVisible &&
        string.Equals(Text, other.Text, StringComparison.Ordinal) &&
        string.Equals(LobbyInfoText, other.LobbyInfoText, StringComparison.Ordinal);

    public override bool Equals(object? obj) => Equals(obj as FooterHudState);
    public override int GetHashCode() => HashCode.Combine(Text, LobbyInfoText, IsVisible);
}

/// <summary>中央下トースト通知（ShowHint 代替）のペイロード。</summary>
public sealed class ToastHudPayload
{
    public ToastHudPayload(string title, string body, float duration = 4f, Color? accent = null, bool isAlert = false)
    {
        Title = title ?? string.Empty;
        Body = body ?? string.Empty;
        Duration = duration;
        Accent = accent ?? (isAlert ? UiColors.AlertAmber : UiColors.UnitBlue);
        IsAlert = isAlert;
    }

    public string Title { get; }
    public string Body { get; }
    public float Duration { get; }
    public Color Accent { get; }
    public bool IsAlert { get; }
}
