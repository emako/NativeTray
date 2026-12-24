[![NuGet](https://img.shields.io/nuget/v/NativeTray.svg)](https://nuget.org/packages/NativeTray) [![Actions](https://github.com/emako/NativeTray/actions/workflows/library.nuget.yml/badge.svg)](https://github.com/emako/NativeTray/actions/workflows/library.nuget.yml) [![Platform](https://img.shields.io/badge/platform-Windows-blue?logo=windowsxp&color=1E9BFA)](https://dotnet.microsoft.com/zh-cn/download/dotnet/latest/runtime)

# NativeTray

NativeTray is a modern, easy-to-use library for displaying tray icons (NotifyIcon) in .NET applications. It supports WPF, WinForms, and other .NET platforms, providing non-intrusive system notifications and quick access functionality in the Windows taskbar.

> Supports dark mode, custom icons, checkable menu items, and submenus.

## Features

- Native Win32 tray icon integration.
- Context menu with checkable, disabled, and bold items.
- Balloon notifications with custom title, text, and icon.
- Theme mode support (light, dark, system).
- Monochrome icons (`ShowAsMonochrome`) on both `Win32Icon` and `Win32Image`, auto-adapting to light/dark themes.
- Icon twinkle (`IsTwink` / `TwinkInterval`) by alternating the tray icon on and off.
- High DPI support for crisp icon rendering.
- Easy API for menu and icon management.

## Usage

Install NativeTray via NuGet:

```bash
dotnet add package NativeTray
```

Example usage:

```csharp
using System.NativeTray;

var trayIcon = new TrayIconHost
{
    ToolTipText = "NativeTray Demo.",
    Icon = ... // Load your icon handle here.
};

trayIcon.Menu = new TrayMenu
{
    new TrayMenuItem { Header = "Item 1", Command = new TrayCommand(_ => { /* action */ }) },
    new TraySeparator(),
    new TrayMenuItem { Header = "Exit", Command = new TrayCommand(_ => { trayIcon.Dispose(); Environment.Exit(0); }) }
};

trayIcon.ShowBalloonTip(3000, "Hello", "This is a balloon tip.", TrayToolTipIcon.Info);
```

The hidden window keeps the host alive until cleanup. Call `trayIcon.Dispose()` on the owning thread before its message loop exits, for example in WPF's `Application.Exit` or WinForms' `ApplicationExit`. The host also cleans up on a confirmed `WM_ENDSESSION`. Repeated disposal is safe.

From another thread, `Dispose()` queues a close request and returns immediately. The owning thread must continue processing messages. If the request cannot be queued, `Dispose()` throws `Win32Exception` and you can retry.

Menu item commands use the `ITrayCommand` abstraction. For simple actions, use `TrayCommand`.

You can set the tray icon theme mode:

```csharp
trayIcon.ThemeMode = TrayThemeMode.Dark;
```

You can render icons as monochrome (auto black/white for light/dark). For tray icons that follow system theme changes, bind with <c>IconSource</c> (do not pass a one-shot <c>Handle</c> copy):

```csharp
var icon = new Win32Icon(iconStream)
{
    ShowAsMonochrome = true,
    ThemeMode = TrayThemeMode.System,
};

var trayIcon = new TrayIconHost
{
    IconSource = icon,
    ThemeMode = TrayThemeMode.System,
};
```

Menu items can use the same `Win32Icon` / `Win32Image` objects directly:

```csharp
new TrayMenuItem
{
    Header = "Exit",
    Icon = new Win32Image(pngStream) { ShowAsMonochrome = true },
};
```

You can twinkle the tray icon (show/hide the icon at a fixed interval):

```csharp
trayIcon.TwinkInterval = TimeSpan.FromMilliseconds(500);
trayIcon.IsTwink = true;
```

## Demo

- [NativeTray.Demo.WPF](https://github.com/emako/NativeTray/tree/master/src/NativeTray.Demo.WPF) for [WPF](https://github.com/dotnet/wpf) applications.
- [NativeTray.Demo.WinForms](https://github.com/emako/NativeTray/tree/master/src/NativeTray.Demo.WinForms) for [WinForms](https://github.com/dotnet/winforms) applications.
- [NativeTray.Demo.Avalonia](https://github.com/emako/NativeTray/tree/master/src/NativeTray.Demo.Avalonia) for [Avalonia](https://github.com/AvaloniaUI/Avalonia) applications.
- [NativeTray.Demo.WinUI](https://github.com/emako/NativeTray/tree/master/src/NativeTray.Demo.WinUI) for [WinUI](https://github.com/microsoft/microsoft-ui-xaml) applications.
- [NativeTray.Demo.Maui](https://github.com/emako/NativeTray/tree/master/src/NativeTray.Demo.Maui) for [MAUI](https://github.com/dotnet/maui) applications.
- [NativeTray.Demo.Wice](https://github.com/emako/NativeTray/tree/master/src/NativeTray.Demo.Wice) for [Wice](https://github.com/smourier/Wice) applications.
- [NativeTray.Demo.ConsoleApp](https://github.com/emako/NativeTray/tree/master/src/NativeTray.Demo.ConsoleApp) for Console applications.

## Note

UWP is not supported.

NativeTray relies on Win32 tray APIs (such as Shell_NotifyIcon), while UWP runs in a sandboxed app model and does not provide the required system tray/NotifyIcon capabilities. In short, this limitation comes from UWP itself rather than NativeTray.

For UWP applications, migration to WinUI3 is recommended, and WinUI3 is supported by NativeTray.

## License

NativeTray is released under the MIT license. You are free to use and modify it, as long as you comply with the terms of the license.

