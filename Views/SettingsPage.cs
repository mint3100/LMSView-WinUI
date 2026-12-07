using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.AppNotifications;

namespace LMSView;

public sealed class SettingsPage : PageView
{
    public override string Title => L("설정");

    public SettingsPage()
    {
        var pivot = new Pivot { Margin = new Thickness(8, 0, 8, 0) };
        pivot.Items.Add(new PivotItem { Header = L("계정"), Content = Scroll(new Reactive(Account)) });
        pivot.Items.Add(new PivotItem { Header = "LearningX", Content = Scroll(new Reactive(LearningX)) });
        pivot.Items.Add(new PivotItem { Header = L("알림"), Content = Scroll(Notifications()) });
        pivot.Items.Add(new PivotItem { Header = L("에이전트"), Content = Scroll(Agent()) });
        pivot.Items.Add(new PivotItem { Header = L("테마"), Content = Scroll(ThemeTab()) });
        pivot.Items.Add(new PivotItem { Header = L("일반"), Content = Scroll(General()) });
        // 테마를 바꾸면 화면이 다시 만들어지므로 보던 탭을 기억한다.
        pivot.SelectedIndex = Math.Clamp(_lastTab, 0, pivot.Items.Count - 1);
        pivot.SelectionChanged += (_, _) => _lastTab = pivot.SelectedIndex;
        Content = pivot;
    }

    private static int _lastTab;

    private static ScrollViewer Scroll(UIElement content)
    {
        var s = UI.Scroll(content, 0);
        if (content is FrameworkElement fe) { fe.MaxWidth = 760; fe.HorizontalAlignment = HorizontalAlignment.Left; fe.Margin = new Thickness(4, 12, 16, 24); }
        return s;
    }

    /// 제목이 있는 설정 묶음
    /// 줄마다 높이를 맞춘다 (글자만 있는 줄·스위치·버튼 줄이 모두 같은 높이, 내용은 세로 가운데).
    private static UIElement Group(string title, string? footer, params UIElement?[] rows)
    {
        // 내용이 숨겨진 줄(조건부 메시지 등)은 칸과 구분선을 함께 숨긴다.
        var items = new List<(UIElement Row, Border Box, Border Divider)>();
        var panel = new StackPanel();
        foreach (var r in rows)
        {
            if (r == null) continue;
            if (r is FrameworkElement fe && fe.ReadLocalValue(FrameworkElement.VerticalAlignmentProperty) == DependencyProperty.UnsetValue)
                fe.VerticalAlignment = VerticalAlignment.Center;
            var divider = UI.Divider();
            var box = new Border { Child = r, MinHeight = 44, Padding = new Thickness(0, 6, 0, 6) };
            panel.Children.Add(divider);
            panel.Children.Add(box);
            items.Add((r, box, divider));
        }
        void Sync()
        {
            var any = false;
            foreach (var (row, box, divider) in items)
            {
                var visible = row.Visibility == Visibility.Visible;
                box.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
                divider.Visibility = visible && any ? Visibility.Visible : Visibility.Collapsed;
                any |= visible;
            }
        }
        foreach (var (row, _, _) in items) row.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => Sync());
        Sync();
        var card = UI.Card(panel);
        card.Padding = new Thickness(14, 4, 14, 4);
        return UI.V(6,
            UI.T(title, F.Headline, semibold: true),
            card,
            footer != null ? UI.Secondary(footer) : null);
    }

    private static UIElement Labeled(string label, UIElement value) => UI.Row(12, UI.T(label, F.Body), UI.Fill(null), value);

    private static UIElement LabeledText(string label, string value) => Labeled(label, UI.T(value, F.Body, fg: Theme.Secondary, select: true, lines: 1));

    // MARK: 계정

    private UIElement Account()
    {
        var newToken = new PasswordBox { PlaceholderText = L("새 액세스 토큰"), Width = 320 };
        var message = UI.Secondary("");
        message.Visibility = Visibility.Collapsed;
        var save = UI.AsyncBtn(L("저장"), async () =>
        {
            try
            {
                await App.Connect(App.BaseURLString, newToken.Password);
                newToken.Password = "";
                message.Text = L("토큰을 교체했습니다.");
            }
            catch (Exception e) { message.Text = e.Message; }
            message.Visibility = Visibility.Visible;
        });
        var tokenExpander = new Expander
        {
            Header = L("API 토큰 직접 입력 (고급)"),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = UI.V(6, UI.H(8, newToken, save), message),
        };
        return UI.V(18,
            Group(L("연결"), null,
                LabeledText(L("학교"), SchoolDirectory.NameFor(App.BaseURL) ?? "-"),
                LabeledText(L("LMS 주소"), App.BaseURL?.AbsoluteUri ?? "-"),
                LabeledText(L("사용자"), App.Profile?.Name ?? "-"),
                LabeledText(L("로그인 ID"), App.Profile?.LoginId ?? "-"),
                LabeledText(L("이메일"), App.Profile?.PrimaryEmail ?? "-")),
            Group(L("LMS 다시 로그인"),
                L("토큰이 만료되었거나 LMS에서 삭제했을 때 씁니다. 다시 로그인하면 API 토큰을 새로 발급하고 LearningX도 다시 연결합니다. 예전 토큰은 LMS [계정 → 설정 → 승인된 통합]에서 지울 수 있습니다."),
                UI.Btn(L("LMS에 다시 로그인"), () => LXLoginWindow.Open(createToken: true), Icons.Key, accent: true),
                AppSettings.DeveloperMode ? tokenExpander : null),
            Group(L("로그아웃"), L("저장된 토큰, 오프라인 캐시, 내장 브라우저 로그인 정보가 삭제되고 모든 설정이 처음 상태로 돌아갑니다. 받은 파일은 지우지 않습니다."),
                UI.Btn(L("로그아웃 (토큰·캐시·설정 삭제)"), async () =>
                {
                    if (await Dialogs.Confirm(L("로그아웃할까요?"), L("저장된 토큰, 오프라인 캐시, 내장 브라우저 로그인 정보가 삭제되고 모든 설정이 처음 상태로 돌아갑니다. 받은 파일은 지우지 않습니다."), L("로그아웃"), destructive: true))
                        App.Logout();
                }).With(b => b.Foreground = Theme.B(Palette.Red))));
    }

    // MARK: LearningX

    private UIElement LearningX()
    {
        UIElement state = App.LxConnected
            ? UI.H(6, UI.Icon(App.LxError == null ? Icons.CompletedSolid : Icons.Warning, App.LxError == null ? Palette.Green : Palette.Orange),
                UI.Colored(App.LxError == null ? L("연결됨") : L("오류"), App.LxError == null ? Palette.Green : Palette.Orange, F.Body))
            : UI.Secondary(L("연결 안 됨"), F.Body);
        var manual = new PasswordBox { PlaceholderText = "xn_api_token", Width = 320 };
        return UI.V(18,
            Group(L("LearningX 세션"),
                L("할 일 목록, 동영상 진도율, 24시간 마감 알림은 LMS 로그인 세션(xn_api_token 쿠키)으로 조회합니다. 앱이 15분마다 세션을 연장합니다."),
                Labeled(L("상태"), state),
                App.LxStudentId is { } id ? LabeledText(L("학번"), id) : null,
                App.LxTokenExpiry is { } exp ? LabeledText(L("세션 만료"), Fmt.Date(exp)) : null,
                App.LxError is { } err ? UI.Colored(err, Palette.Red) : null,
                UI.H(8,
                    UI.Btn(App.LxConnected ? L("다시 로그인") : L("LMS 로그인으로 연결"), () => LXLoginWindow.Open(), Icons.Key, accent: !App.LxConnected),
                    App.LxConnected ? UI.Btn(L("연결 해제"), () => App.SetLXToken(null)) : null)),
            AppSettings.DeveloperMode
                ? Group(L("토큰 직접 입력 (개발자 모드)"), null,
                    UI.H(8, manual, UI.Btn(L("저장"), () => { App.SetLXToken(manual.Password); manual.Password = ""; })))
                : null);
    }

    // MARK: 알림

    private static UIElement Toggle(string key, string label, Action? changed = null)
    {
        var t = UI.Switch(AppSettings.GetBool(key), label);
        t.Toggled += (_, _) => { AppSettings.Set(key, t.IsOn); changed?.Invoke(); };
        return UI.Row(12, UI.Fill(UI.T(label, F.Body)), t);
    }

    private static readonly (string Label, double Hours)[] Presets =
        { (K("3일 전"), 72), (K("1일 전"), 24), (K("6시간 전"), 6), (K("3시간 전"), 3), (K("1시간 전"), 1), (K("30분 전"), 0.5) };

    private static HashSet<double> SelectedLeads() =>
        (AppSettings.GetString("reminderLeadHours") ?? "").Split(',')
            .Select(s => double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? (double?)d : null)
            .Where(d => d != null).Select(d => d!.Value).ToHashSet();

    private UIElement Notifications()
    {
        var leads = new WrapPanel { Spacing = 10 };
        void RenderLeads()
        {
            leads.Children.Clear();
            leads.Visibility = AppSettings.GetBool("notifyReminders") ? Visibility.Visible : Visibility.Collapsed;
            var selected = SelectedLeads();
            foreach (var (label, hours) in Presets)
            {
                var cb = new CheckBox { Content = L(label), IsChecked = selected.Contains(hours), MinWidth = 0 };
                cb.Click += (_, _) =>
                {
                    var s = SelectedLeads();
                    if (cb.IsChecked == true) s.Add(hours); else s.Remove(hours);
                    AppSettings.Set("reminderLeadHours", string.Join(",", s.OrderByDescending(x => x)
                        .Select(x => x == Math.Round(x) ? ((int)x).ToString() : x.ToString(CultureInfo.InvariantCulture))));
                    App.ScheduleReminders();
                };
                leads.Children.Add(cb);
            }
        }
        RenderLeads();

        var status = new ContentControl { IsTabStop = false };
        void RenderStatus()
        {
            status.Content = NotificationManager.Setting switch
            {
                AppNotificationSetting.Enabled => UI.H(6, UI.Icon(Icons.CompletedSolid, Palette.Green), UI.Colored(L("알림이 허용되어 있습니다."), Palette.Green, F.Body)),
                AppNotificationSetting.DisabledForApplication => UI.V(4,
                    UI.H(6, UI.Icon(Icons.ErrorBadge, Palette.Red), UI.Colored(L("이 앱의 알림이 꺼져 있습니다."), Palette.Red, F.Body)),
                    UI.Secondary(L("Windows 설정 → 시스템 → 알림 → LMS View 에서 알림을 켜 주세요."))),
                AppNotificationSetting.DisabledForUser => UI.V(4,
                    UI.H(6, UI.Icon(Icons.ErrorBadge, Palette.Red), UI.Colored(L("Windows 알림이 모두 꺼져 있습니다."), Palette.Red, F.Body)),
                    UI.Secondary(L("Windows 설정 → 시스템 → 알림 에서 알림을 켜 주세요."))),
                AppNotificationSetting.DisabledByGroupPolicy => UI.Colored(L("그룹 정책으로 알림이 막혀 있습니다."), Palette.Red, F.Body),
                _ => UI.Colored(L("이 환경에서는 알림을 확인할 수 없습니다."), Palette.Orange, F.Body),
            };
        }
        RenderStatus();

        return UI.V(18,
            Group(L("마감 알림"), L("예약 알림은 앱이 켜져 있는 동안(트레이 포함) 앱이 직접 보냅니다."),
                Toggle("notifyLX24h", L("24시간 이내 마감 항목 알림 (확장 프로그램과 동일, 항목당 1회)")),
                Toggle("notifyReminders", L("마감 전 예약 알림"), () => { RenderLeads(); App.ScheduleReminders(); }),
                leads),
            Group(L("변경 알림"), null,
                Toggle("notifyAnnouncements", L("새 공지가 올라오면 알림")),
                Toggle("notifyGrades", L("새 성적이 등록되면 알림")),
                Toggle("notifyAttendance", L("강의가 지각·결석으로 처리되면 알림"))),
            Group(L("로그인"), L("자동으로 세션을 이어받지 못했을 때 한 번 알립니다. 알림을 누르면 로그인 창이 열립니다."),
                Toggle("notifyLoginFailure", L("LMS·LearningX 로그인이 풀리면 알림"))),
            Group(L("알림 권한"), null,
                status,
                UI.H(8,
                    UI.Btn(L("Windows 알림 설정 열기"), () => Shell.Open("ms-settings:notifications")),
                    UI.Btn(L("상태 새로고침"), RenderStatus),
                    UI.Btn(L("테스트 알림 보내기"), () => NotificationManager.Notify("test." + Guid.NewGuid(), "LMS View", L("알림이 정상적으로 동작합니다."))))));
    }

    // MARK: 에이전트 연동 (MCP)

    private static string Executable => AppInfo.LaunchPath;

    private static string ClaudeCodeCommand => $"claude mcp add learningx --scope user -- \"{Executable}\" --mcp";

    private static string DesktopConfigPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Claude", "claude_desktop_config.json");

    private static string DesktopJSON => new JsonObject
    {
        ["mcpServers"] = new JsonObject
        {
            ["learningx"] = new JsonObject { ["command"] = Executable, ["args"] = new JsonArray("--mcp") }
        }
    }.ToJsonString(Json.NodeOptions(true));

    private static bool IsTemporaryLocation =>
        Executable.Contains(@"\bin\Debug\", StringComparison.OrdinalIgnoreCase) || Executable.Contains(@"\bin\Release\", StringComparison.OrdinalIgnoreCase) ||
        Executable.Contains(@"\Temp\", StringComparison.OrdinalIgnoreCase);

    private UIElement Agent()
    {
        var message = UI.Secondary("");
        message.Visibility = Visibility.Collapsed;
        Button CopyButton(string label, Func<string> text)
        {
            Button? b = null;
            b = UI.Btn(label, () => { Dialogs.CopyText(text()); b!.Content = L("복사됨 ✓"); });
            return b;
        }
        return UI.V(18,
            Group(L("에이전트 연동 (MCP)"), null,
                UI.T(L("Claude 같은 AI 에이전트가 이 앱을 통해 LMS에 직접 접근할 수 있게 하는 MCP 서버입니다. 과목·마감·공지·퀴즈·토론·출석·성적·파일·강의 영상 등 앱의 기능을 41개 도구로 제공하고, 앱 화면(로그인 창, 재생 창)도 열 수 있으며, 앱에 등록한 토큰과 LearningX 세션을 그대로 씁니다."), F.Callout),
                UI.V(4, UI.T(L("실행 파일"), F.Body), UI.T(Executable, F.Caption, mono: true, select: true, fg: Theme.Secondary)),
                IsTemporaryLocation
                    ? UI.Row(6, UI.Icon(Icons.Warning, Palette.Orange), UI.Fill(UI.Colored(L("지금 앱이 빌드 폴더에서 실행 중입니다. 앱을 고정된 폴더(예: C:\\Program Files\\LMS View 또는 %LOCALAPPDATA%\\Programs)로 옮긴 뒤 다시 등록하면 경로가 바뀌지 않습니다."), Palette.Orange)))
                    : null),
            Group("Claude Code", null,
                UI.T(ClaudeCodeCommand, F.Caption, mono: true, select: true),
                UI.Row(8, CopyButton(L("명령어 복사"), () => ClaudeCodeCommand), UI.Fill(UI.Secondary(L("터미널(PowerShell)에 붙여넣어 실행하면 모든 프로젝트에서 쓸 수 있습니다."))))),
            Group("Claude Desktop", L("추가한 뒤 Claude Desktop을 완전히 종료(트레이 아이콘 → 종료)했다가 다시 열면 도구가 나타납니다."),
                UI.H(8,
                    UI.Btn(L("Claude Desktop 설정에 추가…"), async () =>
                    {
                        if (!await Dialogs.Confirm(L("Claude Desktop 설정 파일에 learningx 서버를 추가할까요?"),
                                L("{0}\n기존 파일은 .bak 으로 백업하고, 다른 서버 설정은 그대로 둡니다.", DesktopConfigPath), L("추가"))) return;
                        message.Text = AddToClaudeDesktop();
                        message.Visibility = Visibility.Visible;
                    }),
                    CopyButton(L("설정 JSON 복사"), () => DesktopJSON)),
                message),
            Group(L("다른 MCP 클라이언트"), null,
                UI.T(L("명령: {0}\n인자: --mcp\n전송 방식: stdio", Executable), F.Caption, mono: true, select: true)));
    }

    private static string AddToClaudeDesktop()
    {
        var path = DesktopConfigPath;
        try
        {
            var root = new JsonObject();
            if (File.Exists(path) && new FileInfo(path).Length > 0)
            {
                if (JsonNode.Parse(File.ReadAllText(path)) is not JsonObject obj)
                    return L("설정 파일 형식을 읽을 수 없어 바꾸지 않았습니다. JSON을 복사해 직접 넣어 주세요.");
                root = obj;
                File.Copy(path, path + ".bak", true);
            }
            var servers = root["mcpServers"] as JsonObject ?? new JsonObject();
            servers["learningx"] = new JsonObject { ["command"] = Executable, ["args"] = new JsonArray("--mcp") };
            root["mcpServers"] = servers;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, root.ToJsonString(Json.NodeOptions(true)));
            return L("추가했습니다. Claude Desktop을 다시 시작하세요.");
        }
        catch (Exception e)
        {
            return L("추가하지 못했습니다: ") + e.Message;
        }
    }

    // MARK: 일반

    /// 개발자 모드 스위치. 켤 때 경고를 한 번 보여 주고, 확인해야만 켠다. 끄면 디버그 로그 기록도 끈다.
    private UIElement DeveloperToggle(FrameworkElement debugRow)
    {
        var debugBlock = UI.V(0, UI.Divider(6), debugRow);
        debugBlock.Visibility = AppSettings.DeveloperMode ? Visibility.Visible : Visibility.Collapsed;
        var t = UI.Switch(AppSettings.DeveloperMode, L("개발자 모드"));
        var reverting = false;
        t.Toggled += async (_, _) =>
        {
            if (reverting) return;
            if (t.IsOn)
            {
                var ok = await Dialogs.Confirm(L("개발자 모드를 켤까요?"), string.Join(Environment.NewLine, new[]
                {
                    L("문제 해결용 메뉴가 나타납니다."),
                    "",
                    L("• 디버그 로그: LMS 통신 기록과 응답 원문을 이 PC에 저장합니다. 과목·성적 등 개인 정보가 들어갈 수 있으니 공유할 때 주의하세요."),
                    L("• 토큰 직접 입력: API 토큰과 LearningX 토큰은 비밀번호와 같습니다. 다른 사람에게 보여 주거나, 출처를 모르는 값을 붙여넣지 마세요."),
                    "",
                    L("평소에는 꺼 두는 것을 권장합니다."),
                }), L("켜기"));
                if (!ok)
                {
                    reverting = true;
                    t.IsOn = false;
                    reverting = false;
                    return;
                }
                AppSettings.Set("developerMode", true);
            }
            else
            {
                AppSettings.Set("developerMode", false);
                AppSettings.Set("debugMode", false);
                DebugLog.Clear();
            }
            debugBlock.Visibility = AppSettings.DeveloperMode ? Visibility.Visible : Visibility.Collapsed;
            App.Notify();   // 계정·LearningX 탭, 연결 안내 화면, 사이드바를 다시 그린다
        };
        // 디버그 로그 기록은 같은 칸 안에 둔다: 숨길 때 구분선·여백도 함께 사라진다.
        return UI.V(0,
            UI.Row(12, UI.Fill(UI.V(2,
                UI.T(L("개발자 모드"), F.Body),
                UI.Secondary(L("디버그 로그, 토큰 직접 입력 같은 문제 해결용 메뉴를 보입니다.")))), t),
            debugBlock);
    }

    /// 버전 줄. 빠르게 세 번 누르면 숨겨진 블록 쌓기 게임이 열린다.
    private static UIElement VersionRow()
    {
        var row = (FrameworkElement)LabeledText(L("버전"), AppInfo.VersionText);
        var panel = new Border { Child = row, Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent) };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(panel, L("버전 ") + AppInfo.VersionText);
        var taps = 0;
        var last = DateTime.MinValue;
        void Tap()
        {
            var now = DateTime.UtcNow;
            taps = (now - last).TotalMilliseconds < 500 ? taps + 1 : 1;
            last = now;
            if (taps < 3) return;
            taps = 0;
            GameWindow.Open();
        }
        // 빠른 두 번째 클릭은 Tapped 가 아니라 DoubleTapped 로 온다.
        panel.Tapped += (_, _) => Tap();
        panel.DoubleTapped += (_, _) => Tap();
        return panel;
    }

    // MARK: 시작

    /// Windows 시작 시 자동 실행 + 시작 방식(창 / 트레이)
    private static UIElement StartupRow()
    {
        var toggle = UI.Switch(false, L("Windows 시작 시 자동 실행"));
        toggle.IsEnabled = false;
        var note = UI.Secondary("");
        note.Visibility = Visibility.Collapsed;
        var mode = UI.Segmented(new[] { (L("창 띄우기"), "window"), (L("트레이로 최소화"), "tray") },
            StartupManager.StartInTray ? "tray" : "window", v => AppSettings.Set("startupMode", v));
        var modeRow = UI.Row(12, UI.Fill(UI.V(2,
                UI.T(L("시작 방식"), F.Body),
                UI.Secondary(L("트레이로 최소화: 창 없이 알림 영역 아이콘으로만 시작합니다. 트레이 아이콘이 꺼져 있으면 최소화된 창으로 시작합니다.")))),
            mode);
        modeRow.Margin = new Thickness(16, 0, 0, 0);
        var modeBlock = UI.V(0, UI.Divider(6), modeRow);
        modeBlock.Visibility = Visibility.Collapsed;

        var busy = true;
        void Show(StartupManager.State s)
        {
            busy = true;
            toggle.IsOn = s.Enabled;
            toggle.IsEnabled = s.CanChange;
            busy = false;
            note.Text = s.Note ?? "";
            note.Visibility = s.Note == null ? Visibility.Collapsed : Visibility.Visible;
            modeBlock.Visibility = s.Enabled ? Visibility.Visible : Visibility.Collapsed;
        }
        toggle.Toggled += async (_, _) =>
        {
            if (busy) return;
            toggle.IsEnabled = false;
            Show(await StartupManager.SetEnabled(toggle.IsOn));
        };
        toggle.Loaded += async (_, _) => Show(await StartupManager.GetState());

        return UI.V(0,
            UI.Row(12, UI.Fill(UI.V(2,
                UI.T(L("Windows 시작 시 자동 실행"), F.Body),
                note)), toggle),
            modeBlock);
    }

    // MARK: 테마

    private static DispatcherQueueTimerHolder? _cardTimer;

    private sealed class DispatcherQueueTimerHolder
    {
        public Microsoft.UI.Dispatching.DispatcherQueueTimer Timer = null!;
        public bool Pressed;
    }

    private UIElement ThemeTab()
    {
        var hasBg = ThemeManager.HasBackground;

        // 모드
        var modeRow = Labeled(L("모드"), UI.Segmented(new[] { (L("시스템 설정"), "system"), (L("라이트"), "light"), (L("다크"), "dark") },
            ThemeManager.Mode, ThemeManager.SetMode));

        // 강조색
        var current = ThemeManager.CustomAccent;
        var swatches = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        Button Swatch(Windows.UI.Color color, string name, bool selected, Action onClick, string? glyph = null)
        {
            var light = color.R * 0.299 + color.G * 0.587 + color.B * 0.114 > 160;
            var b = new Button
            {
                Width = 30, Height = 30, Padding = new Thickness(0), MinWidth = 0,
                CornerRadius = new CornerRadius(15),
                Background = Theme.B(color),
                BorderBrush = selected ? Theme.Primary : Theme.CardStroke,
                BorderThickness = new Thickness(selected ? 2 : 1),
                Content = selected || glyph != null
                    ? new FontIcon { Glyph = glyph ?? Icons.Checkmark, FontSize = 12, Foreground = Theme.B(light ? Microsoft.UI.Colors.Black : Microsoft.UI.Colors.White) }
                    : null,
            };
            b.Resources["ButtonBackgroundPointerOver"] = Theme.B(color);
            b.Resources["ButtonBackgroundPressed"] = Theme.B(color);
            ToolTipService.SetToolTip(b, name);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, L("강조색 ") + name);
            b.Click += (_, _) => onClick();
            return b;
        }
        var systemShade = new Windows.UI.ViewManagement.UISettings().GetColorValue(Windows.UI.ViewManagement.UIColorType.Accent);
        swatches.Children.Add(Swatch(systemShade, L("Windows 강조색"), current == null, () => ThemeManager.SetAccent(null), current == null ? null : "\uE770"));
        swatches.Children.Add(new Border { Width = 1, Background = Theme.Divider, Margin = new Thickness(2, 4, 2, 4) });
        var isPreset = false;
        foreach (var (name, color) in ThemeManager.AccentPresets)
        {
            var sel = current is { } c && c.R == color.R && c.G == color.G && c.B == color.B;
            isPreset |= sel;
            swatches.Children.Add(Swatch(color, L(name), sel, () => ThemeManager.SetAccent(color)));
        }
        // 사용자 지정 색
        var picker = new ColorPicker
        {
            Color = current ?? systemShade,
            IsAlphaEnabled = false,
            IsMoreButtonVisible = false,
            IsColorSliderVisible = true,
            IsColorChannelTextInputVisible = false,
            IsHexInputVisible = true,
        };
        var flyout = new Flyout();
        var apply = UI.Btn(L("적용"), () => { flyout.Hide(); ThemeManager.SetAccent(picker.Color); }, accent: true);
        flyout.Content = UI.V(10, picker, UI.Row(8, UI.Fill(null), UI.Btn(L("취소"), () => flyout.Hide()), apply));
        var customSelected = current != null && !isPreset;
        var custom = Swatch(customSelected ? current!.Value : Palette.WithAlpha(Palette.Gray, 0.25), customSelected ? L("사용자 지정 ") + ThemeManager.ToHex(current!.Value) : L("사용자 지정…"),
            customSelected, () => { }, customSelected ? null : "\uE710");
        custom.Flyout = flyout;
        swatches.Children.Add(custom);

        var accentRow = UI.V(8,
            UI.T(L("강조색"), F.Body),
            new ScrollViewer
            {
                Content = swatches,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                HorizontalScrollMode = ScrollMode.Auto,
                VerticalScrollMode = ScrollMode.Disabled,
                Padding = new Thickness(0, 2, 0, 6),
            },
            UI.Secondary(L("선택 표시, 스위치, 강조 버튼, 사이드바 선택 막대 등에 쓰입니다.")));

        // 배경 이미지
        var thumb = new Image { Width = 160, Height = 90, Stretch = Microsoft.UI.Xaml.Media.Stretch.UniformToFill };
        var thumbBox = new Border
        {
            Width = 160, Height = 90, CornerRadius = new CornerRadius(6),
            BorderBrush = Theme.CardStroke, BorderThickness = new Thickness(1),
            Background = Theme.Subtle,
            Child = hasBg ? thumb : UI.Secondary(L("없음")).With(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center; }),
        };
        if (hasBg) _ = LoadThumb(thumb, ThemeManager.BackgroundPath!);

        var choose = UI.Btn(hasBg ? L("바꾸기…") : L("이미지 선택…"), async () =>
        {
            try
            {
                var p = new Windows.Storage.Pickers.FileOpenPicker { ViewMode = Windows.Storage.Pickers.PickerViewMode.Thumbnail };
                foreach (var ext in new[] { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".webp" }) p.FileTypeFilter.Add(ext);
                if (LMSView.App.Current?.MainWindow is { } w) WinRT.Interop.InitializeWithWindow.Initialize(p, WindowHelper.Hwnd(w));
                var file = await p.PickSingleFileAsync();
                if (file == null) return;
                if (new FileInfo(file.Path).Length > 32L * 1024 * 1024) { await Dialogs.Message(L("이미지가 너무 큽니다"), L("32MB 이하의 이미지를 골라 주세요.")); return; }
                ThemeManager.SetBackgroundImage(file.Path);
            }
            catch (Exception e) { await Dialogs.Error(e); }
        }, Icons.Folder);
        var remove = hasBg ? UI.Btn(L("없애기"), () => ThemeManager.SetBackgroundImage(null)) : null;

        var fit = new ComboBox { MinWidth = 140 };
        var fits = new[] { (L("채우기"), "fill"), (L("맞추기"), "fit"), (L("늘이기"), "stretch"), (L("가운데"), "center") };
        foreach (var (label, value) in fits) fit.Items.Add(new ComboBoxItem { Content = label, Tag = value });
        fit.SelectedIndex = Math.Max(0, Array.FindIndex(fits, f => f.Item2 == (AppSettings.GetString("bgFit") ?? "fill")));
        fit.SelectionChanged += (_, _) =>
        {
            if (fit.SelectedItem is ComboBoxItem { Tag: string v }) { AppSettings.Set("bgFit", v); ThemeManager.BackgroundSettingsChanged(); }
        };

        // 이미지 진하기: 바로 반영 (이미지 투명도만 바뀌므로 화면을 다시 만들 필요가 없다)
        var opacity = PercentSlider(AppSettings.GetInt("bgOpacity"), 5, v =>
        {
            AppSettings.Set("bgOpacity", v);
            LMSView.App.Current?.MainWindow?.UpdateBackgroundOpacity();
        });
        // 카드 불투명도: 카드를 다시 그려야 하므로 슬라이더를 놓은 뒤 적용한다.
        var card = PercentSlider(AppSettings.GetInt("cardOpacity"), 0, v =>
        {
            AppSettings.Set("cardOpacity", v);
            ScheduleCardRepaint();
        }, trackPress: true);

        var bgRows = UI.V(0,
            UI.Row(12, thumbBox, UI.Fill(UI.V(8,
                UI.T(L("배경 이미지"), F.Body),
                UI.Secondary(L("대시보드 등 오른쪽 내용 영역 뒤에 깔립니다.")),
                UI.H(8, choose, remove)))),
            hasBg ? UI.V(0,
                UI.Divider(10),
                Labeled(L("맞춤"), fit),
                UI.Divider(10),
                Labeled(L("이미지 진하기"), opacity),
                UI.Divider(10),
                UI.Row(12, UI.Fill(UI.V(2, UI.T(L("카드 불투명도"), F.Body), UI.Secondary(L("낮추면 카드 뒤로 이미지가 비칩니다. 글자가 잘 읽히도록 조절하세요.")))), card)) : null);

        // 테마 파일
        var files = UI.V(8,
            UI.H(8,
                UI.Btn(L("테마 불러오기…"), async () => { if (LMSView.App.Current?.MainWindow is { } w) await ThemeFiles.PickAndImport(w); }, Icons.Folder),
                UI.Btn(L("현재 테마 내보내기…"), async () => { if (LMSView.App.Current?.MainWindow is { } w) await ThemeFiles.Export(w); }, Icons.Save),
                UI.Btn(L("기본값으로"), async () =>
                {
                    if (await Dialogs.Confirm(L("테마를 기본값으로 되돌릴까요?"), L("모드, 강조색, 배경 이미지 설정이 모두 처음 상태로 돌아갑니다."), L("되돌리기")))
                        ThemeFiles.Reset();
                })));

        return UI.V(18,
            Group(L("색"), null, modeRow, accentRow),
            Group(L("배경"), null, bgRows),
            Group(L("테마 파일"), L("모드·강조색·배경 이미지를 하나의 {0} 파일로 저장해 다른 PC나 친구와 주고받을 수 있습니다.", ThemeFiles.Extension), files));
    }

    private static async Task LoadThumb(Image target, string path)
    {
        try
        {
            var bmp = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage { DecodePixelWidth = 320 };
            using var ms = new MemoryStream(await File.ReadAllBytesAsync(path));
            await bmp.SetSourceAsync(ms.AsRandomAccessStream());
            target.Source = bmp;
        }
        catch { }
    }

    /// 0~100% 슬라이더 + 값 표시
    private static FrameworkElement PercentSlider(int value, int min, Action<int> changed, bool trackPress = false)
    {
        var label = UI.T($"{value}%", F.Body, fg: Theme.Secondary).With(t => { t.Width = 44; t.TextAlignment = TextAlignment.Right; });
        var s = new Slider { Minimum = min, Maximum = 100, StepFrequency = 5, Value = Math.Clamp(value, min, 100), Width = 200, IsThumbToolTipEnabled = false };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(s, L("퍼센트"));
        s.ValueChanged += (_, e) =>
        {
            var v = (int)Math.Round(e.NewValue);
            label.Text = $"{v}%";
            changed(v);
        };
        if (trackPress)
        {
            s.AddHandler(UIElement.PointerPressedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, _) => { if (_cardTimer != null) _cardTimer.Pressed = true; }), true);
            s.AddHandler(UIElement.PointerReleasedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, _) => { if (_cardTimer != null) { _cardTimer.Pressed = false; ScheduleCardRepaint(); } }), true);
            s.PointerCaptureLost += (_, _) => { if (_cardTimer != null) { _cardTimer.Pressed = false; ScheduleCardRepaint(); } };
            EnsureCardTimer();
        }
        return UI.H(8, s, label);
    }

    private static void EnsureCardTimer()
    {
        if (_cardTimer != null) return;
        var t = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().CreateTimer();
        t.Interval = TimeSpan.FromMilliseconds(500);
        t.IsRepeating = false;
        var holder = new DispatcherQueueTimerHolder { Timer = t };
        t.Tick += (_, _) =>
        {
            if (holder.Pressed) { t.Start(); return; }   // 끌고 있는 중이면 놓을 때까지 미룬다
            ThemeManager.BackgroundSettingsChanged();
        };
        _cardTimer = holder;
    }

    private static void ScheduleCardRepaint()
    {
        EnsureCardTimer();
        _cardTimer!.Timer.Stop();
        _cardTimer.Timer.Start();
    }

    private UIElement General()
    {
        // 디버그 로그 기록 스위치는 개발자 모드에서만 보인다.
        var debugRow = (FrameworkElement)Toggle("debugMode", L("디버그 로그 기록 (사이드바에 표시)"), () => App.Notify());
        var refresh = new ComboBox { MinWidth = 140 };
        var options = new[] { (L("끄기"), 0), (L("15분"), 15), (L("30분"), 30), (L("1시간"), 60), (L("3시간"), 180) };
        foreach (var (label, value) in options) refresh.Items.Add(new ComboBoxItem { Content = label, Tag = value });
        refresh.SelectedIndex = Math.Max(0, Array.FindIndex(options, o => o.Item2 == AppSettings.GetInt("refreshMinutes")));
        refresh.SelectionChanged += (_, _) => { if (refresh.SelectedItem is ComboBoxItem { Tag: int v }) AppSettings.Set("refreshMinutes", v); };

        var cacheText = UI.T(Fmt.Bytes(ResponseCache.TotalSize()), F.Body, fg: Theme.Secondary);
        var folderText = UI.T(FileLocations.DownloadsRoot, F.Body, fg: Theme.Secondary, lines: 1).Tip(FileLocations.DownloadsRoot);
        folderText.TextAlignment = TextAlignment.Right;
        folderText.TextTrimming = TextTrimming.CharacterEllipsis;
        var resetFolder = UI.Btn(L("기본값"), () => { AppSettings.Set("downloadFolder", (string?)null); folderText.Text = FileLocations.DownloadsRoot; });

        return UI.V(18,
            Group(L("언어"), null,
                Labeled(L("표시 언어"), LanguagePicker())),
            Group(L("데이터"), null,
                Labeled(L("자동 새로고침"), refresh),
                Toggle("showPastCourses", L("지난 학기 과목도 표시"), () => _ = App.RefreshAll()),
                UI.Row(12, UI.T(L("오프라인 캐시"), F.Body), UI.Fill(null), cacheText, UI.Btn(L("캐시 비우기"), () => { ResponseCache.ClearAll(); cacheText.Text = Fmt.Bytes(ResponseCache.TotalSize()); }))),
            Group(L("다운로드"), null,
                UI.Row(12, UI.T(L("저장 위치"), F.Body), UI.Fill(folderText),
                    UI.Btn(L("변경…"), async () =>
                    {
                        try
                        {
                            var picker = new Windows.Storage.Pickers.FolderPicker();
                            picker.FileTypeFilter.Add("*");
                            if (LMSView.App.Current?.MainWindow is { } w) WinRT.Interop.InitializeWithWindow.Initialize(picker, WindowHelper.Hwnd(w));
                            var folder = await picker.PickSingleFolderAsync();
                            if (folder == null) return;
                            AppSettings.Set("downloadFolder", folder.Path);
                            folderText.Text = FileLocations.DownloadsRoot;
                        }
                        catch (Exception e) { await Dialogs.Error(e); }
                    }),
                    resetFolder)),
            Group(L("시작 및 트레이"), null,
                TrayToggle(),
                StartupRow()),
            Group(L("고급"), null,
                DeveloperToggle(debugRow),
                ResetRow()),
            Group(L("정보"), null,
                VersionRow()));
    }

    /// 표시 언어. "시스템 설정" 은 Windows 표시 언어를 따른다 (지원하지 않는 언어면 영어).
    private static UIElement LanguagePicker()
    {
        var combo = new ComboBox { MinWidth = 180 };
        var system = Loc.Languages.First(l => l.Code == Loc.SystemLanguage()).Name;
        combo.Items.Add(new ComboBoxItem { Content = L("시스템 설정 ({0})", system), Tag = "system" });
        foreach (var (code, name) in Loc.Languages) combo.Items.Add(new ComboBoxItem { Content = name, Tag = code });
        combo.SelectedItem = combo.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == Loc.Setting) ?? combo.Items[0];
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(combo, L("표시 언어"));
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is ComboBoxItem { Tag: string code } && code != Loc.Setting)
                // 고른 뒤 바로 화면을 다시 그리면 펼친 목록이 닫히기 전에 사라지므로 한 박자 늦춘다.
                combo.DispatcherQueue.TryEnqueue(() => Loc.Set(code));
        };
        return combo;
    }

    /// 알림 영역(트레이) 아이콘. 끄면 창을 닫을 때 앱이 끝나므로 그 점을 함께 적는다.
    private static UIElement TrayToggle()
    {
        var t = UI.Switch(AppSettings.GetBool("showMenuBar"), L("알림 영역(트레이) 아이콘"));
        t.Toggled += (_, _) => AppSettings.Set("showMenuBar", t.IsOn);
        return UI.Row(12, UI.Fill(UI.V(2,
            UI.T(L("알림 영역(트레이) 아이콘"), F.Body),
            UI.Secondary(L("창을 닫아도 앱이 트레이에서 계속 실행되며 마감 알림을 보냅니다. 아이콘을 누르면 다가오는 마감을 볼 수 있습니다. 끄면 창을 닫을 때 앱이 종료됩니다.")))), t);
    }

    /// 설정 초기화. 로그인과 받은 파일은 그대로 두고 나머지 설정을 처음 상태로 되돌린다.
    private static UIElement ResetRow() =>
        UI.Row(12, UI.Fill(UI.V(2,
                UI.T(L("설정 초기화"), F.Body),
                UI.Secondary(L("알림·테마·시작·다운로드 위치 등 모든 설정을 처음 상태로 되돌립니다. 로그인 정보와 받은 파일은 그대로 둡니다.")))),
            UI.Btn(L("초기화…"), async () =>
            {
                if (await Dialogs.Confirm(L("설정을 초기화할까요?"),
                        L("알림, 테마(배경 이미지 포함), Windows 자동 실행, 다운로드 위치, 개발자 모드 등 모든 설정이 처음 상태로 돌아갑니다. 되돌릴 수 없습니다."),
                        L("초기화"), destructive: true))
                    AppState.Shared.ResetSettings(keepAccount: true);
            }));
}
