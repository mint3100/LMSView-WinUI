using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Web.WebView2.Core;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;

namespace LMSView;

// MARK: - 알림 (Windows 알림 센터)

public static class NotificationManager
{
    private static bool _registered;
    private static readonly object Gate = new();
    private static List<(DateTimeOffset Fire, string Id, string Title, string Body, string? Url)> _reminders = new();
    private static Timer? _timer;

    /// 앱 모드에서 한 번 호출. 알림을 누르면 연결된 주소를 연다.
    public static void Register()
    {
        if (_registered) return;
        try
        {
            // 알림 클릭은 백그라운드 스레드로 온다 → UI 스레드에서 처리
            AppNotificationManager.Default.NotificationInvoked += (_, args) =>
            {
                var request = RequestFor(args.Arguments) ?? new AppRequest { Action = AppAction.Activate };
                AppState.Shared.OnUI(() =>
                {
                    if (request.Action == AppAction.OpenUrl) Shell.Open(request.Url);
                    else AppState.Shared.Handle(request);
                });
            };
            AppNotificationManager.Default.Register();
            _registered = true;
            DebugLog.Log("알림 등록 완료");
        }
        catch (Exception e)
        {
            DebugLog.Log("알림 등록 실패: " + e.Message, LogLevel.Error);
        }
        _timer = new Timer(_ => FireDueReminders(), null, TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(30));
    }

    public static void Unregister()
    {
        try { if (_registered) AppNotificationManager.Default.Unregister(); } catch { }
        _timer?.Dispose();
    }

    public static AppNotificationSetting Setting
    {
        get
        {
            try { return AppNotificationManager.Default.Setting; } catch { return AppNotificationSetting.Unsupported; }
        }
    }

    private static string Tag(string id)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(id));
        return Convert.ToHexString(hash)[..16];
    }

    /// 알림 인자 → 앱 요청. url 이 있으면 주소 열기, action 이 있으면 그 동작 (로그인 창 등).
    public static AppRequest? RequestFor(IDictionary<string, string> args)
    {
        if (args.TryGetValue("action", out var a) && Enum.TryParse<AppAction>(a, true, out var action))
            return new AppRequest { Action = action };
        if (args.TryGetValue("url", out var url) && !string.IsNullOrEmpty(url))
            return new AppRequest { Action = AppAction.OpenUrl, Url = url };
        return null;
    }

    public static void Notify(string id, string title, string body, string? url = null, AppAction? action = null)
    {
        try
        {
            var builder = new AppNotificationBuilder()
                .AddArgument("url", url ?? "")
                .AddText(title)
                .AddText(body);
            if (action is { } act) builder.AddArgument("action", act.ToString());
            var n = builder.BuildNotification();
            n.Tag = Tag(id);
            n.Group = "lmsview";
            AppNotificationManager.Default.Show(n);
        }
        catch (Exception e)
        {
            DebugLog.Log("알림 표시 실패: " + e.Message, LogLevel.Error);
        }
    }

    /// 마감 N시간 전 예약 알림을 모두 다시 건다. (앱이 켜져 있는 동안 앱이 직접 보낸다)
    public static void ScheduleReminders(IEnumerable<DeadlineItem> items, IReadOnlyCollection<double> leadHours)
    {
        var now = DateTimeOffset.Now;
        var list = new List<(DateTimeOffset, string, string, string, string?)>();
        if (leadHours.Count > 0)
        {
            foreach (var item in items.OrderBy(i => i.Due))
            {
                foreach (var hours in leadHours)
                {
                    var fire = item.Due.AddHours(-hours);
                    if (fire <= now.AddSeconds(5)) continue;
                    list.Add((fire, $"reminder.{item.Id}.{(int)(hours * 60)}", item.CourseName,
                        L("[{0} 마감] {1}: {2}", LeadLabel(hours), item.KindLabel, item.Title), item.Url));
                }
            }
        }
        lock (Gate) _reminders = list.OrderBy(r => r.Item1).Take(200).ToList();
        DebugLog.Log($"예약 알림 {Math.Min(list.Count, 200)}개 등록");
    }

    private static void FireDueReminders()
    {
        List<(DateTimeOffset Fire, string Id, string Title, string Body, string? Url)> due;
        var now = DateTimeOffset.Now;
        lock (Gate)
        {
            due = _reminders.Where(r => r.Fire <= now).ToList();
            _reminders = _reminders.Where(r => r.Fire > now).ToList();
        }
        // 컴퓨터가 잠자기에서 깨어난 경우 너무 오래된 예약은 버린다.
        foreach (var r in due.Where(r => now - r.Fire < TimeSpan.FromMinutes(30)))
            Notify(r.Id, r.Title, r.Body, r.Url);
    }

    public static string LeadLabel(double hours)
    {
        if (hours >= 24 && hours % 24 == 0) return L("{0}일 전", (int)(hours / 24));
        if (hours < 1) return L("{0}분 전", (int)(hours * 60));
        return L("{0}시간 전", (int)hours);
    }
}

// MARK: - 앱 내장 브라우저(WebView2) 공용 설정과 쿠키

public static class WebViewHost
{
    public const string UserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0.0.0 Safari/537.36 Edg/130.0.0.0";

    /// 모든 WebView2 가 같은 로그인 정보(쿠키)를 쓰도록 데이터 폴더를 고정한다. 앱 시작 시 호출.
    public static void Configure()
    {
        System.Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", AppPaths.Sub("WebView2"));
    }

    private static Task<CoreWebView2Environment>? _environment;

    /// 모든 WebView2 가 함께 쓰는 환경. 같은 데이터 폴더를 다른 설정으로 열면 초기화가 조용히 실패하므로 하나만 만든다.
    public static Task<CoreWebView2Environment> Environment()
    {
        if (_environment is { IsFaulted: false } existing) return existing;
        return _environment = CoreWebView2Environment.CreateAsync().AsTask();
    }

    /// WinUI WebView2 컨트롤을 공용 환경으로 초기화한다. 실패하면 원인을 담은 예외를 던진다.
    public static async Task<CoreWebView2> Init(Microsoft.UI.Xaml.Controls.WebView2 web)
    {
        Exception? failure = null;
        void OnInitialized(Microsoft.UI.Xaml.Controls.WebView2 s, Microsoft.UI.Xaml.Controls.CoreWebView2InitializedEventArgs e) => failure = e.Exception;
        web.CoreWebView2Initialized += OnInitialized;
        try
        {
            await web.EnsureCoreWebView2Async(await Environment());
        }
        finally
        {
            web.CoreWebView2Initialized -= OnInitialized;
        }
        var core = web.CoreWebView2 ?? throw new InvalidOperationException(
            L("WebView2 를 초기화하지 못했습니다.") + (failure != null ? $" ({failure.Message})" : ""), failure);
        ApplyColorScheme(core.Profile);
        return core;
    }

    private static CoreWebView2Profile? _profile;
    private static bool _themeHooked;

    /// 본문 HTML 의 prefers-color-scheme 을 앱 테마에 맞춘다 (모든 웹뷰가 같은 프로필을 쓴다).
    private static void ApplyColorScheme(CoreWebView2Profile profile)
    {
        _profile = profile;
        if (!_themeHooked)
        {
            _themeHooked = true;
            ThemeManager.Changed += () => { if (_profile != null) ApplyColorScheme(_profile); };
        }
        try
        {
            profile.PreferredColorScheme = ThemeManager.Mode switch
            {
                "dark" => CoreWebView2PreferredColorScheme.Dark,
                "light" => CoreWebView2PreferredColorScheme.Light,
                _ => CoreWebView2PreferredColorScheme.Auto,
            };
        }
        catch { }
    }

    private static CoreWebView2Controller? _hidden;
    private static Task<CoreWebView2Controller?>? _creating;

    /// 쿠키를 읽기 위한 보이지 않는 웹뷰 (메인 창 핸들에 붙인다)
    private static Task<CoreWebView2Controller?> Hidden()
    {
        if (_hidden != null) return Task.FromResult<CoreWebView2Controller?>(_hidden);
        return _creating ??= CreateHidden();
    }

    private static async Task<CoreWebView2Controller?> CreateHidden()
    {
        try
        {
            var hwnd = App.Current?.MainHwnd ?? IntPtr.Zero;
            if (hwnd == IntPtr.Zero) { _creating = null; return null; }
            var env = await Environment();
            var controller = await env.CreateCoreWebView2ControllerAsync(CoreWebView2ControllerWindowReference.CreateFromWindowHandle((ulong)hwnd));
            controller.IsVisible = false;
            _hidden = controller;
            return controller;
        }
        catch (Exception e)
        {
            DebugLog.Log("내장 브라우저 초기화 실패: " + e.Message, LogLevel.Error);
            _creating = null;
            return null;
        }
    }

    /// 내장 브라우저에 저장된 xn_api_token 쿠키를 찾는다.
    /// 보이지 않는 웹뷰로 웹 세션을 다시 만들고 새 xn_api_token 을 받는다.
    /// sessionUrl: Canvas /login/session_token 이 준 일회용 로그인 주소 (API 토큰으로 받음, 비밀번호 불필요)
    public static async Task<string?> RefreshLXToken(Uri baseUrl, Uri sessionUrl, IReadOnlyList<(string Name, Uri Url)>? toolLaunches = null)
    {
        var c = await Hidden();
        if (c == null) return null;
        var core = c.CoreWebView2;

        async Task Go(string url)
        {
            var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            void OnCompleted(CoreWebView2 s, CoreWebView2NavigationCompletedEventArgs e) => done.TrySetResult(e.IsSuccess);
            core.NavigationCompleted += OnCompleted;
            try
            {
                core.Navigate(url);
                await Task.WhenAny(done.Task, Task.Delay(TimeSpan.FromSeconds(25)));
            }
            finally { core.NavigationCompleted -= OnCompleted; }
        }

        // 1) 일회용 주소로 Canvas 웹 세션을 만든다 (앱 안 공식 플레이어 창도 이 세션으로 로그인 없이 열린다).
        //    Canvas 화면만으로는 xn_api_token 이 생기지 않는다 (SSO 로그인 때 또는 LearningX 도구 실행 때만 발급).
        var log = new List<string>();
        await Go(sessionUrl.AbsoluteUri);
        if (await LXToken(core, baseUrl.Host) is { } early) return early;
        log.Add("session " + await Diagnose(core, baseUrl));
        // 2) 과목의 LearningX 도구를 LTI 로 실행하면 LearningX 가 xn_api_token 을 발급한다
        //    (sessionless_launch: API 토큰으로 받은 일회용 실행 주소). 실제 학교에서 확인.
        foreach (var (name, url) in toolLaunches ?? Array.Empty<(string, Uri)>())
        {
            await Go(url.AbsoluteUri);
            for (var i = 0; i < 8; i++)
            {
                if (await LXToken(core, baseUrl.Host) is { } t)
                {
                    DebugLog.Log($"LearningX 토큰 발급: 도구 실행 ({name})");
                    return t;
                }
                await Task.Delay(1000);
            }
            log.Add($"tool '{name}' " + await Diagnose(core, baseUrl));
        }
        LastRefreshDiagnostics = string.Join(" | ", log);
        return null;
    }

    /// 실패 원인 확인용: 마지막으로 도착한 주소(쿼리 제외)와 LMS 쿠키 이름 (값은 남기지 않는다)
    public static string? LastRefreshDiagnostics { get; private set; }

    private static async Task<string> Diagnose(CoreWebView2 core, Uri baseUrl)
    {
        var where = Uri.TryCreate(core.Source, UriKind.Absolute, out var u) ? $"{u.Host}{u.AbsolutePath}" : core.Source;
        try
        {
            var cookies = await core.CookieManager.GetCookiesAsync(baseUrl.AbsoluteUri);
            var names = string.Join(", ", cookies.Select(c => c.Name + (c.IsSession ? "(session)" : "")));
            return $"page={where} cookies=[{names}]";
        }
        catch (Exception e) { return $"page={where} cookies=? ({e.Message})"; }
    }

    public static async Task<string?> LXToken(string host)
    {
        var c = await Hidden();
        if (c == null) return null;
        return await LXToken(c.CoreWebView2, host);
    }

    public static async Task<string?> LXToken(CoreWebView2 core, string host)
    {
        try
        {
            var cookies = await core.CookieManager.GetCookiesAsync("https://" + host + "/");
            var now = DateTimeOffset.Now.ToUnixTimeSeconds();
            return cookies
                .Where(c => c.Name == "xn_api_token" && !string.IsNullOrEmpty(c.Value) && (c.IsSession || c.Expires <= 0 || c.Expires > now))
                .Select(c => c.Value)
                .FirstOrDefault(v => !JWT.IsExpired(v));
        }
        catch (Exception e)
        {
            DebugLog.Log("쿠키 읽기 실패: " + e.Message, LogLevel.Error);
            return null;
        }
    }

    /// 로그아웃: 내장 브라우저의 쿠키와 저장소를 모두 지운다.
    public static async Task ClearSession()
    {
        try
        {
            var c = await Hidden();
            if (c != null) await c.CoreWebView2.Profile.ClearBrowsingDataAsync();
        }
        catch (Exception e) { DebugLog.Log("브라우저 데이터 삭제 실패: " + e.Message, LogLevel.Error); }
    }
}

// MARK: - ICS 내보내기

public static class ICSExporter
{
    public static string Make(IEnumerable<DeadlineItem> items)
    {
        var stamp = Utc(DateTimeOffset.Now);
        var lines = new List<string>
        {
            "BEGIN:VCALENDAR", "VERSION:2.0", "PRODID:-//LearningX Viewer//KO", "CALSCALE:GREGORIAN",
            L("X-WR-CALNAME:LearningX 마감"), "METHOD:PUBLISH"
        };
        foreach (var item in items)
        {
            lines.AddRange(new[]
            {
                "BEGIN:VEVENT",
                $"UID:{item.Id}@learningx-viewer",
                $"DTSTAMP:{stamp}",
                $"DTSTART:{Utc(item.Due.AddMinutes(-30))}",
                $"DTEND:{Utc(item.Due)}",
                $"SUMMARY:{Escape($"[{item.KindLabel}] {item.Title}")}",
                $"DESCRIPTION:{Escape(L("{0} · 마감 {1}", item.CourseName, Fmt.Date(item.Due)))}"
            });
            if (item.Url != null) lines.Add($"URL:{item.Url}");
            lines.AddRange(new[] { "BEGIN:VALARM", "ACTION:DISPLAY", $"DESCRIPTION:{Escape(item.Title)}", "TRIGGER:-PT1H", "END:VALARM", "END:VEVENT" });
        }
        lines.Add("END:VCALENDAR");
        return string.Join("\r\n", lines);
    }

    private static string Utc(DateTimeOffset d) => d.ToUniversalTime().ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);

    private static string Escape(string s) =>
        s.Replace("\\", "\\\\").Replace(";", "\\;").Replace(",", "\\,").Replace("\n", "\\n");
}

// MARK: - 파일 저장 위치

public static class FileLocations
{
    public static string DownloadsRoot
    {
        get
        {
            var custom = AppSettings.GetString("downloadFolder");
            if (!string.IsNullOrWhiteSpace(custom)) return custom;
            return Path.Combine(AppPaths.Downloads, "LearningX");
        }
    }

    public static string PreviewCache => AppPaths.Sub("files");

    private static readonly char[] Bad = "/\\:*?\"<>|\r\n\t".ToCharArray();

    public static string Sanitize(string name)
    {
        var parts = name.Split(Bad);
        var cleaned = string.Join("_", parts).Trim().TrimEnd('.', ' ');
        return cleaned.Length == 0 ? L("파일") : cleaned;
    }

    /// Downloads\LearningX\<과목>\<폴더 경로>\<파일명>
    public static string Destination(string course, string? folderPath, string fileName)
    {
        var path = Path.Combine(DownloadsRoot, Sanitize(course));
        if (folderPath != null)
        {
            var parts = folderPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < parts.Length; i++)
            {
                if (i == 0 && parts[i] is "course files" or "unfiled") continue;
                path = Path.Combine(path, Sanitize(parts[i]));
            }
        }
        return Path.Combine(path, Sanitize(fileName));
    }

    public static string CourseFolder(string course) => Path.Combine(DownloadsRoot, Sanitize(course));
}
