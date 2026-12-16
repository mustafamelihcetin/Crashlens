using System.IO;
using Microsoft.Win32;

namespace Lupa;

/// <summary>
/// Lupa was called Crashlens before 1.3. On first start it moves the old settings, log and copied dumps
/// over, and the sign-in entry, so nothing is lost and nothing is left behind. The Store copy never had
/// another name, so it has nothing to move.
/// </summary>
public static class Migration
{
    private const string OldName = "Crashlens";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static void FromCrashlens()
    {
        if (Autostart.IsPackaged) return;
        MoveFolder(Environment.SpecialFolder.ApplicationData);      // settings (state.json)
        MoveFolder(Environment.SpecialFolder.LocalApplicationData); // log, update choice, copied dumps
        MoveSignIn();
    }

    private static void MoveFolder(Environment.SpecialFolder root)
    {
        var from = Path.Combine(Environment.GetFolderPath(root), OldName);
        var to = Path.Combine(Environment.GetFolderPath(root), "Lupa");
        if (!Directory.Exists(from)) return;
        try
        {
            if (!Directory.Exists(to))
            {
                Directory.Move(from, to);
                return;
            }
            // Lupa already has a folder of its own: keep its files, bring over only what it lacks.
            foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            {
                var target = Path.Combine(to, Path.GetRelativePath(from, file));
                if (File.Exists(target)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Move(file, target);
            }
            Directory.Delete(from, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write($"Old {OldName} folder not moved: " + e.Message);
        }
    }

    /// <summary>"Start with Windows" stays on if it was on; the old entry would start a program that is gone.</summary>
    private static void MoveSignIn()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            if (k?.GetValue(OldName) is not string) return;
            k.DeleteValue(OldName, throwOnMissingValue: false);
            if (k.GetValue("Lupa") is null) k.SetValue("Lupa", $"\"{Environment.ProcessPath}\" --tray");
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            Log.Write("Old sign-in entry not moved: " + e.Message);
        }
    }
}
