using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.UI.Dispatching;

namespace LMSView;

/// 사이드바 항목
public sealed record SidebarItem(string Kind, int CourseId = 0)
{
    public static readonly SidebarItem Dashboard = new("dashboard");
    public static readonly SidebarItem Todos = new("todos");
    public static readonly SidebarItem Attendance = new("attendance");
    public static readonly SidebarItem Downloads = new("downloads");
    public static readonly SidebarItem Calendar = new("calendar");
    public static readonly SidebarItem Grades = new("grades");
    public static readonly SidebarItem Inbox = new("inbox");
    public static readonly SidebarItem Debug = new("debug");
    public static readonly SidebarItem Settings = new("settings");
    public static SidebarItem Course(int id) => new("course", id);

    public string Tag => Kind == "course" ? $"course:{CourseId}" : Kind;

    public static SidebarItem? FromTag(string? tag)
    {
        if (tag == null) return null;
        if (tag.StartsWith("course:", StringComparison.Ordinal) && int.TryParse(tag[7..], out var id)) return Course(id);
        return new SidebarItem(tag);
    }
}

/// 앱 전체 상태. UI 스레드에서만 다룬다. 값이 바뀌면 Changed 가 (한 프레임에 한 번으로 묶여) 발생한다.
public sealed class AppState
{
    public static AppState Shared { get; } = new();

    public event Action? Changed;
    /// MCP 등이 특정 화면을 요청했을 때
    public event Action<SidebarItem>? NavigationRequested;

    private DispatcherQueue? _dispatcher;
    private bool _notifyPending;

    /// Changed 가 발생할 때마다 1씩 늘어난다. 화면에서 잠시 빠져 있던 영역이 다시 그릴지 판단할 때 쓴다.
    public int Version { get; private set; }

    public void Notify()
    {
        if (_dispatcher == null) { Version++; Changed?.Invoke(); return; }
        if (_notifyPending) return;
        _notifyPending = true;
        _dispatcher.TryEnqueue(DispatcherQueuePriority.Normal, () =>
        {
            _notifyPending = false;
            Version++;
            Changed?.Invoke();
        });
    }

    public void OnUI(Action action)
    {
        if (_dispatcher == null || _dispatcher.HasThreadAccess) action();
        else _dispatcher.TryEnqueue(() => action());
    }

    // MARK: 연결 상태
    public string BaseURLString { get; set; } = AppSettings.GetString("baseURL") ?? "";
    public LMSClient? Client { get; private set; }
    public string? LxToken { get; private set; }
    public bool IsConfigured => Client != null;
    public bool LxConnected => LxToken != null;
    public string? LxStudentId => JWT.UserLogin(LxToken);
    public DateTimeOffset? LxTokenExpiry => JWT.Expiry(LxToken);

    // MARK: Canvas 데이터
    public UserProfile? Profile { get; private set; }
    public List<Course> Courses { get; private set; } = new();
    public Dictionary<int, List<Assignment>> AssignmentsByCourse { get; private set; } = new();
    public List<DiscussionTopic> Announcements { get; private set; } = new();
    public bool IsRefreshing { get; private set; }
    public DateTimeOffset? LastRefresh { get; private set; }
    public string? ErrorMessage { get; private set; }
    public bool IsOffline { get; private set; }
    /// 값이 바뀌면 화면의 개별 로더들이 다시 불러온다.
    public int ReloadToken { get; private set; }

    // MARK: LearningX 데이터 (확장 프로그램 기능)
    public List<LXTerm> LxTerms { get; private set; } = new();
    public int? LxTermId { get; set; }
    public Dictionary<int, string> LxCourseNames { get; private set; } = new();
    public List<LXTodoGroup> LxTodos { get; private set; } = new();
    public Dictionary<string, string> LxModuleMap { get; private set; } = new();
    public Dictionary<string, LXProgressState> LxProgress { get; } = new();
    public string? LxError { get; private set; }
    public bool LxLoading { get; private set; }
    public DateTimeOffset? LxLastRefresh { get; private set; }

    // MARK: 출석 현황 (LearningX 모듈 상세)
    public Dictionary<int, List<AttendanceItem>> Attendance { get; private set; } = new();
    public DateTimeOffset? AttendanceLastRefresh { get; private set; }

    private bool _bootstrapped;
    private readonly List<CancellationTokenSource> _loops = new();

    // MARK: - 시작

    public void Bootstrap(DispatcherQueue dispatcher)
    {
        if (_bootstrapped) return;
        _bootstrapped = true;
        _dispatcher = dispatcher;
        ResponseCache.UsedCache += () => OnUI(() => { IsOffline = true; Notify(); });
        LxToken = SecretStore.Get("lxToken");
        if (SecretStore.Get("canvasToken") is { } token && LMSClient.Normalize(BaseURLString) is { } url)
            SetClient(new LMSClient(url, token, LxToken));
        StartLoops();
        _ = StartupRefresh();
    }

    private async Task StartupRefresh()
    {
        // 앱을 다시 켜면 웹 세션 쿠키가 사라져 있으므로, 저장된 LearningX 토큰이 없거나 만료됐으면 조용히 새로 받는다.
        if (Client != null && (LxToken == null || JWT.IsExpired(LxToken))) await RenewLXSession();
        else await SyncLXTokenFromCookies();
        await RefreshAll();
    }

    private bool _renewing;
    private DateTimeOffset _lastRenewFailure = DateTimeOffset.MinValue;

    private static readonly string[] AdminToolWords = { "관리", "설정", "config", "admin", "운영", "통계", "statistics", "auditor" };

    /// 과목에 설치된 LearningX 외부 도구의 일회용 실행 주소 (sessionless_launch), 최대 2개.
    /// 주소에 /learningx 가 들어간 도구를 고르고, 관리·설정용으로 보이는 도구는 뒤로 미룬다.
    private async Task<List<(string Name, Uri Url)>> LearningXToolLaunches(LMSClient client)
    {
        var result = new List<(string, Uri)>();
        try
        {
            var courseId = Courses.FirstOrDefault()?.Id;
            if (courseId == null)
            {
                var list = await client.GetAll<Course>("/api/v1/courses", LMSClient.Q(("enrollment_state", "active")), maxPages: 1);
                courseId = list.FirstOrDefault(c => c.Name != null && c.AccessRestrictedByDate != true)?.Id;
            }
            if (courseId == null) return result;
            var tools = await client.GetAll<JsonElement>($"/api/v1/courses/{courseId}/external_tools", LMSClient.Q(("include_parents", "true")), maxPages: 2);
            var candidates = tools
                .Select(t => (Id: t.Get("id").Str(), Name: t.Get("name").Str() ?? "?", Url: t.Get("url").Str() ?? ""))
                .Where(t => t.Id != null && (t.Url.Contains("/learningx", StringComparison.OrdinalIgnoreCase) || t.Name.Contains("LearningX", StringComparison.OrdinalIgnoreCase)))
                .OrderBy(t => AdminToolWords.Any(w => t.Name.Contains(w, StringComparison.OrdinalIgnoreCase)) ? 1 : 0)
                .Take(2)
                .ToList();
            if (candidates.Count == 0)
                ErrorLog.Write("LearningXTools", new InvalidOperationException("LearningX 도구를 찾지 못했습니다: " + string.Join(", ", tools.Select(t => t.Get("name").Str()))));
            foreach (var d in candidates)
            {
                try
                {
                    var r = await client.Get<JsonElement>($"/api/v1/courses/{courseId}/external_tools/sessionless_launch", LMSClient.Q(("id", d.Id!)), cache: false);
                    if (r.Get("url").Str() is { } s && Uri.TryCreate(s, UriKind.Absolute, out var u)) result.Add((d.Name, u));
                }
                catch (Exception e) { DebugLog.Log($"도구 실행 주소 받기 실패 ({d.Name}): {e.Message}", LogLevel.Error); }
            }
        }
        catch (Exception e) { DebugLog.Log("LearningX 도구 찾기 실패: " + e.Message, LogLevel.Error); }
        return result;
    }

    /// LearningX 세션을 다시 로그인 없이 새로 받는다.
    ///  1) 내장 브라우저에 아직 유효한 xn_api_token 쿠키가 있으면 그것을 쓴다.
    ///  2) 없으면 만료되지 않는 Canvas API 토큰으로 일회용 웹 로그인 주소(/login/session_token)를 받아
    ///     보이지 않는 웹뷰에서 열고, LMS 화면이 주는 새 xn_api_token 을 읽는다.
    /// 실패하면 false (이때만 사용자가 다시 로그인해야 한다). 실패 직후 2분 동안은 다시 시도하지 않는다.
    public async Task<bool> RenewLXSession()
    {
        if (_renewing || DateTimeOffset.Now - _lastRenewFailure < TimeSpan.FromMinutes(2)) return false;
        if (Client is not { } client || BaseURL is not { } baseUrl) return false;
        _renewing = true;
        try
        {
            if (await SyncLXTokenFromCookies() && LxToken != null && !JWT.IsExpired(LxToken)) return true;

            Uri? sessionUrl = null;
            foreach (var path in new[] { "/login/session_token", "/api/v1/login/session_token" })
            {
                try
                {
                    var r = await client.Get<JsonElement>(path, LMSClient.Q(("return_to", baseUrl.AbsoluteUri)), cache: false);
                    if (r.Get("session_url").Str() is { } s && Uri.TryCreate(s, UriKind.Absolute, out var u)) { sessionUrl = u; break; }
                }
                catch (Exception e)
                {
                    DebugLog.Log($"세션 주소 받기 실패 ({path}): {e.Message}", LogLevel.Error);
                }
            }
            if (sessionUrl == null)
            {
                ErrorLog.Write("RenewLXSession", new InvalidOperationException("이 LMS 는 API 토큰으로 웹 세션을 만들 수 없습니다 (/login/session_token 실패)."));
                _lastRenewFailure = DateTimeOffset.Now;
                return false;
            }

            var tools = await LearningXToolLaunches(client);
            var token = await WebViewHost.RefreshLXToken(baseUrl, sessionUrl, tools);
            if (token == null)
            {
                ErrorLog.Write("RenewLXSession", new InvalidOperationException("웹 세션은 만들었지만 LearningX 토큰(xn_api_token)이 생기지 않았습니다. " + WebViewHost.LastRefreshDiagnostics));
                _lastRenewFailure = DateTimeOffset.Now;
                return false;
            }
            DebugLog.Log("LearningX 세션을 자동으로 새로 받았습니다.");
            LxToken = token;
            SecretStore.Set(token, "lxToken");
            SetClient(new LMSClient(client.BaseURL, client.CanvasToken, token));
            LxError = null;
            Notify();
            return true;
        }
        catch (Exception e)
        {
            ErrorLog.Write("RenewLXSession", e);
            _lastRenewFailure = DateTimeOffset.Now;
            return false;
        }
        finally
        {
            _renewing = false;
        }
    }

    private void SetClient(LMSClient? c)
    {
        Client = c;
        ClientStore.Current = c;
    }

    public Uri? BaseURL => Client?.BaseURL ?? LMSClient.Normalize(BaseURLString);

    public string? WebURL(string path)
    {
        if (BaseURL is not { } b) return null;
        return Uri.TryCreate(b, path, out var u) ? u.AbsoluteUri : null;
    }

    // MARK: - 계정

    /// 토큰을 검증(프로필 조회)한 뒤 저장한다.
    public async Task Connect(string raw, string token)
    {
        var url = LMSClient.Normalize(raw) ?? throw new LMSException(LMSErrorKind.InvalidBaseURL);
        var trimmed = token.Trim();
        var candidate = new LMSClient(url, trimmed, LxToken);
        var me = await candidate.Get<UserProfile>("/api/v1/users/self/profile", cache: false);
        BaseURLString = url.AbsoluteUri;
        AppSettings.Set("baseURL", BaseURLString);
        SecretStore.Set(trimmed, "canvasToken");
        Profile = me;
        SetClient(candidate);
        Notify();
        // 화면은 바로 넘어가고, 내용은 뒤에서 불러온다.
        _ = StartupRefresh();
    }

    public void Logout()
    {
        SecretStore.Set(null, "canvasToken");
        SecretStore.Set(null, "lxToken");
        ResponseCache.ClearAll();
        ViewCache.Store.Clear();
        SetClient(null);
        LxToken = null;
        Profile = null;
        Courses = new();
        AssignmentsByCourse = new();
        Announcements = new();
        ClearLXData();
        _ = WebViewHost.ClearSession();
        ResetSettings(keepAccount: false);
    }

    /// 설정 값을 모두 처음 상태로 되돌린다 (테마·배경 이미지·Windows 자동 실행 포함, 받은 파일은 그대로).
    /// keepAccount: 로그인한 학교와 이미 보낸 알림 기록은 남긴다 (설정 → 일반 → 설정 초기화).
    public void ResetSettings(bool keepAccount)
    {
        var background = ThemeManager.BackgroundPath;
        AppSettings.Reset(keepAccount ? AppSettings.IsAppState : null);
        if (background != null) { try { File.Delete(background); } catch { } }
        if (!keepAccount) BaseURLString = "";
        _ = StartupManager.SetEnabled(false);
        DebugLog.Clear();
        Loc.Reload();
        ThemeManager.ApplyAccent();
        ThemeManager.BackgroundSettingsChanged();   // 모드·배경을 다시 적용하고 지금 화면을 새 값으로 다시 그린다
        Notify();
    }

    public void SetLXToken(string? token)
    {
        var t = token?.Trim();
        LxToken = string.IsNullOrEmpty(t) ? null : t;
        SecretStore.Set(LxToken, "lxToken");
        if (Client is { } c) SetClient(new LMSClient(c.BaseURL, c.CanvasToken, LxToken));
        if (LxToken == null) ClearLXData(); else _ = RefreshLearningX();
        Notify();
    }

    private void ClearLXData()
    {
        LxTerms = new(); LxTermId = null; LxCourseNames = new(); LxTodos = new();
        LxModuleMap = new(); LxProgress.Clear(); LxError = null; LxLastRefresh = null;
        Attendance = new(); AttendanceLastRefresh = null;
    }

    /// 앱 내장 브라우저에 남아있는 최신 xn_api_token 으로 갱신
    public async Task<bool> SyncLXTokenFromCookies()
    {
        if (BaseURL?.Host is not { Length: > 0 } host) return false;
        var token = await WebViewHost.LXToken(host);
        if (token == null) return false;
        if (token != LxToken)
        {
            DebugLog.Log("쿠키에서 새 xn_api_token 을 읽었습니다.");
            LxToken = token;
            SecretStore.Set(token, "lxToken");
            if (Client is { } c) SetClient(new LMSClient(c.BaseURL, c.CanvasToken, token));
            Notify();
        }
        return true;
    }

    // MARK: - 주기 작업

    private void StartLoops()
    {
        foreach (var l in _loops) l.Cancel();
        _loops.Clear();

        // 자동 새로고침
        Loop(async ct =>
        {
            var minutes = Math.Max(AppSettings.GetInt("refreshMinutes"), 0);
            await Task.Delay(TimeSpan.FromMinutes(minutes == 0 ? 5 : minutes), ct);
            if (minutes > 0) await RefreshAll();
        });
        // 세션 유지 (확장 프로그램의 keepAlive: 15분)
        Loop(async ct =>
        {
            await Task.Delay(TimeSpan.FromMinutes(15), ct);
            await KeepAlive();
        });
        // 마감 알림 검사 (확장 프로그램의 deadlineCheck: 60분)
        Loop(async ct =>
        {
            await Task.Delay(TimeSpan.FromMinutes(60), ct);
            if (LxConnected) await RefreshLearningX();
        });
    }

    private void Loop(Func<CancellationToken, Task> body)
    {
        var cts = new CancellationTokenSource();
        _loops.Add(cts);
        _ = Run();
        async Task Run()
        {
            while (!cts.IsCancellationRequested)
            {
                try { await body(cts.Token); }
                catch (OperationCanceledException) { return; }
                catch (Exception e) { DebugLog.Log("주기 작업 오류: " + e.Message, LogLevel.Error); }
            }
        }
    }

    private async Task KeepAlive()
    {
        if (Client is not { } client || !LxConnected) return;
        // 토큰 자체의 유효 시간이 곧 끝나면 미리 새로 받는다 (keepAlive 로는 만료 시각이 늘어나지 않는다).
        if (LxTokenExpiry is { } exp && exp - DateTimeOffset.Now < TimeSpan.FromMinutes(20))
        {
            DebugLog.Log("LearningX 토큰 만료가 가까워 미리 새로 받습니다.");
            if (await RenewLXSession()) return;
        }
        DebugLog.Log("keepAlive 세션 연장");
        try { await client.LxKeepAlive(); }
        catch (LMSException e) when (e.Kind == LMSErrorKind.LXExpired) { await RenewLXSession(); }
        catch (Exception e) { DebugLog.Log("세션 연장 통신 장애: " + e.Message, LogLevel.Error); }
    }

    // MARK: - 새로고침

    public async Task RefreshAll()
    {
        if (Client == null || IsRefreshing) return;
        IsRefreshing = true;
        IsOffline = false;
        ErrorMessage = null;
        Notify();
        await Task.WhenAll(RefreshCanvas(), RefreshLearningX());
        LastRefresh = DateTimeOffset.Now;
        ReloadToken++;
        IsRefreshing = false;
        Notify();
        ScheduleReminders();
    }

    public async Task RefreshCanvas()
    {
        if (Client is not { } client) return;
        try
        {
            var meTask = client.Get<UserProfile>("/api/v1/users/self/profile");
            var q = LMSClient.Q(("include[]", "term"), ("include[]", "teachers"), ("include[]", "total_scores"));
            if (AppSettings.GetBool("showPastCourses"))
            {
                q.Add(("state[]", "available"));
                q.Add(("state[]", "completed"));
            }
            else q.Add(("enrollment_state", "active"));
            var coursesTask = client.GetAll<Course>("/api/v1/courses", q);
            await Task.WhenAll(meTask, coursesTask);

            Profile = meTask.Result;
            Courses = coursesTask.Result
                .Where(c => c.Name != null && c.AccessRestrictedByDate != true)
                .OrderByDescending(c => c.Term?.StartAt ?? DateTimeOffset.MinValue)
                .ThenBy(c => c.CleanName, StringComparer.CurrentCulture)
                .ToList();
            Notify();

            var aTask = LoadAssignments(client, Courses);
            var nTask = LoadAnnouncements(client, Courses);
            await Task.WhenAll(aTask, nTask);
            AssignmentsByCourse = aTask.Result;
            Announcements = nTask.Result;
            DetectChanges();
            LoginRecovered("lms");
        }
        catch (Exception e)
        {
            ErrorMessage = e.Message;
            DebugLog.Log("Canvas 새로고침 실패: " + e, LogLevel.Error);
            if (e is LMSException { Kind: LMSErrorKind.InvalidToken })
                LoginFailed("lms", L("LMS 로그인이 풀렸습니다"),
                    L("API 토큰이 만료되었거나 삭제되었습니다. 눌러서 LMS에 다시 로그인하세요."), AppAction.Relogin);
        }
        Notify();
    }

    // MARK: - 로그인 실패 알림

    private readonly HashSet<string> _loginFailureNotified = new();

    /// 로그인이 풀린 것을 알림으로 알린다. 같은 실패는 다시 성공할 때까지 한 번만 알린다.
    /// 알림을 누르면 action 에 맞는 로그인 창이 열린다.
    private void LoginFailed(string kind, string title, string body, AppAction action)
    {
        if (!AppSettings.GetBool("notifyLoginFailure")) return;
        lock (_loginFailureNotified) if (!_loginFailureNotified.Add(kind)) return;
        DebugLog.Log($"로그인 실패 알림: {kind}", LogLevel.Error);
        NotificationManager.Notify("login." + kind, title, body, action: action);
    }

    private void LoginRecovered(string kind)
    {
        lock (_loginFailureNotified) _loginFailureNotified.Remove(kind);
    }

    private static async Task<Dictionary<int, List<Assignment>>> LoadAssignments(LMSClient client, List<Course> courses)
    {
        var tasks = courses.Select(async course =>
        {
            try
            {
                var list = await client.GetAll<Assignment>($"/api/v1/courses/{course.Id}/assignments",
                    LMSClient.Q(("include[]", "submission"), ("order_by", "due_at")));
                return (course.Id, list);
            }
            catch { return (course.Id, (List<Assignment>?)null); }
        });
        var results = await Task.WhenAll(tasks);
        return results.Where(r => r.Item2 != null).ToDictionary(r => r.Item1, r => r.Item2!);
    }

    private static async Task<List<DiscussionTopic>> LoadAnnouncements(LMSClient client, List<Course> courses)
    {
        var codes = courses.Select(c => $"course_{c.Id}").ToList();
        var start = Fmt.IsoString(DateTimeOffset.Now.AddDays(-120));
        var end = Fmt.IsoString(DateTimeOffset.Now.AddDays(1));
        var tasks = codes.Chunk(10).Select(async chunk =>
        {
            var q = chunk.Select(c => ("context_codes[]", c)).ToList();
            q.Add(("start_date", start));
            q.Add(("end_date", end));
            try { return await client.GetAll<DiscussionTopic>("/api/v1/announcements", q, maxPages: 5); }
            catch { return new List<DiscussionTopic>(); }
        });
        var parts = await Task.WhenAll(tasks);
        return parts.SelectMany(p => p).OrderByDescending(a => a.PostedAt ?? DateTimeOffset.MinValue).ToList();
    }

    // MARK: - LearningX (확장 프로그램 기능)

    public async Task RefreshLearningX()
    {
        if (Client is not { } client || !LxConnected) return;
        LxLoading = true;
        Notify();
        try
        {
            await LoadLearningX(client);
            LxError = null;
            LoginRecovered("lx");
        }
        catch (LMSException e) when (e.Kind == LMSErrorKind.LXExpired)
        {
            // 다시 로그인하지 않고 세션을 새로 받아 한 번 더 시도
            var retried = false;
            if (await RenewLXSession() && Client is { } c)
            {
                try { await LoadLearningX(c); retried = true; } catch { }
            }
            LxError = retried ? null : new LMSException(LMSErrorKind.LXExpired).Message;
            if (retried) LoginRecovered("lx");
            else LoginFailed("lx", L("LearningX 로그인이 풀렸습니다"),
                L("LearningX 세션을 자동으로 이어받지 못했습니다. 눌러서 다시 로그인하세요."), AppAction.LxLogin);
        }
        catch (Exception e)
        {
            LxError = e.Message;
            DebugLog.Log("LearningX 데이터 수집 실패: " + e, LogLevel.Error);
        }
        LxLoading = false;
        LxLastRefresh = DateTimeOffset.Now;
        CheckLXDeadlines();
        Notify();
    }

    private async Task LoadLearningX(LMSClient client)
    {
        var studentId = JWT.UserLogin(client.LXToken) ?? throw new LMSException(LMSErrorKind.LXExpired);
        DebugLog.Log($"데이터 통신 준비. 학번: {studentId}");

        var terms = await client.LxGet<LXTermsResponse>($"/users/{studentId}/terms", LMSClient.Q(("include_invited_course_contained", "true")));
        LxTerms = terms.EnrollmentTerms;
        if (LxTermId == null || !LxTerms.Any(t => t.Id == LxTermId))
            LxTermId = (LxTerms.FirstOrDefault(t => t.IsDefault == true) ?? LxTerms.FirstOrDefault())?.Id;
        if (LxTermId is not { } termId) { LxTodos = new(); return; }
        var termQuery = LMSClient.Q(("term_ids[]", termId.ToString()));

        var coursesTask = client.LxGet<List<LXCourse>>("/learn_activities/courses", termQuery);
        var todosTask = client.LxGet<LXTodosResponse>("/learn_activities/to_dos", termQuery);
        await Task.WhenAll(coursesTask, todosTask);

        LxCourseNames = coursesTask.Result.GroupBy(c => c.Id).ToDictionary(g => g.Key, g => LMSView.Course.Clean(g.First().Name ?? L("과목 {0}", g.Key)));
        LxTodos = todosTask.Result.ToDos;
        DebugLog.Log($"할 일 및 과목 데이터 조회 성공 ({LxTodoCount}건)");
        Notify();

        // 학기 과목 전체의 모듈 상세를 받아 출석 현황과 동영상 링크 매핑을 함께 만든다.
        var courseIds = new HashSet<int>(LxCourseNames.Keys);
        foreach (var g in LxTodos.Where(g => g.TodoList.Count > 0)) if (g.CourseId.Int is { } id) courseIds.Add(id);
        if (courseIds.Count == 0) courseIds = Courses.Select(c => c.Id).ToHashSet();
        var details = await LoadModuleDetails(client, courseIds);
        var map = new Dictionary<string, string>();
        foreach (var items in details.Values)
            foreach (var item in items)
                if (item.ModuleItemId is { } mid) map[item.Id] = mid;
        LxModuleMap = map;
        Attendance = details;
        AttendanceLastRefresh = DateTimeOffset.Now;
        DebugLog.Log($"모듈 URL 매핑 {map.Count}건, 출석 항목 {details.Values.Sum(v => v.Count)}건");
        DetectAttendanceChanges();
    }

    /// 과목별 modules?include_detail=true 에서 출석 항목(attendance_item)을 모은다.
    public static async Task<Dictionary<int, List<AttendanceItem>>> LoadModuleDetails(LMSClient client, IEnumerable<int> courseIds)
    {
        var tasks = courseIds.Select(async cid =>
        {
            try
            {
                var modules = await client.LxGet<JsonElement>($"/courses/{cid}/modules", LMSClient.Q(("include_detail", "true")));
                return (cid, AttendanceParser.FromModules(cid, modules));
            }
            catch { return (cid, new List<AttendanceItem>()); }
        });
        var results = await Task.WhenAll(tasks);
        return results.Where(r => r.Item2.Count > 0).ToDictionary(r => r.cid, r => r.Item2);
    }

    // MARK: - 출석 현황

    public List<AttendanceItem> AttendanceItems(int courseId)
    {
        var list = Attendance.TryGetValue(courseId, out var l) ? l.ToList() : new List<AttendanceItem>();
        list.Sort(AttendanceItem.Compare);
        return list;
    }

    public List<AttendanceItem> AllAttendanceItems => Attendance.Values.SelectMany(v => v).ToList();

    /// 지금 들어야 하는 강의 (출석/지각 인정 기간 중 미완료), 마감 빠른 순
    public List<AttendanceItem> LecturesToWatch =>
        AllAttendanceItems.Where(i => i.NeedsWatching).OrderBy(i => i.FinalDeadline ?? DateTimeOffset.MaxValue).ToList();

    public string AttendanceCourseName(int id) =>
        LxCourseNames.TryGetValue(id, out var n) ? n : Course(id)?.CleanName ?? L("과목 {0}", id);

    public string? AttendanceURL(AttendanceItem item)
    {
        var cid = item.CourseId;
        return item.ModuleItemId is { } mid ? WebURL($"/courses/{cid}/modules/items/{mid}") : WebURL($"/courses/{cid}/modules");
    }

    /// 지각/결석으로 바뀐 항목 알림
    private void DetectAttendanceChanges()
    {
        if (LxStudentId is not { } login) return;
        var key = $"seen.attendance.{BaseURL?.Host ?? ""}.{login}";
        var first = !AppSettings.Has(key);
        var seen = new Dictionary<string, string>();
        if (AppSettings.Get(key) is JsonObject obj)
            foreach (var (k, v) in obj) if (v?.GetValue<string>() is { } s) seen[k] = s;
        var notify = AppSettings.GetBool("notifyAttendance");
        foreach (var item in AllAttendanceItems)
        {
            var s = item.Status();
            var kindKey = s.Key;   // 화면 언어와 관계없는 고정 이름으로 기억한다 (언어를 바꿔도 다시 알리지 않게)
            if (!first && notify && (!seen.TryGetValue(item.Id, out var prev) || prev != kindKey) &&
                s.Kind is AttendanceKind.Absent or AttendanceKind.Late)
            {
                NotificationManager.Notify($"att.{item.Id}.{kindKey}", L("{0} 처리 · {1}", s.Label, AttendanceCourseName(item.CourseId)),
                    item.Title, AttendanceURL(item));
            }
            seen[item.Id] = kindKey;
        }
        var outObj = new JsonObject();
        foreach (var (k, v) in seen) outObj[k] = v;
        AppSettings.Set(key, outObj);
    }

    public List<LXTodoGroup> LxActiveGroups => LxTodos.Where(g => g.TodoList.Count > 0).ToList();

    public int LxTodoCount => LxTodos.Sum(g => g.TodoList.Count);

    public int LxCount(LXItemType type) => LxTodos.Sum(g => g.TodoList.Count(i => i.Kind == type));

    public string LxCourseName(FlexibleID id)
    {
        if (id.Int is { } i)
        {
            if (LxCourseNames.TryGetValue(i, out var n)) return n;
            if (Courses.FirstOrDefault(c => c.Id == i) is { } c) return c.CleanName;
        }
        return L("알 수 없는 과목");
    }

    /// 확장 프로그램과 같은 규칙으로 할 일 링크를 만든다.
    public string? LxURL(LXTodoItem item, FlexibleID courseId)
    {
        var cid = courseId.Value;
        if (item.Kind == LXItemType.Video)
        {
            if (item.TargetId is { } tid && LxModuleMap.TryGetValue($"{cid}_{tid}", out var mid))
                return WebURL($"/courses/{cid}/modules/items/{mid}");
            if (item.HtmlUrl is { } h && Uri.TryCreate(h, UriKind.Absolute, out _)) return h;
            return WebURL($"/courses/{cid}/modules");
        }
        if (item.HtmlUrl is { } s && Uri.TryCreate(s, UriKind.Absolute, out var u) && u.Scheme.StartsWith("http", StringComparison.Ordinal)) return s;
        if (!string.IsNullOrEmpty(item.HtmlUrl)) return WebURL(item.HtmlUrl);
        return WebURL($"/courses/{cid}");
    }

    public static string ProgressKey(FlexibleID courseId, string itemId) => $"{courseId.Value}_{itemId}";

    /// 동영상 진도율 조회 (attendance_items)
    public async Task FetchProgress(FlexibleID courseId, string itemId)
    {
        if (Client is not { } client) return;
        var key = ProgressKey(courseId, itemId);
        LxProgress[key] = new LXProgressState.Loading();
        Notify();
        try
        {
            var data = await client.LxGet<JsonElement>($"/courses/{courseId.Value}/attendance_items/{itemId}", cache: false);
            if (data.Get("item_content_type").Str() != "commons") { LxProgress[key] = new LXProgressState.Failed(L("영상 파일이 아님")); }
            else if (data.Get("attendance_data") is not { } att || ((JsonElement?)att).IsNullOrMissing()) { LxProgress[key] = new LXProgressState.Failed(L("출석 데이터 없음")); }
            else
            {
                var duration = data.Get("item_content_data").Get("duration").Dbl() ?? 0;
                var progress = ((JsonElement?)att).Get("progress").Dbl() ?? 0;
                var completed = ((JsonElement?)att).Get("completed").Bool() ?? false;
                LxProgress[key] = new LXProgressState.Loaded(new LXProgress(duration, progress, completed));
                DebugLog.Log($"진도율 조회 성공 {key}: {(int)progress}/{(int)duration}s");
            }
        }
        catch (Exception e)
        {
            LxProgress[key] = new LXProgressState.Failed(e.Message);
        }
        Notify();
    }

    public async Task FetchAllProgress()
    {
        var tasks = new List<Task>();
        foreach (var g in LxActiveGroups)
            foreach (var item in g.TodoList.Where(i => i.Kind == LXItemType.Video))
                if (item.TargetId is { } id) tasks.Add(FetchProgress(g.CourseId, id));
        await Task.WhenAll(tasks);
    }

    // MARK: - 마감 목록 (트레이/알림/캘린더 공통)

    public List<DeadlineItem> LxDeadlines =>
        LxTodos.SelectMany(group => group.TodoList.Where(i => i.Due != null).Select(item => new DeadlineItem
        {
            Id = $"lx.{group.CourseId.Value}.{item.TargetId ?? item.DisplayTitle}",
            Title = item.DisplayTitle,
            CourseId = group.CourseId.Int ?? 0,
            CourseName = LxCourseName(group.CourseId),
            Due = item.Due!.Value,
            LearningXType = item.Kind,
            Url = LxURL(item, group.CourseId),
        })).ToList();

    public List<DeadlineItem> CanvasDeadlines =>
        Courses.SelectMany(course => (AssignmentsByCourse.TryGetValue(course.Id, out var l) ? l : new())
            .Where(a => a.Status() == SubmissionStatus.Upcoming && a.DueAt != null)
            .Select(a => new DeadlineItem
            {
                Id = $"cv.{a.Id}", Title = a.Title, CourseId = course.Id, CourseName = course.CleanName,
                Due = a.DueAt!.Value, LearningXType = null, Url = a.HtmlUrl,
            })).ToList();

    /// LearningX 할 일이 있으면 그것을 우선으로, 없으면 Canvas 과제로 마감 목록을 만든다.
    /// (둘 다 있으면 LearningX 에 없는 Canvas 과제만 추가)
    public List<DeadlineItem> UpcomingDeadlines
    {
        get
        {
            var now = DateTimeOffset.Now;
            var items = LxDeadlines.Where(d => d.Due > now).ToList();
            var titles = items.Select(d => $"{d.CourseId}|{d.Title}").ToHashSet();
            items.AddRange(CanvasDeadlines.Where(d => d.Due > now && !titles.Contains($"{d.CourseId}|{d.Title}")));
            return items.OrderBy(d => d.Due).ToList();
        }
    }

    public List<(LMSView.Course Course, Assignment Assignment)> OverdueAssignments
    {
        get
        {
            var cutoff = DateTimeOffset.Now.AddDays(-30);
            return Courses.SelectMany(c => (AssignmentsByCourse.TryGetValue(c.Id, out var l) ? l : new())
                    .Where(a => a.Status() == SubmissionStatus.Missing && (a.DueAt ?? DateTimeOffset.MinValue) > cutoff)
                    .Select(a => (c, a)))
                .OrderByDescending(p => p.a.DueAt ?? DateTimeOffset.MinValue)
                .ToList();
        }
    }

    public LMSView.Course? Course(int? id) => id is { } i ? Courses.FirstOrDefault(c => c.Id == i) : null;

    public List<Assignment> AssignmentsFor(int courseId) => AssignmentsByCourse.TryGetValue(courseId, out var l) ? l : new();

    // MARK: - 알림

    /// 확장 프로그램과 동일: 24시간 이내 마감 항목을 항목당 한 번만 알린다.
    public void CheckLXDeadlines()
    {
        if (!AppSettings.GetBool("notifyLX24h")) return;
        var notified = new Dictionary<string, double>();
        if (AppSettings.Get("notifiedTasks") is JsonObject obj)
            foreach (var (k, v) in obj) if (v is JsonValue jv && jv.TryGetValue(out double d)) notified[k] = d;
        var now = DateTimeOffset.Now;
        var changed = false;
        foreach (var group in LxTodos)
        {
            var courseName = LxCourseName(group.CourseId);
            foreach (var item in group.TodoList)
            {
                if (item.Due is not { } due || item.DueDate is not { } raw) continue;
                var hoursLeft = (due - now).TotalHours;
                if (hoursLeft <= 0 || hoursLeft > 24) continue;
                var key = $"{item.DisplayTitle}_{raw}";
                if (notified.ContainsKey(key)) continue;
                var rounded = (int)hoursLeft;
                var msg = rounded > 0 ? L("{0}시간 남음", rounded) : L("1시간 미만 남음!");
                NotificationManager.Notify($"lx24.{key}", courseName, $"[{msg}] {item.DisplayTitle}", LxURL(item, group.CourseId));
                DebugLog.Log($"[알림 발송] {courseName} - {item.DisplayTitle} ({msg})");
                notified[key] = due.ToUnixTimeSeconds();
                changed = true;
            }
        }
        // 이미 지난 항목은 정리
        var limit = now.ToUnixTimeSeconds() - 7 * 86_400;
        var pruned = notified.Where(p => p.Value > limit).ToDictionary(p => p.Key, p => p.Value);
        if (changed || pruned.Count != notified.Count)
        {
            var o = new JsonObject();
            foreach (var (k, v) in pruned) o[k] = v;
            AppSettings.Set("notifiedTasks", o);
        }
    }

    public void ScheduleReminders()
    {
        if (!AppSettings.GetBool("notifyReminders"))
        {
            NotificationManager.ScheduleReminders(Array.Empty<DeadlineItem>(), Array.Empty<double>());
            return;
        }
        var leads = (AppSettings.GetString("reminderLeadHours") ?? "").Split(',')
            .Select(s => double.TryParse(s.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) ? (double?)d : null)
            .Where(d => d != null).Select(d => d!.Value).ToList();
        NotificationManager.ScheduleReminders(UpcomingDeadlines, leads);
    }

    /// 새 공지 / 새 성적 감지
    private void DetectChanges()
    {
        if (Profile?.Id is not { } pid) return;
        var prefix = $"seen.{BaseURL?.Host ?? ""}.{pid}";

        var annKey = prefix + ".announcements";
        var firstAnn = !AppSettings.Has(annKey);
        var seenAnn = new HashSet<int>();
        if (AppSettings.Get(annKey) is JsonArray arr)
            foreach (var n in arr) if (n is JsonValue v && v.TryGetValue(out int i)) seenAnn.Add(i);
        var newAnn = Announcements.Where(a => !seenAnn.Contains(a.Id)).ToList();
        if (!firstAnn && AppSettings.GetBool("notifyAnnouncements"))
        {
            foreach (var a in newAnn.Take(5))
                NotificationManager.Notify($"ann.{a.Id}", L("새 공지 · {0}", Course(a.CourseId)?.CleanName ?? ""), a.Title ?? "", a.HtmlUrl);
        }
        var annOut = new JsonArray();
        foreach (var id in seenAnn.Union(Announcements.Select(a => a.Id))) annOut.Add(id);
        AppSettings.Set(annKey, annOut);

        var gradeKey = prefix + ".grades";
        var firstGrade = !AppSettings.Has(gradeKey);
        var seenGrades = new HashSet<string>();
        if (AppSettings.Get(gradeKey) is JsonArray garr)
            foreach (var n in garr) if (n is JsonValue v && v.TryGetValue(out string? s) && s != null) seenGrades.Add(s);
        var current = new Dictionary<string, (LMSView.Course, Assignment)>();
        foreach (var c in Courses)
            foreach (var a in AssignmentsFor(c.Id))
                if (a.Submission is { WorkflowState: "graded", Score: { } score })
                    current[$"{a.Id}:{Fmt.Score(score)}"] = (c, a);
        if (!firstGrade && AppSettings.GetBool("notifyGrades"))
        {
            foreach (var (key, (c, a)) in current.Where(p => !seenGrades.Contains(p.Key)))
            {
                NotificationManager.Notify($"grade.{key}", L("성적 등록 · {0}", c.CleanName),
                    $"{a.Title}: {Fmt.Score(a.Submission?.Score)} / {Fmt.Score(a.PointsPossible)}", a.HtmlUrl);
            }
        }
        var gradeOut = new JsonArray();
        foreach (var k in seenGrades.Union(current.Keys)) gradeOut.Add(k);
        AppSettings.Set(gradeKey, gradeOut);
    }

    // MARK: - 기타

    public void Open(string? url) => Shell.Open(url);

    public void OpenLMS() => Shell.Open(BaseURL);

    /// MCP 프로세스(또는 두 번째 실행)가 보낸 요청 처리
    public void Handle(AppRequest r)
    {
        DebugLog.Log($"앱 요청: {r.Action}");
        if (r.Action == AppAction.Startup) return;
        var app = App.Current;
        app?.ShowMainWindow();
        switch (r.Action)
        {
            case AppAction.LxLogin:
                app?.ShowLXLogin();
                break;
            case AppAction.Relogin:
                LXLoginWindow.Open(createToken: true);
                break;
            case AppAction.ImportTheme:
                if (r.Url != null) _ = ThemeFiles.ImportWithConfirm(r.Url);
                break;
            case AppAction.Refresh:
                _ = RefreshAll();
                break;
            case AppAction.Show:
                if (r.Tab != null) AppSettings.Set("lastCourseTab", r.Tab);
                var target = r.Screen switch
                {
                    "todos" => SidebarItem.Todos,
                    "attendance" => SidebarItem.Attendance,
                    "videos" => SidebarItem.Downloads,
                    "calendar" => SidebarItem.Calendar,
                    "grades" => SidebarItem.Grades,
                    "inbox" => SidebarItem.Inbox,
                    "course" => r.CourseId is { } cid ? SidebarItem.Course(cid) : SidebarItem.Dashboard,
                    _ => SidebarItem.Dashboard
                };
                NavigationRequested?.Invoke(target);
                break;
            case AppAction.Lecture:
                if (r.Lecture != null) app?.OpenLecture(r.Lecture);
                break;
            case AppAction.Video:
                if (r.Video != null) app?.OpenVideo(r.Video);
                break;
            case AppAction.OpenUrl:
                Shell.Open(r.Url);
                break;
            case AppAction.Activate:
                break;
        }
    }
}
