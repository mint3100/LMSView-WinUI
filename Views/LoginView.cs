using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using Windows.System;

namespace LMSView;

/// 처음 실행: 학교를 목록에서 고르고 LMS 에 한 번 로그인하면 끝난다.
/// (API 토큰 발급과 LearningX 연결은 로그인 창이 알아서 한다)
public sealed class LoginView : UserControl
{
    private readonly TextBox _search = new() { PlaceholderText = L("학교 이름 또는 주소로 검색") };
    private readonly ListView _list = new() { SelectionMode = ListViewSelectionMode.Single, Height = 300 };
    private readonly ContentControl _listHost = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, IsTabStop = false };
    private readonly TextBox _manualUrl = new() { PlaceholderText = L("예: https://canvas.학교.ac.kr") };
    private readonly PasswordBox _manualToken = new() { PlaceholderText = L("발급받은 Canvas 액세스 토큰") };
    private readonly TextBlock _error = UI.Colored("", Palette.Red, F.Callout);
    private readonly Button _login;
    private readonly Button _tokenConnect;
    private List<School> _schools = new();
    private School? _selected;
    private bool _busy;

    public LoginView()
    {
        _error.Visibility = Visibility.Collapsed;
        _login = UI.Btn(L("LMS 로그인"), Login, Icons.Key, accent: true);
        _login.MinWidth = 160;
        _login.Padding = new Thickness(16, 8, 16, 9);
        _tokenConnect = UI.Btn(L("토큰으로 연결"), () => _ = ConnectWithToken());
        _search.TextChanged += (_, _) => RenderList();
        _list.SelectionChanged += (_, _) =>
        {
            if (_list.SelectedItem is ListViewItem { Tag: School s }) _selected = s;
            UpdateButtons();
        };
        _list.DoubleTapped += (_, _) => { if (_selected != null) Login(); };
        _manualUrl.TextChanged += (_, _) => UpdateButtons();
        _manualToken.PasswordChanged += (_, _) => UpdateButtons();
        _manualToken.KeyDown += (_, e) => { if (e.Key == VirtualKey.Enter) _ = ConnectWithToken(); };

        var manualExpander = new Expander
        {
            Header = L("목록에 없는 학교 (LMS 주소 직접 입력)"),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = UI.V(6,
                UI.Secondary(L("LearningX(Canvas)를 쓰는 학교라면 주소를 넣고 [LMS 로그인]을 누르세요. 주소를 넣으면 목록 선택보다 우선합니다."), F.Caption),
                _manualUrl),
        };
        var tokenExpander = new Expander
        {
            Header = L("API 토큰 직접 입력 (고급)"),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = UI.V(6,
                UI.Secondary(L("LMS → 계정 → 설정 → 승인된 통합 → [+ 새 액세스 토큰]에서 발급한 토큰을 붙여넣습니다. 학교가 자동 발급을 막아 둔 경우에 씁니다."), F.Caption),
                UI.Row(8, UI.Fill(_manualToken), _tokenConnect)),
        };

        var left = UI.V(14,
            UI.Icon(Icons.Education, Theme.AccentColor, 44).With(i => i.HorizontalAlignment = HorizontalAlignment.Left),
            UI.T("LMS View", F.LargeTitle, bold: true),
            UI.Secondary(L("LearningX 2.0 (Canvas) LMS의 과목, 공지, 과제, 강의 영상, 성적, 일정을 한 곳에 정리해서 보여줍니다."), F.Body),
            UI.T(L("학교 선택"), F.Headline, semibold: true).Pad(0, 6, 0, 0),
            _search,
            _listHost,
            _error,
            _login,
            manualExpander,
            AppSettings.DeveloperMode ? tokenExpander : null);
        left.Padding = new Thickness(36, 28, 36, 28);

        UIElement Step(int n, string text) => UI.Row(10,
            new Border
            {
                Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = Theme.Accent,
                Child = new TextBlock { Text = n.ToString(), FontSize = F.Caption, FontWeight = Microsoft.UI.Text.FontWeights.Bold, Foreground = Theme.B(Palette.White), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                VerticalAlignment = VerticalAlignment.Top
            },
            UI.Fill(UI.T(text, F.Body)));

        var right = UI.V(14,
            UI.T(L("시작하기"), F.Title3, bold: true),
            Step(1, L("왼쪽 목록에서 학교를 고릅니다.")),
            Step(2, L("[LMS 로그인]을 누르면 앱 안에 학교 LMS 로그인 창이 열립니다. 평소처럼 학교 계정으로 로그인하세요.")),
            Step(3, L("로그인이 끝나면 앱이 알아서 API 토큰을 발급하고 LearningX(할 일·출석·강의 영상)까지 연결합니다. 토큰은 LMS의 [계정 → 설정 → 승인된 통합]에 ‘LMS View (Windows)’로 표시되며, 언제든 그곳에서 삭제할 수 있습니다.")),
            Step(4, L("창이 자동으로 닫히면 끝입니다. 다음부터는 로그인할 필요가 없습니다.")),
            UI.Divider(),
            UI.Row(8, UI.Icon(Icons.Lock, brush: Theme.Secondary).With(i => i.VerticalAlignment = VerticalAlignment.Top),
                UI.Fill(UI.Secondary(L("비밀번호는 앱에 저장하지 않습니다. 발급된 토큰은 Windows 데이터 보호(DPAPI)로 암호화해 이 PC의 사용자 계정만 읽을 수 있게 저장하며, 이 PC와 학교 LMS 서버 사이에서만 사용됩니다."), F.Callout))),
            UI.Row(8, UI.Icon(Icons.Info, brush: Theme.Secondary).With(i => i.VerticalAlignment = VerticalAlignment.Top),
                UI.Fill(UI.Secondary(L("학교 목록은 공식 LearningX Student 앱과 같은 목록(xinics.com)에서 받아옵니다."), F.Callout))));
        right.Padding = new Thickness(36, 28, 36, 28);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(470) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(new ScrollViewer { Content = left });
        var divider = new Border { Width = 1, Background = Theme.Divider };
        Grid.SetColumn(divider, 1);
        grid.Children.Add(divider);
        var scroll = new ScrollViewer { Content = right };
        Grid.SetColumn(scroll, 2);
        grid.Children.Add(scroll);
        Content = grid;

        UpdateButtons();
        _ = LoadSchools(false);
    }

    private async Task LoadSchools(bool refresh)
    {
        _listHost.Content = UI.V(8, UI.Spinner(20), UI.Secondary(L("학교 목록을 불러오는 중…"), F.Caption))
            .With(s => { s.Height = 300; s.VerticalAlignment = VerticalAlignment.Center; s.HorizontalAlignment = HorizontalAlignment.Center; });
        try
        {
            _schools = await SchoolDirectory.Load(refresh);
            // 이전에 쓰던 학교를 미리 고른다.
            if (LMSClient.Normalize(AppState.Shared.BaseURLString) is { } previous)
                _selected = _schools.FirstOrDefault(s => string.Equals(s.Host, previous.Host, StringComparison.OrdinalIgnoreCase));
            _listHost.Content = _list;
            RenderList();
        }
        catch (Exception e)
        {
            _listHost.Content = UI.V(8,
                UI.Colored(e.Message, Palette.Red, F.Callout),
                UI.Btn(L("다시 시도"), () => _ = LoadSchools(true), Icons.Refresh)).Pad(0, 8, 0, 8);
        }
        UpdateButtons();
    }

    private void RenderList()
    {
        var q = _search.Text.Trim();
        var shown = _schools.Where(s => q.Length == 0 || s.Name.ContainsCI(q) || s.Host.ContainsCI(q)).ToList();
        _list.Items.Clear();
        foreach (var s in shown)
        {
            var item = new ListViewItem
            {
                Tag = s,
                Content = UI.V(0, UI.T(s.Name, F.Body, lines: 1), UI.Secondary(s.Host, F.Caption, 1)).Pad(0, 4, 0, 4),
            };
            _list.Items.Add(item);
            if (_selected != null && s.Id == _selected.Id && s.Domain == _selected.Domain) _list.SelectedItem = item;
        }
        if (_list.SelectedItem is ListViewItem selected) _list.ScrollIntoView(selected);
    }

    /// 로그인할 LMS 주소와 표시 이름 (직접 입력한 주소가 우선)
    private (Uri Url, string Name)? Target()
    {
        if (_manualUrl.Text.Trim().Length > 0)
            return LMSClient.Normalize(_manualUrl.Text) is { } u ? (u, u.Host) : null;
        if (_selected is { } s && LMSClient.Normalize(s.Domain) is { } su) return (su, s.Name);
        return null;
    }

    private void UpdateButtons()
    {
        var target = Target();
        _login.IsEnabled = !_busy && target != null;
        _tokenConnect.IsEnabled = !_busy && target != null && _manualToken.Password.Trim().Length > 0;
    }

    private void ShowError(string? message)
    {
        _error.Text = message ?? "";
        _error.Visibility = string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Login()
    {
        ShowError(null);
        if (Target() is not { } target)
        {
            ShowError(_manualUrl.Text.Trim().Length > 0 ? L("LMS 주소가 올바르지 않습니다.") : L("학교를 먼저 고르세요."));
            return;
        }
        AppState.Shared.BaseURLString = target.Url.AbsoluteUri;
        AppSettings.Set("schoolName", target.Name);
        LXLoginWindow.Open(createToken: true);
    }

    private async Task ConnectWithToken()
    {
        if (_busy || Target() is not { } target || _manualToken.Password.Trim().Length == 0) return;
        _busy = true;
        UpdateButtons();
        ShowError(null);
        try
        {
            AppSettings.Set("schoolName", target.Name);
            await AppState.Shared.Connect(target.Url.AbsoluteUri, _manualToken.Password);
        }
        catch (Exception e)
        {
            ShowError(e.Message);
        }
        _busy = false;
        UpdateButtons();
    }
}

/// LearningX 연결 안내 (할 일·출석·영상 화면)
public static class LXConnectPrompt
{
    public static FrameworkElement Build()
    {
        var manual = new PasswordBox { PlaceholderText = "xn_api_token", Width = 320 };
        var save = UI.Btn(L("저장"), () => AppState.Shared.SetLXToken(manual.Password));
        var expander = new Expander
        {
            Header = L("토큰 직접 입력 (고급)"),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = UI.V(6,
                UI.Secondary(L("브라우저 개발자 도구(F12) → 애플리케이션 → 쿠키에서 xn_api_token 값을 복사해 붙여넣으세요."), F.Caption),
                UI.H(8, manual, save)),
            Width = 460,
        };
        var s = UI.V(16,
            UI.Icon(Icons.Video, Palette.LxVideo, 46).With(i => i.HorizontalAlignment = HorizontalAlignment.Center),
            UI.T(L("LearningX 연결이 필요합니다"), F.Title2, bold: true).With(t => t.HorizontalAlignment = HorizontalAlignment.Center),
            UI.Secondary(L("동영상 강의·과제·퀴즈 할 일 목록과 진도율은 LMS 로그인 세션(xn_api_token)으로 조회합니다.\nLMS에 다시 로그인하면 자동으로 연결됩니다."), F.Body)
                .With(t => { t.TextAlignment = TextAlignment.Center; t.HorizontalAlignment = HorizontalAlignment.Center; }),
            UI.Btn(L("LMS 로그인으로 연결"), () => LXLoginWindow.Open(), Icons.Key, accent: true).With(b => b.HorizontalAlignment = HorizontalAlignment.Center),
            AppSettings.DeveloperMode ? expander.With(e => e.HorizontalAlignment = HorizontalAlignment.Center) : null);
        s.HorizontalAlignment = HorizontalAlignment.Center;
        s.VerticalAlignment = VerticalAlignment.Center;
        s.Margin = new Thickness(40);
        return new ScrollViewer { Content = s };
    }
}

// MARK: - LMS 로그인 창

/// 앱 안의 브라우저로 LMS 에 한 번 로그인하면
///  1) 로그인 세션으로 Canvas API 토큰을 발급하고 (LMS 설정의 '+ 새 액세스 토큰'과 같은 요청)
///  2) LearningX 세션 쿠키(xn_api_token)를 읽어 연결한다.
/// 비밀번호는 앱이 보지도 저장하지도 않는다. 로그인 화면은 학교 LMS(SSO) 페이지 그대로다.
public sealed class LXLoginWindow : Window
{
    private const string TokenPurpose = "LMS View (Windows)";

    private static LXLoginWindow? _open;
    private readonly WebView2 _web = new();
    private readonly TextBlock _status = UI.T(L("학교 계정으로 로그인하세요. 로그인이 끝나면 자동으로 연결됩니다."), F.Callout);
    private readonly FontIcon _icon = UI.Icon(Icons.Key, brush: Theme.Secondary);
    private readonly ProgressRing _ring = UI.Spinner(16);
    private readonly CancellationTokenSource _cts = new();
    private readonly Dictionary<string, TaskCompletionSource<JsonElement>> _replies = new();
    private readonly Uri _base;
    private readonly bool _needToken;

    /// createToken: Canvas API 토큰도 새로 발급한다 (처음 연결하거나 토큰이 만료된 경우). 연결 전이면 항상 발급한다.
    public static void Open(bool createToken = false)
    {
        if (_open != null) { WindowHelper.Activate(_open); return; }
        if (AppState.Shared.BaseURL is not { } baseUrl) return;
        _open = new LXLoginWindow(baseUrl, createToken || !AppState.Shared.IsConfigured);
        _open.Activate();
    }

    private LXLoginWindow(Uri baseUrl, bool needToken)
    {
        _base = baseUrl;
        _needToken = needToken;
        var school = SchoolDirectory.NameFor(baseUrl) ?? baseUrl.Host;
        Title = L("LMS 로그인 — {0}", school);
        WindowHelper.Prepare(this);
        WindowHelper.Size(this, 980, 760);
        _ring.Visibility = Visibility.Collapsed;
        var grid = ThemeManager.SurfaceGrid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var bar = UI.V(0,
            UI.Row(10, _icon, _ring, UI.Fill(_status), UI.Btn(L("닫기"), Close)).Pad(12, 10, 12, 10),
            UI.Divider());
        grid.Children.Add(bar);
        Grid.SetRow(_web, 1);
        grid.Children.Add(_web);
        Content = grid;
        Closed += (_, _) => { _cts.Cancel(); _open = null; };
        var started = false;
        _web.Loaded += async (_, _) =>
        {
            if (started) return;
            started = true;
            await Run();
        };
    }

    private void Status(string text, bool busy = false, bool? ok = null)
    {
        _status.Text = text;
        _ring.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        _icon.Visibility = busy ? Visibility.Collapsed : Visibility.Visible;
        if (ok == true) { _icon.Glyph = Icons.CompletedSolid; _icon.Foreground = Theme.B(Palette.Green); }
        else if (ok == false) { _icon.Glyph = Icons.Warning; _icon.Foreground = Theme.B(Palette.Red); }
    }

    private async Task Run()
    {
        try
        {
            var core = await WebViewHost.Init(_web);
            core.Settings.UserAgent = WebViewHost.UserAgent;
            // SSO 페이지가 새 창(target=_blank)을 열면 같은 화면에서 이어서 연다.
            core.NewWindowRequested += (_, e) => { e.Handled = true; core.Navigate(e.Uri); };
            core.WebMessageReceived += OnMessage;
            core.Navigate(_base.AbsoluteUri);

            await WaitForLogin(core);

            if (_needToken)
            {
                Status(L("로그인되었습니다. API 토큰을 발급하는 중…"), busy: true);
                var token = await CreateToken(core);
                Status(L("LMS 연결을 확인하는 중…"), busy: true);
                await AppState.Shared.Connect(_base.AbsoluteUri, token);
            }

            Status(L("LearningX(할 일·출석·강의 영상)를 연결하는 중…"), busy: true);
            var lx = await WaitForLXToken(core);
            if (lx != null)
            {
                AppState.Shared.SetLXToken(lx);
                Status(L("연결되었습니다! (학번 {0})", JWT.UserLogin(lx) ?? "?"), ok: true);
            }
            else
            {
                Status(L("LMS는 연결되었지만 LearningX 세션을 찾지 못했습니다. 나중에 설정 → LearningX 에서 다시 로그인하세요."), ok: false);
                await Task.Delay(3500, _cts.Token);
            }
            await Task.Delay(1200, _cts.Token);
            Close();
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            Status(e.Message, ok: false);
            ErrorLog.Write("LXLoginWindow", e);
        }
    }

    private bool OnLmsPage(CoreWebView2 core) =>
        Uri.TryCreate(core.Source, UriKind.Absolute, out var u) && string.Equals(u.Host, _base.Host, StringComparison.OrdinalIgnoreCase);

    /// 로그인이 끝날 때까지 기다린다.
    /// 토큰을 발급해야 하면 LMS 페이지에서 /api/v1/users/self 가 세션으로 열리는지, 아니면 LearningX 쿠키가 생겼는지로 판단한다.
    private async Task WaitForLogin(CoreWebView2 core)
    {
        while (true)
        {
            _cts.Token.ThrowIfCancellationRequested();
            if (_needToken)
            {
                if (OnLmsPage(core) && await Fetch(core, "GET", "/api/v1/users/self", null) is { } r && r.Status == 200) return;
            }
            else if (await WebViewHost.LXToken(core, _base.Host) != null) return;
            await Task.Delay(1500, _cts.Token);
        }
    }

    /// 로그인 세션으로 개인 액세스 토큰을 발급한다. (LMS 설정의 '+ 새 액세스 토큰'과 같은 요청)
    private async Task<string> CreateToken(CoreWebView2 core)
    {
        var body = JsonSerializer.Serialize(new { token = new { purpose = TokenPurpose } });
        var r = await Fetch(core, "POST", "/api/v1/users/self/tokens", body, "application/json");
        if (r is { Status: 404 })
        {
            // 예전 Canvas: 설정 화면의 토큰 생성 엔드포인트
            r = await Fetch(core, "POST", "/profile/tokens", "access_token%5Bpurpose%5D=" + Uri.EscapeDataString(TokenPurpose), "application/x-www-form-urlencoded");
        }
        if (r is not { } res) throw new InvalidOperationException(L("LMS 응답이 없습니다. 잠시 뒤 다시 시도하세요."));
        if (res.Status is 401 or 403)
            throw new InvalidOperationException(L("이 학교는 앱에서 API 토큰을 발급하지 못하게 막아 두었습니다. 로그인 화면의 [API 토큰 직접 입력]을 이용하세요."));
        if (res.Status is < 200 or >= 300)
            throw new InvalidOperationException(L("API 토큰을 발급하지 못했습니다. (서버 응답 {0})", res.Status));
        if (ParseToken(res.Body) is { } token)
        {
            DebugLog.Log("Canvas API 토큰 발급 완료");
            return token;
        }
        // 원인을 알 수 있도록 응답 구조만 기록한다 (토큰처럼 보이는 값은 남기지 않는다).
        ErrorLog.Write("CreateToken", new InvalidOperationException($"status={res.Status} path={res.Path} shape={Describe(res.Body)}"));
        throw new InvalidOperationException(L("발급된 토큰을 응답에서 찾지 못했습니다. [API 토큰 직접 입력]을 이용하세요. (자세한 내용: error.log)"));
    }

    /// 전체 토큰: "숫자~문자열"(새 Canvas) 또는 접두사 없는 긴 문자열(예전 Canvas 의 visible_token, 64자).
    /// 가려진 토큰(앞 4글자 등)은 짧아서 걸러진다. 실제로 쓸 수 있는지는 뒤에서 프로필 조회로 확인한다.
    private static readonly System.Text.RegularExpressions.Regex TokenPattern = new(@"^(\d+~)?[A-Za-z0-9]{32,}$");

    private static string StripGuard(string body) => body.StartsWith("while(1);", StringComparison.Ordinal) ? body["while(1);".Length..] : body;

    /// 응답에서 전체 토큰을 찾는다. 토큰이 담기는 키만 본다.
    /// 새 Canvas: {"token": "1~..."}, 예전 Canvas: {"visible_token": "..."} 또는 {"access_token": {"visible_token": ...}}
    private static string? ParseToken(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(StripGuard(body.Trim()));
            return Find(doc.RootElement, 0);
        }
        catch (JsonException) { return null; }

        static string? Find(JsonElement e, int depth)
        {
            if (e.ValueKind != JsonValueKind.Object || depth > 2) return null;
            foreach (var key in new[] { "token", "full_token", "visible_token", "access_token" })
            {
                if (!e.TryGetProperty(key, out var v)) continue;
                if (v.ValueKind == JsonValueKind.String && v.GetString() is { } s && TokenPattern.IsMatch(s)) return s;
                if (Find(v, depth + 1) is { } nested) return nested;
            }
            return null;
        }
    }

    /// 응답 모양 요약: JSON 이면 키 이름과 값의 종류·길이, 아니면 앞부분 몇 글자 (값은 남기지 않는다)
    private static string Describe(string body)
    {
        var b = StripGuard(body.Trim());
        try
        {
            using var doc = JsonDocument.Parse(b);
            return Shape(doc.RootElement, 0);
        }
        catch (JsonException)
        {
            var head = new string(b.Take(60).Select(c => char.IsControl(c) ? ' ' : c).ToArray());
            return $"not-json len={b.Length} head=\"{head}\"";
        }

        static string Shape(JsonElement e, int depth) => e.ValueKind switch
        {
            JsonValueKind.Object when depth < 3 => "{" + string.Join(", ", e.EnumerateObject().Select(p => p.Name + ":" + Shape(p.Value, depth + 1))) + "}",
            JsonValueKind.Array => $"array[{e.GetArrayLength()}]",
            JsonValueKind.String => $"str({e.GetString()?.Length ?? 0}{((e.GetString() ?? "").Contains('~') ? ",~" : "")})",
            _ => e.ValueKind.ToString().ToLowerInvariant()
        };
    }

    /// 로그인 뒤 LearningX 쿠키가 생길 때까지 잠시 기다린다. 없으면 LMS 첫 화면을 한 번 더 열어 본다.
    private async Task<string?> WaitForLXToken(CoreWebView2 core)
    {
        for (var i = 0; i < 20; i++)
        {
            if (await WebViewHost.LXToken(core, _base.Host) is { } t) return t;
            if (i == 5) core.Navigate(_base.AbsoluteUri);
            await Task.Delay(1000, _cts.Token);
        }
        return null;
    }

    // MARK: 페이지 안에서 같은 출처 요청 보내기

    private sealed record FetchResult(int Status, string Body, string Path);

    /// LMS 페이지 안에서 로그인 세션(쿠키 + CSRF 토큰)으로 같은 출처 요청을 보낸다.
    private async Task<FetchResult?> Fetch(CoreWebView2 core, string method, string path, string? body, string? contentType = null)
    {
        var id = Guid.NewGuid().ToString("N");
        var tcs = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        _replies[id] = tcs;
        var script = $$"""
            (async () => {
              const send = (o) => window.chrome.webview.postMessage(JSON.stringify(Object.assign({ id: {{JsonSerializer.Serialize(id)}} }, o)));
              try {
                const m = document.cookie.match(/(?:^|;\s*)_csrf_token=([^;]+)/);
                const headers = { 'Accept': 'application/json', 'X-Requested-With': 'XMLHttpRequest' };
                if (m) headers['X-CSRF-Token'] = decodeURIComponent(m[1]);
                const ct = {{JsonSerializer.Serialize(contentType)}};
                if (ct) headers['Content-Type'] = ct;
                const body = {{JsonSerializer.Serialize(body)}};
                const r = await fetch({{JsonSerializer.Serialize(path)}}, { method: {{JsonSerializer.Serialize(method)}}, credentials: 'same-origin', headers, body: body === null ? undefined : body });
                send({ status: r.status, body: await r.text() });
              } catch (e) {
                send({ status: 0, body: String(e) });
              }
            })();
            """;
        try
        {
            await core.ExecuteScriptAsync(script);
            var done = await Task.WhenAny(tcs.Task, Task.Delay(20000, _cts.Token));
            if (done != tcs.Task) return null;
            var reply = tcs.Task.Result;
            return new FetchResult((int)(reply.Get("status").Dbl() ?? 0), reply.Get("body").Str() ?? "", path);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception e)
        {
            DebugLog.Log("로그인 창 요청 실패: " + e.Message, LogLevel.Error);
            return null;
        }
        finally
        {
            _replies.Remove(id);
        }
    }

    private void OnMessage(CoreWebView2 sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        // LMS 페이지에서 보낸 응답만 받는다.
        if (!Uri.TryCreate(args.Source, UriKind.Absolute, out var src) || !string.Equals(src.Host, _base.Host, StringComparison.OrdinalIgnoreCase)) return;
        try
        {
            using var doc = JsonDocument.Parse(args.TryGetWebMessageAsString());
            var root = doc.RootElement.Clone();
            if (root.Get("id").Str() is { } id && _replies.TryGetValue(id, out var tcs)) tcs.TrySetResult(root);
        }
        catch { }
    }
}
