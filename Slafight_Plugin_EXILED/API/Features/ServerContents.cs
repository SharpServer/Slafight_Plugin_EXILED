using System;
using System.IO;
using System.Linq;
using Exiled.API.Features;

namespace Slafight_Plugin_EXILED.API.Features;

/// <summary>
/// サーバー固有のコンテンツ (音声・アニメーション・ObjectPrefab マップ・実行時の状態) を置く ServerContents の配置。
/// </summary>
/// <remarks>
/// ルートは <see cref="Config.AudioReferences"/> (既定は <c>EXILED/ServerContents</c>) で、ServerContents-Git の作業ツリーそのもの。
/// <see cref="State"/> だけはサーバーごとに違うので Git で管理しない。
/// </remarks>
public static class ServerContents
{
    /// <summary>ServerContents のルート。音声ファイルの相対パスもここを基準にする。</summary>
    public static string Root => Plugin.Singleton.Config.AudioReferences;

    /// <summary>Filmmaker のクリップ (<c>*.json</c>)・シーン (<c>*.scene.json</c>)・<c>templates/</c>。</summary>
    public static string Animations => Path.Combine(Root, "Animations");

    /// <summary>ObjectPrefab の保存マップ (<c>&lt;マップ名&gt;.json</c>)。</summary>
    public static string ObjectPrefabMaps => Path.Combine(Root, "ObjectPrefabMaps");

    /// <summary>コマンドで書き換わる実行時の状態。サーバーごとに違うので Git では管理しない。</summary>
    public static string State => Path.Combine(Root, "State");

    /// <summary>待機ロビーで再生するアニメーション名。</summary>
    public static string LobbyAnimationStatePath => Path.Combine(State, "LobbyAnimation.txt");

    /// <summary>管理者ごとのデバッグ HUD 設定 (ポート別)。</summary>
    public static string DebugHudDirectory => Path.Combine(State, "DebugHud");

    /// <summary>以前の保存先 (<c>EXILED/Configs/Slafight_Plugin_EXILED</c>)。移行にだけ使う。</summary>
    private static string LegacyConfigDirectory => Path.Combine(Paths.Configs, nameof(Slafight_Plugin_EXILED));

    /// <summary>
    /// 以前の保存先に残っているファイルを ServerContents へ移す。移し先に別の内容のファイルがあるときは上書きせず残す。
    /// </summary>
    internal static void MigrateLegacyConfigDirectory()
    {
        string legacy = LegacyConfigDirectory;
        if (!Directory.Exists(legacy))
            return;

        try
        {
            string legacyAnimations = Path.Combine(legacy, "animations");

            // Studio のトークンは今はメモリだけに持つ。古いファイルは移さずに消す。
            DeleteFile(Path.Combine(legacyAnimations, ".studio-token"));
            MoveFile(Path.Combine(legacyAnimations, ".lobby_active"), LobbyAnimationStatePath);

            MoveTree(legacyAnimations, Animations);
            MoveTree(Path.Combine(legacy, "Maps"), ObjectPrefabMaps);
            MoveTree(Path.Combine(legacy, "DebugHud"), DebugHudDirectory);
            DeleteEmptyDirectories(legacy);
        }
        catch (Exception exception)
        {
            Log.Error($"[ServerContents] {legacy} からの移行に失敗しました: {exception}");
        }

        if (Directory.Exists(legacy))
            Log.Warn($"[ServerContents] {legacy} に移せなかったファイルが残っています。中身を確認して {Root} へ移してください。");
    }

    private static void MoveTree(string source, string destination)
    {
        if (!Directory.Exists(source))
            return;

        string root = Path.GetFullPath(source).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        foreach (string file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            MoveFile(file, Path.Combine(destination, Path.GetFullPath(file).Substring(root.Length)));
    }

    private static void MoveFile(string source, string destination)
    {
        if (!File.Exists(source))
            return;

        if (File.Exists(destination))
        {
            if (Enumerable.SequenceEqual(File.ReadAllBytes(source), File.ReadAllBytes(destination)))
                File.Delete(source);
            else
                Log.Warn($"[ServerContents] {destination} が既にあるため {source} は移しませんでした。");

            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.Move(source, destination);
        Log.Info($"[ServerContents] {source} → {destination}");
    }

    private static void DeleteFile(string path)
    {
        if (File.Exists(path))
            File.Delete(path);
    }

    private static void DeleteEmptyDirectories(string directory)
    {
        foreach (string child in Directory.GetDirectories(directory))
            DeleteEmptyDirectories(child);

        if (!Directory.EnumerateFileSystemEntries(directory).Any())
            Directory.Delete(directory);
    }
}
