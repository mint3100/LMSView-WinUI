using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Shapes;

namespace LMSView;

// MARK: - 전체 출석 현황

public sealed class AttendancePage : PageView
{
    public override string Title => L("출석 현황");

    public AttendancePage()
    {
        Content = new Reactive(Build);
    }

    public override IEnumerable<UIElement> ToolbarItems()
    {
        yield return new Reactive(() => App.LxLoading
            ? UI.Spinner(16).With(s => s.Margin = new Thickness(10, 0, 10, 0))
            : UI.IconBtn(Icons.Refresh, L("출석 새로고침 (출석 정보만 다시 불러오기)"), () => _ = App.RefreshLearningX()));
    }

    private List<int> CourseIds() => App.Attendance.Keys.OrderBy(App.AttendanceCourseName, StringComparer.CurrentCulture).ToList();

    private UIElement Build()
    {
        if (!App.LxConnected) return LXConnectPrompt.Build();
        if (App.Attendance.Count == 0)
        {
            return App.LxLoading
                ? UI.Loading(L("출석 정보를 불러오는 중…"))
                : UI.Empty(L("출석 정보가 없습니다"), Icons.Contact, App.LxError ?? L("이번 학기 과목에 출석이 반영되는 강의 콘텐츠가 없습니다."));
        }
        var total = new AttendanceSummary(App.AllAttendanceItems);
        var toWatch = App.LecturesToWatch;
        var stack = new StackPanel { Spacing = 18 };
        stack.Children.Add(UI.AdaptiveGrid(160, 12, new UIElement[]
        {
            UI.StatTile(L("전체 출석률"), Fmt.Percent(total.Rate), Icons.Chart, Palette.LxAssignment),
            UI.StatTile(L("출석#상태"), (total.Attended + total.Excused).ToString(), Icons.CompletedSolid, Palette.LxAssignment),
            UI.StatTile(L("지각"), total.Late.ToString(), Icons.Clock, Palette.Orange),
            UI.StatTile(L("결석"), total.Absent.ToString(), Icons.ErrorBadge, Palette.Red),
            UI.StatTile(L("지금 들어야 할 강의"), toWatch.Count.ToString(), Icons.Play, Palette.LxVideo),
        }));

        if (toWatch.Count > 0)
            stack.Children.Add(UI.SectionCard(L("지금 들어야 할 강의"), Icons.Video, UI.Separated(toWatch.Select(i => AttendanceRow.Build(i, showCourse: true)))));

        var ids = CourseIds();
        stack.Children.Add(UI.SectionCard(L("과목별 출석"), Icons.CheckList, UI.Separated(ids.Select(cid =>
        {
            var row = CourseAttendanceRow.Build(cid);
            if (App.Course(cid) == null) return row;
            return (UIElement)UI.LinkRow(row, () =>
            {
                AppSettings.Set("lastCourseTab", CourseTab.Attendance.Key());
                Navigator.Select(SidebarItem.Course(cid));
            });
        }))));

        stack.Children.Add(Legend());
        if (App.AttendanceLastRefresh is { } t)
            stack.Children.Add(UI.Secondary(L("조회: {0} · 출석률은 판정이 끝난 강의 기준이며, 지각은 출석에 포함하지 않았습니다.", Fmt.FullDate(t))));
        return UI.Scroll(stack);
    }

    private static UIElement Legend()
    {
        var states = new[] { AttendanceStatus.Attended, AttendanceStatus.Late, AttendanceStatus.Absent, AttendanceStatus.Excused, AttendanceStatus.Pending, AttendanceStatus.Undecided, AttendanceStatus.Upcoming };
        return UI.H(14, states.Select(s => (UIElement)UI.H(4,
            new Rectangle { Width = 12, Height = 12, RadiusX = 3, RadiusY = 3, Fill = Theme.B(s.Color) },
            UI.Secondary(s.Label))));
    }
}

/// 과목 한 줄: 출석률 + 개수 + 주차별 칸
public static class CourseAttendanceRow
{
    public static UIElement Build(int courseId)
    {
        var app = AppState.Shared;
        var items = app.AttendanceItems(courseId);
        var summary = new AttendanceSummary(items);
        var rate = UI.T(Fmt.Percent(summary.Rate), F.Title3, bold: true, fg: summary.Absent > 0 ? Theme.B(Palette.Red) : null);
        rate.Width = 72;
        rate.TextAlignment = TextAlignment.Right;
        return UI.V(8,
            UI.Row(8,
                UI.Dot(Palette.Course(courseId), 10),
                UI.Fill(UI.T(app.AttendanceCourseName(courseId), F.Headline, semibold: true, lines: 1)),
                summary.Absent > 0 ? UI.Badge(L("결석 {0}", summary.Absent), Palette.Red) : null,
                summary.Late > 0 ? UI.Badge(L("지각 {0}", summary.Late), Palette.Orange) : null,
                summary.Pending > 0 ? UI.Badge(L("수강 필요 {0}", summary.Pending), Palette.LxVideo) : null,
                rate),
            WeekStrip.Build(items)).Pad(0, 10, 0, 10);
    }
}

/// 주차별 색 칸 (주차 안에서 가장 나쁜 상태를 표시)
public static class WeekStrip
{
    public static UIElement Build(List<AttendanceItem> items)
    {
        var weeks = items.Where(i => i.Week != null && i.UseAttendance).GroupBy(i => i.Week!.Value).ToDictionary(g => g.Key, g => g.ToList());
        var maxWeek = Math.Max(weeks.Keys.DefaultIfEmpty(0).Max(), 1);
        var grid = new Grid { ColumnSpacing = 3, HorizontalAlignment = HorizontalAlignment.Stretch };
        for (var w = 1; w <= maxWeek; w++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MaxWidth = 34 });
            var list = weeks.TryGetValue(w, out var l) ? l : new();
            AttendanceStatus? worst = list.Count == 0 ? null : list.Select(i => i.Status()).MaxBy(s => s.Severity);
            var cell = UI.V(2,
                new Border { Height = 16, CornerRadius = new CornerRadius(3), Background = worst is { } ws ? Theme.B(ws.Color) : Theme.B(Palette.Gray, 0.12) },
                UI.Secondary(w.ToString(), 9).With(t => t.HorizontalAlignment = HorizontalAlignment.Center));
            ToolTipService.SetToolTip(cell, list.Count == 0
                ? L("{0}주차: 출석 콘텐츠 없음", w)
                : L("{0}주차\n", w) + string.Join("\n", list.Select(i => $"· {i.Title}: {i.Status().Label}")));
            Grid.SetColumn(cell, w - 1);
            grid.Children.Add(cell);
        }
        return grid;
    }
}

/// 출석 항목 한 줄
public static class AttendanceRow
{
    public static UIElement Build(AttendanceItem item, bool showCourse = false)
    {
        var app = AppState.Shared;
        var status = item.Status();
        var url = app.AttendanceURL(item);

        var parts = new List<string>();
        if (showCourse) parts.Add(app.AttendanceCourseName(item.CourseId));
        if (item.Week is { } w) parts.Add(item.Lesson is { } l ? L("{0}주차 {1}차시", w, l) : L("{0}주차", w));
        if (item.Duration is { } d && d > 0) parts.Add(Fmt.Duration(d));
        if (item.DueAt is { } due) parts.Add(L("마감 {0}", Fmt.Date(due)));
        if (item.LateAt is { } late) parts.Add(L("지각 {0}", Fmt.Date(late)));
        if (item.Completed) parts.Add(L("학습 완료"));

        var top = UI.Row(8,
            UI.Icon(status.Icon, status.SolidColor, 18),
            UI.Fill(UI.V(2,
                UI.LinkRow(UI.H(4, UI.T(item.Title, F.Body), UI.Icon(Icons.OpenExternal, size: 11, brush: Theme.Secondary))
                    .With(h => h.HorizontalAlignment = HorizontalAlignment.Left), () => Shell.Open(url), L("LMS에서 강의 열기")),
                UI.Secondary(string.Join(" · ", parts)))),
            UI.Badge(status.Label, status.SolidColor));

        UIElement? deadline = null;
        if (status.Kind == AttendanceKind.Pending && item.FinalDeadline is { } fd)
        {
            deadline = item.DueAt is { } dd && dd > DateTimeOffset.Now
                ? UI.H(6, UI.Icon(Icons.Clock, size: 11, brush: Theme.Secondary), UI.Secondary(L("출석 인정 {0} 까지", Fmt.ShortDate(dd))), Countdown.Text(dd))
                : UI.H(6, UI.Icon(Icons.Clock, size: 11, brush: Theme.Secondary), UI.Colored(L("지각 인정 {0} 까지", Fmt.ShortDate(fd)), Palette.Orange), Countdown.Text(fd));
            ((FrameworkElement)deadline).Margin = new Thickness(30, 0, 0, 0);
        }

        UIElement? actions = null;
        if (item.IsVideo && status.Kind != AttendanceKind.Upcoming)
        {
            // 출석이 끝난 영상도 다시 보기·다운로드 가능
            actions = new VideoActions(item, status.Kind != AttendanceKind.Attended).With(v => v.Margin = new Thickness(30, 0, 0, 0));
        }
        else if (item.ContentType != null && item.Duration != null && status.Kind is not (AttendanceKind.Upcoming or AttendanceKind.Attended))
        {
            actions = new Reactive(() => ProgressLine.Build(new FlexibleID(item.CourseId.ToString()), item.ItemId)).With(v => { v.Margin = new Thickness(30, 0, 0, 0); v.HorizontalAlignment = HorizontalAlignment.Left; });
        }
        return UI.V(5, top, deadline, actions).Pad(0, 8, 0, 8);
    }
}

// MARK: - 과목 상세의 출석 탭

public static class AttendanceTab
{
    public static UIElement Build(Course course) => new Reactive(() => Content(course));

    private static UIElement Content(Course course)
    {
        var app = AppState.Shared;
        var items = app.AttendanceItems(course.Id);
        if (!app.LxConnected) return LXConnectPrompt.Build();
        if (items.Count == 0)
            return UI.Empty(L("출석 콘텐츠가 없습니다"), Icons.Contact, app.LxLoading ? L("불러오는 중…") : L("이 과목에는 출석이 반영되는 강의 콘텐츠가 없습니다."));

        var summary = new AttendanceSummary(items);
        UIElement Stat(string title, int n, Windows.UI.Color color) =>
            UI.V(2, UI.Secondary(title), UI.T(n.ToString(), F.Title2, bold: true, fg: n > 0 ? Theme.B(color) : Theme.Secondary));

        var header = UI.Card(UI.V(10,
            UI.Row(22,
                UI.V(2, UI.Secondary(L("출석률")), UI.T(Fmt.Percent(summary.Rate), F.Title, bold: true)),
                Stat(L("출석#상태"), summary.Attended + summary.Excused, Palette.LxAssignment),
                Stat(L("지각"), summary.Late, Palette.Orange),
                Stat(L("결석"), summary.Absent, Palette.Red),
                Stat(L("수강 필요"), summary.Pending, Palette.LxVideo),
                Stat(L("공개 전"), summary.Upcoming, Palette.Gray),
                UI.Fill(null),
                UI.H(8,
                    UI.Btn(L("진도율 조회"), async () =>
                    {
                        foreach (var item in items.Where(i => i.Status().Kind is not (AttendanceKind.Upcoming or AttendanceKind.Attended)))
                            await app.FetchProgress(new FlexibleID(item.CourseId.ToString()), item.ItemId);
                    }, Icons.Chart),
                    UI.Btn(L("영상 전체 다운로드"), () => _ = DownloadAll(course, items), Icons.Download,
                        enabled: items.Any(i => i.IsVideo && i.Status().Kind != AttendanceKind.Upcoming)),
                    UI.Btn(L("LMS에서 보기"), () => Shell.Open(app.WebURL($"/courses/{course.Id}/modules")), Icons.Globe))),
            WeekStrip.Build(items)));

        var stack = new StackPanel { Spacing = 14 };
        stack.Children.Add(header);
        var byWeek = items.GroupBy(i => i.Week ?? 0).OrderBy(g => g.Key == 0 ? int.MaxValue : g.Key);
        foreach (var g in byWeek)
        {
            stack.Children.Add(UI.V(6,
                UI.T(g.Key == 0 ? L("주차 미지정") : L("{0}주차", g.Key), F.Headline, semibold: true),
                UI.Card(UI.Separated(g.Select(i => AttendanceRow.Build(i))), 10)));
        }
        return UI.Scroll(stack);
    }

    /// 공개된 영상 중 아직 저장하지 않은 것만 차례로 받는다.
    private static async Task DownloadAll(Course course, List<AttendanceItem> items)
    {
        if (!await Dialogs.AcceptVideoNotice(L("동의하고 모두 다운로드"))) return;
        VideoDownloads.Shared.Enqueue(items.Where(i => i.IsVideo && i.Status().Kind != AttendanceKind.Upcoming),
            AppState.Shared.AttendanceCourseName(course.Id));
    }
}
