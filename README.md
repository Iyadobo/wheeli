# Wheeli

A game-style app wheel for Windows. Hold `\`, point at an app, let go.

[![The wheel opening, picking apps and pairing two of them](docs/demo.gif)](docs/demo.mp4)

[Watch the full 44-second demo with sound](docs/demo.mp4)

## Install

You need 64-bit Windows 11. Windows 10 may work but has not been tried.

**From a release:** download `wheeli.zip` from Releases, unzip it and double-click `install.cmd`. It needs the .NET 9 Desktop Runtime:

```powershell
winget install Microsoft.DotNet.DesktopRuntime.9
```

**From the source:** clone the repo and double-click `install.cmd`. It builds the app first, which needs the .NET 9 SDK:

```powershell
winget install Microsoft.DotNet.SDK.9
```

Wheeli installs for your account only, in `%LOCALAPPDATA%\Programs\Wheeli`, and starts with Windows. Run `install.cmd` again to update. To remove it, run `uninstall.ps1`.

## Use

| To | Do this |
| --- | --- |
| Open an app full screen | Hold `\`, point at it, let go. A quick flick works too. |
| Open two apps side by side | Click the first, let go on the second. The first goes on the left. |
| Cancel | Let go in the middle, or press Esc |
| See more apps | Point at the **+** |
| Save an app to the + | Click it on the second wheel |
| Change a saved app, or the bottom one | Double-click it, then click another |
| Type a `\` | Tap the key as usual |
| Switch the wheel off or on | Tap Ctrl + left Alt together. While it is off, `\` is a normal key. |

It works well on a spare mouse button: set the button to `\` in your mouse's software.

The tray icon dims while the wheel is off, and it stays off after a restart. The tray menu has the same switch, and one for sounds.

![Two apps about to open side by side](docs/fuse.png)

![The second wheel](docs/second-wheel.png)

## If `\` does nothing

The wheel may be switched off. Tap Ctrl + left Alt together to switch it on.

Windows also hides key presses from Wheeli in two cases:

- The window in front is running as administrator. Click another window and try again.
- Wheeli was started from a folder that Windows gives low trust. Use the installed copy.

## Change the apps

The apps are in [`src/Apps.cs`](src/Apps.cs), one line each: name, position, how to start it, how to recognise its windows, colour and logo. `Get-StartApps` in PowerShell lists the ids of installed apps. Run `install.cmd` afterwards.

Apps that are not installed on a computer are left off its wheel. It checks when it starts, so restart Wheeli after installing one.

Saved slots belong to each computer and are kept in `slot.txt` next to the app.

## How it is put together

| File | Does |
| --- | --- |
| `HoldKey.cs` | Watches the `\` key: hold, flick, tap or accidental slip |
| `SwitchKeys.cs` | Spots Ctrl+Alt, which switches the wheel on and off |
| `CursorLeash.cs` | Keeps the cursor inside the wheel and catches clicks |
| `WheelWindow.cs` | Draws the wheel and decides what is picked |
| `Spotlight.cs`, `Screenshot.cs` | The blurred, darkened screen behind it |
| `Launcher.cs`, `Installed.cs` | Finds, starts and arranges app windows |
| `Sounds.cs` | Makes every sound from scratch |

To try it without opening anything, quit Wheeli from the tray and run `Wheeli.exe --pretend` from the folder it is installed in.

## License

The code is under the [MIT license](LICENSE). App names and logos belong to their owners and are not covered by it.
