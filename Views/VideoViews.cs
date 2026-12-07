using System.Net;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Web.WebView2.Core;
using Windows.Storage.Streams;

namespace LMSView;

// MARK: - 동영상 진도율 캡슐 (확장 프로그램의 '진도율 조회'). 누르면 조회/새로고침.

public static class ProgressLine
{
    public static UIElement Build(FlexibleID courseId, string itemId)
    {
        var app = AppState.Shared;
        void Refresh() => _ = app.FetchProgress(courseId, itemId);
        app.LxProgress.TryGetValue(AppState.ProgressKey(courseId, itemId), out var state);
        switch (state)
        {
            case null:
                return UI.Pill(L("진도율"), Palette.Secondary, Refresh, Icons.Chart, tooltip: L("동영상 진도율 조회"));
            case LXProgressState.Loading:
                return UI.PillLabel(Palette.Secondary, UI.Spinner(11), UI.PillText(L("조회 중"), Palette.Secondary));
            case LXProgressState.Loaded { Value: var p }:
                var tint = p.Completed ? Palette.LxAssignment : Palette.LxQuiz;
                var leading = p.Completed ? (UIElement)UI.Icon(Icons.CompletedSolid, tint, 11) : UI.Ring(p.Percent / 100.0, tint);
                return UI.Pill(L("{0}%  {1}/{2}분", p.Percent, (int)(p.Progress / 60), (int)(p.Duration / 60)), tint, Refresh,
                    leading: leading, tooltip: p.Completed ? L("시청 완료 · 눌러서 새로고침") : L("시청 중 · 눌러서 새로고침"));
            case LXProgressState.Failed { Message: var msg }:
                return UI.Pill(L("진도율 조회 실패"), Palette.Red, Refresh, Icons.ErrorBadge, tooltip: msg);
            default:
                return new Border();
        }
    }
}

// MARK: - 영상 버튼 묶음 (출석/할 일/강의 영상 화면에서 사용)

/// [진도율] | [▶ 재생] [배속 재생] [↓ 다운로드] 를 한 줄의 캡슐 버튼으로 보여준다.
public sealed class VideoActions : ContentControl
{
    private readonly AttendanceItem _item;
    private readonly bool _showProgress;
    private bool _resolving;
    private string? _error;

    public VideoActions(AttendanceItem item, bool showProgress = false)
    {
        _item = item;
        _showProgress = showProgress;
        IsTabStop = false;
        HorizontalAlignment = HorizontalAlignment.Left;
        Content = new Reactive(Build, downloads: true);
    }

    private string CourseName => AppState.Shared.AttendanceCourseName(_item.CourseId);

    private UIElement Build()
    {
        var items = new List<UIElement?>();
        if (_showProgress)
        {
            items.Add(ProgressLine.Build(new FlexibleID(_item.CourseId.ToString()), _item.ItemId));
            items.Add(UI.VDivider());
        }
        items.Add(UI.Pill(L("재생"), Palette.LxVideo, PlayOfficial, Icons.Play, filled: true, tooltip: L("LMS 공식 플레이어로 재생 — 진도와 출석이 기록됩니다")));
        items.Add(_resolving
            ? UI.PillLabel(Palette.Indigo, UI.Spinner(11), UI.PillText(L("배속 재생"), Palette.Indigo))
            : UI.Pill(L("배속 재생"), Palette.Indigo, () => _ = PlayQuick(), Icons.Speed, tooltip: L("앱 플레이어로 재생 (0.75~2배속) — 출석에는 반영되지 않습니다")));
        items.AddRange(DownloadControl());
        if (_error != null) items.Add(UI.H(4, UI.Icon(Icons.Warning, Palette.Red, 11), UI.Colored(_error, Palette.Red, F.Caption, lines: 1)).Tip(_error));
        return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { } }.With(s => { foreach (var i in items) if (i != null) s.Children.Add(i); });
    }

    private IEnumerable<UIElement> DownloadControl()
    {
        var dl = VideoDownloads.Shared;
        var existing = dl.ExistingFiles(_item, CourseName);
        switch (dl.JobFor(_item)?.State)
        {
            case DownloadState.Resolving:
                yield return UI.PillLabel(Palette.Blue, UI.Spinner(11), UI.PillText(L("준비 중"), Palette.Blue));
                break;
            case DownloadState.Downloading d:
                var fraction = d.Total > 0 ? (double)d.Received / d.Total : 0;
                yield return UI.Pill($"{(d.Parts > 1 ? $"{d.Part}/{d.Parts} · " : "")}{(int)(fraction * 100)}%", Palette.Blue, () => dl.Cancel(_item.Id),
                    Icons.Cancel, leading: UI.Ring(fraction, Palette.Blue),
                    tooltip: L("다운로드 중 {0} / {1} — 누르면 취소", Fmt.Bytes(d.Received), Fmt.Bytes(d.Total)));
                break;
            case DownloadState.Failed f:
                yield return UI.Pill(L("다시 받기"), Palette.Red, () => _ = RequestDownload(), Icons.Refresh, tooltip: f.Message);
                break;
            default:
                if (existing.Count > 0)
                {
                    var saved = UI.Pill(L("저장됨"), Palette.LxAssignment, () => App.Current?.OpenVideo(new VideoTarget(_item.Title, existing, null)),
                        Icons.CompletedSolid, tooltip: L("저장된 파일로 재생"));
                    saved.ContextFlyout = UI.Menu((L("탐색기에서 보기"), () => Shell.Reveal(existing[0])), (L("다시 다운로드"), () => _ = RequestDownload(force: true)));
                    yield return saved;
                    yield return UI.Pill(null, Palette.Secondary, () => Shell.Reveal(existing[0]), Icons.Folder, tooltip: L("탐색기에서 보기"));
                }
                else
                {
                    yield return UI.Pill(_item.FileSize is { } s ? Fmt.Bytes((long)s) : L("다운로드"), Palette.Secondary, () => _ = RequestDownload(), Icons.Download, tooltip: L("다운로드"));
                }
                break;
        }
    }

    private async Task RequestDownload(bool force = false)
    {
        _error = null;
        if (!await Dialogs.AcceptVideoNotice()) return;
        VideoDownloads.Shared.Start(_item, CourseName);
    }

    private void PlayOfficial()
    {
        if (AppState.Shared.AttendanceURL(_item) is not { } url) return;
        App.Current?.OpenLecture(new LectureTarget(_item.Title, url, _item.CourseId, _item.ItemId));
    }

    private async Task PlayQuick()
    {
        _error = null;
        var existing = VideoDownloads.Shared.ExistingFiles(_item, CourseName);
        if (existing.Count > 0)
        {
            App.Current?.OpenVideo(new VideoTarget(_item.Title, existing, null));
            return;
        }
        _resolving = true;
        (Content as Reactive)?.Rebuild();
        try
        {
            var media = await VideoService.Resolve(_item);
            App.Current?.OpenVideo(new VideoTarget(_item.Title, media.Urls.Select(u => u.AbsoluteUri).ToList(), media.Referer));
        }
        catch (Exception e)
        {
            _error = e.Message;
        }
        _resolving = false;
        (Content as Reactive)?.Rebuild();
    }
}

// MARK: - 공식 플레이어 창 (LMS 페이지)

public sealed class LecturePlayerWindow : Window
{
    private readonly LectureTarget _target;
    private readonly WebView2 _web = new();

    public LecturePlayerWindow(LectureTarget target)
    {
        _target = target;
        Title = target.Title;
        WindowHelper.Prepare(this);
        WindowHelper.Size(this, 1180, 780);
        var grid = ThemeManager.SurfaceGrid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var courseId = new FlexibleID(target.CourseId.ToString());
        var bar = UI.V(0,
            UI.Row(8,
                UI.Icon(Icons.CompletedSolid, Palette.LxAssignment),
                UI.Fill(UI.T(L("LMS 공식 플레이어 — 시청 진도와 출석이 LMS에 기록됩니다."), F.Callout, lines: 1)),
                new Reactive(() => ProgressLine.Build(courseId, target.ItemId)),
                UI.Btn(L("브라우저에서 열기"), () => Shell.Open(target.Url), Icons.Globe)).Pad(12, 8, 12, 8),
            UI.Divider());
        grid.Children.Add(bar);
        Grid.SetRow(_web, 1);
        grid.Children.Add(_web);
        Content = grid;

        Closed += (_, _) =>
        {
            // 창을 닫으면 진도율·출석 상태를 다시 읽어온다.
            try { _web.Close(); } catch { }
            var app = AppState.Shared;
            _ = Task.WhenAll(app.FetchProgress(courseId, target.ItemId), app.RefreshLearningX());
        };
        var started = false;
        _web.Loaded += async (_, _) =>
        {
            if (started) return;
            started = true;
            await Init();
        };
    }

    private async Task Init()
    {
        try
        {
            var core = await WebViewHost.Init(_web);
            core.Settings.UserAgent = WebViewHost.UserAgent;
            core.Settings.IsStatusBarEnabled = false;
            core.NewWindowRequested += (_, e) => { e.Handled = true; core.Navigate(e.Uri); };
            core.ContainsFullScreenElementChanged += (_, _) =>
                AppWindow.SetPresenter(core.ContainsFullScreenElement ? AppWindowPresenterKind.FullScreen : AppWindowPresenterKind.Default);
            core.Navigate(_target.Url);
        }
        catch (Exception e)
        {
            Content = UI.Empty(L("플레이어를 열지 못했습니다"), Icons.Warning, L("Microsoft Edge WebView2 런타임이 필요합니다.\n") + e.Message,
                UI.Btn(L("브라우저에서 열기"), () => Shell.Open(_target.Url)));
        }
    }
}

// MARK: - 앱 플레이어 창 (빠른 재생 / 저장된 파일)

/// 내장 브라우저의 HTML5 플레이어로 재생한다. (0.75~2배속, 전체 화면, PIP)
/// 스트리밍은 영상 서버가 요구하는 Referer 를 맞추기 위해 플레이어 페이지를 서버 주소에서 제공하는 것처럼 꾸민다.
public sealed class QuickPlayerWindow : Window
{
    private const string LocalHost = "lmsview-media.local";
    private const string PlayerPath = "__lmsview_player.html";
    private readonly VideoTarget _target;
    private readonly WebView2 _web = new();
    private int _part;

    public QuickPlayerWindow(VideoTarget target)
    {
        _target = target;
        Title = target.Title;
        WindowHelper.Prepare(this);
        WindowHelper.Size(this, 1080, 660);

        var grid = new Grid { Background = new SolidColorBrush(Microsoft.UI.Colors.Black) };
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var parts = target.Urls.Count > 1
            ? UI.Segmented(target.Urls.Select((_, i) => (L("파트 {0}", i + 1), i)).ToList(), 0, i => { _part = i; Load(); })
            : null;
        var bar = ThemeManager.SurfaceBorder();
        bar.Child = UI.V(0,
            UI.Row(8,
                target.IsLocal ? UI.Icon(Icons.HardDrive, brush: Theme.Secondary) : UI.Icon(Icons.Warning, Palette.Orange),
                UI.Fill(UI.T(target.IsLocal ? L("저장된 파일 재생") : L("빠른 재생 — 출석에 반영되지 않습니다."), F.Callout, lines: 1)),
                parts).Pad(12, 8, 12, 8),
            UI.Divider());
        grid.Children.Add(bar);
        Grid.SetRow(_web, 1);
        grid.Children.Add(_web);
        Content = grid;
        Closed += (_, _) => { try { _web.Close(); } catch { } };
        var started = false;
        _web.Loaded += async (_, _) =>
        {
            if (started) return;
            started = true;
            await Init();
        };
    }

    private async Task Init()
    {
        if (_target.Urls.Count == 0)
        {
            Content = UI.Empty(L("재생할 영상이 없습니다"), Icons.Video);
            return;
        }
        try
        {
            var core = await WebViewHost.Init(_web);
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.ContainsFullScreenElementChanged += (_, _) =>
                AppWindow.SetPresenter(core.ContainsFullScreenElement ? AppWindowPresenterKind.FullScreen : AppWindowPresenterKind.Default);
            if (_target.IsLocal)
            {
                var folder = Path.GetDirectoryName(_target.Urls[0])!;
                core.SetVirtualHostNameToFolderMapping(LocalHost, folder, CoreWebView2HostResourceAccessKind.Allow);
            }
            else if (_target.Referer is { } referer)
            {
                core.AddWebResourceRequestedFilter(referer + PlayerPath + "*", CoreWebView2WebResourceContext.All);
                core.WebResourceRequested += OnPlayerRequest;
            }
            Load();
        }
        catch (Exception e)
        {
            Content = UI.Empty(L("플레이어를 열지 못했습니다"), Icons.Warning, L("Microsoft Edge WebView2 런타임이 필요합니다.\n") + e.Message);
        }
    }

    private string CurrentSource()
    {
        var url = _target.Urls[Math.Min(_part, _target.Urls.Count - 1)];
        return _target.IsLocal ? $"https://{LocalHost}/{Uri.EscapeDataString(Path.GetFileName(url))}" : url;
    }

    private void Load()
    {
        if (_web.CoreWebView2 is not { } core) return;
        if (_target.IsLocal || _target.Referer == null) core.NavigateToString(PlayerHtml(CurrentSource()));
        else core.Navigate(_target.Referer + PlayerPath + "?part=" + _part);
    }

    private void OnPlayerRequest(CoreWebView2 sender, CoreWebView2WebResourceRequestedEventArgs args)
    {
        var html = PlayerHtml(CurrentSource());
        var stream = new InMemoryRandomAccessStream();
        var writer = new DataWriter(stream.GetOutputStreamAt(0));
        writer.WriteString(html);
        var deferral = args.GetDeferral();
        _ = Finish();
        async Task Finish()
        {
            try
            {
                await writer.StoreAsync();
                await writer.FlushAsync();
                writer.DetachStream();
                writer.Dispose();
                stream.Seek(0);
                args.Response = sender.Environment.CreateWebResourceResponse(stream, 200, "OK", "Content-Type: text/html; charset=utf-8");
            }
            finally { deferral.Complete(); }
        }
    }

    private string PlayerHtml(string src) => $$"""
        <!doctype html><html><head><meta charset="utf-8"><title>{{WebUtility.HtmlEncode(_target.Title)}}</title>
        <style>
          html, body { margin: 0; height: 100%; background: #000; overflow: hidden; font-family: "Segoe UI", "Malgun Gothic", sans-serif; }
          video { width: 100%; height: 100%; background: #000; outline: none; }
          #speed { position: absolute; top: 12px; right: 12px; display: flex; gap: 4px; opacity: 0; transition: opacity .2s; }
          body:hover #speed { opacity: 1; }
          #speed button { background: rgba(30,30,30,.75); color: #fff; border: 1px solid rgba(255,255,255,.25); border-radius: 12px;
                          padding: 3px 10px; font-size: 12px; cursor: pointer; }
          #speed button.on { background: #18A2C1; border-color: #18A2C1; }
          #msg { position: absolute; inset: 0; display: none; align-items: center; justify-content: center; color: #ddd; text-align: center; padding: 24px; }
        </style></head><body>
        <video id="v" src="{{WebUtility.HtmlEncode(src)}}" controls autoplay playsinline></video>
        <div id="speed"></div>
        <div id="msg"></div>
        <script>
          const v = document.getElementById('v');
          const box = document.getElementById('speed');
          const speeds = [0.75, 1, 1.25, 1.5, 1.75, 2];
          function render() {
            box.innerHTML = '';
            for (const s of speeds) {
              const b = document.createElement('button');
              b.textContent = s + 'x';
              if (Math.abs(v.playbackRate - s) < 0.01) b.className = 'on';
              b.onclick = () => { v.playbackRate = s; render(); };
              box.appendChild(b);
            }
          }
          v.addEventListener('ratechange', render);
          v.addEventListener('error', () => {
            const m = document.getElementById('msg');
            m.style.display = 'flex';
            m.textContent = '영상을 재생하지 못했습니다. 다운로드한 뒤 재생하거나 LMS 공식 플레이어를 이용하세요.';
          });
          document.addEventListener('keydown', e => {
            if (e.key === ' ' ) { e.preventDefault(); v.paused ? v.play() : v.pause(); }
            else if (e.key === 'ArrowRight') v.currentTime += 5;
            else if (e.key === 'ArrowLeft') v.currentTime -= 5;
            else if (e.key === ']') { v.playbackRate = Math.min(2, v.playbackRate + 0.25); }
            else if (e.key === '[') { v.playbackRate = Math.max(0.75, v.playbackRate - 0.25); }
            else if (e.key === 'f') { document.fullscreenElement ? document.exitFullscreen() : v.requestFullscreen(); }
          });
          render();
        </script></body></html>
        """;
}

// MARK: - 강의 영상 라이브러리 (출석이 끝난 영상 포함 전체)

public sealed class VideoLibraryPage : PageView
{
    private string _search = "";
    private int _filter; // 0 전체, 1 저장 안 됨, 2 저장됨
    private readonly Reactive _body;

    public override string Title => L("강의 영상");

    public VideoLibraryPage()
    {
        _body = new Reactive(Build);
        Content = _body;
    }

    public override IEnumerable<UIElement> ToolbarItems()
    {
        var box = new AutoSuggestBox { PlaceholderText = L("강의 제목·과목 검색"), Width = 220, QueryIcon = new SymbolIcon(Symbol.Find) };
        box.TextChanged += (s, _) => { _search = s.Text.Trim(); _body.Rebuild(); };
        yield return box;
        yield return UI.Segmented(new[] { (L("전체"), 0), (L("저장 안 됨"), 1), (L("저장됨"), 2) }, _filter, v => { _filter = v; _body.Rebuild(); });
        yield return UI.IconBtn(Icons.Folder, L("다운로드 폴더 열기"), () => Shell.OpenFolder(FileLocations.DownloadsRoot));
    }

    private List<int> CourseIds() => App.Attendance.Where(p => p.Value.Any(i => i.IsVideo)).Select(p => p.Key)
        .OrderBy(App.AttendanceCourseName, StringComparer.CurrentCulture).ToList();

    private List<AttendanceItem> Videos(int cid)
    {
        var name = App.AttendanceCourseName(cid);
        var dl = VideoDownloads.Shared;
        return App.AttendanceItems(cid).Where(item =>
        {
            if (!item.IsVideo || item.Status().Kind == AttendanceKind.Upcoming) return false;
            if (_search.Length > 0 && !item.Title.ContainsCI(_search) && !name.ContainsCI(_search)) return false;
            return _filter switch
            {
                1 => dl.ExistingFiles(item, name).Count == 0,
                2 => dl.ExistingFiles(item, name).Count > 0,
                _ => true
            };
        }).ToList();
    }

    private UIElement Build()
    {
        if (!App.LxConnected) return LXConnectPrompt.Build();
        var ids = CourseIds();
        if (ids.Count == 0)
            return UI.Empty(App.LxLoading ? L("불러오는 중…") : L("강의 영상이 없습니다"), Icons.Video, L("LearningX 강의 콘텐츠(동영상)가 있는 과목이 여기에 표시됩니다."));

        var stack = new StackPanel { Spacing = 16 };
        stack.Children.Add(new Reactive(ActiveJobs, downloads: true));
        foreach (var cid in ids)
        {
            var items = Videos(cid);
            if (items.Count == 0) continue;
            stack.Children.Add(UI.V(6,
                new Reactive(() => CourseHeader(cid, items), downloads: true),
                UI.Card(UI.Separated(items.Select(i => (UIElement)VideoLibraryRow(i))), 10)));
        }
        return UI.Scroll(stack);
    }

    private UIElement? ActiveJobs()
    {
        var jobs = VideoDownloads.Shared.OrderedJobs.Where(j => j.State is DownloadState.Resolving or DownloadState.Downloading or DownloadState.Failed).ToList();
        if (jobs.Count == 0) return null;
        return UI.V(6, UI.T(L("다운로드 중"), F.Headline, semibold: true), UI.Card(UI.Separated(jobs.Select(DownloadJobRow.Build)), 10));
    }

    private UIElement CourseHeader(int cid, List<AttendanceItem> items)
    {
        var name = App.AttendanceCourseName(cid);
        var dl = VideoDownloads.Shared;
        var saved = items.Count(i => dl.ExistingFiles(i, name).Count > 0);
        var totalSize = items.Sum(i => i.FileSize ?? 0);
        return UI.Row(8,
            UI.Dot(Palette.Course(cid), 9),
            UI.T(name, F.Headline, semibold: true, lines: 1),
            UI.Secondary(L("{0}개 · {1}", items.Count, Fmt.Bytes((long)totalSize))),
            saved > 0 ? UI.Badge(L("{0}개 저장됨", saved), Palette.LxAssignment) : null,
            UI.Fill(null),
            UI.Pill(null, Palette.Secondary, () => Shell.OpenFolder(VideoDownloads.Folder(name)), Icons.Folder, tooltip: L("이 과목 영상 폴더 열기"), enabled: saved > 0),
            UI.Pill(L("전체 다운로드"), Palette.Blue, async () =>
            {
                if (await Dialogs.AcceptVideoNotice()) dl.Enqueue(items, name);
            }, Icons.Download, enabled: saved < items.Count));
    }

    private static UIElement VideoLibraryRow(AttendanceItem item)
    {
        var status = item.Status();
        var badge = new Border
        {
            Width = 40, Height = 36, CornerRadius = new CornerRadius(8),
            Background = Theme.B(Palette.Course(item.CourseId), 0.15),
            Child = UI.V(1,
                UI.T(item.Week is { } w ? L("{0}주", w) : "-", 12, bold: true).With(t => t.HorizontalAlignment = HorizontalAlignment.Center),
                item.Lesson is { } l ? UI.Secondary(L("{0}차시", l), 9).With(t => t.HorizontalAlignment = HorizontalAlignment.Center) : null)
                .With(s => s.VerticalAlignment = VerticalAlignment.Center),
        };
        return UI.Row(12,
            badge,
            UI.Fill(UI.V(5,
                UI.H(6, UI.T(item.Title, F.Body, lines: 1), UI.Badge(status.Label, status.SolidColor)),
                UI.H(8,
                    item.Duration is { } d && d > 0 ? UI.H(4, UI.Icon(Icons.Clock, size: 11, brush: Theme.Secondary), UI.Secondary(Fmt.Duration(d))) : null,
                    new VideoActions(item, status.Kind != AttendanceKind.Attended))))).Pad(0, 5, 0, 5);
    }
}

public static class DownloadJobRow
{
    public static UIElement Build(DownloadJob job)
    {
        var dl = VideoDownloads.Shared;
        var trailing = new List<UIElement?>();
        switch (job.State)
        {
            case DownloadState.Resolving:
                trailing.Add(UI.PillLabel(Palette.Blue, UI.Spinner(11), UI.PillText(L("준비 중"), Palette.Blue)));
                break;
            case DownloadState.Downloading d:
                var fraction = d.Total > 0 ? (double)d.Received / d.Total : 0;
                trailing.Add(new ProgressBar { Value = fraction, Maximum = 1, Width = 160, Foreground = Theme.B(Palette.Blue) });
                trailing.Add(UI.Secondary($"{(d.Parts > 1 ? $"{d.Part}/{d.Parts} · " : "")}{Fmt.Bytes(d.Received)} / {Fmt.Bytes(d.Total)}").With(t => { t.Width = 150; t.TextAlignment = TextAlignment.Right; }));
                trailing.Add(UI.Pill(L("취소"), Palette.Secondary, () => dl.Cancel(job.Id), Icons.Cancel));
                break;
            case DownloadState.Done done:
                trailing.Add(UI.Pill(L("재생"), Palette.LxAssignment, () => App.Current?.OpenVideo(new VideoTarget(job.Title, done.Files, null)), Icons.Play));
                break;
            case DownloadState.Failed f:
                trailing.Add(UI.H(4, UI.Icon(Icons.Warning, Palette.Red, 11), UI.Colored(f.Message, Palette.Red, F.Caption, lines: 2)).Tip(f.Message));
                trailing.Add(UI.Pill(null, Palette.Secondary, () => dl.Remove(job.Id), Icons.Cancel));
                break;
            default:
                trailing.Add(UI.Secondary(L("취소됨")));
                break;
        }
        var items = new List<object?>
        {
            UI.Icon(Icons.Download, Palette.Blue),
            UI.Fill(UI.V(2, UI.T(job.Title, F.Body, lines: 1), UI.Secondary(job.CourseName)))
        };
        items.AddRange(trailing);
        return UI.Row(10, items.ToArray()).Pad(0, 4, 0, 4);
    }
}
