using CentralAuth;
using Exiled.API.Features;
using Exiled.Events.EventArgs.Player;
using Exiled.Permissions.Extensions;
using Slafight_Plugin_EXILED.API.Core.Commands;
using Slafight_Plugin_EXILED.API.Core.Features;
using UnityEngine;
using UserSettings.ServerSpecific;

using PlayerHandlers = Exiled.Events.Handlers.Player;

namespace Slafight_Plugin_EXILED.API.Features;

/// <summary>通常設定と操作キーを一つの一覧として送ります。</summary>
public static class ServerSpecifics
{
    // クライアントが ID ごとに値を保存するため、廃止したページ・HUD の番号は再利用しない。
    public const int HeaderSettingId = 0;
    public const int ProximityChatKeybindSettingId = 3;
    public const int CannedChatKeybindSettingId = 4;
    public const int RpNameSettingId = 5;
    public const int AbilityUseKeybindSettingId = 7;
    public const int AbilitySwitchKeybindSettingId = 8;
    public const int AbilityOptionPreviousKeybindSettingId = 9;
    public const int AbilityOptionNextKeybindSettingId = 10;
    public const int ItemModeSwitchKeybindSettingId = 12;
    public const int SuicideButtonKeybindSettingId = 13;
    public const int DocumentHintDurationSettingId = 15;
    public const int AccessibilityModeSettingId = 16;
    public const int SecretPasscodeSettingId = 18;
    private const int LegacyDebugModeSettingId = 19; // 旧設定の削除専用。
    private const int KeybindGroupSettingId = 21;
    public const int BlinkKeybindSettingId = 22;

    public const float DefaultDocumentHintDuration = 10f;
    public const float MinDocumentHintDuration = 1f;
    public const float MaxDocumentHintDuration = 60f;

    public static ServerSpecificSettingBase[] Settings() =>
    [
        new SSGroupHeader(
            HeaderSettingId,
            "シャープ鯖 機能設定",
            hint: "シャープ鯖特有機能の個人設定です。"),

        new SSPlaintextSetting(
            RpNameSettingId,
            "RPキャラクター名",
            "",
            20,
            hint: "RPのキャラ名です。設定した名前の後に本当の名前が表示されます。"),

        new SSSliderSetting(
            DocumentHintDurationSettingId,
            "資料表示時間",
            MinDocumentHintDuration,
            MaxDocumentHintDuration,
            DefaultDocumentHintDuration,
            false,
            "0.#",
            "{0}秒",
            hint: "Documentを調べた時に内容を表示する秒数です。"),

        new SSTwoButtonsSetting(
            AccessibilityModeSettingId,
            "アクセシビリティモード",
            "OFF",
            "ON",
            hint: "一部のモデルを見やすい表示へ切り替えます。"),

        new SSPlaintextSetting(
            SecretPasscodeSettingId,
            "シークレットパスコード",
            "00000",
            5,
            hint: "特別な場面で必要となるかもしれません・・・"),

        new SSGroupHeader(KeybindGroupSettingId, "操作キー"),

        new SSKeybindSetting(
            ProximityChatKeybindSettingId,
            "近接チャット",
            KeyCode.V,
            true,
            false,
            hint: "一部の利用可能ロールで、近接チャットを使用するのに必要です。Vを推奨します。"),

        new SSKeybindSetting(
            CannedChatKeybindSettingId,
            "定型文通信メニュー",
            KeyCode.Y,
            true,
            false,
            hint: "定型文通信メニューを開閉します。役職によって表示と内容が変わります。Yを推奨します。"),

        new SSKeybindSetting(
            AbilityUseKeybindSettingId,
            "アビリティ使用",
            KeyCode.LeftAlt,
            true,
            false,
            hint: "HUDの Ability に表示されている選択中アビリティを発動します。左Altを推奨します。"),

        new SSKeybindSetting(
            AbilitySwitchKeybindSettingId,
            "アビリティ切り替え",
            KeyCode.Mouse2,
            true,
            false,
            hint: "HUDに Ability 1/2 のように表示されている場合、次のアビリティへ切り替えます。中マウスボタンを推奨します。"),

        new SSKeybindSetting(
            AbilityOptionPreviousKeybindSettingId,
            "アビリティオプション左",
            KeyCode.LeftArrow,
            true,
            false,
            hint: "選択中アビリティに複数のオプションがある場合、前のオプションへ切り替えます。左矢印キーを推奨します。"),

        new SSKeybindSetting(
            AbilityOptionNextKeybindSettingId,
            "アビリティオプション右",
            KeyCode.RightArrow,
            true,
            false,
            hint: "選択中アビリティに複数のオプションがある場合、次のオプションへ切り替えます。右矢印キーを推奨します。"),

        new SSKeybindSetting(
            ItemModeSwitchKeybindSettingId,
            "アイテムモード切り替え",
            KeyCode.G,
            true,
            false,
            hint: "Hybridアイテムのモードを切り替えます。Gを推奨します。"),

        new SSKeybindSetting(
            SuicideButtonKeybindSettingId,
            "自害ボタン",
            KeyCode.K,
            true,
            false,
            hint: "銃器や近接武器を所持しているときに自分に向けて攻撃します。Kを推奨します。"),

        new SSKeybindSetting(
            BlinkKeybindSettingId,
            "瞬き",
            KeyCode.X,
            true,
            false,
            hint: "SCP-173を見ている間、自分のタイミングで瞬きして目の乾きを戻します。2人で見るときは交互に使うと止め続けられます。Xを推奨します。"),
    ];

    public static bool IsManagedSettingId(int settingId) =>
        settingId is HeaderSettingId or RpNameSettingId or DocumentHintDurationSettingId or
            AccessibilityModeSettingId or SecretPasscodeSettingId or LegacyDebugModeSettingId or KeybindGroupSettingId or
            ProximityChatKeybindSettingId or CannedChatKeybindSettingId or AbilityUseKeybindSettingId or
            AbilitySwitchKeybindSettingId or AbilityOptionPreviousKeybindSettingId or AbilityOptionNextKeybindSettingId or
            ItemModeSwitchKeybindSettingId or SuicideButtonKeybindSettingId or BlinkKeybindSettingId;

    public static void Send(Player player)
    {
        if (!NetGuards.IsReadyClient(player))
            return;

        ServerSpecificSettingsSync.SendToPlayer(player.ReferenceHub, ServerSpecificSettingsSync.DefinedSettings);
    }
}

/// <summary>接続時に設定を送り、権限を失ったプレイヤーのデバッグ表示を解除します。</summary>
public sealed class ServerSpecificsSync : EventHandlerBase
{
    public override void RegisterEvents()
    {
        PlayerAuthenticationManager.OnInstanceModeChanged += OnInstanceModeChanged;
        PlayerHandlers.ChangingGroup += OnChangingGroup;
        base.RegisterEvents();
    }

    public override void UnregisterEvents()
    {
        PlayerAuthenticationManager.OnInstanceModeChanged -= OnInstanceModeChanged;
        PlayerHandlers.ChangingGroup -= OnChangingGroup;
        base.UnregisterEvents();
    }

    private static void OnInstanceModeChanged(ReferenceHub hub, ClientInstanceMode mode)
    {
        if (mode == ClientInstanceMode.ReadyClient && Player.Get(hub) is { } player)
            ServerSpecifics.Send(player);
    }

    private static void OnChangingGroup(ChangingGroupEventArgs ev)
    {
        if (!NetGuards.IsReadyClient(ev.Player))
            return;

        // 権限の反映を待つ。退出・ラウンド再開時には PlayerScope がキャンセルする。
        PlayerScope.Of(ev.Player).Delay(0.5f, player =>
        {
            if (!NetGuards.IsReadyClient(player))
                return;

            if (!player.CheckPermission(DebugCommand.PermissionNode) && DebugMode.IsEnabled(player))
                DebugMode.Set(player, false);
        });
    }
}
