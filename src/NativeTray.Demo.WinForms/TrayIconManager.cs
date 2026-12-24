using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.NativeTray;

namespace WinFormsApp;

internal partial class TrayIconManager
{
    private static TrayIconManager _instance = null!;

    private readonly TrayIconHost? _iconHost = null;

    private TrayIconManager()
    {
        _iconHost = new TrayIconHost()
        {
            ToolTipText = "NativeTray.Demo.WinForms",
            IconSource = new Win32Icon(ResourceHelper.GetStream("NativeTray.Demo.WinForms.logo.ico"))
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
                                    Command = new TrayCommand(ShowNotification),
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
                    Header = "Show Window",
                    Command = new TrayCommand(ShowWindow),
                },
                new TrayMenuItem()
                {
                    Header = "Show Notification\ttest",
                    Command = new TrayCommand(ShowNotification),
                    IsBold = true,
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
                }
            ],
        };

        _iconHost.LeftDoubleClick += (_, _) => ActivateOrRestoreMainWindow();
        Application.ApplicationExit += (_, _) => _iconHost.Dispose();
    }

    public static TrayIconManager GetInstance()
    {
        return _instance ??= new TrayIconManager();
    }

    public static void Start()
    {
        _ = GetInstance();
    }

    public static void ShowNotificationTip(string title, string content, TrayToolTipIcon icon = default, int timeout = 5000, Action? clickEvent = null, Action? closeEvent = null)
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
        Form? mainForm = Application.OpenForms["MainForm"];
        if (mainForm is not null)
        {
            if (mainForm.Visible)
            {
                mainForm.Hide();
            }
            else
            {
                mainForm.Show();
                mainForm.Activate();
            }
        }
    }

    private void ShowWindow(object? commandParameter)
    {
        Form? mainForm = Application.OpenForms["MainForm"];
        if (mainForm is not null)
        {
            mainForm.Show();
            mainForm.Activate();
        }
    }

    private void ShowNotification(object? commandParameter)
    {
        ShowNotificationTip("NativeTray", "This is a balloon tip from WinForms!", TrayToolTipIcon.Info, 3000);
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
        Application.Exit();
    }
}

file static class ResourceHelper
{
    public static Stream GetStream(string name, Assembly assembly = null!)
    {
        Stream stream = (assembly ?? Assembly.GetExecutingAssembly()).GetManifestResourceStream(name)!;
        return stream;
    }
}
