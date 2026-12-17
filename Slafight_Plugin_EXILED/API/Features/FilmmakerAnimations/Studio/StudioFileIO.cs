using System;
using System.IO;
using System.Security.Cryptography;

namespace Slafight_Plugin_EXILED.API.Features.FilmmakerAnimations;

internal static class StudioFileIO
{
    public static void WriteAtomic(string path, byte[] bytes)
    {
        string directory = Path.GetDirectoryName(path);
        Directory.CreateDirectory(directory);
        string temp = Path.Combine(directory, "." + Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(true);
            }

            if (!File.Exists(path))
            {
                File.Move(temp, path);
                return;
            }

            try
            {
                File.Replace(temp, path, null);
            }
            catch (PlatformNotSupportedException)
            {
                ReplaceWithRollback(temp, path);
            }
            catch (IOException)
            {
                // Mono/Linux implementations vary; preserve the old file if the fallback move fails.
                ReplaceWithRollback(temp, path);
            }
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
        }
    }

    private static void ReplaceWithRollback(string temp, string path)
    {
        string backup = path + "." + Guid.NewGuid().ToString("N") + ".bak";
        File.Move(path, backup);
        try
        {
            File.Move(temp, path);
            File.Delete(backup);
        }
        catch
        {
            if (!File.Exists(path) && File.Exists(backup)) File.Move(backup, path);
            throw;
        }
    }

    public static string Sha256(byte[] bytes)
    {
        using (var sha = SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", string.Empty).ToLowerInvariant();
    }
}
