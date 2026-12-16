using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;

namespace Slafight_Plugin_EXILED.API.Features.FilmmakerAnimations;

/// <summary>
/// <see cref="FilmmakerScene"/> を <c>Animations/&lt;name&gt;.scene.json</c> として読み書きします。
/// </summary>
public static class FilmmakerSceneStorage
{
    public const string FileSuffix = ".scene.json";

    private static readonly JsonSerializerSettings JsonSettings = new()
    {
        Formatting = Formatting.Indented,
        ReferenceLoopHandling = ReferenceLoopHandling.Ignore,
        TypeNameHandling = TypeNameHandling.None,
        NullValueHandling = NullValueHandling.Ignore,
    };

    public static string GetFilePath(string name)
        => Path.Combine(FilmmakerAnimationStorage.DirectoryPath, $"{name}{FileSuffix}");

    public static string GetRevision(string name)
    {
        if (!FilmmakerAnimationStorage.TryNormalizeName(name, out string normalized, out _)) return null;
        string path = GetFilePath(normalized);
        if (!File.Exists(path)) return null;
        using (var sha = SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(path))).Replace("-", string.Empty).ToLowerInvariant();
    }

    public static bool Exists(string name)
    {
        if (!FilmmakerAnimationStorage.TryNormalizeName(name, out string normalized, out _))
            return false;

        return File.Exists(GetFilePath(normalized));
    }

    public static bool TrySave(FilmmakerScene scene, out string path, out string error)
        => TrySave(scene, null, false, out path, out error);

    public static bool TrySave(FilmmakerScene scene, string baseRevision, bool force, out string path, out string error)
    {
        path = string.Empty;
        error = string.Empty;

        if (scene == null)
        {
            error = "Scene is null.";
            return false;
        }

        if (!FilmmakerAnimationStorage.TryNormalizeName(scene.Name, out string normalized, out error))
            return false;

        scene.Name = normalized;
        scene.UpdatedUtc = DateTime.UtcNow;
        scene.Normalize();

        try
        {
            Directory.CreateDirectory(FilmmakerAnimationStorage.DirectoryPath);
            path = Path.GetFullPath(GetFilePath(normalized));
            string root = Path.GetFullPath(FilmmakerAnimationStorage.DirectoryPath);
            if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                error = "Scene path escaped animations directory.";
                return false;
            }

            string currentRevision = File.Exists(path) ? GetRevision(normalized) : null;
            if (!force && baseRevision != null && currentRevision != null &&
                !string.Equals(baseRevision, currentRevision, StringComparison.Ordinal))
            {
                error = "conflict:" + currentRevision;
                return false;
            }

            StudioFileIO.WriteAtomic(path, Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(scene, JsonSettings)));
            return true;
        }
        catch (Exception exception)
        {
            error = exception.Message;
            return false;
        }
    }

    public static bool TryLoad(string name, out FilmmakerScene scene, out string error)
    {
        scene = null;
        error = string.Empty;

        if (!FilmmakerAnimationStorage.TryNormalizeName(name, out string normalized, out error))
            return false;

        try
        {
            Directory.CreateDirectory(FilmmakerAnimationStorage.DirectoryPath);
            string path = Path.GetFullPath(GetFilePath(normalized));
            if (!File.Exists(path))
            {
                error = $"Scene not found: {normalized}";
                return false;
            }

            scene = JsonConvert.DeserializeObject<FilmmakerScene>(File.ReadAllText(path), JsonSettings);
            if (scene == null)
            {
                error = $"Failed to deserialize scene: {normalized}";
                return false;
            }

            scene.Name = normalized;
            scene.Normalize();
            return true;
        }
        catch (Exception exception)
        {
            scene = null;
            error = exception.Message;
            return false;
        }
    }

    /// <summary>
    /// シーンを別名へ移します。移動先が既にあるときは上書きしません。
    /// </summary>
    public static bool TryRename(string oldName, string newName, out string normalizedNew, out string error)
    {
        normalizedNew = string.Empty;
        if (!FilmmakerAnimationStorage.TryNormalizeName(newName, out normalizedNew, out error))
            return false;

        if (Exists(normalizedNew))
        {
            error = $"Scene already exists: {normalizedNew}";
            return false;
        }

        if (!TryLoad(oldName, out FilmmakerScene scene, out error))
            return false;

        string loadedName = scene.Name;
        scene.Name = normalizedNew;
        if (!TrySave(scene, out _, out error))
            return false;

        return TryDelete(loadedName, out error);
    }

    public static bool TryDelete(string name, out string error)
    {
        error = string.Empty;
        if (!FilmmakerAnimationStorage.TryNormalizeName(name, out string normalized, out error))
            return false;

        try
        {
            string path = Path.GetFullPath(GetFilePath(normalized));
            if (!File.Exists(path))
            {
                error = $"Scene not found: {normalized}";
                return false;
            }

            File.Delete(path);
            return true;
        }
        catch (Exception exception)
        {
            error = exception.Message;
            return false;
        }
    }

    public static IReadOnlyList<string> GetSceneNames(string filter = null)
    {
        try
        {
            if (!Directory.Exists(FilmmakerAnimationStorage.DirectoryPath))
                return [];

            return
            [
                .. Directory.GetFiles(FilmmakerAnimationStorage.DirectoryPath, $"*{FileSuffix}")
                    .Select(file => Path.GetFileName(file))
                    .Where(name => name.EndsWith(FileSuffix, StringComparison.OrdinalIgnoreCase))
                    .Select(name => name.Substring(0, name.Length - FileSuffix.Length))
                    .Where(name => string.IsNullOrEmpty(filter) ||
                                   name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                    .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            ];
        }
        catch
        {
            return [];
        }
    }
}
