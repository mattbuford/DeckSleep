# DeckSleep

DeckSleep turns off an Elgato Stream Deck XL when you lock Windows and turns it back on when you unlock. It disables the Windows device, which extinguishes the backlight on the tested XL. It doesn't guarantee that the USB port loses electrical power.

## Install

1. Connect one Stream Deck XL (USB VID 0FD9, PID 008F). Other models, including the Pedal, are ignored.
2. Run [DeckSleep.exe](https://github.com/mattbuford/DeckSleep/releases/latest/download/DeckSleep.exe) from your usual Windows account. Approve the administrator prompt using the same account. The executable is unsigned.
3. Find the grid icon in the notification area, possibly under hidden icons. Right-click for status, Turn off, Turn on, Restart, automatic switching, startup and Exit.
4. Press Win+L and check the backlight. Unlock and confirm your profiles return. The Elgato software may take a moment to reconnect.

Designed for a single user on Windows 11 x64 with .NET Framework 4.8, Windows Management Instrumentation and Task Scheduler. Install from a local drive. Exit the existing tray instance before installing an update.

## Operation

The tray app subscribes to Windows session lock and unlock notifications. It must be running for automatic switching. Status is refreshed when opening the menu and briefly after operations. Restart uses Windows device restart. Exit leaves the current device state unchanged.

Setup copies the tray app to `%LOCALAPPDATA%\DeckSleep` and stores the paired instance ID and preferences in `HKCU\Software\DeckSleep`. Start with Windows controls the DeckSleep value under the current user's Run key.

Three tasks named `DeckSleep XL - enable`, `DeckSleep XL - disable` and `DeckSleep XL - restart` run as SYSTEM. The installing account receives read and execute permissions. Each action invokes Windows System32 pnputil.exe with a fixed verb and a validated local device ID. No elevated action runs the tray executable or reads a user-editable script. The enable task also runs at boot for recovery, independently of tray settings. No network access is needed.

## Build and test

Run `build.cmd` from the source checkout. This uses the x64 .NET Framework compiler bundled with Windows. No package restore is required.

From PowerShell in the build directory, run the following after installation to test the two tasks. This briefly disables the XL, verifies Windows reports problem code 22, then enables it and checks that it started. Exit code 0 indicates success. This test does not lock Windows.

```powershell
(Start-Process .\DeckSleep.exe -ArgumentList /test -Wait -PassThru).ExitCode
```

## Remove

Exit from the tray menu. From the directory containing the original download or build, run `DeckSleep.exe /uninstall` in Command Prompt. Approve removal of the tasks. This requests device enablement, removes startup and settings, and deletes the installed copy when run from another location. You can delete the original download afterward.

If recovery is needed, run the enable task from Task Scheduler or enable the XL in Device Manager. Reinstall to pair a replacement XL.
