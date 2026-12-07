using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

namespace LMSView;

/// 작업 표시줄 알림 영역(트레이) 아이콘 — macOS 메뉴 막대 위젯 대응.
/// 왼쪽 클릭: 다가오는 마감 창, 오른쪽 클릭: 메뉴
internal sealed class TrayIcon : IDisposable
{
    private const int WM_APP_TRAY = 0x8000 + 1;
    private const int WM_LBUTTONUP = 0x0202, WM_RBUTTONUP = 0x0205, WM_LBUTTONDBLCLK = 0x0203;
    private const int NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2;
    private const int NIF_MESSAGE = 1, NIF_ICON = 2, NIF_TIP = 4;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public int uID;
        public int uFlags;
        public int uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public int dwState;
        public int dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public int uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public int dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEX
    {
        public int cbSize;
        public int style;
        public WndProc lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }

    private delegate IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern bool Shell_NotifyIcon(int msg, ref NOTIFYICONDATA data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern ushort RegisterClassEx(ref WNDCLASSEX wc);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateWindowEx(int exStyle, string cls, string name, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr DefWindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr LoadImage(IntPtr inst, string name, uint type, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr LoadIcon(IntPtr inst, IntPtr name);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
    [DllImport("user32.dll")] private static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool AppendMenu(IntPtr menu, uint flags, UIntPtr id, string? text);
    [DllImport("user32.dll")] private static extern int TrackPopupMenu(IntPtr menu, uint flags, int x, int y, int reserved, IntPtr hwnd, IntPtr rect);
    [DllImport("user32.dll")] private static extern bool DestroyMenu(IntPtr menu);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);

    private readonly WndProc _proc;
    private readonly IntPtr _hwnd;
    private readonly IntPtr _icon;
    private readonly uint _taskbarCreated;
    private bool _added;
    private string _tip = "LMS View";

    public TrayIcon()
    {
        _proc = Proc;
        var cls = "LMSViewTrayWindow";
        var wc = new WNDCLASSEX
        {
            cbSize = Marshal.SizeOf<WNDCLASSEX>(),
            lpfnWndProc = _proc,
            hInstance = GetModuleHandle(null),
            lpszClassName = cls,
        };
        RegisterClassEx(ref wc);
        _hwnd = CreateWindowEx(0, cls, "LMS View Tray", 0, 0, 0, 0, 0, new IntPtr(-3), IntPtr.Zero, wc.hInstance, IntPtr.Zero);
        _taskbarCreated = RegisterWindowMessage("TaskbarCreated");

        var size = GetSystemMetrics(49); // SM_CXSMICON
        var ico = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
        _icon = File.Exists(ico) ? LoadImage(IntPtr.Zero, ico, 1, size, size, 0x10) : IntPtr.Zero;
        if (_icon == IntPtr.Zero) _icon = LoadIcon(IntPtr.Zero, new IntPtr(32512));

        Add();
        AppState.Shared.Changed += UpdateTip;
        UpdateTip();
    }

    private NOTIFYICONDATA Data(int flags) => new()
    {
        cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
        hWnd = _hwnd,
        uID = 1,
        uFlags = flags,
        uCallbackMessage = WM_APP_TRAY,
        hIcon = _icon,
        szTip = _tip,
        szInfo = "",
        szInfoTitle = "",
    };

    private void Add()
    {
        var d = Data(NIF_MESSAGE | NIF_ICON | NIF_TIP);
        _added = Shell_NotifyIcon(NIM_ADD, ref d);
    }

    private void UpdateTip()
    {
        var app = AppState.Shared;
        var urgent = app.UpcomingDeadlines.Count(d => (d.Due - DateTimeOffset.Now).TotalSeconds < 86_400);
        var tip = urgent > 0 ? L("LMS View — 24시간 내 마감 {0}개", urgent) : "LMS View";
        if (tip == _tip && _added) return;
        _tip = tip;
        var d = Data(NIF_TIP | NIF_ICON);
        Shell_NotifyIcon(NIM_MODIFY, ref d);
    }

    private IntPtr Proc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == WM_APP_TRAY)
        {
            var ev = (int)(lParam.ToInt64() & 0xFFFF);
            if (ev == WM_LBUTTONUP) TrayFlyoutWindow.Toggle();
            else if (ev == WM_LBUTTONDBLCLK) App.Current?.ShowMainWindow();
            else if (ev == WM_RBUTTONUP) ShowMenu();
            return IntPtr.Zero;
        }
        if (msg == _taskbarCreated && _taskbarCreated != 0)
        {
            Add();
            return IntPtr.Zero;
        }
        return DefWindowProc(hWnd, msg, wParam, lParam);
    }

    private void ShowMenu()
    {
        var menu = CreatePopupMenu();
        AppendMenu(menu, 0, (UIntPtr)1, L("앱 열기"));
        AppendMenu(menu, 0, (UIntPtr)2, L("다가오는 마감"));
        AppendMenu(menu, 0, (UIntPtr)3, L("LMS 가기"));
        AppendMenu(menu, 0, (UIntPtr)4, L("새로고침"));
        AppendMenu(menu, 0x800, UIntPtr.Zero, null);
        AppendMenu(menu, 0, (UIntPtr)9, L("종료"));
        GetCursorPos(out var p);
        SetForegroundWindow(_hwnd);
        var cmd = TrackPopupMenu(menu, 0x100 | 0x2, p.X, p.Y, 0, _hwnd, IntPtr.Zero);
        DestroyMenu(menu);
        switch (cmd)
        {
            case 1: App.Current?.ShowMainWindow(); break;
            case 2: TrayFlyoutWindow.Toggle(); break;
            case 3: AppState.Shared.OpenLMS(); break;
            case 4: _ = AppState.Shared.RefreshAll(); break;
            case 9: App.Current?.Quit(); break;
        }
    }

    public static PointInt32 CursorPosition()
    {
        GetCursorPos(out var p);
        return new PointInt32(p.X, p.Y);
    }

    public void Dispose()
    {
        AppState.Shared.Changed -= UpdateTip;
        var d = Data(0);
        Shell_NotifyIcon(NIM_DELETE, ref d);
        DestroyWindow(_hwnd);
        TrayFlyoutWindow.CloseInstance();
    }
}

/// 트레이 아이콘을 누르면 나오는 작은 창: 다가오는 마감과 실시간 카운트다운
public sealed class TrayFlyoutWindow : Window
{
    private static TrayFlyoutWindow? _instance;
    private bool _allowClose;
    private DateTime _hiddenAt = DateTime.MinValue;

    public static void Toggle()
    {
        _instance ??= new TrayFlyoutWindow();
        var w = _instance;
        if (w.AppWindow.IsVisible) { w.AppWindow.Hide(); return; }
        // 아이콘을 눌러 창이 비활성화되며 숨겨진 직후라면 다시 열지 않는다.
        if ((DateTime.UtcNow - w._hiddenAt).TotalMilliseconds < 300) return;
        w.Place();
        w.AppWindow.Show();
        w.Activate();
        WindowHelper.SetForegroundWindow(WindowHelper.Hwnd(w));
    }

    public static void CloseInstance()
    {
        if (_instance == null) return;
        _instance._allowClose = true;
        _instance.Close();
        _instance = null;
    }

    private TrayFlyoutWindow()
    {
        Title = L("다가오는 마감");
        WindowHelper.Prepare(this);
        if (AppWindow.Presenter is OverlappedPresenter p)
        {
            p.IsResizable = false;
            p.IsMaximizable = false;
            p.IsMinimizable = false;
            p.IsAlwaysOnTop = true;
            p.SetBorderAndTitleBar(true, false);
        }
        AppWindow.IsShownInSwitchers = false;
        var root = ThemeManager.SurfaceGrid();
        root.Children.Add(new Reactive(TrayContent.Build));
        Content = root;
        WindowHelper.Size(this, 360, 540, center: false);
        Activated += (_, e) =>
        {
            if (e.WindowActivationState == WindowActivationState.Deactivated && AppWindow.IsVisible)
            {
                AppWindow.Hide();
                _hiddenAt = DateTime.UtcNow;
            }
        };
        AppWindow.Closing += (_, e) =>
        {
            if (_allowClose) return;
            e.Cancel = true;
            AppWindow.Hide();
        };
    }

    /// 커서가 있는 화면의 작업 영역 오른쪽 아래(작업 표시줄 근처)에 놓는다.
    private void Place()
    {
        var cursor = TrayIcon.CursorPosition();
        var area = DisplayArea.GetFromPoint(cursor, DisplayAreaFallback.Nearest).WorkArea;
        var size = AppWindow.Size;
        var x = Math.Clamp(cursor.X - size.Width / 2, area.X + 8, area.X + area.Width - size.Width - 8);
        var y = cursor.Y > area.Y + area.Height / 2 ? area.Y + area.Height - size.Height - 8 : area.Y + 8;
        AppWindow.Move(new PointInt32(x, y));
    }
}

/// 트레이 창 내용 (macOS 메뉴 막대 위젯과 같은 구성)
public static class TrayContent
{
    public static UIElement Build()
    {
        var app = AppState.Shared;
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = UI.V(0,
            UI.Row(8,
                UI.Fill(UI.T(L("다가오는 마감"), F.Headline, semibold: true)),
                app.IsRefreshing ? UI.Spinner() : UI.Btn(null, () => _ = app.RefreshAll(), Icons.Refresh, L("새로고침"))
                    .With(b => { b.Background = null; b.BorderThickness = new Thickness(0); }))
                .Pad(12, 10, 12, 10),
            UI.Divider());
        grid.Children.Add(header);

        UIElement body;
        if (!app.IsConfigured)
        {
            body = UI.Secondary(L("앱에서 API 토큰을 먼저 등록하세요."), F.Body).Pad(12, 12, 12, 12);
        }
        else
        {
            var stack = new StackPanel();
            if (app.LxConnected)
            {
                stack.Children.Add(UI.H(6, LXItemTypeExt.Summary.Select(t =>
                {
                    var n = app.LxCount(t);
                    return (UIElement)new Border
                    {
                        Child = new TextBlock { Text = $"{t.SummaryLabel()} {n}", FontSize = F.Caption, FontWeight = Microsoft.UI.Text.FontWeights.Bold, Foreground = Theme.B(Palette.White) },
                        Background = Theme.B(n > 0 ? Palette.Lx(t) : Palette.LxInactive),
                        CornerRadius = new CornerRadius(10),
                        Padding = new Thickness(8, 2, 8, 3),
                    };
                })).Pad(12, 10, 12, 4));
            }
            var items = app.UpcomingDeadlines.Take(10).ToList();
            if (items.Count == 0) stack.Children.Add(UI.Secondary(L("예정된 마감이 없습니다 🎉"), F.Body).Pad(12, 12, 12, 12));
            foreach (var item in items)
            {
                var row = UI.Row(8,
                    UI.Icon(item.Icon, item.IconColor).With(i => { i.Width = 16; i.VerticalAlignment = VerticalAlignment.Top; i.Margin = new Thickness(0, 3, 0, 0); }),
                    UI.Fill(UI.V(2,
                        UI.T(item.Title, F.Body, lines: 1),
                        UI.Secondary(item.CourseName, F.Caption, 1),
                        Countdown.Text(item.Due))));
                stack.Children.Add(UI.LinkRow(row.Pad(12, 6, 12, 6), () => Shell.Open(item.Url), item.Url));
            }
            body = new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        }
        Grid.SetRow((FrameworkElement)body, 1);
        grid.Children.Add(body);

        var footer = UI.V(0,
            UI.Divider(),
            UI.Row(8,
                UI.Btn(L("앱 열기"), () => App.Current?.ShowMainWindow()),
                UI.Btn(L("LMS 가기"), app.OpenLMS),
                UI.Fill(null),
                UI.Btn(L("종료"), () => App.Current?.Quit())).Pad(12, 10, 12, 10));
        Grid.SetRow(footer, 2);
        grid.Children.Add(footer);
        return grid;
    }
}
