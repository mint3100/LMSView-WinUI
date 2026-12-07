using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LMSView;

// MARK: - 파일

public sealed class FilesTab : ContentControl
{
    public sealed record Listing(List<CanvasFile> Files, List<Folder> Folders);

    private readonly Course _course;
    private string _search = "";
    private bool _sortByDate = true;
    private readonly HashSet<int> _busy = new();
    private (int Done, int Total)? _bulk;
    private string? _bulkError;
    private Listing? _listing;
    private readonly ContentControl _listHost = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch, IsTabStop = false };
    private readonly ContentControl _barHost = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, IsTabStop = false };

    public FilesTab(Course course)
    {
        _course = course;
        IsTabStop = false;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        Content = AsyncContent.Create($"files-{course.Id}", async () =>
        {
            var client = AppState.Shared.Client ?? throw new LMSException(LMSErrorKind.InvalidToken);
            var files = client.GetAll<CanvasFile>($"/api/v1/courses/{course.Id}/files");
            List<Folder> folders;
            try { folders = await client.GetAll<Folder>($"/api/v1/courses/{course.Id}/folders"); } catch { folders = new(); }
            return new Listing(await files, folders);
        }, listing =>
        {
            _listing = listing;
            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.Children.Add(_barHost);
            var div = UI.Divider();
            Grid.SetRow(div, 1);
            grid.Children.Add(div);
            Grid.SetRow(_listHost, 2);
            grid.Children.Add(_listHost);
            RenderBar();
            RenderList();
            return grid;
        });
    }

    private Dictionary<int, string> FolderNames() =>
        (_listing?.Folders ?? new()).GroupBy(f => f.Id).ToDictionary(g => g.Key, g => g.First().FullName ?? g.First().Name ?? "");

    private void RenderBar()
    {
        if (_listing is not { } listing) return;
        var box = new AutoSuggestBox { PlaceholderText = L("파일 검색"), QueryIcon = new SymbolIcon(Symbol.Find), Width = 220, Text = _search };
        box.TextChanged += (s, _) => { _search = s.Text.Trim(); RenderList(); };
        var folderRoot = FileLocations.CourseFolder(_course.CleanName);
        _barHost.Content = UI.V(4,
            UI.Row(10,
                UI.Segmented(new[] { (L("최근 수정순"), true), (L("이름순"), false) }, _sortByDate, v => { _sortByDate = v; RenderList(); }),
                UI.Secondary(L("{0}개 · {1}", listing.Files.Count, Fmt.Bytes(listing.Files.Sum(f => f.Size ?? 0)))),
                UI.Fill(null),
                _bulk is { } b ? new ProgressBar { Value = b.Done, Maximum = Math.Max(b.Total, 1), Width = 140 } : null,
                _bulk is { } b2 ? UI.T($"{b2.Done}/{b2.Total}", F.Caption) : null,
                box,
                UI.Btn(L("폴더 열기"), () => Shell.OpenFolder(folderRoot), Icons.Folder),
                UI.Btn(L("전체 다운로드"), () => _ = DownloadAll(), Icons.Download, enabled: _bulk == null && listing.Files.Count > 0)),
            _bulkError != null ? UI.Colored(_bulkError, Palette.Red) : null).Pad(16, 8, 16, 8);
    }

    private void RenderList()
    {
        if (_listing is not { } listing) return;
        if (listing.Files.Count == 0) { _listHost.Content = UI.Empty(L("파일이 없습니다"), Icons.Folder); return; }
        var names = FolderNames();
        var filtered = listing.Files.Where(f => _search.Length == 0 || f.Name.ContainsCI(_search)).ToList();
        filtered.Sort((a, b) => _sortByDate
            ? (b.UpdatedAt ?? DateTimeOffset.MinValue).CompareTo(a.UpdatedAt ?? DateTimeOffset.MinValue)
            : StringExt.NaturalCompare(a.Name, b.Name));
        _listHost.Content = CourseTabs.ListOf(filtered.Select(f => FileRow(f, f.FolderId is { } id && names.TryGetValue(id, out var n) ? n : null)));
    }

    private UIElement FileRow(CanvasFile file, string? folder)
    {
        var meta = string.Join(" · ", new[] { folder?.Replace("course files", L("파일")), Fmt.Bytes(file.Size), Fmt.Date(file.UpdatedAt) }.Where(s => s != null));
        UIElement actions = _busy.Contains(file.Id)
            ? UI.Spinner(16)
            : UI.H(4,
                UI.Btn(L("열기"), () => Run(file, () => FileActions.Open(file))),
                UI.Btn(null, () => Run(file, async () => { try { await FileActions.Save(file, _course.CleanName, folder); } catch (Exception e) { await Dialogs.Error(e); } }), Icons.Download, L("다운로드 폴더에 저장")));
        var row = UI.Row(10,
            UI.Icon(IconFor(file), brush: Theme.Secondary).With(i => i.Width = 20),
            UI.Fill(UI.V(2, UI.T(file.Name, F.Body, lines: 1), UI.Secondary(meta))),
            file.LockedForUser == true ? UI.Icon(Icons.Lock, brush: Theme.Secondary) : null,
            actions).Pad(0, 4, 0, 4);
        row.ContextFlyout = UI.Menu(
            (L("열기"), () => Run(file, () => FileActions.Open(file))),
            (L("다운로드 폴더에 저장"), () => Run(file, async () => { try { await FileActions.Save(file, _course.CleanName, folder); } catch (Exception e) { await Dialogs.Error(e); } })),
            (L("LMS에서 보기"), () => Shell.Open(AppState.Shared.WebURL($"/courses/{_course.Id}/files/{file.Id}"))));
        return row;
    }

    private async void Run(CanvasFile file, Func<Task> work)
    {
        _busy.Add(file.Id);
        RenderList();
        try { await work(); }
        finally
        {
            _busy.Remove(file.Id);
            RenderList();
        }
    }

    private static string IconFor(CanvasFile file)
    {
        var n = file.Name.ToLowerInvariant();
        if (n.EndsWith(".zip", StringComparison.Ordinal) || n.EndsWith(".7z", StringComparison.Ordinal) || n.EndsWith(".rar", StringComparison.Ordinal)) return Icons.Zip;
        if (file.MimeClass == "image") return Icons.Photo;
        if (file.MimeClass == "video") return Icons.Video;
        return Icons.Document;
    }

    /// 과목 파일 일괄 다운로드 (동시 4개)
    private async Task DownloadAll()
    {
        if (_listing is not { } listing) return;
        var names = FolderNames();
        var targets = listing.Files.Where(f => f.LockedForUser != true).ToList();
        _bulk = (0, targets.Count);
        _bulkError = null;
        RenderBar();
        var failed = 0;
        var courseName = _course.CleanName;
        using var gate = new SemaphoreSlim(4);
        var tasks = targets.Select(async f =>
        {
            await gate.WaitAsync();
            try
            {
                var folder = f.FolderId is { } id && names.TryGetValue(id, out var n) ? n : null;
                await FileActions.Save(f, courseName, folder, reveal: false);
            }
            catch { Interlocked.Increment(ref failed); }
            finally
            {
                gate.Release();
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (_bulk is { } b) _bulk = (b.Done + 1, b.Total);
                    RenderBar();
                });
            }
        }).ToList();
        await Task.WhenAll(tasks);
        _bulk = null;
        if (failed > 0) _bulkError = L("{0}개 파일을 받지 못했습니다.", failed);
        RenderBar();
        Shell.OpenFolder(FileLocations.CourseFolder(courseName));
    }
}

// MARK: - 과목 성적 + 예상 점수 계산기

public sealed class GradesTab : ContentControl
{
    private readonly Course _course;
    private readonly Dictionary<int, string> _whatIf = new();
    private List<AssignmentGroup> _groups = new();
    private readonly ContentControl _summaryHost = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, IsTabStop = false };
    private readonly Dictionary<int, TextBlock> _groupPercents = new();

    public GradesTab(Course course)
    {
        _course = course;
        IsTabStop = false;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        Content = AsyncContent.Create($"grades-{course.Id}",
            () => (AppState.Shared.Client ?? throw new LMSException(LMSErrorKind.InvalidToken)).GetAll<AssignmentGroup>(
                $"/api/v1/courses/{course.Id}/assignment_groups", LMSClient.Q(("include[]", "assignments"), ("include[]", "submission"))),
            groups =>
            {
                _groups = groups;
                return Build();
            });
    }

    private bool Weighted => _course.ApplyAssignmentGroupWeights == true;

    private Dictionary<int, double> Overrides() =>
        _whatIf.Where(p => double.TryParse(p.Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _))
               .ToDictionary(p => p.Key, p => double.Parse(p.Value, System.Globalization.CultureInfo.InvariantCulture));

    private UIElement Build()
    {
        var stack = new StackPanel { Spacing = 14 };
        stack.Children.Add(UI.V(6, UI.Card(_summaryHost),
            UI.Secondary(L("아직 채점되지 않은 과제에 예상 점수를 입력하면 최종 점수를 미리 계산합니다. (최저점 제외 규칙 등은 반영되지 않습니다)"))));
        _groupPercents.Clear();
        foreach (var g in _groups.OrderBy(g => g.Position ?? 0))
        {
            var pct = UI.T("", F.Callout, semibold: true, fg: Theme.Secondary);
            _groupPercents[g.Id] = pct;
            var header = UI.Row(6,
                UI.T(g.Name ?? L("그룹"), F.Callout, semibold: true, fg: Theme.Secondary),
                Weighted && g.GroupWeight is { } w ? UI.Secondary(L("· 비중 {0}%", Fmt.Score(w)), F.Callout) : null,
                UI.Fill(null),
                pct);
            var rows = (g.Assignments ?? new()).Select(GradeRow).ToList();
            stack.Children.Add(UI.V(6, header, rows.Count > 0 ? UI.Card(UI.Separated(rows), 10) : UI.Secondary(L("과제가 없습니다."))));
        }
        UpdateSummary();
        return UI.Scroll(stack, 16);
    }

    private void UpdateSummary()
    {
        var overrides = Overrides();
        var actual = GradeCalculator.Compute(_groups, Weighted, new Dictionary<int, double>());
        var simulated = GradeCalculator.Compute(_groups, Weighted, overrides);
        UIElement Box(string title, string value, string? sub, Windows.UI.Color? color = null) => UI.V(2,
            UI.Secondary(title),
            UI.T(value, F.Title, bold: true, fg: color is { } c ? Theme.B(c) : null),
            sub != null ? UI.Secondary(sub, F.Caption2) : null);
        var e = _course.StudentEnrollment;
        _summaryHost.Content = UI.Row(24,
            Box(L("LMS 현재 점수"), Fmt.Percent(e?.ComputedCurrentScore), e?.ComputedCurrentGrade),
            Box(L("직접 계산"), Fmt.Percent(actual.Total), Weighted ? L("그룹 가중치 적용") : L("총점 기준")),
            overrides.Count > 0 ? Box(L("예상 점수"), Fmt.Percent(simulated.Total), L("입력한 가정 점수 반영"), Palette.Purple) : null,
            overrides.Count > 0 ? UI.Btn(L("가정 점수 지우기"), () => { _whatIf.Clear(); Content = AsyncContent.Create($"grades-{_course.Id}", () => Task.FromResult(_groups), _ => Build()); }) : null,
            UI.Fill(null));
        foreach (var (id, tb) in _groupPercents) tb.Text = Fmt.Percent(simulated.GroupPercent(id));
    }

    private UIElement GradeRow(Assignment a)
    {
        var status = a.Status();
        UIElement trailing;
        if (a.IsGraded)
        {
            trailing = UI.T($"{Fmt.Score(a.Submission?.Score)} / {Fmt.Score(a.PointsPossible)}", F.Body).With(t => { t.Width = 110; t.TextAlignment = TextAlignment.Right; });
        }
        else if (a.OmitFromFinalGrade != true && (a.PointsPossible ?? 0) > 0)
        {
            var box = new TextBox { PlaceholderText = L("예상"), Width = 64, TextAlignment = TextAlignment.Right, Text = _whatIf.TryGetValue(a.Id, out var v) ? v : "" };
            box.TextChanged += (_, _) =>
            {
                var t = box.Text.Trim();
                if (t.Length == 0) _whatIf.Remove(a.Id); else _whatIf[a.Id] = t;
                UpdateSummary();
            };
            trailing = UI.H(4, box, UI.T($"/ {Fmt.Score(a.PointsPossible)}", F.Body)).With(h => { h.Width = 110; h.HorizontalAlignment = HorizontalAlignment.Right; });
        }
        else
        {
            trailing = UI.T("-", F.Body).With(t => { t.Width = 110; t.TextAlignment = TextAlignment.Right; });
        }
        return UI.Row(10,
            UI.Fill(UI.V(2, UI.T(a.Title, F.Body, lines: 1), UI.Secondary(a.DueAt is { } d ? L("마감 {0}", Fmt.Date(d)) : L("마감일 없음")))),
            UI.Badge(status.Label(), Palette.Of(status)),
            trailing).Pad(0, 4, 0, 4);
    }
}
