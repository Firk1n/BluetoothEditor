# BluetoothEditor

A Windows tray app for managing audio output/input devices and paired Bluetooth devices —
switch the default endpoint by hotkey, auto-switch to a headset the moment it connects, and
toggle each Bluetooth device's `ConnectOnStart` ("auto-connect") flag.

## Features

- **Live device tracking** — registers a Core Audio `IMMNotificationClient` and a WinRT
  `DeviceWatcher`, so the app reacts to headsets connecting, docks unplugging, and Windows
  re-pointing the default endpoint on its own.
- **On-screen banner** when a device connects, drops, or becomes the default. Configurable
  position, monitor, and duration.
- **Hotkey rotation** — cycle the default output/input through a chosen set of devices.
  Disconnected devices are skipped.
- **Auto-switch rules** — mark a device to become default as soon as it connects, and
  optionally revert to the previous device when it drops.
- **Auto-connect toggle** — writes `ConnectOnStart` under
  `HKLM\SYSTEM\CurrentControlSet\Services\BTHPORT\Parameters\Devices\<MAC>` via a small
  elevated helper, then restarts the Bluetooth radio or service so it takes effect.
- **Adapter picker** — Windows drives only one Bluetooth radio at a time, so on a machine with both
  an onboard radio and a USB dongle the loser reports problem code 31 and its devices simply never
  appear. Pick a preferred adapter and the app disables the rest via `pnputil`. That disable persists
  across reboots, so the preference holds without the app needing to win anything at boot.
- Per-device rename and custom icons, tray quick-switch menu, start-with-Windows.

## Notes on the adapter picker

The startup check is **unelevated and silent** — a WMI read of `ConfigManagerErrorCode`. It never
raises a UAC prompt on its own; if the layout has drifted it only shows a message, and acting on it
stays an explicit click. In the steady state it is a no-op.

Two states are deliberately *not* actionable:

- **Preferred adapter unplugged** — disabling the remaining radio here would leave the machine with
  no Bluetooth at all.
- **Warning dismissed** — `SuppressRadioHardenPrompt` stops the nudge without touching hardware.

Pairings live on the adapter, not in Windows, so switching adapters orphans every paired device;
the confirmation dialog says so.

## Layout

| Path | What it is |
|---|---|
| `src/BluetoothEditor` | The WPF app (.NET 9, `net9.0-windows10.0.19041.0`) |
| `src/BluetoothEditor.ElevatedHelper` | Console helper that runs elevated to write HKLM, restart the radio, and enable/disable adapters |
| `tests/BluetoothEditor.Tests` | xUnit tests over the pure logic (rotation, BT matching, icon guessing, sorting) |
| `installer/setup.iss` | Inno Setup script |

The app runs unelevated. Only the auto-connect toggle needs admin, which is why it shells out
to `BluetoothEditor.ElevatedHelper.exe` with `runas` rather than elevating the whole app.

## Build

```
dotnet build BluetoothEditor.sln
dotnet test BluetoothEditor.sln
```

## Publish

Build output is not committed. To produce the portable (framework-dependent) build:

```
dotnet publish src/BluetoothEditor/BluetoothEditor.csproj -c Release -o publish-portable-fdd
dotnet publish src/BluetoothEditor.ElevatedHelper/BluetoothEditor.ElevatedHelper.csproj -c Release -o publish-portable-fdd
```

Then, for the installer (requires [Inno Setup 6](https://jrsoftware.org/isdl.php)):

```
ISCC installer\setup.iss
```

## Runtime data

Settings and custom icons live in `%APPDATA%\BluetoothEditor\` — not next to the executable,
so they survive upgrades and work for non-admin users.

## Requirements

- Windows 10 2004 (build 19041) or later
- [.NET 9 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/9.0)
