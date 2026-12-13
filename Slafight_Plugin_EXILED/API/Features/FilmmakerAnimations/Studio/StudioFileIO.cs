using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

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

internal static class FilmmakerStudioSecurity
{
    private const string TokenFileName = ".studio-token";
    private static string activeToken;

    public static string Token => activeToken;
    public static string TokenPath => Path.Combine(FilmmakerAnimationStorage.DirectoryPath, TokenFileName);

    public static void Start()
    {
        byte[] bytes = new byte[32];
        using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(bytes);
        activeToken = BitConverter.ToString(bytes).Replace("-", string.Empty).ToLowerInvariant();
        Directory.CreateDirectory(FilmmakerAnimationStorage.DirectoryPath);
        File.WriteAllText(TokenPath, activeToken, new UTF8Encoding(false));
        try { chmod(TokenPath, Convert.ToUInt32("600", 8)); } catch { }
    }

    public static void Stop()
    {
        activeToken = null;
        try { if (File.Exists(TokenPath)) File.Delete(TokenPath); } catch { }
    }

    public static bool IsAuthorized(string candidate)
    {
        string expected = activeToken;
        if (expected == null || candidate == null) return false;
        int diff = expected.Length ^ candidate.Length;
        int max = Math.Max(expected.Length, candidate.Length);
        for (int i = 0; i < max; i++)
            diff |= (i < expected.Length ? expected[i] : 0) ^ (i < candidate.Length ? candidate[i] : 0);
        return diff == 0;
    }

    [DllImport("libc", EntryPoint = "chmod", SetLastError = true)]
    private static extern int chmod(string pathname, uint mode);
}
