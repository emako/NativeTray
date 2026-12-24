using System.NativeTray.Win32;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;

namespace System.NativeTray;

/// <summary>
/// Manages a Win32 tray icon and its context menu.
/// </summary>
public partial class TrayIconHost : IDisposable
{
    private static readonly uint TaskbarCreatedMessageId = User32.RegisterWindowMessage("TaskbarCreated");
    private static readonly object DisposeLock = new();
    private static int nextId;

    private enum DisposeState : byte { Active, ClosePosted, Disposed }

    private readonly int _ownerThreadId = Environment.CurrentManagedThreadId;
    private readonly ushort _classAtom;
    private DisposeState _disposeState;
    private GCHandle _wndProcHandle;

    /// <summary>
    /// Data structure for the tray icon.
    /// </summary>
    private Shell32.NotifyIconData notifyIconData = default;

    private nint WindowHandle => notifyIconData.hWnd;

    /// <summary>
    /// Owned tray icon handle. Displayed handle may temporarily be zero while twinkling.
    /// </summary>
    private nint _iconHandle = IntPtr.Zero;

    /// <summary>
    /// Optional live icon source. When set, the tray icon follows <see cref="Win32Icon"/> rebuilds
    /// (including system light/dark changes for monochrome icons).
    /// </summary>
    private Win32Icon? _iconSource;

    /// <summary>
    /// The theme mode for the tray icon (e.g., auto adapt to light/dark mode).
    /// </summary>
    public TrayThemeMode ThemeMode
    {
        get => field;
        set => SetThemeMode(field = value);
    } = TrayThemeMode.None;

    /// <summary>
    /// Tooltip text for the tray icon.
    /// </summary>
    public string ToolTipText
    {
        get => notifyIconData.szTip;
        set
        {
            notifyIconData.szTip = value;
            notifyIconData.uFlags |= (int)Shell32.NotifyIconFlags.NIF_TIP;
            _ = Shell32.Shell_NotifyIcon((int)Shell32.NOTIFY_COMMAND.NIM_MODIFY, ref notifyIconData);
        }
    }

    /// <summary>
    /// Live <see cref="Win32Icon"/> used as the tray icon source.
    /// Prefer this over <see cref="Icon"/> when using <see cref="Win32Icon.ShowAsMonochrome"/>
    /// with <see cref="TrayThemeMode.System"/> so the tray icon updates on theme changes.
    /// </summary>
    public Win32Icon? IconSource
    {
        get => _iconSource;
        set
        {
            if (ReferenceEquals(_iconSource, value))
                return;

            UnbindIconSource();
            _iconSource = value;

            if (_iconSource is not null)
            {
                _iconSource.HandleChanged += OnIconSourceHandleChanged;
                SetIconHandle(_iconSource.Handle);
            }
        }
    }

    /// <summary>
    /// Handle to the icon image.
    /// Assigning a raw handle clears <see cref="IconSource"/>.
    /// </summary>
    public nint Icon
    {
        get => _iconHandle;
        set
        {
            UnbindIconSource();
            SetIconHandle(value);
        }
    }

    private void UnbindIconSource()
    {
        if (_iconSource is null)
            return;

        _iconSource.HandleChanged -= OnIconSourceHandleChanged;
        _iconSource = null;
    }

    private void OnIconSourceHandleChanged(object? sender, EventArgs e)
    {
        if (_iconSource is not null)
            SetIconHandle(_iconSource.Handle);
    }

    private void SetIconHandle(nint value)
    {
        if (_iconHandle != IntPtr.Zero)
            _ = User32.DestroyIcon(_iconHandle);

        _iconHandle = value != IntPtr.Zero ? User32.CopyIcon(value) : IntPtr.Zero;

        // Keep current twinkle phase: blank stays blank until the next timer tick.
        ApplyTrayIcon(_isTwink && !_twinkShowingIcon ? IntPtr.Zero : _iconHandle);
    }

    private void RefreshBoundIconForSystemTheme()
    {
        _ = _iconSource?.RefreshMonochromeForSystemTheme();
    }

    /// <summary>
    /// Whether the tray icon is visible.
    /// </summary>
    public bool IsVisible
    {
        get => notifyIconData.dwState != (uint)Shell32.NotifyIconState.NIS_HIDDEN;
        set
        {
            notifyIconData.dwState = value ? 0 : (uint)Shell32.NotifyIconState.NIS_HIDDEN;
            notifyIconData.dwStateMask = (uint)(Shell32.NotifyIconState.NIS_HIDDEN | Shell32.NotifyIconState.NIS_SHAREDICON);
            notifyIconData.uFlags |= (int)Shell32.NotifyIconFlags.NIF_STATE;
            _ = Shell32.Shell_NotifyIcon((int)Shell32.NOTIFY_COMMAND.NIM_MODIFY, ref notifyIconData);
            SyncTwinkWithVisibility();
        }
    }

    /// <summary>
    /// Balloon tip text.
    /// </summary>
    public string BalloonTipText
    {
        get => field;
        set
        {
            if (value != field)
            {
                field = value;
            }
        }
    } = string.Empty;

    /// <summary>
    /// Balloon tip icon type.
    /// </summary>
    public TrayToolTipIcon BalloonTipIcon
    {
        get => field;
        set
        {
            if ((int)value < 0 || (int)value > 3)
            {
                throw new InvalidEnumArgumentException(nameof(value), (int)value, typeof(TrayToolTipIcon));
            }

            if (value != field)
            {
                field = value;
            }
        }
    }

    /// <summary>
    /// Balloon tip title.
    /// </summary>
    public string BalloonTipTitle
    {
        get => field;
        set
        {
            if (value != field)
            {
                field = value;
            }
        }
    } = string.Empty;

    /// <summary>
    /// User-defined tag.
    /// </summary>
    public object? Tag { get; set; } = null;

    /// <summary>
    /// Context menu for the tray icon.
    /// </summary>
    public TrayMenu Menu { get; set; } = null!;

    /// <summary>
    /// Gets or sets how the tray context menu is horizontally aligned relative to the popup anchor point.
    /// This controls whether the menu's left edge, center, or right edge is placed at the popup location.
    /// </summary>
    public TrayContextMenuHorizontalAlignment MenuHorizontalAlignment { get; set; } = TrayContextMenuHorizontalAlignment.Left;

    /// <summary>
    /// Gets or sets how the tray context menu is vertically aligned relative to the popup anchor point.
    /// This controls whether the menu's top edge, center, or bottom edge is placed at the popup location.
    /// </summary>
    public TrayContextMenuVerticalAlignment MenuVerticalAlignment { get; set; } = TrayContextMenuVerticalAlignment.Top;

    /// <summary>
    /// Occurs when the user preference (such as theme) changes.
    /// </summary>
    public event EventHandler<EventArgs>? UserPreferenceChanged = null;

    /// <summary>
    /// Occurs when the balloon tip is clicked.
    /// </summary>
    public event EventHandler<EventArgs>? BalloonTipClicked = null;

    /// <summary>
    /// Occurs when the balloon tip is closed.
    /// </summary>
    public event EventHandler<EventArgs>? BalloonTipClosed = null;

    /// <summary>
    /// Occurs when the balloon tip is shown.
    /// </summary>
    public event EventHandler<EventArgs>? BalloonTipShown = null;

    /// <summary>
    /// Occurs when the tray icon is clicked.
    /// </summary>
    public event EventHandler<EventArgs>? Click = null;

    /// <summary>
    /// Occurs when the right mouse button is pressed down on the tray icon.
    /// </summary>
    public event EventHandler<EventArgs>? RightDown = null;

    /// <summary>
    /// Occurs when the right mouse button is clicked on the tray icon.
    /// </summary>
    public event EventHandler<EventArgs>? RightClick = null;

    /// <summary>
    /// Occurs when the right mouse button is double-clicked on the tray icon.
    /// </summary>
    public event EventHandler<EventArgs>? RightDoubleClick = null;

    /// <summary>
    /// Occurs when the left mouse button is pressed down on the tray icon.
    /// </summary>
    public event EventHandler<EventArgs>? LeftDown = null;

    /// <summary>
    /// Occurs when the left mouse button is clicked on the tray icon.
    /// </summary>
    public event EventHandler<EventArgs>? LeftClick = null;

    /// <summary>
    /// Occurs when the left mouse button is double-clicked on the tray icon.
    /// </summary>
    public event EventHandler<EventArgs>? LeftDoubleClick = null;

    /// <summary>
    /// Occurs when the middle mouse button is pressed down on the tray icon.
    /// </summary>
    public event EventHandler<EventArgs>? MiddleDown = null;

    /// <summary>
    /// Occurs when the middle mouse button is clicked on the tray icon.
    /// </summary>
    public event EventHandler<EventArgs>? MiddleClick = null;

    /// <summary>
    /// Occurs when the middle mouse button is double-clicked on the tray icon.
    /// </summary>
    public event EventHandler<EventArgs>? MiddleDoubleClick = null;

    public TrayIconHost()
    {
        User32.WndProcDelegate wndProcDelegate = WndProc;

        // Each class holds a callback bound to this particular host.
        User32.WNDCLASS wc = new() { lpfnWndProc = Marshal.GetFunctionPointerForDelegate(wndProcDelegate) };
        int id;
        while (true)
        {
            id = Interlocked.Increment(ref nextId);
            wc.lpszClassName = $"TrayIconHostWindowClass.NativeTray.{id}";
            _classAtom = User32.RegisterClass(ref wc);
            if (_classAtom != 0)
                break;

            // Another load of the library can have its own counter in this process.
            const int ERROR_CLASS_ALREADY_EXISTS = 1410;
            int error = Marshal.GetLastWin32Error();
            if (error != ERROR_CLASS_ALREADY_EXISTS)
                throw new Win32Exception(error);
        }

        nint hWnd = User32.CreateWindowEx(0, _classAtom, "TrayIconHostWindow", 0, 0, 0, 0, 0,
            IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);

        if (hWnd == IntPtr.Zero)
        {
            int error = Marshal.GetLastWin32Error();
            _ = User32.UnregisterClass(_classAtom, IntPtr.Zero);
            throw new Win32Exception(error);
        }

        // The native function pointer does not keep the delegate or its host alive.
        _wndProcHandle = GCHandle.Alloc(wndProcDelegate);

        notifyIconData = new Shell32.NotifyIconData()
        {
            cbSize = Marshal.SizeOf<Shell32.NotifyIconData>(),
            hWnd = hWnd,
            uID = id,
            uFlags = (int)(Shell32.NotifyIconFlags.NIF_ICON | Shell32.NotifyIconFlags.NIF_MESSAGE | Shell32.NotifyIconFlags.NIF_TIP),
            uCallbackMessage = (int)User32.WindowMessage.WM_TRAYICON,
            hIcon = IntPtr.Zero,
            szTip = null!,
        };

        _ = Shell32.Shell_NotifyIcon((int)Shell32.NOTIFY_COMMAND.NIM_ADD, ref notifyIconData);
    }

    protected virtual nint WndProc(nint hWnd, uint msg, nint wParam, nint lParam)
    {
        switch ((User32.WindowMessage)msg)
        {
            case User32.WindowMessage.WM_QUERYENDSESSION:
                return 1;

            case User32.WindowMessage.WM_ENDSESSION:
                if (wParam != IntPtr.Zero)
                    Dispose();
                return IntPtr.Zero;

            case User32.WindowMessage.WM_CLOSE:
                Dispose();
                return IntPtr.Zero;
        }

        // Handle TaskbarCreated message to re-register tray icon after Explorer restart
        if (msg == TaskbarCreatedMessageId)
        {
            // Ensure the owned icon is restored before re-adding (may be blank during twinkle).
            notifyIconData.hIcon = _isTwink && !_twinkShowingIcon ? IntPtr.Zero : _iconHandle;
            _ = Shell32.Shell_NotifyIcon((int)Shell32.NOTIFY_COMMAND.NIM_ADD, ref notifyIconData);
            return IntPtr.Zero;
        }

        if (msg == (uint)User32.WindowMessage.WM_TIMER && wParam == TwinkTimerId)
        {
            OnTwinkTimer();
            return IntPtr.Zero;
        }

        if (msg == (uint)User32.WindowMessage.WM_TRAYICON)
        {
            if ((int)wParam == notifyIconData.uID)
            {
                User32.WindowMessage mouseMsg = (User32.WindowMessage)lParam;

                switch (mouseMsg)
                {
                    case User32.WindowMessage.WM_LBUTTONDOWN:
                        LeftDown?.Invoke(this, EventArgs.Empty);
                        break;

                    case User32.WindowMessage.WM_LBUTTONUP:
                        LeftClick?.Invoke(this, EventArgs.Empty);
                        Click?.Invoke(this, EventArgs.Empty);
                        break;

                    case User32.WindowMessage.WM_LBUTTONDBLCLK:
                        LeftDoubleClick?.Invoke(this, EventArgs.Empty);
                        break;

                    case User32.WindowMessage.WM_RBUTTONDOWN:
                        RightDown?.Invoke(this, EventArgs.Empty);
                        break;

                    case User32.WindowMessage.WM_RBUTTONUP:
                        RightClick?.Invoke(this, EventArgs.Empty);
                        ShowContextMenu();
                        break;

                    case User32.WindowMessage.WM_RBUTTONDBLCLK:
                        RightDoubleClick?.Invoke(this, EventArgs.Empty);
                        break;

                    case User32.WindowMessage.WM_MBUTTONDOWN:
                        MiddleDown?.Invoke(this, EventArgs.Empty);
                        break;

                    case User32.WindowMessage.WM_MBUTTONUP:
                        MiddleClick?.Invoke(this, EventArgs.Empty);
                        Click?.Invoke(this, EventArgs.Empty);
                        break;

                    case User32.WindowMessage.WM_MBUTTONDBLCLK:
                        MiddleDoubleClick?.Invoke(this, EventArgs.Empty);
                        break;

                    case User32.WindowMessage.WM_NOTIFYICON_BALLOONSHOW:
                        BalloonTipShown?.Invoke(this, EventArgs.Empty);
                        break;

                    case User32.WindowMessage.WM_NOTIFYICON_BALLOONHIDE:
                        BalloonTipClosed?.Invoke(this, EventArgs.Empty);
                        break;

                    case User32.WindowMessage.WM_NOTIFYICON_BALLOONTIMEOUT:
                        BalloonTipClosed?.Invoke(this, EventArgs.Empty);
                        break;

                    case User32.WindowMessage.WM_NOTIFYICON_BALLOONUSERCLICK:
                        BalloonTipClicked?.Invoke(this, EventArgs.Empty);
                        break;
                }
            }
        }
        else if (msg == (uint)User32.WindowMessage.WM_SETTINGCHANGE)
        {
            string? area = Marshal.PtrToStringUni(lParam);

            if (string.Equals(area, "ImmersiveColorSet", StringComparison.Ordinal))
            {
                RefreshBoundIconForSystemTheme();

                if (ThemeMode != TrayThemeMode.None)
                {
                    if (ThemeMode == TrayThemeMode.System)
                        SetThemeMode(TrayThemeMode.System);

                    UserPreferenceChanged?.Invoke(this, EventArgs.Empty);
                }
            }
        }
        else if (msg == (uint)User32.WindowMessage.WM_THEMECHANGED)
        {
            RefreshBoundIconForSystemTheme();

            if (ThemeMode != TrayThemeMode.None)
            {
                if (ThemeMode == TrayThemeMode.System)
                    SetThemeMode(TrayThemeMode.System);

                UserPreferenceChanged?.Invoke(this, EventArgs.Empty);
            }
        }
        return User32.DefWindowProc(hWnd, msg, wParam, lParam);
    }

    /// <summary>
    /// Shows the context menu associated with the tray icon.
    /// </summary>
    public virtual void ShowContextMenu()
    {
        Menu?.Open(WindowHandle, MenuHorizontalAlignment, MenuVerticalAlignment);
    }

    /// <summary>
    /// Shows a balloon tip with the specified timeout.
    /// </summary>
    public virtual void ShowBalloonTip(int timeout)
    {
        ShowBalloonTip(timeout, BalloonTipTitle, BalloonTipText, BalloonTipIcon);
    }

    /// <summary>
    /// Shows a balloon tip with the specified parameters.
    /// </summary>
    public virtual void ShowBalloonTip(int timeout, string tipTitle, string tipText, TrayToolTipIcon tipIcon)
    {
        if (timeout < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout));
        }

        if (string.IsNullOrEmpty(tipText))
        {
            throw new ArgumentException("NotifyIconEmptyOrNullTipText");
        }

        if ((int)tipIcon < 0 || (int)tipIcon > 3)
        {
            throw new InvalidEnumArgumentException(nameof(tipIcon), (int)tipIcon, typeof(TrayToolTipIcon));
        }

        var balloon = new Shell32.NotifyIconData()
        {
            cbSize = notifyIconData.cbSize,
            hWnd = WindowHandle,
            uID = notifyIconData.uID,
            uFlags = (int)Shell32.NotifyIconFlags.NIF_INFO,
            uTimeoutOrVersion = (uint)timeout,
            szInfoTitle = tipTitle,
            szInfo = tipText,
            dwInfoFlags = tipIcon switch
            {
                TrayToolTipIcon.Info => 1,
                TrayToolTipIcon.Warning => 2,
                TrayToolTipIcon.Error => 3,
                TrayToolTipIcon.None or _ => 0,
            },
        };

        _ = Shell32.Shell_NotifyIcon((int)Shell32.NOTIFY_COMMAND.NIM_MODIFY, ref balloon);
    }

    /// <summary>
    /// Disposes the tray icon and its resources. Call on the owning thread before its message loop exits.
    /// Calls from other threads request cleanup through the window's message queue.
    /// </summary>
    /// <exception cref="Win32Exception">The cleanup request could not be posted. Disposal can be retried.</exception>
    public void Dispose()
    {
        lock (DisposeLock)
        {
            if (_disposeState == DisposeState.Disposed)
                return;

            if (Environment.CurrentManagedThreadId != _ownerThreadId)
            {
                if (_disposeState == DisposeState.ClosePosted)
                    return;

                if (!User32.PostMessage(WindowHandle, (uint)User32.WindowMessage.WM_CLOSE, IntPtr.Zero, IntPtr.Zero))
                    throw new Win32Exception(Marshal.GetLastWin32Error());

                _disposeState = DisposeState.ClosePosted;
                return;
            }

            _disposeState = DisposeState.Disposed;
        }

        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
        {
            StopTwink(restoreIcon: false);
            UnbindIconSource();

            // Remove tray icon
            _ = Shell32.Shell_NotifyIcon((int)Shell32.NOTIFY_COMMAND.NIM_DELETE, ref notifyIconData);

            // Clean up icon resources
            if (_iconHandle != IntPtr.Zero)
            {
                _ = User32.DestroyIcon(_iconHandle);
                _iconHandle = IntPtr.Zero;
            }
            notifyIconData.hIcon = IntPtr.Zero;

            // Destroy window
            if (WindowHandle != IntPtr.Zero && User32.DestroyWindow(WindowHandle))
            {
                notifyIconData.hWnd = IntPtr.Zero;
                if (User32.UnregisterClass(_classAtom, IntPtr.Zero))
                    _wndProcHandle.Free();
            }
        }
    }

    ~TrayIconHost()
    {
        Dispose(false);
    }
}
