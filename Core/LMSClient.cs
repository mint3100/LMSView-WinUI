using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace LMSView;

public enum LMSErrorKind { InvalidBaseURL, InvalidToken, Forbidden, NotFound, Http, Decoding, NoLXToken, LXExpired, MissingDownloadURL }

public sealed class LMSException : Exception
{
    public LMSErrorKind Kind { get; }
    public int StatusCode { get; }
    public string? Detail { get; }

    public LMSException(LMSErrorKind kind, string? detail = null, int status = 0) : base(Describe(kind, detail, status))
    {
        Kind = kind;
        Detail = detail;
        StatusCode = status;
    }

    private static string Describe(LMSErrorKind kind, string? m, int code) => kind switch
    {
        LMSErrorKind.InvalidBaseURL => L("LMS 주소가 올바르지 않습니다."),
        LMSErrorKind.InvalidToken => L("API 토큰이 유효하지 않거나 만료되었습니다. 설정에서 토큰을 다시 등록하세요."),
        LMSErrorKind.Forbidden => L("접근 권한이 없습니다.") + (m != null ? $" ({m})" : "") + L("\n교수자가 이 메뉴를 비활성화했을 수 있습니다."),
        LMSErrorKind.NotFound => L("요청한 내용을 찾을 수 없습니다. (404)"),
        LMSErrorKind.Http => L("서버 오류 {0}", code) + (m != null ? $": {m}" : ""),
        LMSErrorKind.Decoding => L("응답을 해석하지 못했습니다: {0}", m),
        LMSErrorKind.NoLXToken => L("LearningX 로그인이 필요합니다. 설정 > LearningX 에서 연결하세요."),
        LMSErrorKind.LXExpired => L("LearningX 세션이 만료되었습니다. LMS에 다시 로그인하세요."),
        LMSErrorKind.MissingDownloadURL => L("다운로드 주소가 없습니다. (잠긴 파일일 수 있습니다)"),
        _ => L("알 수 없는 오류")
    };

    public bool IsPermissionProblem => Kind is LMSErrorKind.Forbidden or LMSErrorKind.NotFound;
}

/// Canvas REST API(/api/v1, 사용자 발급 토큰)와 LearningX API(/learningx/api/v1, xn_api_token)를 모두 다루는 클라이언트.
public sealed class LMSClient
{
    public Uri BaseURL { get; }
    public string CanvasToken { get; }
    public string? LXToken { get; }

    private static readonly HttpClient Http = CreateHttp();
    private readonly ResponseCache _cache;

    private static HttpClient CreateHttp()
    {
        var handler = new SocketsHttpHandler
        {
            UseCookies = false,
            MaxConnectionsPerServer = 6,
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        };
        var c = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("LMSView/1.0 (Windows)");
        return c;
    }

    /// 큰 파일 다운로드용 (시간 제한 없음)
    public static readonly HttpClient DownloadHttp = new(new SocketsHttpHandler { UseCookies = false, AutomaticDecompression = DecompressionMethods.All })
    {
        Timeout = Timeout.InfiniteTimeSpan
    };

    public LMSClient(Uri baseURL, string canvasToken, string? lxToken)
    {
        BaseURL = baseURL;
        CanvasToken = canvasToken;
        LXToken = lxToken;
        _cache = new ResponseCache(baseURL.Host.Length > 0 ? baseURL.Host : "default");
    }

    /// "lms.example.ac.kr", "https://lms.example.ac.kr/courses" 등을 https://host 형태로 정리
    public static Uri? Normalize(string? raw)
    {
        var s = raw?.Trim() ?? "";
        if (s.Length == 0) return null;
        if (!s.StartsWith("http", StringComparison.OrdinalIgnoreCase)) s = "https://" + s;
        if (!Uri.TryCreate(s, UriKind.Absolute, out var u) || string.IsNullOrEmpty(u.Host)) return null;
        var b = new UriBuilder(u.Scheme, u.Host, u.IsDefaultPort ? -1 : u.Port);
        return b.Uri;
    }

    public Uri MakeURL(string path, IEnumerable<(string, string)>? query = null)
    {
        var sb = new StringBuilder();
        sb.Append(BaseURL.GetLeftPart(UriPartial.Authority));
        sb.Append(path.StartsWith('/') ? path : "/" + path);
        var q = query?.ToList();
        if (q is { Count: > 0 })
        {
            sb.Append('?');
            sb.Append(string.Join("&", q.Select(p => Uri.EscapeDataString(p.Item1) + "=" + Uri.EscapeDataString(p.Item2))));
        }
        return new Uri(sb.ToString());
    }

    public Uri WebURL(string path)
    {
        try { return MakeURL(path); } catch { return BaseURL; }
    }

    // MARK: 공통 전송

    private static async Task<(byte[] Data, HttpResponseMessage Response)> Send(HttpRequestMessage request, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var label = $"{request.Method} {request.RequestUri?.AbsolutePath}";
        try
        {
            var response = await Http.SendAsync(request, ct).ConfigureAwait(false);
            var data = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            var code = (int)response.StatusCode;
            DebugLog.Log($"{label} → {code} · {data.Length}B · {sw.ElapsedMilliseconds}ms",
                code is >= 200 and < 300 ? LogLevel.Info : LogLevel.Error);
            return (data, response);
        }
        catch (Exception e)
        {
            DebugLog.Log($"{label} 실패: {e.Message}", LogLevel.Error);
            throw;
        }
    }

    private static string? ServerMessage(byte[] data)
    {
        try
        {
            using var doc = JsonDocument.Parse(data);
            var json = doc.RootElement;
            var errs = json.Get("errors");
            if (errs is { ValueKind: JsonValueKind.Array } arr && arr.GetArrayLength() > 0)
            {
                if (((JsonElement?)arr[0]).Get("message").Str() is { } m) return m;
            }
            return json.Get("message").Str() ?? json.Get("error").Str();
        }
        catch { return null; }
    }

    private static void Validate(byte[] data, HttpResponseMessage http, bool learningX)
    {
        var code = (int)http.StatusCode;
        switch (code)
        {
            case >= 200 and < 300: return;
            case 401:
                if (learningX) throw new LMSException(LMSErrorKind.LXExpired);
                var msg = ServerMessage(data);
                // 토큰 자체가 잘못된 경우 WWW-Authenticate 헤더가 붙는다. 나머지는 권한 문제.
                if (http.Headers.WwwAuthenticate.Count > 0 || (msg?.Contains("access token", StringComparison.OrdinalIgnoreCase) ?? false))
                    throw new LMSException(LMSErrorKind.InvalidToken);
                throw new LMSException(LMSErrorKind.Forbidden, msg);
            case 403: throw new LMSException(LMSErrorKind.Forbidden, ServerMessage(data));
            case 404: throw new LMSException(LMSErrorKind.NotFound);
            default: throw new LMSException(LMSErrorKind.Http, ServerMessage(data), code);
        }
    }

    private static T Decode<T>(byte[] data, string path)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(data, Json.Options) ?? throw new JsonException("빈 응답");
        }
        catch (Exception e) when (e is JsonException or NotSupportedException or InvalidOperationException)
        {
            DebugLog.Log($"디코딩 실패 {path}: {e.Message}", LogLevel.Error);
            throw new LMSException(LMSErrorKind.Decoding, $"{path} — {e.Message}");
        }
    }

    private HttpRequestMessage CanvasRequest(Uri url, HttpMethod? method = null)
    {
        var r = new HttpRequestMessage(method ?? HttpMethod.Get, url);
        r.Headers.Authorization = new AuthenticationHeaderValue("Bearer", CanvasToken);
        r.Headers.Accept.ParseAdd("application/json");
        return r;
    }

    /// 네트워크 오류(서버 오류가 아닌)인지
    public static bool IsNetworkError(Exception e) =>
        e is HttpRequestException || (e is TaskCanceledException tce && tce.InnerException is TimeoutException);

    private async Task<T> WithCacheFallback<T>(string key, bool useCache, Func<Task<T>> work)
    {
        try
        {
            var value = await work().ConfigureAwait(false);
            if (useCache) _cache.Store(value, key, Json.Options);
            return value;
        }
        catch (Exception e) when (IsNetworkError(e))
        {
            if (useCache && _cache.Load<T>(key, Json.Options) is { } cached)
            {
                DebugLog.Log($"오프라인 캐시 사용: {key}");
                ResponseCache.RaiseUsedCache();
                return cached;
            }
            throw;
        }
    }

    // MARK: Canvas API

    public static List<(string, string)> Q(params (string, string)[] items) => items.ToList();

    public Task<T> Get<T>(string path, IEnumerable<(string, string)>? query = null, bool cache = true)
    {
        var url = MakeURL(path, query);
        return WithCacheFallback(url.AbsoluteUri, cache, async () =>
        {
            var (data, http) = await Send(CanvasRequest(url)).ConfigureAwait(false);
            Validate(data, http, false);
            return Decode<T>(data, path);
        });
    }

    /// Link 헤더(rel="next")를 따라 모든 페이지를 모은다.
    public Task<List<T>> GetAll<T>(string path, IEnumerable<(string, string)>? query = null, int maxPages = 50, CancellationToken ct = default)
    {
        var q = query?.ToList() ?? new();
        if (!q.Any(p => p.Item1 == "per_page")) q.Add(("per_page", "100"));
        var first = MakeURL(path, q);
        return WithCacheFallback(first.AbsoluteUri, true, async () =>
        {
            var results = new List<T>();
            Uri? next = first;
            var pages = 0;
            while (next != null && pages < maxPages)
            {
                ct.ThrowIfCancellationRequested();
                var (data, http) = await Send(CanvasRequest(next), ct).ConfigureAwait(false);
                Validate(data, http, false);
                results.AddRange(Decode<List<T>>(data, path));
                next = NextLink(http);
                pages++;
            }
            return results;
        });
    }

    public async Task<T> Post<T>(string path, IEnumerable<(string, string)> form)
    {
        var url = MakeURL(path);
        var r = CanvasRequest(url, HttpMethod.Post);
        var body = string.Join("&", form.Select(p => Uri.EscapeDataString(p.Item1) + "=" + Uri.EscapeDataString(p.Item2)));
        r.Content = new StringContent(body, Encoding.UTF8, "application/x-www-form-urlencoded");
        var (data, http) = await Send(r).ConfigureAwait(false);
        Validate(data, http, false);
        return Decode<T>(data, path);
    }

    public static Uri? NextLink(HttpResponseMessage http)
    {
        if (!http.Headers.TryGetValues("Link", out var values)) return null;
        foreach (var part in string.Join(",", values).Split(','))
        {
            var s = part.Trim();
            if (!s.Contains("rel=\"next\"")) continue;
            int a = s.IndexOf('<'), b = s.IndexOf('>');
            if (a >= 0 && b > a && Uri.TryCreate(s[(a + 1)..b], UriKind.Absolute, out var u)) return u;
        }
        return null;
    }

    // MARK: LearningX API

    private HttpRequestMessage LxRequest(string path, IEnumerable<(string, string)>? query)
    {
        if (string.IsNullOrEmpty(LXToken)) throw new LMSException(LMSErrorKind.NoLXToken);
        var r = new HttpRequestMessage(HttpMethod.Get, MakeURL("/learningx/api/v1" + path, query));
        r.Headers.Authorization = new AuthenticationHeaderValue("Bearer", LXToken);
        r.Headers.Accept.ParseAdd("application/json");
        return r;
    }

    public Task<T> LxGet<T>(string path, IEnumerable<(string, string)>? query = null, bool cache = true)
    {
        var probe = LxRequest(path, query);
        var key = probe.RequestUri!.AbsoluteUri;
        return WithCacheFallback(key, cache, async () =>
        {
            var (data, http) = await Send(LxRequest(path, query)).ConfigureAwait(false);
            Dump(path, (int)http.StatusCode, data);
            Validate(data, http, true);
            return Decode<T>(data, path);
        });
    }

    public static string DumpDirectory => Path.Combine(AppPaths.Base, "Debug");

    /// 디버그 모드일 때 응답 원문을 %LOCALAPPDATA%\LearningXViewer\Debug 에 저장
    public static void Dump(string path, int status, byte[] data)
    {
        if (!AppSettings.GetBool("debugMode")) return;
        try
        {
            var name = path.Replace('/', '_').Replace('?', '_').Trim('_');
            Directory.CreateDirectory(DumpDirectory);
            File.WriteAllBytes(Path.Combine(DumpDirectory, $"{name}__{status}.json"), data);
        }
        catch { }
    }

    /// 세션 연장용 핑 (확장 프로그램의 keepAlive 알람과 동일)
    public async Task LxKeepAlive()
    {
        var (data, http) = await Send(LxRequest("/users/self", null)).ConfigureAwait(false);
        Validate(data, http, true);
    }

    // MARK: 파일

    /// Canvas 파일의 url 은 서명된 일회성 주소라 인증 헤더 없이 받는다.
    public async Task Download(CanvasFile file, string destination, CancellationToken ct = default)
    {
        var source = file.Url;
        if (string.IsNullOrEmpty(source))
        {
            var fresh = await Get<CanvasFile>($"/api/v1/files/{file.Id}", cache: false).ConfigureAwait(false);
            source = fresh.Url;
        }
        if (string.IsNullOrEmpty(source) || !Uri.TryCreate(source, UriKind.Absolute, out var uri))
            throw new LMSException(LMSErrorKind.MissingDownloadURL);

        using var response = await DownloadHttp.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) throw new LMSException(LMSErrorKind.Http, null, (int)response.StatusCode);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var tmp = destination + ".part";
        await using (var fs = File.Create(tmp))
        {
            await response.Content.CopyToAsync(fs, ct).ConfigureAwait(false);
        }
        File.Move(tmp, destination, true);
    }

    public async Task<(byte[] Data, string? ContentType)> Fetch(Uri url)
    {
        using var response = await Http.GetAsync(url).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var data = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
        return (data, response.Content.Headers.ContentType?.MediaType);
    }
}

/// 액터 밖(웹뷰 요청 처리 등)에서 현재 클라이언트가 필요한 곳을 위한 보관함
public static class ClientStore
{
    public static volatile LMSClient? Current;
}
