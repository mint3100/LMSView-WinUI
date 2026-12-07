using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LMSView;

public sealed class DashboardPage : PageView
{
    public override string Title => L("대시보드");

    public DashboardPage()
    {
        Content = new ScrollViewer { Content = new Reactive(Build).With(r => r.Margin = new Thickness(20)) };
    }

    private static string Greeting()
    {
        var h = DateTime.Now.Hour;
        return h is >= 5 and < 12 ? L("좋은 아침이에요") : h is >= 12 and < 18 ? L("좋은 오후예요") : L("좋은 저녁이에요");
    }

    private UIElement Build()
    {
        var stack = new StackPanel { Spacing = 18 };
        stack.Children.Add(UI.V(4,
            UI.T(L("{0}, {1}님", Greeting(), App.Profile?.ShortName ?? App.Profile?.Name ?? ""), F.LargeTitle, bold: true),
            UI.Secondary(Fmt.DayHeader(DateTimeOffset.Now) + (App.LxStudentId is { } id ? L(" · 학번 {0}", id) : ""), F.Body)));
        stack.Children.Add(Stats());
        if (App.LxConnected && App.LxTodoCount > 0) stack.Children.Add(LxSummary());

        var two = new Grid { ColumnSpacing = 16 };
        two.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        two.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var up = UpcomingCard();
        var ann = AnnouncementsCard();
        up.VerticalAlignment = VerticalAlignment.Top;
        ann.VerticalAlignment = VerticalAlignment.Top;
        Grid.SetColumn(ann, 1);
        two.Children.Add(up);
        two.Children.Add(ann);
        stack.Children.Add(two);

        if (App.OverdueAssignments.Count > 0) stack.Children.Add(OverdueCard());
        stack.Children.Add(CoursesGrid());
        return stack;
    }

    private UIElement Stats()
    {
        var now = DateTimeOffset.Now;
        var deadlines = App.UpcomingDeadlines;
        var today = deadlines.Count(d => (d.Due - now).TotalSeconds < 86_400);
        var week = deadlines.Count(d => (d.Due - now).TotalSeconds < 7 * 86_400);
        var newAnn = App.Announcements.Count(a => (a.PostedAt ?? DateTimeOffset.MinValue) > now.AddDays(-7));
        var tiles = new List<UIElement>
        {
            UI.StatTile(L("24시간 내 마감"), today.ToString(), Icons.Clock, Palette.Red),
            UI.StatTile(L("7일 내 마감"), week.ToString(), Icons.Calendar, Palette.Orange),
            UI.StatTile(L("미제출 (지난 30일)"), App.OverdueAssignments.Count.ToString(), Icons.ErrorBadge, Palette.Pink),
            UI.StatTile(L("새 공지 (7일)"), newAnn.ToString(), Icons.Megaphone, Palette.Blue),
            UI.StatTile(L("수강 과목"), App.Courses.Count.ToString(), Icons.Library, Palette.Purple),
        };
        if (App.Attendance.Count > 0)
        {
            var att = new AttendanceSummary(App.AllAttendanceItems);
            tiles.Add(UI.LinkRow(UI.StatTile(L("출석률 · 결석 {0} · 지각 {1}", att.Absent, att.Late), Fmt.Percent(att.Rate), Icons.Contact,
                att.Absent > 0 ? Palette.Red : Palette.LxAssignment), () => Navigator.Select(SidebarItem.Attendance)));
        }
        return UI.AdaptiveGrid(170, 12, tiles);
    }

    /// 확장 프로그램 팝업 상단의 동영상/과제/퀴즈 요약
    private static UIElement LxSummary() => TodoPage.Summary(() => Navigator.Select(SidebarItem.Todos));

    private FrameworkElement UpcomingCard()
    {
        var items = App.UpcomingDeadlines.Take(12).ToList();
        UIElement content = items.Count == 0
            ? UI.Secondary(L("예정된 마감이 없습니다 🎉"), F.Body).Pad(0, 8, 0, 8)
            : UI.Separated(items.Select(DeadlineRow.Build));
        return UI.SectionCard(L("다가오는 마감"), Icons.Clock, content);
    }

    private FrameworkElement AnnouncementsCard()
    {
        var items = App.Announcements.Take(10).ToList();
        UIElement content = items.Count == 0
            ? UI.Secondary(L("최근 공지가 없습니다."), F.Body).Pad(0, 8, 0, 8)
            : UI.Separated(items.Select(a => (UIElement)UI.LinkRow(AnnouncementRow.Build(a, App.Course(a.CourseId)),
                () => Navigator.Push(AnnouncementDetail.Create(a, App.Course(a.CourseId))))));
        return UI.SectionCard(L("최근 공지"), Icons.Megaphone, content);
    }

    private UIElement OverdueCard()
    {
        var rows = App.OverdueAssignments.Take(8).Select(p => (UIElement)UI.LinkRow(
            UI.Row(10,
                UI.Dot(Palette.Course(p.Course.Id)),
                UI.Fill(UI.V(0, UI.T(p.Assignment.Title, F.Body, lines: 1), UI.Secondary(p.Course.CleanName))),
                UI.Colored(Fmt.Date(p.Assignment.DueAt), Palette.Red)).Pad(0, 6, 0, 6),
            () => Navigator.Push(new AssignmentDetailView(p.Course, p.Assignment))));
        return UI.SectionCard(L("기한이 지난 미제출 과제"), Icons.Warning, UI.V(0, rows));
    }

    private UIElement CoursesGrid()
    {
        var cards = App.Courses.Select(c => (UIElement)UI.LinkRow(CourseCard.Build(c), () => Navigator.Select(SidebarItem.Course(c.Id))));
        return UI.V(10, UI.T(L("수강 과목"), F.Headline, semibold: true), UI.AdaptiveGrid(230, 12, cards));
    }
}

public static class CourseCard
{
    public static UIElement Build(Course course)
    {
        var app = AppState.Shared;
        var upcoming = app.AssignmentsFor(course.Id).Count(a => a.Status() == SubmissionStatus.Upcoming);
        var lxCount = app.LxTodos.FirstOrDefault(g => g.CourseId.Int == course.Id)?.TodoList.Count ?? 0;
        var color = Palette.Course(course.Id);
        var bar = new Border
        {
            Height = 6, CornerRadius = new CornerRadius(3),
            Background = new Microsoft.UI.Xaml.Media.LinearGradientBrush
            {
                StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(1, 0),
                GradientStops =
                {
                    new Microsoft.UI.Xaml.Media.GradientStop { Color = color, Offset = 0 },
                    new Microsoft.UI.Xaml.Media.GradientStop { Color = Palette.WithAlpha(color, 0.6), Offset = 1 }
                }
            }
        };
        // 모든 카드 높이가 같도록 제목 2줄·배지 줄 자리를 항상 같은 크기로 잡는다.
        var name = UI.T(course.CleanName, F.Headline, semibold: true, lines: 2);
        name.Height = 40;
        name.VerticalAlignment = VerticalAlignment.Top;
        ToolTipService.SetToolTip(name, course.DisplayName);
        return UI.Card(UI.V(8,
            bar,
            name,
            UI.Secondary(course.TeacherNames, F.Caption, 1),
            UI.H(6,
                course.StudentEnrollment?.ComputedCurrentScore is { } score ? UI.Badge(L("현재 {0}", Fmt.Percent(score)), Palette.Blue) : null,
                upcoming > 0 ? UI.Badge(L("과제 {0}", upcoming), Palette.Orange) : null,
                lxCount > 0 ? UI.Badge(L("할 일 {0}", lxCount), Palette.LxVideo) : null).With(h => h.Height = 20)), 12);
    }
}

public static class DeadlineRow
{
    public static UIElement Build(DeadlineItem item)
    {
        var row = UI.Row(10,
            UI.Icon(item.Icon, item.IconColor).With(i => i.Width = 18),
            UI.Fill(UI.V(2,
                UI.T(item.Title, F.Body, lines: 1),
                UI.H(4, UI.Dot(Palette.Course(item.CourseId), 6), UI.Secondary($"{item.CourseName} · {Fmt.Date(item.Due)}", F.Caption, 1)))),
            UI.DDayBadge(item.Due)).Pad(0, 6, 0, 6);
        return UI.LinkRow(row, () => Shell.Open(item.Url), item.Url);
    }
}

public static class AnnouncementRow
{
    public static UIElement Build(DiscussionTopic topic, Course? course = null)
    {
        var meta = new List<string>();
        if (course != null) meta.Add(course.CleanName);
        meta.Add(topic.AuthorName);
        if (topic.PostedAt is { } p) meta.Add(Fmt.Relative(p));
        return UI.Row(10,
            UI.Dot(topic.IsUnread ? Palette.Blue : Microsoft.UI.Colors.Transparent, 7).With(d => { d.VerticalAlignment = VerticalAlignment.Top; d.Margin = new Thickness(0, 7, 0, 0); }),
            UI.Fill(UI.V(2,
                UI.T(topic.Title ?? L("제목 없음"), F.Body, lines: 1, semibold: topic.IsUnread),
                UI.H(4,
                    course != null ? UI.Dot(Palette.Course(course.Id), 6) : null,
                    UI.Secondary(string.Join(" · ", meta), F.Caption, 1)))),
            (topic.Attachments ?? new()).Count > 0 ? UI.Icon(Icons.Attach, brush: Theme.Secondary) : null).Pad(0, 6, 0, 6);
    }
}

public static class AnnouncementDetail
{
    public static PageView Create(DiscussionTopic topic, Course? course) =>
        new HtmlDetailView(
            topic.Title ?? L("공지"),
            string.Join(" · ", new[] { course?.CleanName, topic.AuthorName, Fmt.Date(topic.PostedAt) }.Where(s => s != null)),
            topic.Message ?? "",
            topic.HtmlUrl,
            topic.Attachments ?? new(),
            course?.CleanName);
}
