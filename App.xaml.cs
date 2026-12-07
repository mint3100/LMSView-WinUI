using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Microsoft.Windows.AppNotifications;

namespace LMSView;

public partial class App : Application
{
    public static new App? Current => Application.Current as App;

    public MainWindow? MainWindow { get; private set; }
    public IntPtr MainHwnd { get; private set; }
    public XamlRoot? MainXamlRoot => MainWindow?.Content?.XamlRoot;
    public UIElement? MainWindowContent => MainWindow?.Content;

    private TrayIcon? _tray;
    private DispatcherQueue? _dispatcher;

    public App()
    {
        // 앱 전체 테마는 시작할 때만 정할 수 있다. 실행 중 변경은 ThemeManager 가 창 단위로 적용한다.
        var mode = AppSettings.GetString("appTheme");
        if (mode == "dark") RequestedTheme = ApplicationTheme.Dark;
        else if (mode == "light") RequestedTheme = ApplicationTheme.Light;
        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            DebugLog.Log("처리되지 않은 오류: " + e.Exception, LogLevel.Error);
            e.Handled = true;
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _dispatcher = DispatcherQueue.GetForCurrentThread();
        WebViewHost.Configure();
        NotificationManager.Register();
        ThemeManager.Start(_dispatcher);
        ThemeManager.ApplyAccent();
        Loc.Load();
        Loc.ApplyFonts();

        MainWindow = new MainWindow();
        MainHwnd = WindowHelper.Hwnd(MainWindow);

        AppState.Shared.Bootstrap(_dispatcher);
        AppBridge.StartServer(r => AppState.Shared.Handle(r), _dispatcher);

        MainWindow.Start();
        UpdateTray();
        AppSettings.Changed += key =>
        {
            if (key == "showMenuBar") _dispatcher.TryEnqueue(UpdateTray);
        };

        // 실행 인자·활성화 정보: MCP 요청, 알림 클릭, 테마 파일, Windows 시작 시 자동 실행
        var request = Program.LaunchRequest(Environment.GetCommandLineArgs());
        if (request?.Action == AppAction.Startup && StartupManager.StartInTray)
        {
            // 트레이로 시작: 창은 만들어 두되 띄우지 않는다. 트레이 아이콘이 꺼져 있으면 최소화한 창으로 둔다.
            if (_tray == null) ShowWindow(MainHwnd, 7); // SW_SHOWMINNOACTIVE
            DebugLog.Log("Windows 시작 시 트레이로 실행");
            return;
        }
        MainWindow.Activate();
        if (request != null && request.Action != AppAction.Startup)
            _dispatcher.TryEnqueue(() => AppState.Shared.Handle(request));
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hwnd, int cmd);

    private void UpdateTray()
    {
        if (AppSettings.GetBool("showMenuBar"))
        {
            _tray ??= new TrayIcon();
        }
        else
        {
            _tray?.Dispose();
            _tray = null;
        }
    }

    public void ShowMainWindow()
    {
        if (MainWindow != null) WindowHelper.Activate(MainWindow);
    }

    public void ShowLXLogin() => LXLoginWindow.Open();

    public void OpenLecture(LectureTarget t) => new LecturePlayerWindow(t).Activate();

    public void OpenVideo(VideoTarget t) => new QuickPlayerWindow(t).Activate();

    public void Quit()
    {
        _tray?.Dispose();
        _tray = null;
        NotificationManager.Unregister();
        Exit();
    }
}
