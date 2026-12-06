using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using FsForge.Presentation.Services;

namespace FsForge.App.Services;

/// <summary>
/// Finds FlashTool and starts it with an image. The MSI of FlashTool installs "FlashTool.exe" into
/// "Program Files\FlashTool-net10" or "Program Files\FlashTool-net8" unless another folder was chosen; the
/// Start menu and Desktop shortcuts it creates ("FlashTool (.NET N)") point to the exe wherever it went.
/// </summary>
public sealed class FlashToolLauncher : IFlashTool
{
    private const string ExeName = "FlashTool.exe";
    private static readonly string[] Variants = { "10", "8" };

    public string? Find(string? configuredPath)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            string path = configuredPath.Trim().Trim('"');
            if (File.Exists(path)) return path;
            string inFolder = Path.Combine(path, ExeName);
            if (File.Exists(inFolder)) return inFolder;
        }
        foreach (string candidate in InstalledCandidates())
        {
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    public void Open(string executable, string imagePath)
    {
        // Shell execution, so that the administrator rights prompt of FlashTool appears.
        Process.Start(new ProcessStartInfo
        {
            FileName = executable,
            Arguments = "\"" + imagePath + "\"",
            WorkingDirectory = Path.GetDirectoryName(executable) ?? "",
            UseShellExecute = true,
        })?.Dispose();
    }

    /// <summary>Default install folders first (no COM needed), then the targets of the shortcuts the installer made.</summary>
    private static IEnumerable<string> InstalledCandidates()
    {
        string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (programFiles.Length > 0)
            foreach (string n in Variants) yield return Path.Combine(programFiles, $"FlashTool-net{n}", ExeName);

        foreach (string n in Variants)
        {
            string name = $"FlashTool (.NET {n})";
            foreach (Environment.SpecialFolder folder in new[] { Environment.SpecialFolder.CommonPrograms, Environment.SpecialFolder.Programs })
            {
                string root = Environment.GetFolderPath(folder);
                if (root.Length > 0 && ShortcutTarget(Path.Combine(root, name, name + ".lnk")) is { } target) yield return target;
            }
            foreach (Environment.SpecialFolder folder in new[] { Environment.SpecialFolder.CommonDesktopDirectory, Environment.SpecialFolder.DesktopDirectory })
            {
                string root = Environment.GetFolderPath(folder);
                if (root.Length > 0 && ShortcutTarget(Path.Combine(root, name + ".lnk")) is { } target) yield return target;
            }
        }
    }

    /// <summary>The program a .lnk file starts, read through the Windows Script Host; null when there is none.</summary>
    private static string? ShortcutTarget(string lnk)
    {
        if (!File.Exists(lnk)) return null;
        object? shell = null, shortcut = null;
        try
        {
            Type? type = Type.GetTypeFromProgID("WScript.Shell");
            if (type is null) return null;
            shell = Activator.CreateInstance(type);
            if (shell is null) return null;
            shortcut = ((dynamic)shell).CreateShortcut(lnk);
            string? target = ((dynamic)shortcut!).TargetPath as string;
            return string.Equals(Path.GetFileName(target), ExeName, StringComparison.OrdinalIgnoreCase) ? target : null;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or ArgumentException
                                       or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            return null;
        }
        finally
        {
            if (shortcut is not null && Marshal.IsComObject(shortcut)) Marshal.FinalReleaseComObject(shortcut);
            if (shell is not null && Marshal.IsComObject(shell)) Marshal.FinalReleaseComObject(shell);
        }
    }
}
