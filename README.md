# DeckSleep

![Stream Deck XL with blue backlight showing through its blank keys](assets/stream-deck-xl.png)

Even when your Stream Deck displays a completely black screen, its backlight can still glow in a dark room. DeckSleep is a lightweight Windows tray app that automatically disables your Stream Deck when you lock your PC and re-enables it when you unlock, letting your Stream Deck go completely dark when you're away.

## Install or upgrade

1. Download [DeckSleep.exe](https://github.com/mattbuford/DeckSleep/releases/latest/download/DeckSleep.exe) on Windows 11 x64. The binary is unsigned. Exit any previous version from its tray menu.
2. Run the download from your normal account. On a fresh installation all supported connected decks are selected. Approve Windows elevation using the same account to register their controls. You can also install with no decks attached.
3. Right-click the grid icon in the notification area and open **Devices**. Each entry shows the model, USB instance suffix and current status. Check the decks you want to control. Upgrading from version 1.0 preserves your device pairing, startup settings and automatic switching preferences.
4. Check **Turn off on lock and restore on unlock**, press Win+L and unlock to test your hardware. Allow a moment for Elgato profiles to reconnect.

## Using multiple decks

Turn off, Turn on and Restart apply to every checked, connected deck. Restart requests a Windows device restart. Unchecking a connected deck that DeckSleep sees as disabled requests that it turn back on. Exit stops automatic switching and leaves the current state unchanged.

Windows USB change notifications refresh the list. Reopen Devices after plugging in a deck. New devices stay unchecked until selected. First selection requests one administrator approval per new device. Reconnecting a paired device with the same Windows instance ID reuses its tasks. Disconnected paired devices remain in the menu. With automatic switching enabled, a selected device reconnecting during lock is disabled and a disabled one returning while unlocked is enabled.

## Hardware recognition

Only physical USB device IDs for vendor 0FD9 with the following product IDs are accepted. Pedals (0086), other Elgato peripherals, unknown devices, child interfaces, network and virtual decks are excluded.

| Model | Product IDs |
| --- | --- |
| Original, 2019 | 0060, 006D |
| MK.2, Scissor | 0080, 00A5 |
| Mini, Mini MK.2, Discord | 0063, 0090, 00B3 |
| XL, XL 2022 | 006C, 008F |
| +, + XL | 0084, 00C6 |
| Neo, Studio | 009A, 00AA |
| Modules 6, 15 / MK.2 revision, 32 | 00B8, 00B9, 00BA |

IDs were checked against [Elgato HID documentation](https://docs.elgato.com/streamdeck/hid/) and [python-elgato-streamdeck](https://github.com/abcminiuser/python-elgato-streamdeck/blob/master/src/StreamDeck/ProductIDs.py). Physical testing confirmed that disabling the Stream Deck XL 2022 (008F) turned off its backlight and left the Pedal unaffected. Other models and multi-device setups were tested in simulation. Backlight behavior can vary by model and firmware, and the USB port may still supply power.

## Permissions and recovery

The app uses .NET Framework 4.8, Windows session events, Configuration Manager and Task Scheduler. It runs locally without network access. Intended for a single Windows user. The tray runs from %LOCALAPPDATA%\DeckSleep. Preferences and instance IDs stay under HKCU\Software\DeckSleep. Start with Windows controls the DeckSleep entry in the current user's Run key.

Each paired device has three SYSTEM tasks with fixed pnputil.exe commands for its instance ID. The installing user gets read and execute access. New task names use a device hash. Upgrades preserve the original task names for compatibility. For recovery, the enable task runs at boot for every paired device even if unchecked or automatic switching is off. If needed, run its enable task from Task Scheduler or enable the deck in Device Manager.

## Build and test

Run build.cmd to compile with the included Windows x64 .NET Framework compiler. Run test.cmd for simulated tests without making hardware changes. For a live check after installation, the following PowerShell command briefly disables all selected connected decks, verifies Windows problem code 22, and enables them again. Exit code 0 means success. This does not lock Windows.

~~~powershell
(Start-Process .\DeckSleep.exe -ArgumentList /test -Wait -PassThru).ExitCode
~~~

## Uninstall

Exit the tray app and run DeckSleep.exe /uninstall in Command Prompt from the original download directory. Approve task removal. This requests enablement of disabled paired devices, removes registered tasks, settings and startup, and deletes the installed copy when run from another location.
