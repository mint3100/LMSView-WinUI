using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace LMSView;

// MARK: - 캘린더

public sealed class CalendarPage : PageView
{
    public sealed record Entry(string Id, string Title, DateTimeOffset Date, DateTimeOffset? End, bool AllDay, int? CourseId,
                               string CourseName, string Kind, string Glyph, Windows.UI.Color Color, string? Location, string? Url);

    private int _rangeDays = 30;
    private bool _includePast;
    private readonly ContentControl _host = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch, IsTabStop = false };

    public override string Title => L("캘린더");

    public CalendarPage()
    {
        Content = _host;
        Reload();
    }

    public override IEnumerable<UIElement> ToolbarItems()
    {
        yield return UI.Segmented(new[] { (L("1주"), 7), (L("2주"), 14), (L("1개월"), 30), (L("3개월"), 90) }, _rangeDays, v => { _rangeDays = v; Reload(); });
        var past = new CheckBox { Content = L("지난 일정"), IsChecked = _includePast, MinWidth = 0 };
        past.Click += (_, _) => { _includePast = past.IsChecked == true; Reload(); };
        yield return past;
        var export = UI.IconBtn(Icons.Share, L("내보내기"), () => { });
        var menu = new MenuFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedRight };
        var ics = new MenuFlyoutItem { Text = L("다가오는 마감을 .ics 파일로 내보내기") };
        ics.Click += async (_, _) => { if (LMSView.App.Current?.MainWindow is { } w) await IcsSave.Save(w, App.UpcomingDeadlines); };
        var sub = new MenuFlyoutItem { Text = L("캘린더 앱에 LMS 캘린더 구독하기 (webcal)"), IsEnabled = App.Profile?.Calendar?.Ics != null };
        sub.Click += (_, _) => Subscribe();
        var copy = new MenuFlyoutItem { Text = L("구독 주소 복사 (Outlook·Google 캘린더용)"), IsEnabled = App.Profile?.Calendar?.Ics != null };
        copy.Click += (_, _) => { if (App.Profile?.Calendar?.Ics is { } u) Dialogs.CopyText(u); };
        menu.Items.Add(ics);
        menu.Items.Add(sub);
        menu.Items.Add(copy);
        export.Flyout = menu;
        yield return export;
    }

    private void Reload()
    {
        _host.Content = AsyncContent.Create($"cal-{_rangeDays}-{_includePast}-{App.LxTodoCount}", LoadEntries, entries =>
        {
            if (entries.Count == 0) return UI.Empty(L("일정이 없습니다"), Icons.Calendar);
            var byDay = entries.GroupBy(e => e.Date.ToLocalTime().Date).OrderBy(g => g.Key);
            var today = DateTime.Today;
            return CourseTabs.Sections(byDay.Select(g => (
                (UIElement)UI.H(8,
                    UI.T(Fmt.DayHeader(new DateTimeOffset(g.Key)), F.Callout, semibold: true, fg: Theme.Secondary),
                    g.Key == today ? UI.Badge(L("오늘"), Palette.Red) : null,
                    g.Key == today.AddDays(1) ? UI.Badge(L("내일"), Palette.Orange) : null),
                g.OrderBy(e => e.Date).Select(Row))));
        });
    }

    private UIElement Row(Entry e)
    {
        var time = UI.T(e.AllDay ? L("종일") : Fmt.TimeOnly(e.Date), F.Callout, fg: Theme.Secondary).With(t => t.Width = 44);
        var meta = string.Join(" · ", new[] { e.Kind, e.CourseName, e.Location }.Where(s => !string.IsNullOrEmpty(s)));
        var row = UI.Row(10,
            time,
            new Border { Width = 4, Height = 30, CornerRadius = new CornerRadius(2), Background = Theme.B(e.CourseId is { } id ? Palette.Course(id) : Palette.Gray) },
            UI.Icon(e.Glyph, e.Color),
            UI.Fill(UI.V(1, UI.T(e.Title, F.Body, lines: 1), UI.Secondary(meta))),
            e.Date > DateTimeOffset.Now ? UI.DDayBadge(e.Date) : null).Pad(0, 4, 0, 4);
        return UI.LinkRow(row, () => Shell.Open(e.Url), e.Url);
    }

    private void Subscribe()
    {
        if (App.Profile?.Calendar?.Ics is not { } ics || !Uri.TryCreate(ics, UriKind.Absolute, out var u)) return;
        Shell.Open(new UriBuilder(u) { Scheme = "webcal", Port = -1 }.Uri.AbsoluteUri);
    }

    private async Task<List<Entry>> LoadEntries()
    {
        var client = App.Client ?? throw new LMSException(LMSErrorKind.InvalidToken);
        var now = DateTimeOffset.Now;
        var start = _includePast ? now.AddDays(-_rangeDays) : new DateTimeOffset(DateTime.Today);
        var end = now.AddDays(_rangeDays);
        var codes = App.Courses.Select(c => $"course_{c.Id}").ToList();
        if (App.Profile?.Id is { } pid) codes.Add($"user_{pid}");

        var tasks = new List<Task<List<CalendarEventItem>>>();
        foreach (var chunk in codes.Chunk(10))
        {
            foreach (var type in new[] { "event", "assignment" })
            {
                var q = chunk.Select(c => ("context_codes[]", c)).ToList();
                q.Add(("type", type));
                q.Add(("start_date", Fmt.IsoString(start)));
                q.Add(("end_date", Fmt.IsoString(end)));
                tasks.Add(client.GetAll<CalendarEventItem>("/api/v1/calendar_events", q, maxPages: 10));
            }
        }
        var events = (await Task.WhenAll(tasks)).SelectMany(x => x).ToList();

        var entries = new List<Entry>();
        foreach (var ev in events)
        {
            if ((ev.StartAt ?? ev.Assignment?.DueAt) is not { } date) continue;
            var course = App.Course(ev.CourseId);
            var isAssignment = ev.Type == "assignment";
            entries.Add(new Entry($"cal.{ev.Id.Value}", ev.Title ?? L("일정"), date, ev.EndAt, ev.AllDay ?? false, course?.Id,
                course?.CleanName ?? L("개인 일정"), isAssignment ? L("과제 마감") : L("일정"), isAssignment ? Icons.Document : Icons.Calendar,
                isAssignment ? Palette.LxAssignment : Palette.Blue, ev.LocationName, ev.HtmlUrl));
        }
        // LearningX 할 일(동영상 등)도 함께 표시
        var seen = entries.Select(e => $"{e.CourseId ?? 0}|{e.Title}").ToHashSet();
        foreach (var d in App.LxDeadlines.Where(d => d.Due >= start && d.Due <= end && !seen.Contains($"{d.CourseId}|{d.Title}")))
        {
            if (d.LearningXType is { } t)
                entries.Add(new Entry(d.Id, d.Title, d.Due, null, false, d.CourseId, d.CourseName, L("{0} 마감", t.Label()), t.Icon(), Palette.Lx(t), null, d.Url));
        }
        return entries.GroupBy(e => e.Id).Select(g => g.Last()).ToList();
    }
}

// MARK: - 받은 편지함

public sealed class InboxPage : PageView
{
    private string _scope = "";
    private readonly ContentControl _host = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch, IsTabStop = false };

    public override string Title => L("받은 편지함");

    public InboxPage()
    {
        Content = _host;
        Reload();
    }

    public override IEnumerable<UIElement> ToolbarItems()
    {
        yield return UI.Segmented(new[] { (L("전체"), ""), (L("안 읽음"), "unread"), (L("별표"), "starred"), (L("보낸 메시지"), "sent") }, _scope, v => { _scope = v; Reload(); });
    }

    private void Reload()
    {
        _host.Content = AsyncContent.Create($"inbox-{_scope}", () =>
        {
            var client = App.Client ?? throw new LMSException(LMSErrorKind.InvalidToken);
            var q = new List<(string, string)>();
            if (_scope.Length > 0) q.Add(("scope", _scope));
            return client.GetAll<Conversation>("/api/v1/conversations", q, maxPages: 3);
        }, list => list.Count == 0
            ? UI.Empty(L("메시지가 없습니다"), Icons.Mail)
            : CourseTabs.ListOf(list.Select(c => (UIElement)UI.LinkRow(Row(c), () => Navigator.Push(new ConversationDetailView(c))))));
    }

    private static UIElement Row(Conversation c)
    {
        var names = string.Join(", ", (c.Participants ?? new()).Select(p => p.Name).Where(n => n != null).Take(3));
        return UI.Row(10,
            UI.Dot(c.IsUnread ? Palette.Blue : Microsoft.UI.Colors.Transparent, 7).With(d => { d.VerticalAlignment = VerticalAlignment.Top; d.Margin = new Thickness(0, 7, 0, 0); }),
            UI.Fill(UI.V(2,
                UI.Row(8, UI.Fill(UI.T(names, F.Body, lines: 1, semibold: c.IsUnread)), UI.Secondary(c.LastMessageAt is { } t ? Fmt.Relative(t) : "")),
                UI.T(string.IsNullOrEmpty(c.Subject) ? L("(제목 없음)") : c.Subject, F.Body, lines: 1),
                UI.Secondary(c.LastMessage ?? "", F.Caption, 2),
                c.ContextName != null ? UI.T(c.ContextName, F.Caption2, fg: Theme.Tertiary) : null)),
            c.Starred == true ? UI.Icon(Icons.Star, Palette.Yellow) : null).Pad(0, 4, 0, 4);
    }
}

public sealed class ConversationDetailView : PageView
{
    private readonly Conversation _conversation;
    private readonly ContentControl _host = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch, IsTabStop = false };
    private int _refresh;

    public override string Title => string.IsNullOrEmpty(_conversation.Subject) ? L("(제목 없음)") : _conversation.Subject;

    public ConversationDetailView(Conversation conversation)
    {
        _conversation = conversation;
        Content = _host;
        Reload();
    }

    private void Reload()
    {
        _host.Content = AsyncContent.Create($"conv-{_conversation.Id}-{_refresh}",
            () => (App.Client ?? throw new LMSException(LMSErrorKind.InvalidToken)).Get<Conversation>($"/api/v1/conversations/{_conversation.Id}"),
            full => new HtmlDetailView(
                string.IsNullOrEmpty(full.Subject) ? L("(제목 없음)") : full.Subject,
                string.Join(" · ", new[] { string.Join(", ", (full.Participants ?? new()).Select(p => p.Name).Where(n => n != null)), full.ContextName }.Where(s => !string.IsNullOrEmpty(s))),
                Compose(full),
                App.WebURL("/conversations"),
                (full.Messages ?? new()).SelectMany(m => m.Attachments ?? new()).ToList(),
                footer: ReplyBar()));
    }

    private static string Compose(Conversation c)
    {
        var names = (c.Participants ?? new()).GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.First().Name ?? "");
        return string.Concat((c.Messages ?? new()).OrderBy(m => m.CreatedAt ?? DateTimeOffset.MinValue).Select(m =>
        {
            var body = (m.Body ?? "").HtmlEscaped().Replace("\n", "<br>");
            var who = names.TryGetValue(m.AuthorId ?? -1, out var n) ? n : "?";
            return $"<div class='entry'><div class='meta'><b>{who.HtmlEscaped()}</b> · {Fmt.Date(m.CreatedAt)}</div>{body}</div>";
        }));
    }

    private UIElement ReplyBar()
    {
        var box = new TextBox { PlaceholderText = L("답장 쓰기…"), AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MaxHeight = 120 };
        var error = UI.Colored("", Palette.Red);
        error.Visibility = Visibility.Collapsed;
        Button? send = null;
        send = UI.Btn(L("보내기"), async () =>
        {
            if (App.Client is not { } client || box.Text.Trim().Length == 0) return;
            send!.IsEnabled = false;
            error.Visibility = Visibility.Collapsed;
            try
            {
                await client.Post<Conversation>($"/api/v1/conversations/{_conversation.Id}/add_message", new[] { ("body", box.Text) });
                box.Text = "";
                _refresh++;
                Reload();
            }
            catch (Exception e)
            {
                error.Text = e.Message;
                error.Visibility = Visibility.Visible;
            }
            send.IsEnabled = true;
        }, Icons.Send, accent: true);
        send.VerticalAlignment = VerticalAlignment.Bottom;
        return UI.V(0, UI.Divider(), UI.Row(8, UI.Fill(box), send).Pad(12, 12, 12, 8), error.Pad(12, 0, 12, 8));
    }
}

// MARK: - 전체 성적

public sealed class GradesOverviewPage : PageView
{
    public override string Title => L("성적");

    public GradesOverviewPage()
    {
        Content = new Reactive(Build);
    }

    private UIElement Build()
    {
        var rows = App.Courses.Select(c =>
        {
            var e = c.StudentEnrollment;
            var graded = App.AssignmentsFor(c.Id).Count(a => a.Status() == SubmissionStatus.Graded);
            var score = UI.T(e?.ComputedCurrentGrade ?? Fmt.Percent(e?.ComputedCurrentScore), F.Title3, bold: true).With(t => { t.Width = 80; t.TextAlignment = TextAlignment.Right; });
            var row = UI.Row(10,
                UI.Dot(Palette.Course(c.Id), 10),
                UI.Fill(UI.V(0, UI.T(c.CleanName, F.Body, lines: 1), UI.Secondary(c.Term?.Name ?? ""))),
                UI.Secondary(L("채점 {0}건", graded)),
                e?.ComputedCurrentScore is { } s ? new ProgressBar { Value = Math.Min(s, 100), Maximum = 100, Width = 120 } : null,
                score).Pad(0, 6, 0, 6);
            return (UIElement)UI.LinkRow(row, () => Navigator.Select(SidebarItem.Course(c.Id)));
        }).ToList();
        return UI.Scroll(UI.V(8,
            UI.Card(UI.Separated(rows), 10),
            UI.Secondary(L("LMS가 계산한 현재 점수입니다. 교수자가 성적을 숨긴 과목은 표시되지 않습니다. 과목을 누르면 과제별 점수와 예상 점수 계산기를 볼 수 있습니다."))));
    }
}

// MARK: - 디버그 로그

public sealed class DebugLogPage : PageView
{
    public override string Title => L("디버그 로그");

    public DebugLogPage()
    {
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Content = new Reactive(() =>
        {
            var entries = DebugLog.Entries;
            if (entries.Count == 0) return UI.Empty(L("로그가 없습니다"), Icons.Bug, L("새로고침하면 통신 기록이 여기에 쌓입니다."));
            var stack = new StackPanel { Spacing = 2, Margin = new Thickness(16) };
            foreach (var e in entries.TakeLast(800))
            {
                stack.Children.Add(UI.Row(8,
                    UI.T(Fmt.TimeOnly(e.Date), F.Caption, fg: Theme.Secondary, mono: true).With(t => t.VerticalAlignment = VerticalAlignment.Top),
                    UI.Fill(UI.T(e.Message, F.Caption, fg: e.Level == LogLevel.Error ? Theme.B(Palette.Red) : null, select: true, mono: true))));
            }
            scroll.Content = stack;
            scroll.UpdateLayout();
            scroll.ChangeView(null, scroll.ScrollableHeight, null, true);
            return scroll;
        }, log: true);
    }

    public override IEnumerable<UIElement> ToolbarItems()
    {
        yield return UI.IconBtn(Icons.Copy, L("로그 복사"), () => Dialogs.CopyText(DebugLog.Text));
        yield return UI.IconBtn(Icons.Remove, L("로그 지우기"), DebugLog.Clear);
        yield return UI.IconBtn(Icons.Folder, L("응답 원문 폴더 열기"), () => Shell.OpenFolder(LMSClient.DumpDirectory));
    }
}
