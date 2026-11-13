# Embarr for Windows

A native Windows version of Embarr, in C# (.NET 10, WPF), using Windows' own Bluetooth (WinRT
`Windows.Devices.Bluetooth`). It is built on the Mac (`brew install dotnet`) and tested on a Windows laptop.

## Plan

1. **Bluetooth test** (`Probe/`, `./build-probe.sh`): finds the mug, reads everything Embarr reads, writes the mug's
   own target back unchanged, and listens for push events for 30 seconds. Writes a log next to itself. Status: built
   November 12, 2026, waiting on the first run on the laptop.
2. **Mug logic**: port `Sources/EmberCore` (protocol, programs, glides, heater pulsing below 120 °F, battery look,
   charger watch, update check) with its tests, run on GitHub's Windows runners.
3. **Tray app**: tray icon (the temperature is drawn inside the icon, since the Windows tray has no room for text
   beside it; goal and battery in the tooltip), the flyout panel, the right-click menu, the off-the-charger notification.
4. **Window and settings**: glide editor, light color, units, rename, forget this mug, start at sign-in, programs
   export/import in the Mac's file format.
5. **Releases and updates**: `Embarr-Windows-<version>.zip` on the same GitHub releases, a daily check, checksum plus a
   signature with Embarr's own key. No paid certificate, so SmartScreen asks "More info > Run anyway" once.
