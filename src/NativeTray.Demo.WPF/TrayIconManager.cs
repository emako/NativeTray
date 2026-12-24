using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Packaging;
using System.NativeTray;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Resources;

namespace WpfApp1;

internal partial class TrayIconManager
{
    private static TrayIconManager _instance = null!;
    private readonly TrayIconHost? _iconHost = null;

    private TrayIconManager()
    {
        _iconHost = new TrayIconHost()
        {
            ToolTipText = "NativeTray.Demo.WPF",
            IconSource = new Win32Icon(ResourceHelper.GetStream("pack://application:,,,/NativeTray.Demo.WPF;component/logo.ico"))
            {
                ShowAsMonochrome = true,
                ThemeMode = TrayThemeMode.System,
            },
            ThemeMode = TrayThemeMode.System,
            Menu =
            [
                new TrayMenuItem()
                {
                    Header = Version,
                    IsEnabled = false,
                },
                new TraySeparator(),
                new TrayMenuItem()
                {
                    Header = "Option",
                    Menu =
                    [
                        new TrayMenuItem()
                        {
                            Header = "Option1",
                            Menu =
                            [
                                new TrayMenuItem()
                                {
                                    Header = "Option1-1",
                                },
                                new TrayMenuItem()
                                {
                                    Header = "Option1-2",
                                }
                            ],
                        },
                        new TrayMenuItem()
                        {
                            Header = "Option2",
                            IsChecked = true,
                        }
                    ],
                },
                new TrayMenuItem()
                {
                    Header = "Show Notification\ttest",
                    Command = new TrayCommand(ShowBalloonTip),
                    IsBold = true, // Test the bold style
                },
                new TrayMenuItem()
                {
                    Header = "Twink",
                    IsChecked = false,
                    Command = new TrayCommand(ToggleTwink),
                },
                new TrayMenuItem()
                {
                    Header = "Restart",
                    Command = new TrayCommand(Restart),
                },
                new TrayMenuItem()
                {
                    Header = "Exit",
                    Command = new TrayCommand(Exit),
#if false
                    Icon = new Win32Image(ResourceHelper.GetStream("pack://application:,,,/NativeTray.Demo.WPF;component/close.png"))
                    {
                        ShowAsMonochrome = true,
                    },
#else
                    Icon = new Win32Image(Base64Converter.Decode("data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAABAAAAAQCAYAAAAf8/9hAAAAk0lEQVR4nO3STQ4BQRCG4SfBMRB3sHKQyXAG5xJu4RRY+LsFVmSSEjLpaWNn4d1W+q2u+opfY4Jupj5GLyfYYYVOojbFLSSNjHDGsiYpcQ3JR4Y4YhGSIh5XktYMcMAal5B8zRz3kKR2kqWIzpVk/zZOK8qY+fntfoxTX2ySWURVJnZyiohzd2ITkqZ0tnFsf7x4AMKtG5ek/9cNAAAAAElFTkSuQmCC"))
                    {
                        ShowAsMonochrome = true,
                    },
#endif
                }
            ],
        };

        _iconHost.LeftDoubleClick += (_, _) => ActivateOrRestoreMainWindow();
        Application.Current.Exit += (_, _) => _iconHost.Dispose();
    }

    public static TrayIconManager GetInstance()
    {
        return _instance ??= new TrayIconManager();
    }

    public static void Start()
    {
        _ = GetInstance();
    }

    public static void ShowNotification(string title, string content, TrayToolTipIcon icon = default, int timeout = 5000, Action? clickEvent = null, Action? closeEvent = null)
    {
        var iconHost = GetInstance()._iconHost;
        if (iconHost is null) return;

        iconHost.ShowBalloonTip(timeout, title, content, icon);
        iconHost.BalloonTipClicked += OnIconOnBalloonTipClicked;
        iconHost.BalloonTipClosed += OnIconOnBalloonTipClosed;

        void OnIconOnBalloonTipClicked(object? sender, EventArgs e)
        {
            clickEvent?.Invoke();
            iconHost.BalloonTipClicked -= OnIconOnBalloonTipClicked;
        }

        void OnIconOnBalloonTipClosed(object? sender, EventArgs e)
        {
            closeEvent?.Invoke();
            iconHost.BalloonTipClosed -= OnIconOnBalloonTipClosed;
        }
    }
}

internal partial class TrayIconManager
{
    private static string Version => $"v{Assembly.GetExecutingAssembly().GetName().Version!.ToString(3)}";

    private static void ActivateOrRestoreMainWindow()
    {
        if (Application.Current.MainWindow is not null)
        {
            if (Application.Current.MainWindow.IsVisible)
            {
                Application.Current.MainWindow.Hide();
            }
            else
            {
                Application.Current.MainWindow.Show();
                Application.Current.MainWindow.Activate();
            }
        }
    }

    private void ShowBalloonTip(object? commandParameter)
    {
        _iconHost?.ShowBalloonTip(3000, "Balloon Tip Title", "This is a balloon tip shown from WPF!", TrayToolTipIcon.Info);
    }

    private void ToggleTwink(object? commandParameter)
    {
        if (_iconHost is null)
            return;

        _iconHost.IsTwink = !_iconHost.IsTwink;

        if (_iconHost.Menu is not null)
        {
            foreach (ITrayMenuItemBase item in _iconHost.Menu)
            {
                if (item is TrayMenuItem { Header: "Twink" } twinkItem)
                {
                    twinkItem.IsChecked = _iconHost.IsTwink;
                    break;
                }
            }
        }
    }

    private void Restart(object? commandParameter)
    {
        try
        {
            using Process process = new()
            {
                StartInfo = new ProcessStartInfo()
                {
                    FileName = GetExecutablePath(),
                    WorkingDirectory = Environment.CurrentDirectory,
                    UseShellExecute = true,
                },
            };
            if (!process.Start())
                return;
        }
        catch (Win32Exception)
        {
            return;
        }

        Exit(commandParameter);

        static string GetExecutablePath()
        {
            string fileName = AppDomain.CurrentDomain.FriendlyName;

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                fileName += ".exe";

            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, fileName);
        }
    }

    private void Exit(object? commandParameter)
    {
        Application.Current.Shutdown();
    }
}

file static class ResourceHelper
{
    static ResourceHelper()
    {
        if (!UriParser.IsKnownScheme("pack"))
            _ = PackUriHelper.UriSchemePack;
    }

    public static Stream GetStream(string uriString)
    {
        Uri uri = new(uriString);
        StreamResourceInfo info = Application.GetResourceStream(uri);
        return info?.Stream!;
    }
}
