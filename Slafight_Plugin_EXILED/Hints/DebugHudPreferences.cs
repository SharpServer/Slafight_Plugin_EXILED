using System;
using System.Collections.Generic;
using System.IO;
using Exiled.API.Features;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Slafight_Plugin_EXILED.API.Features;

namespace Slafight_Plugin_EXILED.Hints;

/// <summary>HUD 更新中はメモリだけを参照し、コマンドで変更が確定したときだけ保存します。</summary>
internal static class DebugHudPreferences
{
    private static readonly JsonSerializerSettings JsonSettings = new()
    {
        Formatting = Formatting.Indented,
        Converters = { new StringEnumConverter() },
    };

    private static Dictionary<string, DebugHudOptions> users = new();
    private static bool loadFailed;
    private static string FilePath => Path.Combine(ServerContents.DebugHudDirectory, $"{Server.Port}.json");

    internal static DebugHudOptions Get(string? userId) =>
        !string.IsNullOrEmpty(userId) && users.TryGetValue(userId, out var options)
            ? options : DebugHudOptions.Default;

    internal static void Clear()
    {
        users.Clear();
        loadFailed = false;
    }

    internal static void Load()
    {
        Clear();
        try
        {
            if (!File.Exists(FilePath)) return;

            var loaded = JsonConvert.DeserializeObject<Dictionary<string, DebugHudOptions>>(
                File.ReadAllText(FilePath), JsonSettings) ?? throw new InvalidDataException("Empty DebugHud data");
            foreach (var options in loaded.Values)
                if (!options.IsValid()) throw new InvalidDataException("Invalid DebugHud options");

            users = loaded;
        }
        catch (Exception ex)
        {
            // 読めなかったファイルを次のコマンドで上書きしない。
            loadFailed = true;
            Log.Error($"[DebugHud] 設定を読み込めませんでした: {ex}");
        }
    }

    internal static bool TrySave(string userId, DebugHudOptions options)
    {
        if (loadFailed || string.IsNullOrWhiteSpace(userId) || !options.IsValid()) return false;

        var updated = new Dictionary<string, DebugHudOptions>(users);
        if (options == DebugHudOptions.Default)
            updated.Remove(userId);
        else
            updated[userId] = options;

        try
        {
            string path = FilePath;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + ".tmp";
            File.WriteAllText(temp, JsonConvert.SerializeObject(updated, JsonSettings));
            if (File.Exists(path))
                File.Replace(temp, path, null);
            else
                File.Move(temp, path);

            users = updated;
            return true;
        }
        catch (Exception ex)
        {
            Log.Error($"[DebugHud] 設定を保存できませんでした: {ex}");
            return false;
        }
    }
}
