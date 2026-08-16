using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using BluetoothEditor.Helpers;
using BluetoothEditor.Interop;
using BluetoothEditor.Models;

// WinForms is referenced for the tray icon, which brings the System.Drawing equivalents into scope.
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;

namespace BluetoothEditor.Views;

public partial class DeviceSwitchOverlay : Window
{
    private static readonly Color AccentSwitched = Color.FromRgb(0x6E, 0xCF, 0x6E);      // green
    private static readonly Color AccentConnected = Color.FromRgb(0x5E, 0xC8, 0xF0);     // blue
    private static readonly Color AccentDisconnected = Color.FromRgb(0xE0, 0xA4, 0x58);  // amber

    private readonly Storyboard _fadeIn;
    private readonly Storyboard _fadeOut;
    private System.Threading.Timer? _dismissTimer;
    private bool _isClosed;

    /// <summary>
    /// Bumped on every ShowDevice. The dismiss timer and the fade-out's Completed handler both carry
    /// the generation they belong to, so a banner raised mid-fade can't be hidden by the old one.
    /// </summary>
    private int _showGeneration;
    private int _fadeOutGeneration = -1;

    public DeviceSwitchOverlay()
    {
        InitializeComponent();

        _fadeIn = new Storyboard();
        var fadeInAnim = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150));
        Storyboard.SetTarget(fadeInAnim, Banner);
        Storyboard.SetTargetProperty(fadeInAnim, new PropertyPath("Opacity"));
        _fadeIn.Children.Add(fadeInAnim);

        _fadeOut = new Storyboard();
        var fadeOutAnim = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(300));
        Storyboard.SetTarget(fadeOutAnim, Banner);
        Storyboard.SetTargetProperty(fadeOutAnim, new PropertyPath("Opacity"));
        _fadeOut.Children.Add(fadeOutAnim);
        _fadeOut.Completed += OnFadeOutCompleted;
    }

    public void ShowDevice(
        DeviceNotification notification,
        NotificationPosition position,
        NotificationMonitor monitor,
        double durationSeconds)
    {
        if (_isClosed) return;

        _dismissTimer?.Dispose();
        _dismissTimer = null;

        // Invalidates any in-flight fade-out: beginning the fade-in below takes over the Opacity
        // animation, but the old storyboard's Completed handler can still arrive and would otherwise
        // hide the banner we are about to show.
        var generation = ++_showGeneration;

        DeviceNameText.Text = notification.DisplayName;
        ApplyKind(notification);
        ApplyIcon(notification.IconKey);

        Show();

        // Force layout so we know the actual size before positioning against the screen edge.
        UpdateLayout();

        PositionOnScreen(position, monitor);

        _fadeIn.Begin();

        _dismissTimer = new System.Threading.Timer(
            _ => OnDismissTimerElapsed(generation), null,
            TimeSpan.FromSeconds(durationSeconds), Timeout.InfiniteTimeSpan);
    }

    private void ApplyKind(DeviceNotification notification)
    {
        var (caption, accent) = notification.Kind switch
        {
            DeviceNotificationKind.Connected => ("Connected", AccentConnected),
            DeviceNotificationKind.Disconnected => ("Disconnected", AccentDisconnected),
            _ => (notification.IsInput ? "Recording Device" : "Playback Device", AccentSwitched)
        };

        CategoryText.Text = caption;
        IconBrush.Color = accent;
        CategoryText.Foreground = new SolidColorBrush(accent);
        BannerBorderBrush.Color = Color.FromArgb(0x60, accent.R, accent.G, accent.B);
    }

    private void ApplyIcon(string iconKey)
    {
        var customPath = DeviceIconHelper.ResolveCustomIconPath(iconKey);

        if (customPath != null)
        {
            try
            {
                IconImage.Source = IconKeyToImageSourceConverter.LoadBitmap(customPath, decodeWidth: 56);
                IconImage.Visibility = Visibility.Visible;
                IconPath.Data = null;
                IconPath.Visibility = Visibility.Collapsed;
                return;
            }
            catch
            {
                // Fall through to the built-in geometry below.
            }
        }

        IconImage.Source = null;
        IconImage.Visibility = Visibility.Collapsed;
        IconPath.Data = System.Windows.Application.Current.Resources[iconKey] as Geometry
                        ?? System.Windows.Application.Current.Resources["Icon.SpeakerHifi"] as Geometry;
        IconPath.Visibility = Visibility.Visible;
    }

    private void OnDismissTimerElapsed(int generation)
    {
        // Runs on a thread-pool thread; the dispatcher may already be tearing down at app exit.
        if (_isClosed || Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;

        try
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (_isClosed || generation != _showGeneration) return;
                _fadeOutGeneration = generation;
                _fadeOut.Begin();
            });
        }
        catch (TaskCanceledException)
        {
            // Dispatcher shut down between the check and the post.
        }
    }

    private void OnFadeOutCompleted(object? sender, EventArgs e)
    {
        // A newer banner appeared while this one was fading; it owns the window now.
        if (_isClosed || _fadeOutGeneration != _showGeneration) return;
        Hide();
    }

    private void PositionOnScreen(NotificationPosition position, NotificationMonitor monitor)
    {
        var screen = GetTargetWorkArea(monitor);
        const double margin = 20;

        switch (position)
        {
            case NotificationPosition.TopLeft:
                Left = screen.Left + margin;
                Top = screen.Top + margin;
                break;
            case NotificationPosition.TopCenter:
                Left = screen.Left + (screen.Width - ActualWidth) / 2;
                Top = screen.Top + margin;
                break;
            case NotificationPosition.TopRight:
                Left = screen.Right - ActualWidth - margin;
                Top = screen.Top + margin;
                break;
            case NotificationPosition.BottomLeft:
                Left = screen.Left + margin;
                Top = screen.Bottom - ActualHeight - margin;
                break;
            case NotificationPosition.BottomCenter:
                Left = screen.Left + (screen.Width - ActualWidth) / 2;
                Top = screen.Bottom - ActualHeight - margin;
                break;
            case NotificationPosition.BottomRight:
                Left = screen.Right - ActualWidth - margin;
                Top = screen.Bottom - ActualHeight - margin;
                break;
        }
    }

    /// <summary>
    /// Work area of the requested monitor, in DIPs. SystemParameters.WorkArea only ever describes the
    /// primary display, so anything but Primary has to go through the monitor APIs.
    /// </summary>
    private Rect GetTargetWorkArea(NotificationMonitor monitor)
    {
        if (monitor == NotificationMonitor.Primary)
            return SystemParameters.WorkArea;

        try
        {
            var handle = monitor switch
            {
                NotificationMonitor.Cursor when MonitorInterop.GetCursorPos(out var pt)
                    => MonitorInterop.MonitorFromPoint(pt, MonitorInterop.MONITOR_DEFAULTTOPRIMARY),
                NotificationMonitor.ActiveWindow
                    => MonitorInterop.MonitorFromWindow(MonitorInterop.GetForegroundWindow(), MonitorInterop.MONITOR_DEFAULTTOPRIMARY),
                _ => IntPtr.Zero
            };

            var work = MonitorInterop.GetWorkArea(handle);
            if (work == null) return SystemParameters.WorkArea;

            return DeviceRectToDips(work.Value);
        }
        catch
        {
            return SystemParameters.WorkArea;
        }
    }

    private Rect DeviceRectToDips(MonitorInterop.RECT rect)
    {
        var source = PresentationSource.FromVisual(this);
        var transform = source?.CompositionTarget?.TransformFromDevice;

        if (transform == null)
            return new Rect(rect.Left, rect.Top, rect.Width, rect.Height);

        var topLeft = transform.Value.Transform(new Point(rect.Left, rect.Top));
        var bottomRight = transform.Value.Transform(new Point(rect.Right, rect.Bottom));
        return new Rect(topLeft, bottomRight);
    }

    public void Cleanup()
    {
        _isClosed = true;
        _fadeOut.Completed -= OnFadeOutCompleted;
        _dismissTimer?.Dispose();
        _dismissTimer = null;
        Close();
    }
}
