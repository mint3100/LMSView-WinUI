using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LMSView;

/// MCP 프로세스(--mcp)나 두 번째로 실행된 앱 → 화면이 있는 앱으로 보내는 요청.
/// 앱이 켜져 있으면 이름 있는 파이프로 전달하고, 꺼져 있으면 `--request <base64 json>` 인자로 앱을 실행한다.
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AppAction
{
    LxLogin,   // LearningX 로그인 창 열기
    Lecture,   // 앱 안 공식 플레이어 창
    Video,     // 앱 플레이어(배속) 창
    Show,      // 특정 화면으로 이동
    Refresh,   // 새로고침
    Activate,  // 창을 앞으로
    OpenUrl,   // 주소 열기 (알림 클릭)
    Relogin,   // LMS 다시 로그인 창 (API 토큰 새로 발급) — 로그인 실패 알림 클릭
    ImportTheme, // .lvtheme 파일 불러오기 (Url = 파일 경로)
    Startup,   // Windows 시작 시 자동 실행 (이미 켜져 있으면 아무것도 하지 않는다)
}

public sealed record AppRequest
{
    public AppAction Action { get; init; }
    public LectureTarget? Lecture { get; init; }
    public VideoTarget? Video { get; init; }
    public string? Screen { get; init; }
    public int? CourseId { get; init; }
    public string? Tab { get; init; }
    public string? Url { get; init; }
    public string Id { get; init; } = Guid.NewGuid().ToString();
}

public static class AppBridge
{
    public const string LaunchArgument = "--request";

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private static string PipeName
    {
        get
        {
            string sid;
            try { sid = WindowsIdentity.GetCurrent().User?.Value ?? Environment.UserName; } catch { sid = Environment.UserName; }
            return "LMSView.Request." + sid;
        }
    }

    public static string Encode(AppRequest r) => JsonSerializer.Serialize(r, Options);

    public static AppRequest? Decode(string s)
    {
        try { return JsonSerializer.Deserialize<AppRequest>(s, Options); } catch { return null; }
    }

    /// 실행 인자로 전달된 요청 (앱이 꺼져 있을 때 MCP 가 실행한 경우)
    public static AppRequest? LaunchRequest(string[] args)
    {
        var i = Array.IndexOf(args, LaunchArgument);
        if (i < 0 || i + 1 >= args.Length) return null;
        var raw = args[i + 1];
        try
        {
            var b64 = raw.Replace('-', '+').Replace('_', '/');
            while (b64.Length % 4 != 0) b64 += "=";
            return Decode(Encoding.UTF8.GetString(Convert.FromBase64String(b64)));
        }
        catch
        {
            return Decode(raw);
        }
    }

    /// 실행 중인 앱에 요청을 보낸다. 실행 중이 아니면 false.
    public static bool TrySend(AppRequest request, int timeoutMs = 1500)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(timeoutMs);
            var bytes = Encoding.UTF8.GetBytes(Encode(request) + "\n");
            client.Write(bytes, 0, bytes.Length);
            client.Flush();
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// MCP 프로세스에서 호출. 결과 설명을 돌려준다.
    public static Task<string> Send(AppRequest request)
    {
        if (TrySend(request)) return Task.FromResult(L("실행 중인 LMS View 앱에 요청을 보냈습니다."));
        var exe = AppInfo.LaunchPath;
        var b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(Encode(request))).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, ArgumentList = { LaunchArgument, b64 } });
        return Task.FromResult(L("LMS View 앱을 실행했습니다."));
    }

    /// 앱 쪽: 요청 수신 서버. handler 는 UI 스레드에서 불린다.
    public static void StartServer(Action<AppRequest> handler, Microsoft.UI.Dispatching.DispatcherQueue dispatcher)
    {
        _ = Task.Run(async () =>
        {
            while (true)
            {
                try
                {
                    await using var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 4,
                        PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    await server.WaitForConnectionAsync().ConfigureAwait(false);
                    using var reader = new StreamReader(server, Encoding.UTF8);
                    var line = await reader.ReadLineAsync().ConfigureAwait(false);
                    if (line != null && Decode(line) is { } request)
                        dispatcher.TryEnqueue(() => handler(request));
                }
                catch (Exception e)
                {
                    DebugLog.Log("요청 수신 오류: " + e.Message, LogLevel.Error);
                    await Task.Delay(500).ConfigureAwait(false);
                }
            }
        });
    }
}
