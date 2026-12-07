using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LMSView;

/// 기존 크롬 확장 프로그램(LMS 요약)의 팝업 화면을 그대로 옮긴 LearningX 할 일 목록.
public sealed class TodoPage : PageView
{
    public override string Title => L("할 일 (LearningX)");

    public TodoPage()
    {
        Content = new Reactive(Build);
    }

    private static bool Visible(LXItemType t) => t switch
    {
        LXItemType.Video => AppSettings.GetBool("todoFilterVideo"),
        LXItemType.Assignment => AppSettings.GetBool("todoFilterAssignment"),
        LXItemType.Quiz => AppSettings.GetBool("todoFilterQuiz"),
        _ => true
    };

    private static int CompareDue(DateTimeOffset? a, DateTimeOffset? b) => (a, b) switch
    {
        ({ } x, { } y) => x.CompareTo(y),
        (null, not null) => 1,
        (not null, null) => -1,
        _ => 0
    };

    /// 마감 빠른 순으로 정렬된 과목 그룹 (확장 프로그램과 같은 정렬)
    private List<(LXTodoGroup Group, List<LXTodoItem> Items)> Groups()
    {
        var list = App.LxActiveGroups.Select(g =>
        {
            var sorted = g.TodoList.ToList();
            sorted.Sort((a, b) => CompareDue(a.Due, b.Due));
            return (g, sorted);
        }).ToList();
        list.Sort((a, b) => CompareDue(a.sorted.FirstOrDefault()?.Due, b.sorted.FirstOrDefault()?.Due));
        return list.Select(x => (x.g, x.sorted)).ToList();
    }

    private UIElement Build()
    {
        if (!App.LxConnected) return LXConnectPrompt.Build();
        var stack = new StackPanel { Spacing = 16 };
        stack.Children.Add(ToolbarRow());
        if (App.LxError is { } err)
        {
            stack.Children.Add(new Border
            {
                Background = Theme.B(Palette.Red, 0.08),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10),
                Child = UI.Row(8, UI.Icon(Icons.Warning, Palette.Red), UI.Fill(UI.Colored(err, Palette.Red, F.Body)), UI.Btn(L("다시 로그인"), () => LXLoginWindow.Open()))
            });
        }
        stack.Children.Add(Summary());
        stack.Children.Add(Filters());
        if (App.LxLoading && App.LxTodos.Count == 0)
            stack.Children.Add(UI.Loading(L("데이터를 탐색 중입니다...")));
        else if (App.LxActiveGroups.Count == 0)
            stack.Children.Add(UI.H(8, UI.Icon(Icons.CompletedSolid, Palette.LxAssignment, 20), UI.Colored(L("현재 완료해야 할 과제나 영상이 없습니다."), Palette.LxAssignment, F.Title3))
                .With(h => { h.HorizontalAlignment = HorizontalAlignment.Center; h.Margin = new Thickness(40); }));
        else
        {
            foreach (var (group, items) in Groups())
            {
                var shown = items.Where(i => Visible(i.Kind)).ToList();
                if (shown.Count > 0) stack.Children.Add(TodoCourseGroup(group, shown));
            }
        }
        return UI.Scroll(stack);
    }

    private UIElement ToolbarRow()
    {
        UIElement? termPicker = null;
        if (App.LxTerms.Count > 0)
        {
            var combo = new ComboBox { MinWidth = 220, MaxWidth = 300 };
            foreach (var t in App.LxTerms) combo.Items.Add(new ComboBoxItem { Content = t.Name ?? L("학기 {0}", t.Id), Tag = t.Id });
            combo.SelectedIndex = App.LxTerms.FindIndex(t => t.Id == App.LxTermId);
            combo.SelectionChanged += (_, _) =>
            {
                if (combo.SelectedItem is ComboBoxItem { Tag: int id } && id != App.LxTermId)
                {
                    App.LxTermId = id;
                    _ = App.RefreshLearningX();
                }
            };
            termPicker = combo;
        }
        return UI.Row(8,
            termPicker,
            UI.Fill(null),
            App.LxLastRefresh is { } t2 ? UI.Secondary(L("조회: {0}", Fmt.TimeOnly(t2))) : null,
            UI.Btn(L("진도율 모두 조회"), () => _ = App.FetchAllProgress(), Icons.Chart, enabled: App.LxCount(LXItemType.Video) > 0),
            App.LxLoading ? UI.Spinner(16) : UI.Btn(L("새로고침"), () => _ = App.RefreshLearningX(), Icons.Refresh));
    }

    /// 동영상/과제/퀴즈 개수 타일
    /// 동영상/과제/퀴즈 개수 타일. 다른 통계 카드(StatTile)와 같은 모양이며, 0개면 아이콘만 회색으로.
    /// onTap 이 있으면 타일 전체가 버튼이 된다 (대시보드 → 할 일 화면).
    public static UIElement Summary(Action? onTap = null)
    {
        var app = AppState.Shared;
        var g = new Grid { ColumnSpacing = 12 };
        var col = 0;
        foreach (var type in LXItemTypeExt.Summary)
        {
            var n = app.LxCount(type);
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var tile = UI.StatTile(type.SummaryLabel(), n.ToString(), type.Icon(), n > 0 ? Palette.Lx(type) : Palette.LxInactive);
            FrameworkElement cell = onTap != null ? UI.LinkRow(tile, onTap, L("LearningX 할 일 보기")) : tile;
            Grid.SetColumn(cell, col++);
            g.Children.Add(cell);
        }
        return g;
    }

    private UIElement Filters()
    {
        CheckBox Box(string key, string label, LXItemType type)
        {
            var cb = new CheckBox
            {
                IsChecked = AppSettings.GetBool(key),
                Content = UI.H(6, UI.Icon(type.Icon(), Palette.Lx(type)), UI.Colored(label, Palette.Lx(type), F.Body)),
                MinWidth = 0,
            };
            cb.Click += (_, _) => { AppSettings.Set(key, cb.IsChecked == true); App.Notify(); };
            return cb;
        }
        return UI.H(18,
            Box("todoFilterVideo", L("영상"), LXItemType.Video),
            Box("todoFilterAssignment", L("과제"), LXItemType.Assignment),
            Box("todoFilterQuiz", L("퀴즈"), LXItemType.Quiz));
    }

    private UIElement TodoCourseGroup(LXTodoGroup group, List<LXTodoItem> items)
    {
        var header = UI.Row(8,
            group.CourseId.Int is { } id ? UI.Dot(Palette.Course(id), 10) : null,
            UI.Fill(UI.T(App.LxCourseName(group.CourseId), F.Headline, semibold: true, lines: 1)),
            UI.Secondary(L("{0}건", items.Count))).Pad(0, 0, 0, 8);
        return UI.Card(UI.V(0, header, UI.Separated(items.Select(i => TodoItemRow.Build(group.CourseId, i)))));
    }
}

public static class TodoItemRow
{
    public static UIElement Build(FlexibleID courseId, LXTodoItem item)
    {
        var app = AppState.Shared;
        var url = app.LxURL(item, courseId);
        var title = UI.LinkRow(UI.H(6,
            UI.Icon(item.Kind.Icon(), Palette.Lx(item.Kind)),
            UI.T(item.Kind.Label(), F.Body, bold: true, wrap: false),
            UI.T(item.DisplayTitle, F.Body),
            UI.Icon(Icons.OpenExternal, size: 11, brush: Theme.Secondary)).With(h => h.HorizontalAlignment = HorizontalAlignment.Left),
            () => Shell.Open(url), url);

        var due = item.Due is { } d
            ? UI.H(6, UI.Icon(Icons.Clock, size: 11, brush: Theme.Secondary), UI.Secondary(L("{0} 까지", Fmt.ShortDate(d))), Countdown.Text(d))
            : UI.H(6, UI.Icon(Icons.Clock, size: 11, brush: Theme.Secondary), UI.Secondary(L("마감일 없음")));

        UIElement? video = null;
        if (item.Kind == LXItemType.Video && item.TargetId is { } id)
        {
            if (courseId.Int is { } cid && app.Attendance.TryGetValue(cid, out var list) && list.FirstOrDefault(a => a.ItemId == id) is { IsVideo: true } att)
                video = new VideoActions(att, showProgress: true);
            else
                video = ProgressLine.Build(courseId, id);
        }
        return UI.V(6, title, due, video).Pad(0, 8, 0, 8);
    }
}
