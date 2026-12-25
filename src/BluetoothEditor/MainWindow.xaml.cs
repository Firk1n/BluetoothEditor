using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using BluetoothEditor.Helpers;
using BluetoothEditor.Models;
using BluetoothEditor.ViewModels;
using BluetoothEditor.Views;

namespace BluetoothEditor;

public partial class MainWindow : Window
{
    private MainViewModel ViewModel => (MainViewModel)DataContext;
    private System.Windows.Forms.NotifyIcon? _trayIcon;
    private DeviceSwitchOverlay? _overlay;
    private bool _isExiting;

    // Green accent matching the UI theme
    private static readonly Color IconBgColor = Color.FromArgb(110, 207, 110); // #6ECF6E
    private static readonly Color IconFgColor = Color.FromArgb(10, 10, 10);    // #0A0A0A

    public MainWindow()
    {
        InitializeComponent();
        Loaded += MainWindow_Loaded;
    }

    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        SetWindowIcon();
        ViewModel.Initialize(this);
        SetupTrayIcon();

        _overlay = new DeviceSwitchOverlay();
        ViewModel.DeviceNotified += OnDeviceNotified;
        ViewModel.ActiveDeviceChanged += UpdateTrayTooltip;
        ViewModel.RadioAttentionRequested += OnRadioAttentionRequested;

        // The startup radio check ran in the view model's constructor, before the tray icon existed.
        ViewModel.AnnouncePendingRadioWarning();
    }

    /// <summary>
    /// Surfaces adapter drift where it will actually be seen. The app usually sits minimised in the
    /// tray, so a message on the Bluetooth tab would go unread until something broke.
    /// </summary>
    private void OnRadioAttentionRequested(string message)
    {
        if (_trayIcon == null) return;

        _trayIcon.BalloonTipTitle = "Bluetooth adapter needs attention";
        _trayIcon.BalloonTipText = Truncate(message, 200);
        _trayIcon.BalloonTipIcon = System.Windows.Forms.ToolTipIcon.Warning;
        _trayIcon.ShowBalloonTip(10000);
    }

    private void ShowBluetoothTab()
    {
        ShowAndActivate();

        if (BluetoothTab != null)
            RootTabs.SelectedItem = BluetoothTab;
    }

    private void OnDeviceNotified(DeviceNotification notification)
    {
        UpdateTrayTooltip();

        if (!ViewModel.ShowNotificationOnSwitch) return;

        _overlay?.ShowDevice(
            notification,
            (NotificationPosition)ViewModel.SelectedNotificationPositionIndex,
            (NotificationMonitor)ViewModel.SelectedNotificationMonitorIndex,
            ViewModel.NotificationDurationSeconds);
    }

    private void UpdateTrayTooltip()
    {
        if (_trayIcon == null) return;

        var device = ViewModel.CurrentAudioDevice;
        _trayIcon.Text = string.IsNullOrEmpty(device)
            ? "BluetoothEditor"
            : $"BluetoothEditor — {Truncate(device, 50)}";
    }

    // NotifyIcon.Text throws above 127 characters; capping the device name keeps the tooltip readable too.
    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..(maxLength - 1)] + "…";

    private static Bitmap DrawIconBitmap(int size)
    {
        var bitmap = new Bitmap(size, size);
        using var g = Graphics.FromImage(bitmap);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        g.Clear(Color.Transparent);

        // Fill the entire bitmap with the circle — no padding
        using var brush = new SolidBrush(IconBgColor);
        g.FillEllipse(brush, 0, 0, size, size);

        var fontSize = size * 0.40f;
        using var font = new Font("Segoe UI", fontSize, System.Drawing.FontStyle.Bold);
        using var textBrush = new SolidBrush(IconFgColor);
        var textSize = g.MeasureString("BT", font);
        g.DrawString("BT", font, textBrush, (size - textSize.Width) / 2, (size - textSize.Height) / 2);

        return bitmap;
    }

    private void SetWindowIcon()
    {
        // Create a proper .ico in memory with multiple sizes for crisp display
        // Windows taskbar uses the largest size that fits; 256px ensures sharp rendering
        var icoBytes = CreateMultiResolutionIco(16, 24, 32, 48, 64, 256);
        using var ms = new MemoryStream(icoBytes);
        var decoder = new IconBitmapDecoder(ms, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        // Use the largest frame
        var frame = decoder.Frames.OrderByDescending(f => f.PixelWidth).First();
        Icon = frame;
    }

    private static byte[] CreateMultiResolutionIco(params int[] sizes)
    {
        // ICO format: header (6 bytes) + directory entries (16 bytes each) + PNG image data
        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms);

        // ICO header
        writer.Write((short)0);           // reserved
        writer.Write((short)1);           // type: ICO
        writer.Write((short)sizes.Length); // image count

        // Prepare PNG data for each size
        var pngDataList = new byte[sizes.Length][];
        for (int i = 0; i < sizes.Length; i++)
        {
            using var bitmap = DrawIconBitmap(sizes[i]);
            using var pngMs = new MemoryStream();
            bitmap.Save(pngMs, ImageFormat.Png);
            pngDataList[i] = pngMs.ToArray();
        }

        // Calculate data offset: header (6) + directory entries (16 * count)
        int dataOffset = 6 + 16 * sizes.Length;

        // Write directory entries
        for (int i = 0; i < sizes.Length; i++)
        {
            var s = sizes[i];
            writer.Write((byte)(s >= 256 ? 0 : s)); // width (0 = 256)
            writer.Write((byte)(s >= 256 ? 0 : s)); // height
            writer.Write((byte)0);  // color palette
            writer.Write((byte)0);  // reserved
            writer.Write((short)1); // color planes
            writer.Write((short)32); // bits per pixel
            writer.Write(pngDataList[i].Length); // data size
            writer.Write(dataOffset);            // data offset
            dataOffset += pngDataList[i].Length;
        }

        // Write PNG data
        for (int i = 0; i < sizes.Length; i++)
            writer.Write(pngDataList[i]);

        return ms.ToArray();
    }

    private void SetupTrayIcon()
    {
        _trayIcon = new System.Windows.Forms.NotifyIcon
        {
            Icon = CreateTrayIcon(),
            Visible = true
        };

        UpdateTrayTooltip();

        var menu = new System.Windows.Forms.ContextMenuStrip();
        // The rotation is rebuilt on open so the list and its checkmark are always current.
        menu.Opening += (_, _) => Dispatcher.Invoke(() => BuildTrayMenu(menu));

        _trayIcon.ContextMenuStrip = menu;
        _trayIcon.DoubleClick += (_, _) => Dispatcher.Invoke(ShowAndActivate);

        // Clicking the adapter warning should land on the tab that can fix it, not just any window.
        _trayIcon.BalloonTipClicked += (_, _) => Dispatcher.Invoke(ShowBluetoothTab);
    }

    private void BuildTrayMenu(System.Windows.Forms.ContextMenuStrip menu)
    {
        menu.Items.Clear();

        var switchable = ViewModel.AudioDevices.Where(d => d.IsInRotation && d.IsActive).ToList();
        if (switchable.Count > 0)
        {
            var header = new System.Windows.Forms.ToolStripMenuItem("Output device") { Enabled = false };
            menu.Items.Add(header);

            foreach (var device in switchable)
            {
                var item = new System.Windows.Forms.ToolStripMenuItem(Truncate(device.DisplayName, 40))
                {
                    Checked = device.IsDefault,
                    CheckOnClick = false
                };

                var captured = device;
                item.Click += (_, _) => Dispatcher.Invoke(() =>
                {
                    if (ViewModel.SetDefaultAudioDeviceCommand.CanExecute(captured))
                        ViewModel.SetDefaultAudioDeviceCommand.Execute(captured);
                });

                menu.Items.Add(item);
            }

            menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        }

        menu.Items.Add("Show", null, (_, _) => Dispatcher.Invoke(ShowAndActivate));
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => Dispatcher.Invoke(() => { _isExiting = true; Close(); }));
    }

    private static System.Drawing.Icon CreateTrayIcon()
    {
        using var bitmap = DrawIconBitmap(32);
        var hIcon = bitmap.GetHicon();
        try
        {
            using var icon = System.Drawing.Icon.FromHandle(hIcon);
            return (System.Drawing.Icon)icon.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr handle);

    private void ShowAndActivate()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
        Focus();
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (ViewModel.IsCapturingHotkey)
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            ViewModel.OnHotkeyCaptured(key, Keyboard.Modifiers);
            e.Handled = true;
        }
        else if (ViewModel.IsCapturingInputHotkey)
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            ViewModel.OnInputHotkeyCaptured(key, Keyboard.Modifiers);
            e.Handled = true;
        }
    }

    private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!_isExiting && ViewModel.MinimizeToTray)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        _isExiting = true;

        ViewModel.DeviceNotified -= OnDeviceNotified;
        ViewModel.ActiveDeviceChanged -= UpdateTrayTooltip;

        ViewModel.Cleanup();
        _overlay?.Cleanup();

        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }
    }

    private void UploadIcon_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "Image files|*.png;*.jpg;*.jpeg;*.ico;*.bmp",
            Title = "Choose a custom icon"
        };
        if (dialog.ShowDialog() != true) return;

        string destPath;
        try
        {
            var iconsDir = DeviceIconHelper.IconsFolder;
            Directory.CreateDirectory(iconsDir);

            var destFileName = Path.GetFileName(dialog.FileName);
            destPath = Path.Combine(iconsDir, destFileName);
            if (File.Exists(destPath))
                destPath = Path.Combine(iconsDir,
                    $"{Path.GetFileNameWithoutExtension(destFileName)}_{DateTime.Now:yyyyMMddHHmmss}{Path.GetExtension(destFileName)}");

            File.Copy(dialog.FileName, destPath);
        }
        catch (Exception ex)
        {
            // Copying can fail on permissions, a locked source, or a full disk — don't take the app down.
            ViewModel.StatusText = $"Couldn't add that icon: {ex.Message}";
            return;
        }

        ViewModel.AddCustomIcon(destPath);
        AssignIconFromPopup(sender, destPath);
    }

    private void IconPickerButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is string iconKey)
            AssignIconFromPopup(sender, iconKey);
    }

    /// <summary>
    /// Walks up from the clicked button to the containing Popup, whose PlacementTarget is the toggle
    /// carrying the device as its DataContext.
    /// </summary>
    private void AssignIconFromPopup(object sender, string iconKey)
    {
        DependencyObject? current = sender as DependencyObject;
        Popup? popup = null;

        while (current != null)
        {
            if (current is Popup p)
            {
                popup = p;
                break;
            }
            current = LogicalTreeHelper.GetParent(current)
                      ?? System.Windows.Media.VisualTreeHelper.GetParent(current);
        }

        if (popup?.PlacementTarget is not ToggleButton toggle) return;

        toggle.IsChecked = false; // close popup
        if (toggle.DataContext is AudioDeviceInfo device)
            ViewModel.SetDeviceIcon(device, iconKey);
    }
}
