using System.IO;
using Microsoft.Win32;

namespace Crashlens;

/// <summary>
/// Start with Windows (current user only, no admin rights), quietly in the tray.
/// The setup copy uses the user's Run key. The Microsoft Store copy can't (its registry writes stay
/// inside the package), so it uses the package's own startup task instead, as Dusk does.
/// </summary>
public static class Autostart
{
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "Crashlens";
    /// <summary>Same id as the StartupTask in store\AppxManifest.xml.</summary>
    private const string TaskId = "CrashlensStartup";

    /// <summary>Running as the Store package (it has a package identity).</summary>
    public static bool IsPackaged { get; } = HasIdentity();

    private static bool HasIdentity()
    {
        try { return Windows.ApplicationModel.Package.Current is not null; }
        catch (InvalidOperationException) { return false; }
    }

    /// <summary>The Store copy started by Windows at sign-in: stay in the tray, like "--tray" for the setup copy.</summary>
    public static bool StartedAtSignIn
    {
        get
        {
            if (!IsPackaged) return false;
            try { return Windows.ApplicationModel.AppInstance.GetActivatedEventArgs()?.Kind == Windows.ApplicationModel.Activation.ActivationKind.StartupTask; }
            catch (Exception e) { Log.Write("Activation kind unknown: " + e.Message); return false; }
        }
    }

    public static async Task<bool> IsOnAsync()
    {
        if (!IsPackaged)
        {
            using var k = Registry.CurrentUser.OpenSubKey(Key);
            return k?.GetValue(Name) is string;
        }
        try
        {
            var task = await Windows.ApplicationModel.StartupTask.GetAsync(TaskId);
            return task.State is Windows.ApplicationModel.StartupTaskState.Enabled or Windows.ApplicationModel.StartupTaskState.EnabledByPolicy;
        }
        catch (Exception e) { Log.Write("Startup task unknown: " + e.Message); return false; }
    }

    /// <summary>Returns whether it is on afterwards (the user may have turned it off in Settings, which wins).</summary>
    public static async Task<bool> SetAsync(bool on)
    {
        if (!IsPackaged)
        {
            try
            {
                using var k = Registry.CurrentUser.CreateSubKey(Key);
                if (on) k.SetValue(Name, $"\"{Environment.ProcessPath}\" --tray");
                else k.DeleteValue(Name, false);
            }
            catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException)
            {
                Log.Write("Autostart not changed: " + e.Message);
            }
            return await IsOnAsync();
        }
        try
        {
            var task = await Windows.ApplicationModel.StartupTask.GetAsync(TaskId);
            if (!on)
            {
                if (task.State == Windows.ApplicationModel.StartupTaskState.Enabled) task.Disable();
                return false;
            }
            if (task.State is Windows.ApplicationModel.StartupTaskState.Enabled or Windows.ApplicationModel.StartupTaskState.EnabledByPolicy) return true;
            var state = await task.RequestEnableAsync();
            Log.Write("Startup task: " + state);
            return state is Windows.ApplicationModel.StartupTaskState.Enabled or Windows.ApplicationModel.StartupTaskState.EnabledByPolicy;
        }
        catch (Exception e) { Log.Write("Startup task not changed: " + e.Message); return false; }
    }
}
