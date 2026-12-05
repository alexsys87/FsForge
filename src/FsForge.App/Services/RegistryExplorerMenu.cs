using System.IO;
using System.Runtime.InteropServices;
using FsForge.Presentation.Services;
using FsForge.Presentation.Settings;
using Microsoft.Win32;

namespace FsForge.App.Services;

/// <summary>
/// "Open with FsForge" in the Explorer context menu, written for the current Windows user under
/// HKCU\Software\Classes, so no administrator rights are needed and the file associations of the user are not
/// changed. For each extension:
/// <list type="bullet">
/// <item>SystemFileAssociations\.ext\shell\FsForge.Open — the menu item itself (on Windows 11 under
/// "Show more options");</item>
/// <item>.ext\OpenWithList\FsForge.exe and Applications\FsForge.exe\SupportedTypes — FsForge in the
/// "Open with" submenu, which Windows 11 shows in its short menu too.</item>
/// </list>
/// What was written is recorded in HKCU\Software\FsForge\ExplorerMenu, so that it can be removed exactly,
/// also by the MSI installer when the program is uninstalled (<c>FsForge.exe --unregister-explorer-menu</c>).
/// </summary>
public sealed class RegistryExplorerMenu : IExplorerMenu
{
    public const string RegisterSwitch = "--register-explorer-menu";
    public const string UnregisterSwitch = "--unregister-explorer-menu";

    private const string Classes = @"Software\Classes";
    private const string Verb = "FsForge.Open";
    private const string StateKey = @"Software\FsForge\ExplorerMenu";

    private readonly string _exe;
    private readonly string _exeName;

    private RegistryExplorerMenu(string exe)
    {
        _exe = exe;
        _exeName = Path.GetFileName(exe);
    }

    /// <summary>The menu for this process; null when it is not started from its own exe (for example "dotnet FsForge.dll").</summary>
    public static RegistryExplorerMenu? ForThisProcess()
    {
        string? exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe) || !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            || string.Equals(Path.GetFileNameWithoutExtension(exe), "dotnet", StringComparison.OrdinalIgnoreCase))
            return null;
        return new RegistryExplorerMenu(exe);
    }

    private string Command => $"\"{_exe}\" \"%1\"";

    public IReadOnlyList<string> Registered()
    {
        using RegistryKey? state = Registry.CurrentUser.OpenSubKey(StateKey);
        return state?.GetValue("Extensions") is string[] list ? list : Array.Empty<string>();
    }

    /// <summary>The program the item starts; null when it is off.</summary>
    public string? RegisteredExecutable()
    {
        using RegistryKey? state = Registry.CurrentUser.OpenSubKey(StateKey);
        return state?.GetValue("Executable") as string;
    }

    public void Register(IReadOnlyList<string> extensions)
    {
        if (extensions.Count == 0) throw new ArgumentException("No extensions.", nameof(extensions));
        string title = L.T("Открыть с помощью FsForge");
        RegistryKey user = Registry.CurrentUser;

        // Extensions dropped from the list since the last time lose the item; the rest are written anew.
        bool createdApplication;
        using (RegistryKey? state = user.OpenSubKey(StateKey))
        {
            string[] old = state?.GetValue("Extensions") as string[] ?? Array.Empty<string>();
            foreach (string ext in old.Except(extensions, StringComparer.OrdinalIgnoreCase)) RemoveExtension(ext);
            if (state is not null)
            {
                createdApplication = state.GetValue("CreatedApplicationKey") is int created && created != 0;
            }
            else
            {
                using RegistryKey? existing = user.OpenSubKey($@"{Classes}\Applications\{_exeName}");
                createdApplication = existing is null;
            }
        }

        using (RegistryKey app = user.CreateSubKey($@"{Classes}\Applications\{_exeName}"))
        {
            app.SetValue("FriendlyAppName", "FsForge");
            using (RegistryKey command = app.CreateSubKey(@"shell\open\command")) command.SetValue("", Command);
            using (RegistryKey icon = app.CreateSubKey("DefaultIcon")) icon.SetValue("", $"\"{_exe}\",0");
            app.DeleteSubKeyTree("SupportedTypes", throwOnMissingSubKey: false);
            using RegistryKey types = app.CreateSubKey("SupportedTypes");
            foreach (string ext in extensions) types.SetValue(ext, "");
        }

        foreach (string ext in extensions)
        {
            using (RegistryKey verb = user.CreateSubKey($@"{Classes}\SystemFileAssociations\{ext}\shell\{Verb}"))
            {
                verb.SetValue("MUIVerb", title);
                verb.SetValue("Icon", $"\"{_exe}\",0");
                // FsForge shows one image at a time: offer the item for a single file only.
                verb.SetValue("MultiSelectModel", "Single");
                using RegistryKey command = verb.CreateSubKey("command");
                command.SetValue("", Command);
            }
            user.CreateSubKey($@"{Classes}\{ext}\OpenWithList\{_exeName}").Dispose();
        }

        using (RegistryKey state = user.CreateSubKey(StateKey))
        {
            state.SetValue("Extensions", extensions.ToArray(), RegistryValueKind.MultiString);
            state.SetValue("Executable", _exe);
            state.SetValue("CreatedApplicationKey", createdApplication ? 1 : 0, RegistryValueKind.DWord);
        }
        NotifyShell();
    }

    public void Unregister()
    {
        RegistryKey user = Registry.CurrentUser;
        string[] old;
        bool createdApplication;
        using (RegistryKey? state = user.OpenSubKey(StateKey))
        {
            if (state is null) return;
            old = state.GetValue("Extensions") as string[] ?? Array.Empty<string>();
            createdApplication = state.GetValue("CreatedApplicationKey") is int created && created != 0;
        }
        foreach (string ext in old) RemoveExtension(ext);

        string appPath = $@"{Classes}\Applications\{_exeName}";
        if (createdApplication)
        {
            user.DeleteSubKeyTree(appPath, throwOnMissingSubKey: false);
        }
        else
        {
            // The key was there before FsForge added itself (Windows writes it when the program is chosen in
            // "Open with"): keep it, and with it any association the user made, and take back only the list.
            using RegistryKey? app = user.OpenSubKey(appPath, writable: true);
            if (app is not null)
            {
                app.DeleteSubKeyTree("SupportedTypes", throwOnMissingSubKey: false);
                app.DeleteValue("FriendlyAppName", throwOnMissingValue: false);
            }
        }
        user.DeleteSubKeyTree(StateKey, throwOnMissingSubKey: false);
        DeleteIfEmpty(user, @"Software\FsForge");
        NotifyShell();
    }

    /// <summary>
    /// After the program has been moved (or a newer copy put elsewhere) the item would start a file that is gone:
    /// point it at this copy. An item that starts another existing copy is left alone.
    /// </summary>
    public void RepairIfMoved()
    {
        string? exe = RegisteredExecutable();
        if (exe is null || string.Equals(exe, _exe, StringComparison.OrdinalIgnoreCase) || File.Exists(exe)) return;
        IReadOnlyList<string> extensions = Registered();
        if (extensions.Count > 0) Register(extensions);
    }

    /// <summary>
    /// Handles the switches the MSI installer starts the program with; true when one was given (the program then
    /// exits without a window). Registration uses the extensions from the settings of the user.
    /// </summary>
    public static bool TryRunSwitch(string[] args, out int exitCode)
    {
        exitCode = 0;
        if (args.Length != 1 || (args[0] != RegisterSwitch && args[0] != UnregisterSwitch)) return false;
        try
        {
            RegistryExplorerMenu? menu = ForThisProcess();
            if (menu is null)
            {
                exitCode = 2;
                return true;
            }
            if (args[0] == UnregisterSwitch)
            {
                // Removing one copy (say the .NET 8 one) leaves an item that starts another existing copy.
                string? target = menu.RegisteredExecutable();
                if (target is null || string.Equals(target, menu._exe, StringComparison.OrdinalIgnoreCase) || !File.Exists(target))
                    menu.Unregister();
            }
            else
            {
                AppSettings settings = new SettingsStore().Load();
                L.Set(settings.Language);
                menu.Register(ExplorerMenuExtensions.Parse(settings.ExplorerMenuExtensions, out _) ?? ExplorerMenuExtensions.Defaults);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            exitCode = 1;
        }
        return true;
    }

    private void RemoveExtension(string ext)
    {
        RegistryKey user = Registry.CurrentUser;
        user.DeleteSubKeyTree($@"{Classes}\SystemFileAssociations\{ext}\shell\{Verb}", throwOnMissingSubKey: false);
        DeleteIfEmpty(user, $@"{Classes}\SystemFileAssociations\{ext}\shell");
        DeleteIfEmpty(user, $@"{Classes}\SystemFileAssociations\{ext}");
        user.DeleteSubKeyTree($@"{Classes}\{ext}\OpenWithList\{_exeName}", throwOnMissingSubKey: false);
        DeleteIfEmpty(user, $@"{Classes}\{ext}\OpenWithList");
        DeleteIfEmpty(user, $@"{Classes}\{ext}");
    }

    /// <summary>Deletes a key that has neither values nor subkeys (one FsForge created and emptied).</summary>
    private static void DeleteIfEmpty(RegistryKey root, string path)
    {
        using (RegistryKey? key = root.OpenSubKey(path))
        {
            if (key is null || key.SubKeyCount > 0 || key.ValueCount > 0) return;
        }
        try
        {
            root.DeleteSubKey(path, throwOnMissingSubKey: false);
        }
        catch (InvalidOperationException)
        {
            // Got a subkey in the meantime.
        }
    }

    /// <summary>Tells Explorer that associations changed, so that open windows show the new menu at once.</summary>
    private static void NotifyShell()
    {
        const int ShcneAssocChanged = 0x08000000;
        SHChangeNotify(ShcneAssocChanged, 0, IntPtr.Zero, IntPtr.Zero);
    }

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);
}
