using System.Windows;
using System.Windows.Threading;
using FsForge.App.Services;
using FsForge.App.Views;
using FsForge.Presentation.Mvvm;
using FsForge.Presentation.Services;
using FsForge.Presentation.Settings;
using FsForge.Presentation.Updates;
using FsForge.Presentation.ViewModels;

namespace FsForge.App;

/// <summary>Application entry point: wires the view model to the WPF services.</summary>
public partial class App : Application
{
    private MainViewModel? _viewModel;

    /// <summary>For the GitHub release checks; one for the whole process, as HttpClient is meant to be used.</summary>
    private static readonly System.Net.Http.HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(10) };

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // The MSI installer adds and removes the Explorer menu item through the program: no window then.
        if (RegistryExplorerMenu.TryRunSwitch(e.Args, out int exitCode))
        {
            Shutdown(exitCode);
            return;
        }
        DispatcherUnhandledException += OnUnhandledException;
        AsyncRelayCommand.UnhandledException = ex => ReportCrash(ex);

        var store = new SettingsStore();
        AppSettings settings = store.Load();
        // The language is fixed for the lifetime of the process: every window and list is built in it.
        L.Set(settings.Language);

        // Theme dictionaries are replaced before any control exists, not under a window that is already shown.
        Views.MainWindow.ApplyThemeResources(settings, Views.MainWindow.BackdropOf(settings));

        RegistryExplorerMenu? explorerMenu = RegistryExplorerMenu.ForThisProcess();
        try
        {
            explorerMenu?.RepairIfMoved();
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // The item keeps its old target; the settings dialog can write it again.
        }

        MainWindow? window = null;
        var dialogs = new DialogService(() => window, () => window?.SnackbarHost);
        _viewModel = new MainViewModel(dialogs, new ShellService(), new UiDispatcher(Dispatcher), store, settings, UpdateService.ForThisProcess(Http), explorerMenu, new FlashToolLauncher());
        window = new MainWindow(_viewModel);
        _viewModel.ExitRequested += () => window.Close();
        MainWindow = window;
        window.Show();

        // "Open with" and drag onto the executable pass the file as the first argument.
        if (e.Args.Length > 0 && !string.IsNullOrWhiteSpace(e.Args[0]))
        {
            string path = e.Args[0];
            window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, async () => await _viewModel.OpenPathAsync(path));
        }

        // A new release on GitHub is announced once the window is up (silent when offline or turned off).
        window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, async () => await _viewModel.CheckForUpdatesOnStartupAsync());
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _viewModel?.Dispose();
        base.OnExit(e);
    }

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        ReportCrash(e.Exception);
    }

    private static void ReportCrash(Exception ex)
    {
        string? log = WriteCrashLog(ex);
        // The plain system message box works even when the themed windows are the problem.
        MessageBox.Show(
            L.T("Непредвиденная ошибка. Открытый образ не изменён на диске.") + "\n\n" + ex.GetType().Name + ": " + ex.Message + (log is null ? "" : "\n\n" + log),
            "FsForge", MessageBoxButton.OK, MessageBoxImage.Error);
    }

    /// <summary>Writes the full exception with its stack trace so that a failure can be diagnosed later.</summary>
    private static string? WriteCrashLog(Exception ex)
    {
        try
        {
            string dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FsForge");
            System.IO.Directory.CreateDirectory(dir);
            string path = System.IO.Path.Combine(dir, "crash.log");
            System.IO.File.AppendAllText(path, DateTime.Now.ToString("u") + Environment.NewLine + ex + Environment.NewLine + Environment.NewLine);
            return path;
        }
        catch
        {
            return null;
        }
    }
}
