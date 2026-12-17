using System;
using Exiled.API.Enums;
using Exiled.API.Features;
using Exiled.API.Features.Items;
using Exiled.Events.EventArgs.Player;
using Exiled.Permissions.Extensions;
using Slafight_Plugin_EXILED.API.Core.Commands;
using Slafight_Plugin_EXILED.API.Core.Enums;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.API.Features.FilmmakerAnimations;
using Slafight_Plugin_EXILED.CustomItems.Accesibilities.InventoryChat;
using Slafight_Plugin_EXILED.CustomRoles.SCPs;
using Slafight_Plugin_EXILED.Extensions;
using Slafight_Plugin_EXILED.ProximityChat;
using UserSettings.ServerSpecific;

using PlayerHandlers = Exiled.Events.Handlers.Player;
using ServerHandlers = Exiled.Events.Handlers.Server;

namespace Slafight_Plugin_EXILED.API.Core.Features;

/// <summary>
/// Server Specific Settings のキーバインドを、対応する処理へ渡します。
/// </summary>
public sealed class InputHandler : EventHandlerBase
{
    /// <inheritdoc />
    public override void RegisterEvents()
    {
        ServerSpecificSettingsSync.ServerOnSettingValueReceived += OnSettingValueReceived;
        ServerHandlers.WaitingForPlayers += RestoreDebugMode;
        ServerHandlers.RestartingRound += DebugMode.ClearAll;
        PlayerHandlers.Left += OnLeft;

        base.RegisterEvents();
    }

    /// <inheritdoc />
    public override void UnregisterEvents()
    {
        ServerSpecificSettingsSync.ServerOnSettingValueReceived -= OnSettingValueReceived;
        ServerHandlers.WaitingForPlayers -= RestoreDebugMode;
        ServerHandlers.RestartingRound -= DebugMode.ClearAll;
        PlayerHandlers.Left -= OnLeft;
        DebugMode.ClearAll();

        base.UnregisterEvents();
    }

    private static void OnLeft(LeftEventArgs ev) => DebugMode.Remove(ev.Player);

    /// <summary>
    /// ラウンド再開後、設定画面の値からデバッグ表示を入れ直します。
    /// </summary>
    private static void RestoreDebugMode()
    {
        foreach (Player player in Player.List)
        {
            if (!player.IsSafePlayer()) continue;

            if (!ServerSpecificUserSettings.IsDebugModeSelected(player)) continue;

            if (!player.CheckPermission(DebugCommand.PermissionNode)) continue;

            DebugMode.Set(player, true);
        }
    }

    private static void OnSettingValueReceived(ReferenceHub hub, ServerSpecificSettingBase setting)
    {
        if (Player.Get(hub) is not { } player || !player.IsSafePlayer()) return;

        // テキスト欄は押下ではなく入力確定で届く。キーバインドとは別に拾う。
        if (setting is SSPlaintextSetting { SyncInputText: not null } text)
        {
            HandleText(player, text.SettingId, text.SyncInputText);

            return;
        }

        // 2 択のトグルも押下ではなく値の変化で届く。
        if (setting is SSTwoButtonsSetting twoButtons)
        {
            HandleTwoButtons(player, twoButtons);

            return;
        }

        if (setting is not SSKeybindSetting { SyncIsPressed: true } keybind) return;

        // Filmmaker Studio 稼働中は対象プレイヤーの操作キーを Studio リモコンとして優先処理する。
        if (FilmmakerStudioServer.TryHandleRemoteKeybind(player, keybind.SettingId))
            return;

        // ボイスの切り替えは死んでいても許可する。
        if (keybind.SettingId == ServerSpecifics.ProximityChatKeybindSettingId)
        {
            ActivateHandler.ToggleProximityChat(player);

            return;
        }

        if (keybind.SettingId == ServerSpecifics.CannedChatKeybindSettingId)
        {
            CannedChatMenuApi.Toggle(player);

            return;
        }

        // インベントリを持たない役職向け文字メニューを開いている間だけ、
        // 既存の能力操作キーを選択操作として消費する。閉じれば通常処理へ戻る。
        if (CannedChatMenuApi.TryHandleTextInput(player, keybind.SettingId))
            return;

        if (!player.IsAlive) return;

        if (keybind.SettingId == ServerSpecifics.ItemModeSwitchKeybindSettingId)
        {
            if (player.CurrentItem is { } currentItem &&
                CustomItem.Of(currentItem.Serial) is CustomHybrid hybrid)
                hybrid.TrySwitchModeFromInput(currentItem.Serial, player);

            return;
        }

        if (keybind.SettingId == ServerSpecifics.AbilityUseKeybindSettingId)
        {
            UseActiveAbility(player);

            return;
        }

        if (keybind.SettingId == ServerSpecifics.AbilitySwitchKeybindSettingId)
        {
            AbilityBase.SelectNext(player);

            return;
        }

        if (keybind.SettingId == ServerSpecifics.AbilityOptionPreviousKeybindSettingId)
        {
            SwitchOption(player, AbilityOptionDirection.Previous);

            return;
        }

        if (keybind.SettingId == ServerSpecifics.AbilityOptionNextKeybindSettingId)
        {
            SwitchOption(player, AbilityOptionDirection.Next);

            return;
        }

        if (keybind.SettingId == ServerSpecifics.BlinkKeybindSettingId)
        {
            Scp173.Blink(player);

            return;
        }

        if (keybind.SettingId == ServerSpecifics.SuicideButtonKeybindSettingId)
        {
            Suicide(player);
        }
    }

    /// <summary>
    /// 銃を構えている間だけ、自害できます。
    /// </summary>
    private static void Suicide(Player player)
    {
        if (player.CurrentItem is not Firearm firearm)
            return;

        try
        {
            if (firearm.FirearmType is not (FirearmType.None or FirearmType.ParticleDisruptor))
            {
                firearm.PlaySound(1, AudioPooling.MixerChannel.Weapons);
                SpeakerApi.Play(API.Constants.AudioPaths.System.SuicideShot, $"{player.NetId}_suicideShotSound", player.Position, true);
            }
        }
        catch (Exception exception)
        {
            // 音が出せなくても自害そのものは通す。
            Log.Warn($"[Slafight] 自害音の再生に失敗しました ({player.Nickname}): {exception.Message}");
        }

        player.Kill("自害した");
    }

    /// <summary>
    /// いま選んでいる能力の選択肢を送ります。
    /// </summary>
    private static void SwitchOption(Player player, AbilityOptionDirection direction)
    {
        if (AbilityBase.Active(player) is not { } ability) return;

        if (!ability.TrySwitchOption(direction)) return;

        player.ShowHint(
            $"<size=22>{ability.DisplayName}: <color=#8fdcff>{ability.SelectedOption?.Name}</color></size>",
            2f);
    }

    /// <summary>
    /// 2 択設定の切り替えを受け取ります。デバッグ表示は <see cref="DebugCommand.PermissionNode"/> が必要です。
    /// </summary>
    private static void HandleTwoButtons(Player player, SSTwoButtonsSetting setting)
    {
        // 接続時の設定復元もここへ届くので、切り替えと同じ経路で見た目を合わせる。
        if (setting.SettingId == ServerSpecifics.AccessibilityModeSettingId)
        {
            NetworkVisibilityManager.RefreshPlayer(player);

            return;
        }

        if (setting.SettingId != ServerSpecifics.DebugModeSettingId) return;

        // A が ON。定義 (ServerSpecifics の SSTwoButtonsSetting) の並びと合わせている。
        bool enabled = !setting.SyncIsB;

        if (enabled && !player.CheckPermission(DebugCommand.PermissionNode))
        {
            setting.SyncIsB = true;
            DebugMode.Set(player, false);
            player.ShowHint("<size=22>デバッグモードは管理者専用です。</size>", 3f);

            return;
        }

        DebugMode.Set(player, enabled);
    }

    /// <summary>
    /// テキスト設定の入力を受け取ります。
    /// </summary>
    private static void HandleText(Player player, int settingId, string text)
    {
        if (settingId == ServerSpecifics.RpNameSettingId)
        {
            RPNameSetter.SetInputName(player, text);

            return;
        }

        if (settingId == ServerSpecifics.SecretPasscodeSettingId)
        {
            RPNameSetter.SetPasscode(player, text);
        }
    }

    /// <summary>
    /// いま選んでいる能力を使います。使えなかった理由は本人にだけ返します。
    /// </summary>
    private static void UseActiveAbility(Player player)
    {
        if (AbilityBase.Active(player) is not { } ability)
            return;

        if (!ability.TryUse(out string failureReason) && failureReason is { Length: > 0 })
            player.ShowHint($"<size=22>{ability.DisplayName}: {failureReason}</size>", 2f);
    }
}
