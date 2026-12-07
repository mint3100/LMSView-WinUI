using System.Net.Http.Headers;
using System.Xml;

namespace LMSView;

// MARK: - Commons 영상 주소 찾기

/// 강의 영상의 실제 미디어 주소.
/// 뷰어(/em/<id>)가 읽는 content.php XML 에서 progressive mp4 주소와 파일 이름을 꺼낸다.
public sealed record VideoMedia(string Title, List<Uri> Urls, string Referer, double? Duration);

public sealed class VideoException : Exception
{
    public VideoException(string message) : base(message) { }

    public static VideoException NotSupported(string type) =>
        new(L("이 콘텐츠 형식({0})은 앱에서 재생/다운로드할 수 없습니다. LMS에서 재생하세요.", type));

    public static VideoException NoMedia() => new(L("영상 파일 주소를 찾지 못했습니다."));
}

public static class VideoService
{
    private static readonly Dictionary<string, VideoMedia> Cache = new();
    private static readonly object Gate = new();

    public static async Task<VideoMedia> Resolve(AttendanceItem item)
    {
        if (!item.IsVideo || item.MediaContentId is not { } cid ||
            !Uri.TryCreate(item.ViewUrl, UriKind.Absolute, out var view) || string.IsNullOrEmpty(view.Host))
            throw VideoException.NoMedia();
        lock (Gate)
        {
            if (Cache.TryGetValue(cid, out var hit)) return hit;
        }

        var scheme = view.Scheme;
        var host = view.Authority;
        var url = new Uri($"{scheme}://{host}/viewer/ssplayer/uniplayer_support/content.php?content_id={Uri.EscapeDataString(cid)}");
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Referrer = view;
        using var response = await LMSClient.DownloadHttp.SendAsync(request).ConfigureAwait(false);
        var data = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) throw new LMSException(LMSErrorKind.Http, null, (int)response.StatusCode);
        LMSClient.Dump($"commons_content_{cid}.xml", (int)response.StatusCode, data);
        var parsed = ContentXMLParser.Parse(data);
        DebugLog.Log($"영상 정보 {cid}: type={parsed.ContentType ?? "-"} files={string.Join(",", parsed.MediaFiles)}");

        List<Uri> urls;
        if (parsed.MediaURI is { } template)
        {
            // 형식 1 (upf): service_root 의 [MEDIA_FILE] 템플릿 + story 의 main_media 파일 이름
            var files = parsed.MediaFiles.Count == 0 ? new List<string> { "screen.mp4" } : parsed.MediaFiles;
            urls = files.Select(f => Uri.TryCreate(template.Replace("[MEDIA_FILE]", Uri.EscapeDataString(f)), UriKind.Absolute, out var u) ? u : null)
                        .Where(u => u != null).Select(u => u!).ToList();
        }
        else if ((parsed.DesktopURL ?? parsed.MobileURL) is { } direct && Uri.TryCreate(direct, UriKind.Absolute, out var du))
        {
            // 형식 2 (video1): main_media > desktop > html5 > media_uri 에 주소가 바로 있음
            urls = new List<Uri> { du };
        }
        else
        {
            throw parsed.ContentType is { } t ? VideoException.NotSupported(t) : VideoException.NoMedia();
        }
        if (urls.Count == 0) throw VideoException.NoMedia();
        var media = new VideoMedia(parsed.Title ?? item.Title, urls, $"{scheme}://{host}/", parsed.Duration ?? item.Duration);
        lock (Gate) Cache[cid] = media;
        return media;
    }
}

/// content.php 응답 파서
internal sealed class ContentXMLParser
{
    public string? ContentType, Title, MediaURI, DesktopURL, MobileURL;
    public double? Duration;
    public List<string> MediaFiles = new();

    public static ContentXMLParser Parse(byte[] data)
    {
        var p = new ContentXMLParser();
        try
        {
            using var ms = new MemoryStream(data);
            using var reader = XmlReader.Create(ms, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, IgnoreComments = true });
            var stack = new List<string>();
            var text = new System.Text.StringBuilder();
            var attrs = new Dictionary<string, string>();
            while (reader.Read())
            {
                switch (reader.NodeType)
                {
                    case XmlNodeType.Element:
                        var name = reader.LocalName;
                        stack.Add(name);
                        text.Clear();
                        if (name == "media_uri")
                        {
                            attrs.Clear();
                            if (reader.HasAttributes)
                            {
                                while (reader.MoveToNextAttribute()) attrs[reader.LocalName] = reader.Value;
                                reader.MoveToElement();
                            }
                        }
                        if (reader.IsEmptyElement) p.End(stack, "", attrs);
                        break;
                    case XmlNodeType.Text:
                    case XmlNodeType.CDATA:
                    case XmlNodeType.SignificantWhitespace:
                    case XmlNodeType.Whitespace:
                        text.Append(reader.Value);
                        break;
                    case XmlNodeType.EndElement:
                        p.End(stack, text.ToString(), attrs);
                        text.Clear();
                        break;
                }
            }
        }
        catch (XmlException e)
        {
            DebugLog.Log("content.php 해석 실패: " + e.Message, LogLevel.Error);
        }
        return p;
    }

    private void End(List<string> stack, string raw, Dictionary<string, string> attrs)
    {
        if (stack.Count == 0) return;
        var name = stack[^1];
        var value = raw.Trim();
        var parent = stack.Count >= 2 ? stack[^2] : null;
        if (name == "content_type" && parent == "content_playing_info") ContentType = value;
        else if (name == "content_duration") Duration = double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : null;
        else if (name == "title" && parent == "content_metadata") Title = value.Length == 0 ? null : value;
        else if (name == "media_uri" && stack.Contains("html5") && value.StartsWith("http", StringComparison.Ordinal) && !value.Contains("[MEDIA_FILE]"))
        {
            if (stack.Contains("desktop")) DesktopURL ??= value;
            else if (stack.Contains("mobile")) MobileURL ??= value;
        }
        else if (name == "media_uri")
        {
            attrs.TryGetValue("method", out var method);
            attrs.TryGetValue("target", out var target);
            // progressive + all 을 가장 우선, 없으면 첫 progressive
            if (method == "progressive" && value.Contains("[MEDIA_FILE]") && (target == "all" || MediaURI == null))
                MediaURI = value;
        }
        else if (name == "main_media")
        {
            if (value.Length > 0 && !MediaFiles.Contains(value)) MediaFiles.Add(value);
        }
        stack.RemoveAt(stack.Count - 1);
    }
}

// MARK: - 영상 다운로드 관리

public abstract record DownloadState
{
    public sealed record Resolving : DownloadState;
    public sealed record Downloading(int Part, int Parts, long Received, long Total) : DownloadState;
    public sealed record Done(List<string> Files) : DownloadState;
    public sealed record Failed(string Message) : DownloadState;
    public sealed record Cancelled : DownloadState;

    public bool IsActive => this is Resolving or Downloading;
}

public sealed record DownloadJob(string Id, string Title, string CourseName, DownloadState State, DateTimeOffset Started);

/// 강의 영상 다운로드. 앱과 MCP 프로세스 각각에서 동작하며 스레드에 안전하다.
public sealed class VideoDownloads
{
    public static readonly VideoDownloads Shared = new();

    private readonly object _gate = new();
    private readonly Dictionary<string, DownloadJob> _jobs = new();
    private readonly Dictionary<string, CancellationTokenSource> _cts = new();
    private readonly Dictionary<string, (DateTime Time, string[] Names)> _listing = new();

    /// 아무 스레드에서나 발생한다. UI 는 디스패처로 넘겨 처리한다.
    public event Action? Changed;

    private void Raise() => Changed?.Invoke();

    public List<DownloadJob> OrderedJobs
    {
        get { lock (_gate) return _jobs.Values.OrderByDescending(j => j.Started).ToList(); }
    }

    public int ActiveCount
    {
        get { lock (_gate) return _jobs.Values.Count(j => j.State.IsActive); }
    }

    public DownloadJob? JobFor(AttendanceItem item)
    {
        lock (_gate) return _jobs.TryGetValue(item.Id, out var j) ? j : null;
    }

    private void SetState(string id, DownloadState state)
    {
        lock (_gate)
        {
            if (_jobs.TryGetValue(id, out var j)) _jobs[id] = j with { State = state };
        }
        Raise();
    }

    public static string Folder(string courseName) =>
        Path.Combine(FileLocations.DownloadsRoot, FileLocations.Sanitize(courseName), "강의 영상");   // 폴더 이름은 언어와 관계없이 고정

    /// 이미 저장된 파일이 있으면 그 경로들 (폴더 목록은 2초간 캐시)
    public List<string> ExistingFiles(AttendanceItem item, string courseName)
    {
        var dir = Folder(courseName);
        var baseName = item.FileBaseName;
        return Listing(dir)
            .Where(n => n.StartsWith(baseName, StringComparison.Ordinal) && n.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase))
            .OrderBy(n => n, StringComparer.Ordinal)
            .Select(n => Path.Combine(dir, n))
            .ToList();
    }

    private string[] Listing(string dir)
    {
        lock (_gate)
        {
            if (_listing.TryGetValue(dir, out var c) && (DateTime.UtcNow - c.Time).TotalSeconds < 2) return c.Names;
        }
        string[] names;
        try { names = Directory.Exists(dir) ? Directory.GetFiles(dir).Select(f => Path.GetFileName(f)).Where(n => n != null).Select(n => n!).ToArray() : Array.Empty<string>(); }
        catch { names = Array.Empty<string>(); }
        lock (_gate) _listing[dir] = (DateTime.UtcNow, names);
        return names;
    }

    /// 여러 영상을 하나씩 차례로 받는다. (이미 저장된 것은 건너뜀)
    public void Enqueue(IEnumerable<AttendanceItem> items, string courseName)
    {
        var targets = items.Where(i => ExistingFiles(i, courseName).Count == 0 && !(JobFor(i)?.State.IsActive ?? false)).ToList();
        if (targets.Count == 0) return;
        _ = Task.Run(async () =>
        {
            foreach (var item in targets)
            {
                Start(item, courseName);
                while (JobFor(item)?.State.IsActive == true) await Task.Delay(1000);
                if (JobFor(item)?.State is DownloadState.Cancelled) break;
            }
        });
    }

    public void Start(AttendanceItem item, string courseName)
    {
        CancellationTokenSource cts;
        lock (_gate)
        {
            if (_jobs.TryGetValue(item.Id, out var existing) && existing.State.IsActive) return;
            _jobs[item.Id] = new DownloadJob(item.Id, item.Title, courseName, new DownloadState.Resolving(), DateTimeOffset.Now);
            cts = new CancellationTokenSource();
            _cts[item.Id] = cts;
        }
        Raise();
        _ = Task.Run(async () =>
        {
            try
            {
                var media = await VideoService.Resolve(item).ConfigureAwait(false);
                var dir = Folder(courseName);
                var saved = new List<string>();
                for (var i = 0; i < media.Urls.Count; i++)
                {
                    var suffix = media.Urls.Count > 1 ? $" ({i + 1})" : "";
                    var dest = Path.Combine(dir, item.FileBaseName + suffix + ".mp4");
                    await Download(media.Urls[i], media.Referer, dest, item.Id, i + 1, media.Urls.Count, cts.Token).ConfigureAwait(false);
                    saved.Add(dest);
                }
                lock (_gate) _listing.Clear();
                SetState(item.Id, new DownloadState.Done(saved));
                DebugLog.Log("영상 저장 완료: " + string.Join(", ", saved.Select(f => Path.GetFileName(f))));
            }
            catch (OperationCanceledException)
            {
                SetState(item.Id, new DownloadState.Cancelled());
            }
            catch (Exception e)
            {
                SetState(item.Id, new DownloadState.Failed(e.Message));
            }
            finally
            {
                lock (_gate) _cts.Remove(item.Id);
            }
        });
    }

    public void Cancel(string id)
    {
        lock (_gate)
        {
            if (_cts.TryGetValue(id, out var c)) c.Cancel();
        }
    }

    public void Remove(string id)
    {
        Cancel(id);
        lock (_gate) _jobs.Remove(id);
        Raise();
    }

    public void ClearFinished()
    {
        lock (_gate)
        {
            foreach (var k in _jobs.Where(p => !p.Value.State.IsActive).Select(p => p.Key).ToList()) _jobs.Remove(k);
        }
        Raise();
    }

    private async Task Download(Uri url, string referer, string dest, string jobId, int part, int parts, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Referrer = new Uri(referer);
        SetState(jobId, new DownloadState.Downloading(part, parts, 0, 0));
        using var response = await LMSClient.DownloadHttp.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) throw new LMSException(LMSErrorKind.Http, null, (int)response.StatusCode);
        var total = response.Content.Headers.ContentLength ?? 0;
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        var tmp = dest + ".part";
        try
        {
            await using (var src = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            await using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, true))
            {
                var buffer = new byte[1 << 16];
                long received = 0;
                var last = DateTime.UtcNow;
                int n;
                while ((n = await src.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    await fs.WriteAsync(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
                    received += n;
                    if ((DateTime.UtcNow - last).TotalMilliseconds >= 400)
                    {
                        last = DateTime.UtcNow;
                        SetState(jobId, new DownloadState.Downloading(part, parts, received, total));
                    }
                }
                SetState(jobId, new DownloadState.Downloading(part, parts, received, total));
            }
            File.Move(tmp, dest, true);
        }
        catch
        {
            try { File.Delete(tmp); } catch { }
            throw;
        }
    }
}

// MARK: - 창 대상

/// 공식 플레이어(LMS 페이지)로 재생 — 진도/출석이 LMS에 기록된다.
public sealed record LectureTarget(string Title, string Url, int CourseId, string ItemId);

/// 앱 플레이어로 재생 — 스트리밍(출석 미반영) 또는 다운로드한 파일
public sealed record VideoTarget(string Title, List<string> Urls, string? Referer)
{
    public bool IsLocal => Urls.Count > 0 && !Urls[0].StartsWith("http", StringComparison.OrdinalIgnoreCase);
}
