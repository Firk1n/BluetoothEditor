using System.IO;
using System.IO.Pipes;
using System.Windows;

using Application = System.Windows.Application;

namespace BluetoothEditor;

public partial class App : Application
{
    /// <summary>Far enough off-screen that the window is never composited where anyone can see it.</summary>
    private const double OffScreenCoordinate = -32000;

    private Mutex? _mutex;
    private bool _ownsMutex;
    private CancellationTokenSource? _pipeCts;

    protected override void OnStartup(StartupEventArgs e)
    {
        _mutex = new Mutex(true, "BluetoothEditor_SingleInstance", out bool isNew);
        _ownsMutex = isNew;

        if (!isNew)
        {
            // Signal the existing instance to show its window
            try
            {
                using var client = new NamedPipeClientStream(".", "BluetoothEditorPipe", PipeDirection.Out);
                client.Connect(1000);
                using var writer = new StreamWriter(client);
                writer.Write("SHOW");
            }
            catch { }

            Shutdown();
            return;
        }

        base.OnStartup(e);

        var mw = new MainWindow();
        MainWindow = mw;

        if (e.Args.Contains(Helpers.StartupRegistryHelper.MinimizedArgument))
            ShowHiddenForInitialization(mw);
        else
            mw.Show();

        // Listen for signals from new instances
        _pipeCts = new CancellationTokenSource();
        _ = ListenForShowSignalAsync(_pipeCts.Token);
    }

    /// <summary>
    /// The window's Loaded handler is what sets up the tray icon and global hotkeys, so it has to be
    /// shown at least once even when starting minimized. Showing it off-screen and unactivated avoids
    /// the visible flash that a plain Show()/Hide() produces.
    /// </summary>
    private static void ShowHiddenForInitialization(MainWindow mw)
    {
        mw.WindowStartupLocation = WindowStartupLocation.Manual;
        mw.ShowInTaskbar = false;
        mw.ShowActivated = false;
        mw.Left = OffScreenCoordinate;
        mw.Top = OffScreenCoordinate;

        mw.Show();  // Loaded fires synchronously here
        mw.Hide();

        mw.ShowInTaskbar = true;
        mw.ShowActivated = true;
        CenterOnPrimaryScreen(mw);
    }

    /// <summary>WindowStartupLocation only applies to the first Show, so centre it by hand afterwards.</summary>
    private static void CenterOnPrimaryScreen(Window window)
    {
        var work = SystemParameters.WorkArea;
        var width = double.IsNaN(window.Width) ? window.ActualWidth : window.Width;
        var height = double.IsNaN(window.Height) ? window.ActualHeight : window.Height;

        window.Left = work.Left + (work.Width - width) / 2;
        window.Top = work.Top + (work.Height - height) / 2;
    }

    private async Task ListenForShowSignalAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var server = new NamedPipeServerStream("BluetoothEditorPipe", PipeDirection.In);
                await server.WaitForConnectionAsync(ct);
                using var reader = new StreamReader(server);
                var message = await reader.ReadToEndAsync(ct);
                if (message == "SHOW")
                {
                    Dispatcher.Invoke(() =>
                    {
                        if (MainWindow is not { } window) return;

                        window.Show();
                        window.WindowState = WindowState.Normal;
                        window.Activate();
                    });
                }
            }
            catch (OperationCanceledException) { break; }
            catch { }
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _pipeCts?.Cancel();
        _pipeCts?.Dispose();
        if (_ownsMutex)
            _mutex?.ReleaseMutex();
        _mutex?.Dispose();
        base.OnExit(e);
    }
}
