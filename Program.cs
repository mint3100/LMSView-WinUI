using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Microsoft.Windows.AppNotifications;

namespace LMSView;

/// 진입점: `--mcp` 로 실행하면 화면 없이 MCP 서버(stdio)로, 아니면 일반 앱으로 동작한다.
/// 앱은 한 번에 하나만 실행된다. 이미 실행 중이면 요청(--request, 알림 클릭, 테마 파일 열기 등)을 넘기고 종료한다.
public static class Program
{
    private static Mutex? _mutex;

    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Contains("--mcp"))
        {
            MCPServer.Run();
            return 0;
        }

        WinRT.ComWrappersSupport.InitializeComWrappers();

        _mutex = new Mutex(true, @"Local\LMSView.Main", out bool createdNew);
        if (!createdNew)
        {
            // 이미 실행 중인 앱에 요청을 넘긴다.
            var request = LaunchRequest(args) ?? new AppRequest { Action = AppAction.Activate };
            if (request.Action == AppAction.Startup) return 0;
            if (AppBridge.TrySend(request)) return 0;
            // 파이프가 응답하지 않으면(종료 중 등) 그냥 새로 띄운다.
        }

        Application.Start(p =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            _ = new App();
        });
        return 0;
    }

    /// 실행 인자·활성화 정보에서 읽은 요청 (MCP 요청, 알림 클릭, 테마 파일, 자동 실행)
    public static AppRequest? LaunchRequest(string[] args)
    {
        if (AppBridge.LaunchRequest(args) is { } r) return r;
        if (NotificationRequest() is { } n) return n;
        if (ThemeFileArgument(args) is { } path) return new AppRequest { Action = AppAction.ImportTheme, Url = path };
        if (StartupManager.LaunchedAtStartup(args)) return new AppRequest { Action = AppAction.Startup };
        return null;
    }

    /// 앱이 꺼진 상태에서 알림을 눌러 실행된 경우의 요청
    private static AppRequest? NotificationRequest()
    {
        try
        {
            var activated = AppInstance.GetCurrent().GetActivatedEventArgs();
            if (activated.Kind == ExtendedActivationKind.AppNotification && activated.Data is AppNotificationActivatedEventArgs n)
                return NotificationManager.RequestFor(n.Arguments);
        }
        catch { }
        return null;
    }

    /// .lvtheme 파일을 두 번 눌러 실행한 경우 (실행 파일 버전은 인자로, 패키지 버전은 파일 활성화로 온다)
    private static string? ThemeFileArgument(string[] args)
    {
        foreach (var a in args)
            if (a.EndsWith(ThemeFiles.Extension, StringComparison.OrdinalIgnoreCase) && File.Exists(a)) return Path.GetFullPath(a);
        try
        {
            var activated = AppInstance.GetCurrent().GetActivatedEventArgs();
            if (activated.Kind == ExtendedActivationKind.File && activated.Data is Windows.ApplicationModel.Activation.IFileActivatedEventArgs f)
                foreach (var item in f.Files)
                    if (item.Path.EndsWith(ThemeFiles.Extension, StringComparison.OrdinalIgnoreCase)) return item.Path;
        }
        catch { }
        return null;
    }
}
