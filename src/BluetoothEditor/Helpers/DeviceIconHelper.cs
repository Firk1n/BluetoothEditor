using System.IO;

namespace BluetoothEditor.Helpers;

public static class DeviceIconHelper
{
    // All built-in icon keys for the picker
    public static readonly string[] BuiltInIcons = new[]
    {
        "Icon.SpeakerHifi", "Icon.Headphones", "Icon.Headset", "Icon.Microphone",
        "Icon.MicrophoneStage", "Icon.Webcam", "Icon.Laptop", "Icon.Bluetooth",
        "Icon.Usb", "Icon.Megaphone", "Icon.Broadcast", "Icon.CellTower",
        "Icon.GameController", "Icon.Joystick", "Icon.VirtualReality",
        "Icon.Ear", "Icon.ChatCircleText", "Icon.DiscordLogo", "Icon.TwitchLogo",
        "Icon.AndroidLogo", "Icon.Alien", "Icon.Ghost", "Icon.Skull",
        "Icon.Heart", "Icon.Drone", "Icon.MagicWand", "Icon.Sword",
        "Icon.Butterfly", "Icon.Cat", "Icon.Cow",
        "Icon.Atom", "Icon.Axe", "Icon.Avocado", "Icon.Bathtub",
        "Icon.Cactus", "Icon.Cake", "Icon.Calculator", "Icon.Carrot",
        "Icon.Cheese", "Icon.ChefHat", "Icon.Clock",
    };

    private static readonly string[] IconExtensions = { "*.png", "*.jpg", "*.jpeg", "*.ico", "*.bmp" };

    /// <summary>
    /// Custom icons live under %APPDATA%, not next to the executable: the install directory is
    /// Program Files, which a standard user cannot write to, and its contents are replaced on upgrade.
    /// </summary>
    public static string IconsFolder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "BluetoothEditor",
        "Icons");

    /// <summary>The pre-%APPDATA% location, kept only so existing icons can be migrated out of it.</summary>
    private static readonly string LegacyIconsFolder = Path.Combine(AppContext.BaseDirectory, "Icons");

    /// <summary>Creates the icons folder and migrates anything left in the old install-relative folder.</summary>
    public static void EnsureIconsFolder()
    {
        try
        {
            Directory.CreateDirectory(IconsFolder);
            MigrateLegacyIcons();
        }
        catch
        {
            // Custom icons are optional; built-ins keep working.
        }
    }

    private static void MigrateLegacyIcons()
    {
        if (!Directory.Exists(LegacyIconsFolder)) return;
        if (string.Equals(LegacyIconsFolder, IconsFolder, StringComparison.OrdinalIgnoreCase)) return;

        foreach (var source in EnumerateIconFiles(LegacyIconsFolder))
        {
            try
            {
                var destination = Path.Combine(IconsFolder, Path.GetFileName(source));
                if (!File.Exists(destination))
                    File.Copy(source, destination);
            }
            catch
            {
                // Best effort — a locked or unreadable file just doesn't come across.
            }
        }
    }

    /// <summary>Returns true if the key is a file path (custom icon) rather than a built-in "Icon." key.</summary>
    public static bool IsCustomIcon(string key)
    {
        return !string.IsNullOrEmpty(key) && !key.StartsWith("Icon.");
    }

    /// <summary>
    /// Resolves a stored custom-icon path to a file that exists. Settings written before icons moved to
    /// %APPDATA% point at the old install folder, so fall back to a same-named file in the new one.
    /// </summary>
    public static string? ResolveCustomIconPath(string key)
    {
        if (!IsCustomIcon(key)) return null;
        if (File.Exists(key)) return key;

        try
        {
            var relocated = Path.Combine(IconsFolder, Path.GetFileName(key));
            return File.Exists(relocated) ? relocated : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Scans the Icons/ folder for PNG/JPG/ICO/BMP files and returns their full paths.</summary>
    public static string[] GetCustomIcons()
    {
        var files = EnumerateIconFiles(IconsFolder).ToList();
        files.Sort(StringComparer.OrdinalIgnoreCase);
        return files.ToArray();
    }

    private static IEnumerable<string> EnumerateIconFiles(string folder)
    {
        if (!Directory.Exists(folder)) yield break;

        foreach (var ext in IconExtensions)
        {
            string[] matches;
            try
            {
                matches = Directory.GetFiles(folder, ext);
            }
            catch
            {
                continue;
            }

            foreach (var match in matches)
                yield return match;
        }
    }

    // Display names for the picker
    public static string GetDisplayName(string iconKey)
    {
        if (IsCustomIcon(iconKey))
            return Path.GetFileNameWithoutExtension(iconKey);

        // Strip "Icon." prefix and add spaces before capitals
        var name = iconKey.Replace("Icon.", "");
        var result = new System.Text.StringBuilder();
        foreach (var c in name)
        {
            if (char.IsUpper(c) && result.Length > 0)
                result.Append(' ');
            result.Append(c);
        }
        return result.ToString();
    }

    public static string GuessIcon(string deviceName, string friendlyName, bool isInput)
    {
        var name = (deviceName + " " + friendlyName).ToLowerInvariant();

        // Input-specific
        if (isInput)
        {
            if (name.Contains("webcam") || name.Contains("camera"))
                return "Icon.Webcam";
            if (name.Contains("headset"))
                return "Icon.Headset";
            return "Icon.Microphone"; // default for input
        }

        // Output-specific
        if (name.Contains("headphone"))
            return "Icon.Headphones";
        if (name.Contains("headset"))
            return "Icon.Headset";
        if (name.Contains("speaker") || name.Contains("realtek") || name.Contains("hi-fi") || name.Contains("hifi"))
            return "Icon.SpeakerHifi";
        if (name.Contains("bluetooth") || name.Contains("bt "))
            return "Icon.Bluetooth";
        if (name.Contains("usb") || name.Contains("dac"))
            return "Icon.Usb";
        if (name.Contains("laptop") || name.Contains("built-in") || name.Contains("internal"))
            return "Icon.Laptop";
        if (name.Contains("monitor") || name.Contains("display") || name.Contains("hdmi") || name.Contains("displayport"))
            return "Icon.Broadcast";

        return "Icon.SpeakerHifi"; // default for output
    }
}
