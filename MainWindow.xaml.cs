using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace LMSView;

public sealed partial class MainWindow : Window
{
    private static AppState App => AppState.Shared;

    private readonly Dictionary<string, NavigationViewItem> _items = new();
    private List<int> _courseIds = new();
    private bool _debugShown;
    private bool _suppressSelection;
    private SidebarItem _selection = SidebarItem.Dashboard;
    private bool? _configuredShown;

    public MainWindow()
    {
        InitializeComponent();
        Title = "LMS View";
        WindowHelper.Prepare(this);
        // Mica 가 없으면(Windows 10) 테마를 따라가는 단색 바탕을 깐다.
        if (!WindowHelper.Backdrop(this)) RootGrid.Children.Insert(0, ThemeManager.SurfaceGrid());
        WindowHelper.Size(this, 1240, 800);

        AppWindow.Closing += OnClosing;
        Navigator.Changed += ShowTop;
        // 테마를 바꾸면 코드로 만든 화면(카드 배경, 보조 글자색 등)을 새 테마로 다시 그린다.
        ThemeManager.Changed += Rebuild;
        // 언어를 바꾸면 고정 문구(툴바·사이드바 아래)까지 새 언어로 다시 넣고 화면을 다시 그린다.
        Loc.Changed += () =>
        {
            ApplyTexts();
            Rebuild();
        };
        ApplyTexts();
        Nav.Loaded += (_, _) => ApplyTexts();
        Navigator.HeaderChanged += () => { if (Navigator.Top is { } top) TitleText.Text = top.Title; };
        App.Changed += OnAppChanged;
        App.NavigationRequested += Select;
        VideoDownloads.Shared.Changed += () => DispatcherQueue.TryEnqueue(UpdateBadges);

        BuildFooter();
        ThemeManager.BackgroundChanged += () => _ = LoadBackground();
        _ = LoadBackground();

        AddAccelerator(VirtualKey.R, VirtualKeyModifiers.Control, () => _ = App.RefreshAll());
        AddAccelerator(VirtualKey.L, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift, App.OpenLMS);
        AddAccelerator(VirtualKey.Left, VirtualKeyModifiers.Menu, Navigator.Back);
        AddAccelerator(VirtualKey.Escape, VirtualKeyModifiers.None, () => { if (Navigator.CanGoBack) Navigator.Back(); });
    }

    /// 코드로 만든 화면을 다시 그린다 (테마·언어를 바꿨을 때)
    private void Rebuild()
    {
        if (!App.IsConfigured) { LoginHost.Content = new LoginView(); return; }
        BuildSidebar();
        Show(_selection);
        App.Notify();
    }

    /// XAML 에 둔 고정 문구를 지금 화면 언어로 넣는다.
    private void ApplyTexts()
    {
        void Tip(FrameworkElement e, string name, string? shortcut = null)
        {
            ToolTipService.SetToolTip(e, shortcut == null ? name : $"{name} ({shortcut})");
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(e, name);
        }
        Tip(BackButton, L("뒤로"), "Alt+←");
        Tip(LmsButton, L("LMS 가기"), "Ctrl+Shift+L");
        Tip(RefreshButton, L("새로고침"), "Ctrl+R");
        Tip(MoreButton, L("더 보기"));
        IcsItem.Text = L("다가오는 마감 .ics 내보내기…");
        DownloadsItem.Text = L("다운로드 폴더 열기");
        QuitItem.Text = L("종료");
        if (_accountButton != null) Tip(_accountButton, L("계정 · 연결 상태"));
        // NavigationView 기본 '설정' 항목은 Windows 표시 언어로 나오므로 직접 넣는다 (템플릿이 붙은 뒤에만 있다)
        Loc.ApplyFonts();
        Loc.ApplyTo(Content as FrameworkElement);
        Loc.ApplyTo(Nav);
        if (Nav.SettingsItem is NavigationViewItem settings)
        {
            settings.Content = L("설정");
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(settings, L("설정"));
        }
    }

    // MARK: 사이드바 아래 (계정)

    private FrameworkElement? _footerExpanded, _footerCompact;
    private Button? _accountButton;
    private TeachingTip? _accountTip;

    /// 펼친 사이드바: 이름·주소·상태 전체. 접은 사이드바: 계정 아이콘 + 상태 점, 누르면 말풍선으로 전체 정보.
    private void BuildFooter()
    {
        _footerExpanded = new Reactive(SidebarFooter.Build);

        // 다른 사이드바 항목(NavigationViewItem)과 같은 크기·여백·모서리로 맞춰 누르는 영역이 어긋나지 않게 한다.
        var button = new Button
        {
            Content = new Reactive(() => SidebarFooter.AccountIcon(18)),
            Height = 40,
            Margin = new Thickness(4, 2, 4, 2),
            // NavigationViewItem 아이콘과 같은 자리: 버튼 왼쪽 여백 4 + 안쪽 11 + 아이콘 폭 절반 9 = 24 (접은 사이드바 48px 의 가운데)
            Padding = new Thickness(11, 0, 0, 0),
            CornerRadius = new CornerRadius(4),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            VerticalContentAlignment = VerticalAlignment.Center,
            Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderThickness = new Thickness(0),
        };
        button.Resources["ButtonBackgroundPointerOver"] = Theme.Res("SubtleFillColorSecondaryBrush", Palette.WithAlpha(Palette.Gray, 0.1));
        button.Resources["ButtonBackgroundPressed"] = Theme.Res("SubtleFillColorTertiaryBrush", Palette.WithAlpha(Palette.Gray, 0.06));
        _accountButton = button;
        ApplyTexts();

        _accountTip = new TeachingTip
        {
            Target = button,
            PreferredPlacement = TeachingTipPlacementMode.RightBottom,
            IsLightDismissEnabled = true,
        };
        SidebarFooter.CloseBubble = () => _accountTip.IsOpen = false;
        // 열려 있을 때 아이콘을 누르면 바깥 클릭으로 먼저 닫힌 뒤 Click 이 다시 여는 것을 막는다.
        var closedAt = DateTime.MinValue;
        _accountTip.Closed += (_, _) => closedAt = DateTime.UtcNow;
        button.Click += (_, _) =>
        {
            if (_accountTip.IsOpen) { _accountTip.IsOpen = false; return; }
            if ((DateTime.UtcNow - closedAt).TotalMilliseconds < 300) return;
            // 열 때마다 새로 그려 항상 최신 상태를 보여 준다.
            // TeachingTip 은 제목이 없어도 본문 위에 12px 를 더 둔다 (팝업 안이라 리소스로는 못 바꾼다).
            // 내용을 그만큼 끌어올려 위아래 여백을 같게 한다.
            _accountTip.Content = new Reactive(SidebarFooter.Card).With(r => { r.Width = 280; r.Margin = new Thickness(0, -12, 0, 0); });
            _accountTip.IsOpen = true;
        };
        RootGrid.Children.Add(_accountTip);

        // 접은 상태에서는 NavigationView 가 구분선을 직접 그리므로 따로 넣지 않는다.
        _footerCompact = UI.V(0, button).With(s => s.Margin = new Thickness(0, 0, 0, 4));

        var host = new Grid();
        host.Children.Add(_footerExpanded);
        host.Children.Add(_footerCompact);
        FooterHost.Content = host;

        Nav.PaneOpening += (_, _) => UpdateFooterMode(true);
        Nav.PaneClosing += (_, _) => UpdateFooterMode(false);
        Nav.DisplayModeChanged += (_, _) => UpdateFooterMode(Nav.IsPaneOpen);
        UpdateFooterMode(Nav.IsPaneOpen);
    }

    private string? _bgLoaded;

    /// 설정에서 이미지 진하기 슬라이더를 움직일 때 (그림은 다시 읽지 않는다)
    public void UpdateBackgroundOpacity() => BackgroundImage.Opacity = ThemeManager.BackgroundOpacity;

    /// 배경 이미지를 읽는다. 파일을 잠그지 않도록 스트림으로 읽고, 화면보다 크게 디코딩하지 않는다.
    private async Task LoadBackground()
    {
        var path = ThemeManager.BackgroundPath;
        BackgroundImage.Opacity = ThemeManager.BackgroundOpacity;
        BackgroundImage.Stretch = ThemeManager.BackgroundStretch;
        if (path == null)
        {
            BackgroundImage.Source = null;
            BackgroundImage.Visibility = Visibility.Collapsed;
            _bgLoaded = null;
            return;
        }
        BackgroundImage.Visibility = Visibility.Visible;
        var key = path + "|" + ThemeManager.BackgroundStretch;
        if (key == _bgLoaded) return;
        try
        {
            var bmp = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage();
            var bytes = await File.ReadAllBytesAsync(path);
            using var ms = new MemoryStream(bytes);
            var area = Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(AppWindow.Id, Microsoft.UI.Windowing.DisplayAreaFallback.Primary);
            // '가운데' 는 원래 크기로 보여 주므로 줄이지 않는다.
            if (ThemeManager.BackgroundStretch != Microsoft.UI.Xaml.Media.Stretch.None)
            {
                bmp.DecodePixelWidth = Math.Max(1280, area.OuterBounds.Width);
                bmp.DecodePixelType = Microsoft.UI.Xaml.Media.Imaging.DecodePixelType.Physical;
            }
            await bmp.SetSourceAsync(ms.AsRandomAccessStream());
            BackgroundImage.Source = bmp;
            _bgLoaded = key;
        }
        catch (Exception e)
        {
            DebugLog.Log("배경 이미지 읽기 실패: " + e.Message, LogLevel.Error);
            BackgroundImage.Source = null;
            BackgroundImage.Visibility = Visibility.Collapsed;
        }
    }

    private void UpdateFooterMode(bool open)
    {
        if (_footerExpanded == null || _footerCompact == null) return;
        _footerExpanded.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        _footerCompact.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
        if (open && _accountTip != null) _accountTip.IsOpen = false;
    }

    private void AddAccelerator(VirtualKey key, VirtualKeyModifiers mods, Action action)
    {
        var a = new KeyboardAccelerator { Key = key, Modifiers = mods };
        a.Invoked += (_, e) => { e.Handled = true; action(); };
        RootGrid.KeyboardAccelerators.Add(a);
    }

    /// 앱 상태가 준비된 뒤 한 번 호출
    public void Start()
    {
        OnAppChanged();
    }

    private void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        // 창을 닫아도 트레이 아이콘과 알림이 계속 동작하도록 앱은 유지한다.
        if (AppSettings.GetBool("showMenuBar"))
        {
            args.Cancel = true;
            sender.Hide();
        }
        else
        {
            args.Cancel = true;
            LMSView.App.Current?.Quit();
        }
    }

    private void OnAppChanged()
    {
        var configured = App.IsConfigured;
        if (_configuredShown != configured)
        {
            _configuredShown = configured;
            LoginHost.Visibility = configured ? Visibility.Collapsed : Visibility.Visible;
            Nav.Visibility = configured ? Visibility.Visible : Visibility.Collapsed;
            if (configured)
            {
                LoginHost.Content = null;
                BuildSidebar();
                Show(_selection);
            }
            else
            {
                LoginHost.Content = new LoginView();
                _courseIds = new();
            }
        }
        if (!configured) return;

        var ids = App.Courses.Select(c => c.Id).ToList();
        if (!ids.SequenceEqual(_courseIds) || _debugShown != (AppSettings.DeveloperMode && AppSettings.GetBool("debugMode"))) BuildSidebar();
        UpdateBadges();
        UpdateCourseItems();
        RefreshRing.IsActive = App.IsRefreshing;
        RefreshRing.Visibility = App.IsRefreshing ? Visibility.Visible : Visibility.Collapsed;
        RefreshIcon.Visibility = App.IsRefreshing ? Visibility.Collapsed : Visibility.Visible;
        RefreshButton.IsEnabled = !App.IsRefreshing;
        if (Navigator.Top is { } top && TitleText.Text != top.Title) TitleText.Text = top.Title;
    }

    // MARK: 사이드바

    private NavigationViewItem Item(string tag, string text, string glyph)
    {
        var item = new NavigationViewItem
        {
            Content = text,
            Tag = tag,
            Icon = new FontIcon { Glyph = glyph },
        };
        _items[tag] = item;
        return item;
    }

    private void BuildSidebar()
    {
        _suppressSelection = true;
        _items.Clear();
        Nav.MenuItems.Clear();
        Nav.MenuItems.Add(new NavigationViewItemHeader { Content = L("개요") });
        Nav.MenuItems.Add(Item("dashboard", L("대시보드"), Icons.Dashboard));
        Nav.MenuItems.Add(Item("todos", L("할 일 (LearningX)"), Icons.CheckList));
        Nav.MenuItems.Add(Item("attendance", L("출석 현황"), Icons.Contact));
        Nav.MenuItems.Add(Item("downloads", L("강의 영상"), Icons.Video));
        Nav.MenuItems.Add(Item("calendar", L("캘린더"), Icons.Calendar));
        Nav.MenuItems.Add(Item("grades", L("성적"), Icons.Chart));
        Nav.MenuItems.Add(Item("inbox", L("받은 편지함"), Icons.Mail));
        _debugShown = AppSettings.DeveloperMode && AppSettings.GetBool("debugMode");
        if (_debugShown) Nav.MenuItems.Add(Item("debug", L("디버그 로그"), Icons.Bug));

        _courseIds = App.Courses.Select(c => c.Id).ToList();
        Nav.MenuItems.Add(new NavigationViewItemHeader { Content = L("수강 과목 ({0})", App.Courses.Count) });
        foreach (var course in App.Courses)
        {
            // 사이드바를 접으면 아이콘(과목 색 원)만 보이고, 커서를 올리면 과목 이름이 뜬다.
            var item = new NavigationViewItem
            {
                Tag = SidebarItem.Course(course.Id).Tag,
                Icon = new FontIcon
                {
                    Glyph = "⬤",
                    FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Segoe UI Symbol"),
                    FontSize = 11,
                    Foreground = Theme.B(Palette.Course(course.Id)),
                },
            };
            ToolTipService.SetToolTip(item, course.DisplayName);
            _items[item.Tag.ToString()!] = item;
            Nav.MenuItems.Add(item);
        }
        UpdateCourseItems();
        UpdateBadges();
        SelectItemFor(_selection);
        _suppressSelection = false;
    }

    private void UpdateCourseItems()
    {
        var weekLater = DateTimeOffset.Now.AddDays(7);
        foreach (var course in App.Courses)
        {
            if (!_items.TryGetValue(SidebarItem.Course(course.Id).Tag, out var item)) continue;
            var pending = App.AssignmentsFor(course.Id).Count(a => a.Status() == SubmissionStatus.Upcoming && (a.DueAt ?? DateTimeOffset.MaxValue) < weekLater);
            item.Content = UI.Row(8,
                UI.Fill(UI.T(course.CleanName, F.Body, lines: 1)),
                pending > 0 ? UI.Colored(pending.ToString(), Palette.Orange, F.Caption2, semibold: true) : null);
        }
    }

    private void UpdateBadges()
    {
        SetBadge("todos", App.LxTodoCount, false);
        SetBadge("attendance", new AttendanceSummary(App.AllAttendanceItems).Absent, true);
        SetBadge("downloads", VideoDownloads.Shared.ActiveCount, false);
    }

    private void SetBadge(string tag, int value, bool critical)
    {
        if (!_items.TryGetValue(tag, out var item)) return;
        if (value <= 0) { item.InfoBadge = null; return; }
        if (item.InfoBadge is { } b && b.Value == value) return;
        var badge = new InfoBadge { Value = value };
        if (critical && Application.Current.Resources.TryGetValue("CriticalInfoBadgeStyle", out var s) && s is Style style) badge.Style = style;
        item.InfoBadge = badge;
    }

    private void SelectItemFor(SidebarItem s)
    {
        if (s.Kind == "settings") { Nav.SelectedItem = Nav.SettingsItem; return; }
        Nav.SelectedItem = _items.TryGetValue(s.Tag, out var item) ? item : null;
    }

    private void Nav_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (_suppressSelection) return;
        if (args.IsSettingsSelected) { Show(SidebarItem.Settings); return; }
        if (args.SelectedItem is NavigationViewItem { Tag: string tag } && SidebarItem.FromTag(tag) is { } s) Show(s);
    }

    /// 외부 요청(MCP, 대시보드 버튼 등)으로 화면 이동
    public void Select(SidebarItem s)
    {
        _suppressSelection = true;
        SelectItemFor(s);
        _suppressSelection = false;
        Show(s);
    }

    private void Show(SidebarItem s)
    {
        _selection = s;
        PageView page = s.Kind switch
        {
            "dashboard" => new DashboardPage(),
            "todos" => new TodoPage(),
            "attendance" => new AttendancePage(),
            "downloads" => new VideoLibraryPage(),
            "calendar" => new CalendarPage(),
            "grades" => new GradesOverviewPage(),
            "inbox" => new InboxPage(),
            "debug" => new DebugLogPage(),
            "settings" => new SettingsPage(),
            "course" when App.Course(s.CourseId) is { } c => new CourseDetailPage(c),
            _ => new MessagePage(L("과목을 찾을 수 없습니다"), Icons.Question)
        };
        Navigator.SetRoot(page);
    }

    private void ShowTop()
    {
        if (Navigator.Top is not { } top) return;
        ContentHost.Content = top;
        TitleText.Text = top.Title;
        BackButton.Visibility = Navigator.CanGoBack ? Visibility.Visible : Visibility.Collapsed;
        ToolbarHost.Children.Clear();
        foreach (var t in top.ToolbarItems()) ToolbarHost.Children.Add(t);
    }

    // MARK: 머리글 버튼

    private void Back_Click(object sender, RoutedEventArgs e) => Navigator.Back();
    private void Lms_Click(object sender, RoutedEventArgs e) => App.OpenLMS();
    private void Refresh_Click(object sender, RoutedEventArgs e) => _ = App.RefreshAll();
    private void OpenDownloads_Click(object sender, RoutedEventArgs e) => Shell.OpenFolder(FileLocations.DownloadsRoot);
    private void Quit_Click(object sender, RoutedEventArgs e) => LMSView.App.Current?.Quit();

    private async void ExportIcs_Click(object sender, RoutedEventArgs e) => await IcsSave.Save(this, App.UpcomingDeadlines);

    private sealed class MessagePage : PageView
    {
        public MessagePage(string title, string glyph) { Content = UI.Empty(title, glyph); }
    }
}

/// 사이드바 아래: 사용자, 연결 상태
public static class SidebarFooter
{
    /// 펼친 사이드바 아래에 놓는 형태
    public static UIElement Build() =>
        Card().With(s => s.Margin = new Thickness(12, 6, 12, 10));

    /// 이름·LMS 주소·업데이트 시각·LearningX 상태 (펼친 사이드바와 접었을 때의 말풍선이 함께 쓴다)
    /// 접은 사이드바의 말풍선을 닫는 동작 (메인 창이 채운다)
    public static Action? CloseBubble { get; set; }

    /// 이름 줄 오른쪽의 로그아웃 버튼 (확인 후 토큰·캐시·내장 브라우저 로그인 정보·설정 삭제)
    private static Button LogoutButton()
    {
        var b = UI.IconBtn("\uF3B1", L("로그아웃"), async () =>
        {
            CloseBubble?.Invoke();
            if (await Dialogs.Confirm(L("로그아웃할까요?"), L("저장된 토큰, 오프라인 캐시, 내장 브라우저 로그인 정보가 삭제되고 모든 설정이 처음 상태로 돌아갑니다. 받은 파일은 지우지 않습니다."), L("로그아웃"), destructive: true))
                AppState.Shared.Logout();
        });
        b.Width = 30;
        b.Height = 30;
        b.VerticalAlignment = VerticalAlignment.Top;
        return b;
    }

    public static FrameworkElement Card()
    {
        var app = AppState.Shared;
        UIElement status;
        if (app.IsOffline) status = UI.H(4, UI.Icon(Icons.Wifi, Palette.Orange, 11), UI.Colored(L("오프라인 · 저장된 데이터"), Palette.Orange, F.Caption2));
        else if (app.ErrorMessage is { } err) status = UI.H(4, UI.Icon(Icons.Warning, Palette.Red, 11), UI.Colored(err, Palette.Red, F.Caption2, lines: 2)).Tip(err);
        else if (app.LastRefresh is { } t) status = UI.Secondary(L("업데이트: {0}", Fmt.TimeOnly(t)), F.Caption2);
        else status = UI.Secondary("", F.Caption2);

        return UI.V(4,
            UI.Row(8,
                AccountIcon(18),
                UI.Fill(UI.V(0,
                    UI.T(app.Profile?.Name ?? L("불러오는 중…"), F.Callout, semibold: true, lines: 1),
                    UI.Secondary(app.BaseURL?.Host ?? "", F.Caption2, 1))),
                LogoutButton()),
            UI.Row(6, UI.Fill(status), UI.Dot(LxColor(), 6), UI.Secondary("LearningX", F.Caption2)).Tip(app.LxError));
    }

    /// 계정 아이콘 + 오른쪽 아래 모서리에 겹친 로그인 상태 원
    public static FrameworkElement AccountIcon(double size)
    {
        var dotSize = Math.Round(size * 0.62);
        var ring = Theme.WindowBackground;
        var dot = new Microsoft.UI.Xaml.Shapes.Ellipse
        {
            Width = dotSize,
            Height = dotSize,
            Fill = Theme.B(StatusColor()),
            Stroke = ring,
            StrokeThickness = 2,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
        };
        ToolTipService.SetToolTip(dot, StatusText());
        // 원이 잘리지 않도록 영역 안에 둔다: 아이콘은 왼쪽 위, 원은 오른쪽 아래 모서리에 겹친다.
        var extra = Math.Round(dotSize * 0.35);
        var grid = new Grid { Width = size + extra, Height = size + extra, VerticalAlignment = VerticalAlignment.Center };
        grid.Children.Add(UI.Icon(Icons.Account, size: size, brush: Theme.Secondary).With(i =>
        {
            i.Width = size;
            i.Height = size;
            i.HorizontalAlignment = HorizontalAlignment.Left;
            i.VerticalAlignment = VerticalAlignment.Top;
        }));
        grid.Children.Add(dot);
        return grid;
    }

    private static Windows.UI.Color LxColor()
    {
        var app = AppState.Shared;
        return app.LxConnected ? (app.LxError == null ? Palette.Green : Palette.Orange) : Palette.Gray;
    }

    /// 접은 사이드바의 계정 아이콘 아래 상태 점: 초록 = 정상, 주황 = 오프라인·LearningX 오류, 빨강 = LMS 오류, 회색 = LearningX 미연결
    public static Windows.UI.Color StatusColor()
    {
        var app = AppState.Shared;
        if (app.ErrorMessage != null && !app.IsOffline) return Palette.Red;
        if (app.IsOffline) return Palette.Orange;
        return LxColor();
    }

    public static string StatusText()
    {
        var app = AppState.Shared;
        if (app.IsOffline) return L("오프라인 · 저장된 데이터");
        if (app.ErrorMessage is { } err) return L("오류: ") + err;
        if (!app.LxConnected) return L("온라인 · LearningX 연결 안 됨");
        if (app.LxError is { } lx) return L("온라인 · LearningX 오류: ") + lx;
        return L("온라인 · LearningX 연결됨");
    }
}

/// .ics 저장 (파일 저장 대화상자)
public static class IcsSave
{
    public static async Task Save(Window owner, IEnumerable<DeadlineItem> items)
    {
        try
        {
            var picker = new Windows.Storage.Pickers.FileSavePicker { SuggestedFileName = L("LearningX-마감") };
            picker.FileTypeChoices.Add("iCalendar", new List<string> { ".ics" });
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WindowHelper.Hwnd(owner));
            var file = await picker.PickSaveFileAsync();
            if (file == null) return;
            await File.WriteAllTextAsync(file.Path, ICSExporter.Make(items), new System.Text.UTF8Encoding(false));
            Shell.Reveal(file.Path);
        }
        catch (Exception e)
        {
            await Dialogs.Error(e);
        }
    }
}
