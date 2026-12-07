using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace LMSView;

public enum CourseTab { Overview, Announcements, Assignments, Modules, Attendance, Files, Quizzes, Discussions, Pages, Grades }

public static class CourseTabExt
{
    /// 저장·요청에 쓰는 고정 이름 (한국어 원문, 화면 언어와 관계없음)
    public static string Key(this CourseTab t) => t switch
    {
        CourseTab.Overview => K("개요"),
        CourseTab.Announcements => K("공지"),
        CourseTab.Assignments => K("과제"),
        CourseTab.Modules => K("모듈"),
        CourseTab.Attendance => K("출석"),
        CourseTab.Files => K("파일"),
        CourseTab.Quizzes => K("퀴즈"),
        CourseTab.Discussions => K("토론"),
        CourseTab.Pages => K("페이지"),
        _ => K("성적")
    };

    /// 화면에 보이는 이름
    public static string Label(this CourseTab t) => L(t.Key());

    /// 고정 이름·화면 이름·영문 이름 어느 것이든 받는다 (MCP 요청, 예전 설정 값 포함)
    public static CourseTab FromLabel(string? s) => Enum.GetValues<CourseTab>()
        .FirstOrDefault(t => t.Key() == s || t.Label() == s || string.Equals(t.ToString(), s, StringComparison.OrdinalIgnoreCase));
}

public sealed class CourseDetailPage : PageView
{
    private readonly Course _course;
    private readonly ContentControl _tabHost = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch, IsTabStop = false };

    public override string Title => _course.CleanName;

    public CourseDetailPage(Course course)
    {
        _course = course;
        var tab = CourseTabExt.FromLabel(AppSettings.GetString("lastCourseTab"));
        var tabs = UI.Segmented(Enum.GetValues<CourseTab>().Select(t => (t.Label(), t)).ToList(), tab, t =>
        {
            AppSettings.Set("lastCourseTab", t.Key());
            ShowTab(t);
        });
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(Header());
        var tabScroll = new ScrollViewer
        {
            Content = tabs,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollMode = ScrollMode.Enabled,
            VerticalScrollMode = ScrollMode.Disabled,
            Padding = new Thickness(20, 0, 20, 10),
        };
        Grid.SetRow(tabScroll, 1);
        grid.Children.Add(tabScroll);
        var div = UI.Divider();
        Grid.SetRow(div, 2);
        grid.Children.Add(div);
        Grid.SetRow(_tabHost, 3);
        grid.Children.Add(_tabHost);
        Content = grid;
        ShowTab(tab);
    }

    private UIElement Header()
    {
        var c = _course;
        var e = c.StudentEnrollment;
        var color = Palette.Course(c.Id);
        return UI.Row(14,
            new Border { Width = 6, Height = 46, CornerRadius = new CornerRadius(3), Background = Theme.B(color) },
            UI.Fill(UI.V(3,
                UI.T(c.CleanName, F.Title2, bold: true, lines: 1),
                UI.Secondary(string.Join(" · ", new[] { c.CourseCode, c.Term?.Name, c.TeacherNames }.Where(s => s != null)), F.Callout, 1))),
            e != null && (e.ComputedCurrentScore != null || e.ComputedCurrentGrade != null)
                ? UI.V(0, UI.T(e.ComputedCurrentGrade ?? Fmt.Percent(e.ComputedCurrentScore), F.Title3, bold: true).With(t => t.HorizontalAlignment = HorizontalAlignment.Right),
                          UI.Secondary(L("현재 성적"), F.Caption2).With(t => t.HorizontalAlignment = HorizontalAlignment.Right))
                : null,
            UI.Btn(L("LMS에서 열기"), () => Shell.Open(App.WebURL($"/courses/{c.Id}")), Icons.Globe)).Pad(20, 4, 20, 14);
    }

    private void ShowTab(CourseTab tab)
    {
        _tabHost.Content = tab switch
        {
            CourseTab.Overview => CourseTabs.Overview(_course),
            CourseTab.Announcements => CourseTabs.Announcements(_course),
            CourseTab.Assignments => CourseTabs.Assignments(_course),
            CourseTab.Modules => CourseTabs.Modules(_course),
            CourseTab.Attendance => AttendanceTab.Build(_course),
            CourseTab.Files => new FilesTab(_course),
            CourseTab.Quizzes => CourseTabs.Quizzes(_course),
            CourseTab.Discussions => CourseTabs.Discussions(_course),
            CourseTab.Pages => CourseTabs.Pages(_course),
            _ => new GradesTab(_course),
        };
    }
}

/// 목록 + 검색창 (SwiftUI .searchable 대응)
public sealed class SearchableList : Grid
{
    private readonly ContentControl _host = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch, IsTabStop = false };
    private readonly Func<string, UIElement> _build;

    public SearchableList(string placeholder, Func<string, UIElement> build, UIElement? leading = null)
    {
        _build = build;
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var box = new AutoSuggestBox { PlaceholderText = placeholder, QueryIcon = new SymbolIcon(Symbol.Find), Width = 260 };
        box.TextChanged += (s, _) => _host.Content = _build(s.Text.Trim());
        var bar = UI.Row(8, leading, UI.Fill(null), box).Pad(16, 10, 16, 6);
        Children.Add(bar);
        Grid.SetRow(_host, 1);
        Children.Add(_host);
        _host.Content = build("");
    }
}

public static class CourseTabs
{
    private static AppState App => AppState.Shared;

    private static LMSClient Client() => App.Client ?? throw new LMSException(LMSErrorKind.InvalidToken);

    // MARK: - 개요

    public sealed record OverviewData(Course Course, WikiPage? FrontPage);

    public static UIElement Overview(Course course) => AsyncContent.Create($"overview-{course.Id}", async () =>
    {
        var client = Client();
        var detail = client.Get<Course>($"/api/v1/courses/{course.Id}", LMSClient.Q(("include[]", "syllabus_body")));
        WikiPage? front = null;
        try { front = await client.Get<WikiPage>($"/api/v1/courses/{course.Id}/front_page"); } catch { }
        return new OverviewData(await detail, front);
    }, overview => new ScrollViewer
    {
        Content = new Reactive(() =>
        {
            var stack = new StackPanel { Spacing = 16, Margin = new Thickness(20) };
            if (App.LxTodos.FirstOrDefault(g => g.CourseId.Int == course.Id) is { TodoList.Count: > 0 } group)
                stack.Children.Add(UI.SectionCard(L("LearningX 할 일"), Icons.CheckList, UI.Separated(group.TodoList.Select(i => TodoItemRow.Build(group.CourseId, i)))));

            var upcoming = App.AssignmentsFor(course.Id).Where(a => a.Status() == SubmissionStatus.Upcoming)
                .OrderBy(a => a.DueAt ?? DateTimeOffset.MaxValue).Take(6).ToList();
            stack.Children.Add(UI.SectionCard(L("다가오는 과제"), Icons.Clock, upcoming.Count == 0
                ? UI.Secondary(L("제출할 과제가 없습니다."), F.Body)
                : UI.V(0, upcoming.Select(a => (UIElement)UI.LinkRow(AssignmentRow.Build(a), () => Navigator.Push(new AssignmentDetailView(course, a)))))));

            var anns = App.Announcements.Where(a => a.CourseId == course.Id).Take(5).ToList();
            stack.Children.Add(UI.SectionCard(L("최근 공지"), Icons.Megaphone, anns.Count == 0
                ? UI.Secondary(L("최근 공지가 없습니다."), F.Body)
                : UI.V(0, anns.Select(a => (UIElement)UI.LinkRow(AnnouncementRow.Build(a), () => Navigator.Push(AnnouncementDetail.Create(a, course)))))));

            var buttons = new List<UIElement>();
            if (overview.Course.SyllabusBody is { } syllabus && syllabus.StrippedHTML().Length > 0)
                buttons.Add(UI.Btn(L("강의계획서 보기"), () => Navigator.Push(new HtmlDetailView(L("강의계획서"), course.CleanName, syllabus,
                    App.WebURL($"/courses/{course.Id}/assignments/syllabus"))), Icons.Document));
            if (overview.FrontPage is { } page)
                buttons.Add(UI.Btn(L("과목 홈 페이지 보기"), () => Navigator.Push(new HtmlDetailView(page.Title ?? L("홈"), course.CleanName, page.Body ?? "", page.HtmlUrl)), Icons.Home));
            if (buttons.Count > 0) stack.Children.Add(UI.H(12, buttons));

            stack.Children.Add(UI.SectionCard(L("과목 정보"), Icons.Info, InfoGrid(new[]
            {
                (L("과목명"), course.DisplayName),
                (L("과목 코드"), course.CourseCode ?? "-"),
                (L("학기"), course.Term?.Name ?? "-"),
                (L("교수자"), course.TeacherNames),
                (L("현재 점수"), Fmt.Percent(course.StudentEnrollment?.ComputedCurrentScore)),
                (L("최종 점수"), Fmt.Percent(course.StudentEnrollment?.ComputedFinalScore)),
                (L("과목 ID"), course.Id.ToString()),
            })));
            return stack;
        })
    });

    /// 이름 : 값 표
    public static Grid InfoGrid(IEnumerable<(string Label, string Value)> rows, double size = F.Body)
    {
        var g = new Grid { ColumnSpacing = 14, RowSpacing = 6 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var r = 0;
        foreach (var (label, value) in rows)
        {
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var l = UI.T(label, size, fg: Theme.Secondary).With(t => { t.HorizontalAlignment = HorizontalAlignment.Right; t.VerticalAlignment = VerticalAlignment.Top; });
            var v = UI.T(value, size, select: true).With(t => t.VerticalAlignment = VerticalAlignment.Top);
            Grid.SetRow(l, r);
            Grid.SetRow(v, r);
            Grid.SetColumn(v, 1);
            g.Children.Add(l);
            g.Children.Add(v);
            r++;
        }
        return g;
    }

    // MARK: - 공지

    public static UIElement Announcements(Course course) => AsyncContent.Create($"ann-{course.Id}",
        () => Client().GetAll<DiscussionTopic>($"/api/v1/courses/{course.Id}/discussion_topics", LMSClient.Q(("only_announcements", "true"))),
        list => list.Count == 0
            ? UI.Empty(L("공지가 없습니다"), Icons.Megaphone)
            : new SearchableList(L("공지 검색"), q =>
            {
                var filtered = q.Length == 0 ? list : list.Where(a => (a.Title ?? "").ContainsCI(q) || (a.Message ?? "").StrippedHTML().ContainsCI(q)).ToList();
                return ListOf(filtered.Select(a => (UIElement)UI.LinkRow(AnnouncementRow.Build(a), () => Navigator.Push(AnnouncementDetail.Create(a, course)))));
            }));

    /// 카드 하나에 담긴 목록 (스크롤)
    public static ScrollViewer ListOf(IEnumerable<UIElement> rows, string? emptyText = null)
    {
        var list = rows.ToList();
        UIElement content = list.Count == 0 && emptyText != null ? UI.Secondary(emptyText, F.Body) : UI.Card(UI.Separated(list), 10);
        return UI.Scroll(content, 16);
    }

    /// 제목이 있는 여러 묶음 (SwiftUI List Section)
    public static ScrollViewer Sections(IEnumerable<(UIElement Header, IEnumerable<UIElement> Rows)> sections)
    {
        var stack = new StackPanel { Spacing = 14 };
        foreach (var (header, rows) in sections)
        {
            var list = rows.ToList();
            if (list.Count == 0) continue;
            stack.Children.Add(UI.V(6, header, UI.Card(UI.Separated(list), 10)));
        }
        return UI.Scroll(stack, 16);
    }

    public static UIElement SectionHeader(string text) => UI.T(text, F.Callout, semibold: true, fg: Theme.Secondary);

    // MARK: - 과제

    public static UIElement Assignments(Course course) => AsyncContent.Create($"asg-{course.Id}",
        () => Client().GetAll<Assignment>($"/api/v1/courses/{course.Id}/assignments", LMSClient.Q(("include[]", "submission"), ("order_by", "due_at"))),
        list => list.Count == 0
            ? UI.Empty(L("과제가 없습니다"), Icons.Document)
            : new SearchableList(L("과제 검색"), q =>
            {
                var filtered = q.Length == 0 ? list : list.Where(a => a.Title.ContainsCI(q)).ToList();
                var upcoming = filtered.Where(a => a.Status() == SubmissionStatus.Upcoming).OrderBy(a => a.DueAt ?? DateTimeOffset.MaxValue).ToList();
                var missing = filtered.Where(a => a.Status() == SubmissionStatus.Missing).ToList();
                var done = filtered.Where(a => a.Status() is SubmissionStatus.Graded or SubmissionStatus.Submitted or SubmissionStatus.Excused).ToList();
                var other = filtered.Where(a => a.Status() is SubmissionStatus.NoDue or SubmissionStatus.NotRequired).ToList();
                IEnumerable<UIElement> Rows(List<Assignment> xs) => xs.Select(a => (UIElement)UI.LinkRow(AssignmentRow.Build(a), () => Navigator.Push(new AssignmentDetailView(course, a))));
                return Sections(new[]
                {
                    (SectionHeader(L("다가오는 과제 ({0})", upcoming.Count)), Rows(upcoming)),
                    (SectionHeader(L("기한 지남 · 미제출 ({0})", missing.Count)), Rows(missing)),
                    (SectionHeader(L("제출 완료 ({0})", done.Count)), Rows(done)),
                    (SectionHeader(L("기타 ({0})", other.Count)), Rows(other)),
                });
            }));

    // MARK: - 모듈

    public static UIElement Modules(Course course) => AsyncContent.Create($"mod-{course.Id}", async () =>
    {
        var client = Client();
        var modules = await client.GetAll<CourseModule>($"/api/v1/courses/{course.Id}/modules",
            LMSClient.Q(("include[]", "items"), ("include[]", "content_details")));
        // 아이템이 많으면 items 가 생략되므로 따로 받아온다.
        foreach (var m in modules.Where(m => m.Items == null))
        {
            try { m.Items = await client.GetAll<ModuleItem>($"/api/v1/courses/{course.Id}/modules/{m.Id}/items", LMSClient.Q(("include[]", "content_details"))); }
            catch { }
        }
        return modules;
    }, modules => modules.Count == 0
        ? UI.Empty(L("모듈이 없습니다"), Icons.Library)
        : Sections(modules.Select(m => (
            (UIElement)UI.Row(6,
                UI.T(m.Name ?? L("모듈"), F.Callout, semibold: true, fg: Theme.Secondary),
                m.State == "locked" ? UI.Icon(Icons.Lock, size: 12, brush: Theme.Secondary) : null,
                m.State == "completed" ? UI.Icon(Icons.CompletedSolid, Palette.Green, 12) : null,
                UI.Fill(null),
                m.UnlockAt is { } u && u > DateTimeOffset.Now ? UI.Secondary(L("{0} 공개", Fmt.Date(u))) : null),
            (m.Items ?? new()).Select(i => ModuleItemRow(course, i))))));

    private static UIElement ModuleItemRow(Course course, ModuleItem item)
    {
        var indent = (item.Indent ?? 0) * 18;
        if (item.Type == "SubHeader") return UI.T(item.Title, F.Callout, bold: true).Pad(indent, 4, 0, 4);
        var glyph = item.Type switch
        {
            "File" => Icons.Document,
            "Page" => Icons.Page,
            "Discussion" => Icons.Discussion,
            "Assignment" => Icons.Document,
            "Quiz" => Icons.Question,
            "ExternalUrl" => Icons.Link,
            "ExternalTool" => Icons.Video,
            _ => Icons.Remove
        };
        var due = item.ContentDetails?.DueAt;
        var label = UI.Row(8,
            UI.Icon(glyph, brush: Theme.Secondary).With(i => i.Width = 18),
            UI.Fill(UI.V(1,
                UI.T(item.Title ?? "-", F.Body, lines: 2),
                due is { } d ? UI.Colored(L("마감 {0}", Fmt.Date(d)), d < DateTimeOffset.Now ? Palette.Secondary : Palette.Orange) : null)),
            item.ContentDetails?.LockedForUser == true ? UI.Icon(Icons.Lock, brush: Theme.Secondary) : null,
            item.CompletionRequirement is { } req
                ? UI.Icon(req.Completed == true ? Icons.CompletedSolid : Icons.Completed, req.Completed == true ? Palette.Green : Palette.Secondary)
                    .Tip(req.Completed == true ? L("완료") : L("미완료 ({0})", req.Type ?? ""))
                : null).Pad(indent, 4, 0, 4);

        Action open = item.Type switch
        {
            "Page" when item.PageUrl is { } slug => () => Navigator.Push(PageLoader(course, slug)),
            "Assignment" when item.ContentId is { } id => () => Navigator.Push(AssignmentLoader(course, id)),
            "Discussion" when item.ContentId is { } id => () => Navigator.Push(DiscussionLoader(course, id)),
            "File" when item.ContentId is { } id => () => _ = FileActions.OpenFile(id),
            "ExternalUrl" => () => Shell.Open(item.ExternalUrl ?? item.HtmlUrl),
            _ => () => Shell.Open(item.HtmlUrl),
        };
        return UI.LinkRow(label, open, item.Type is "Page" or "Assignment" or "Discussion" or "File" ? null : L("브라우저에서 열기"));
    }

    // MARK: - 퀴즈

    private static string QuizMeta(Quiz q)
    {
        var parts = new List<string> { q.DueAt is { } d ? L("마감 {0}", Fmt.Date(d)) : L("마감일 없음") };
        if (q.QuestionCount is { } n) parts.Add(L("{0}문항", n));
        if (q.TimeLimit is { } t) parts.Add(L("제한 {0}분", t));
        if (q.AllowedAttempts is { } a) parts.Add(a < 0 ? L("무제한 응시") : L("응시 {0}회", a));
        if (q.PointsPossible is { } p) parts.Add(L("{0}점", Fmt.Score(p)));
        return string.Join(" · ", parts);
    }

    public static UIElement Quizzes(Course course) => AsyncContent.Create($"quiz-{course.Id}",
        () => Client().GetAll<Quiz>($"/api/v1/courses/{course.Id}/quizzes"),
        list => list.Count == 0
            ? UI.Empty(L("퀴즈가 없습니다"), Icons.Question)
            : ListOf(list.OrderBy(q => q.DueAt ?? DateTimeOffset.MaxValue).Select(q => (UIElement)UI.LinkRow(
                UI.Row(10,
                    UI.Icon(Icons.Question, Palette.LxQuiz),
                    UI.Fill(UI.V(2, UI.T(q.Title ?? L("퀴즈"), F.Body), UI.Secondary(QuizMeta(q)))),
                    q.DueAt is { } due && due > DateTimeOffset.Now ? UI.DDayBadge(due) : null,
                    q.LockedForUser == true ? UI.Icon(Icons.Lock, brush: Theme.Secondary) : null).Pad(0, 6, 0, 6),
                () => Navigator.Push(new HtmlDetailView(q.Title ?? L("퀴즈"), QuizMeta(q), q.Description ?? "", q.HtmlUrl))))));

    // MARK: - 토론

    public static UIElement Discussions(Course course) => AsyncContent.Create($"disc-{course.Id}",
        () => Client().GetAll<DiscussionTopic>($"/api/v1/courses/{course.Id}/discussion_topics"),
        list => list.Count == 0
            ? UI.Empty(L("토론이 없습니다"), Icons.Discussion)
            : ListOf(list.Select(t => (UIElement)UI.LinkRow(
                UI.Row(8,
                    UI.Fill(AnnouncementRow.Build(t)),
                    t.DiscussionSubentryCount is { } n && n > 0 ? UI.Badge(L("댓글 {0}", n), Palette.Secondary) : null,
                    t.UnreadCount is { } u && u > 0 ? UI.Badge(L("새 글 {0}", u), Palette.Blue) : null),
                () => Navigator.Push(DiscussionDetail(course, t))))));

    public static PageView DiscussionLoader(Course course, int topicId) => new LoaderPage(L("토론"), AsyncContent.Create($"disc-one-{topicId}",
        () => Client().Get<DiscussionTopic>($"/api/v1/courses/{course.Id}/discussion_topics/{topicId}"),
        t => DiscussionDetail(course, t)));

    public static PageView DiscussionDetail(Course course, DiscussionTopic topic) => new LoaderPage(topic.Title ?? L("토론"), AsyncContent.Create($"entries-{topic.Id}",
        async () =>
        {
            try { return await Client().GetAll<DiscussionEntry>($"/api/v1/courses/{course.Id}/discussion_topics/{topic.Id}/entries"); }
            catch { return new List<DiscussionEntry>(); }
        },
        entries => new HtmlDetailView(
            topic.Title ?? L("토론"),
            L("{0} · {1} · 댓글 {2}", topic.AuthorName, Fmt.Date(topic.PostedAt), topic.DiscussionSubentryCount ?? entries.Count),
            ComposeDiscussion(topic, entries),
            topic.HtmlUrl,
            topic.Attachments ?? new(),
            course.CleanName)));

    private static string ComposeDiscussion(DiscussionTopic topic, List<DiscussionEntry> entries)
    {
        var html = new System.Text.StringBuilder(topic.Message ?? "");
        void Render(DiscussionEntry e, bool reply)
        {
            html.Append($"<div class='entry{(reply ? " reply" : "")}'><div class='meta'><b>{(e.UserName ?? L("익명")).HtmlEscaped()}</b> · {Fmt.Date(e.CreatedAt)}</div>{e.Message ?? ""}</div>");
            foreach (var r in (e.RecentReplies ?? new()).AsEnumerable().Reverse()) Render(r, true);
        }
        if (entries.Count > 0) html.Append(L("<h3>댓글 {0}</h3>", entries.Count));
        foreach (var e in entries.OrderBy(e => e.CreatedAt ?? DateTimeOffset.MinValue)) Render(e, false);
        return html.ToString();
    }

    // MARK: - 페이지

    public static UIElement Pages(Course course) => AsyncContent.Create($"pages-{course.Id}",
        () => Client().GetAll<WikiPage>($"/api/v1/courses/{course.Id}/pages", LMSClient.Q(("sort", "updated_at"), ("order", "desc"))),
        list => list.Count == 0
            ? UI.Empty(L("페이지가 없습니다"), Icons.Page)
            : ListOf(list.Select(p => (UIElement)UI.LinkRow(
                UI.Row(8,
                    UI.Icon(p.FrontPage == true ? Icons.Home : Icons.Page, brush: Theme.Secondary),
                    UI.Fill(UI.T(p.Title ?? p.Url, F.Body, lines: 1)),
                    UI.Secondary(Fmt.Date(p.UpdatedAt))).Pad(0, 6, 0, 6),
                () => Navigator.Push(PageLoader(course, p.Url))))));

    public static PageView PageLoader(Course course, string slug) => new LoaderPage(slug, AsyncContent.Create($"page-{course.Id}-{slug}",
        () => Client().Get<WikiPage>($"/api/v1/courses/{course.Id}/pages/{slug}"),
        page => new HtmlDetailView(page.Title ?? slug, L("{0} · 수정 {1}", course.CleanName, Fmt.Date(page.UpdatedAt)), page.Body ?? "", page.HtmlUrl)));

    public static PageView AssignmentLoader(Course course, int id) => new LoaderPage(L("과제"), AsyncContent.Create($"asg-one-{id}",
        () => Client().Get<Assignment>($"/api/v1/courses/{course.Id}/assignments/{id}", LMSClient.Q(("include[]", "submission"))),
        a => new AssignmentDetailView(course, a)));
}

/// 불러오는 동안 표시하는 상세 화면. 불러온 화면(PageView)의 제목을 그대로 쓴다.
public sealed class LoaderPage : PageView
{
    private readonly string _fallback;
    private readonly ContentControl _inner;

    public LoaderPage(string title, ContentControl inner)
    {
        _fallback = title;
        _inner = inner;
        Content = inner;
    }

    public override string Title => (_inner.Content as PageView)?.Title ?? _fallback;
}

// MARK: - 과제

public static class AssignmentRow
{
    public static UIElement Build(Assignment a)
    {
        var status = a.Status();
        var meta = (a.DueAt is { } d ? L("마감 {0}", Fmt.Date(d)) : L("마감일 없음")) + (a.PointsPossible is { } p ? L(" · {0}점", Fmt.Score(p)) : "");
        return UI.Row(10,
            UI.Icon(a.IsQuizAssignment == true ? Icons.Question : Icons.Document, Palette.Of(status)).With(i => i.Width = 18),
            UI.Fill(UI.V(2, UI.T(a.Title, F.Body, lines: 1), UI.Secondary(meta))),
            a.Submission?.Score is { } s && status == SubmissionStatus.Graded ? UI.T($"{Fmt.Score(s)} / {Fmt.Score(a.PointsPossible)}", F.Callout) : null,
            status == SubmissionStatus.Upcoming && a.DueAt is { } due ? UI.DDayBadge(due) : null,
            UI.Badge(status.Label(), Palette.Of(status)),
            a.Submission?.Late == true ? UI.Badge(L("지각"), Palette.Orange) : null).Pad(0, 4, 0, 4);
    }
}

public sealed class AssignmentDetailView : PageView
{
    private readonly Assignment _a;

    private static readonly Dictionary<string, string> TypeNames = new()
    {
        ["online_upload"] = L("파일 업로드"), ["online_text_entry"] = L("텍스트 입력"), ["online_url"] = L("웹사이트 URL"),
        ["media_recording"] = L("미디어 녹화"), ["online_quiz"] = L("퀴즈"), ["discussion_topic"] = L("토론"),
        ["external_tool"] = L("외부 도구"), ["on_paper"] = L("오프라인 제출"), ["none"] = L("제출 없음"), ["not_graded"] = L("채점 안 함")
    };

    public override string Title => _a.Title;

    public AssignmentDetailView(Course course, Assignment a)
    {
        _a = a;
        var status = a.Status();
        var rows = new List<(string, string)>
        {
            (L("과목"), course.CleanName),
            (L("마감"), Fmt.Date(a.DueAt) + (a.DueAt is { } d ? $"  ({Fmt.DDay(d)})" : "")),
        };
        if (a.UnlockAt != null) rows.Add((L("시작"), Fmt.Date(a.UnlockAt)));
        if (a.LockAt != null) rows.Add((L("제출 종료"), Fmt.Date(a.LockAt)));
        rows.Add((L("배점"), a.PointsPossible is { } p ? L("{0}점", Fmt.Score(p)) : "-"));
        rows.Add((L("제출 방식"), string.Join(", ", (a.SubmissionTypes ?? new()).Select(t => TypeNames.TryGetValue(t, out var n) ? n : t))));
        if (a.Submission is { } s)
        {
            rows.Add((L("제출 시각"), Fmt.Date(s.SubmittedAt) + (s.Late == true ? L(" (지각)") : "")));
            rows.Add((L("점수"), s.Score is { } sc ? $"{Fmt.Score(sc)} / {Fmt.Score(a.PointsPossible)}" : s.Grade ?? "-"));
            if (s.Attempt is { } at) rows.Add((L("시도"), L("{0}회", at)));
        }

        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var top = UI.V(10,
            UI.Row(8, UI.T(a.Title, F.Title2, bold: true, select: true), UI.Badge(status.Label(), Palette.Of(status)), UI.Fill(null)),
            CourseTabs.InfoGrid(rows, F.Callout),
            UI.H(8, UI.Btn(status is SubmissionStatus.Upcoming or SubmissionStatus.Missing ? L("LMS에서 제출하기") : L("LMS에서 보기"),
                () => Shell.Open(a.HtmlUrl), Icons.Globe, accent: true, enabled: a.HtmlUrl != null))).Pad(20, 20, 20, 20);
        grid.Children.Add(top);
        var div = UI.Divider();
        Grid.SetRow(div, 1);
        grid.Children.Add(div);
        var body = new HtmlView(a.Description ?? "");
        Grid.SetRow(body, 2);
        grid.Children.Add(body);
        Content = grid;
    }
}
