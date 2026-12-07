using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Windows.UI;

namespace LMSView;

// MARK: - 날짜/숫자 포맷

public static class Fmt
{
    public static readonly CultureInfo Ko = new("ko-KR");

    /// 화면 언어별 날짜 형식 (전체 / 올해 / 날짜 머리글)
    private static (string Full, string Short, string Day) Formats => Loc.Current switch
    {
        "en" => ("ddd, MMM d, yyyy HH:mm", "ddd, MMM d HH:mm", "dddd, MMMM d"),
        "ja" => ("yyyy'年'M'月'd'日'(ddd) HH:mm", "M'月'd'日'(ddd) HH:mm", "M'月'd'日' dddd"),
        "zh" => ("yyyy'年'M'月'd'日' (ddd) HH:mm", "M'月'd'日' (ddd) HH:mm", "M'月'd'日' dddd"),
        _ => ("yyyy'년' M'월' d'일' (ddd) HH:mm", "M'월' d'일' (ddd) HH:mm", "M'월' d'일' dddd"),
    };

    public static DateTimeOffset Now => DateTimeOffset.Now;

    public static string FullDate(DateTimeOffset d) => d.ToLocalTime().ToString(Formats.Full, Loc.Culture);
    public static string ShortDate(DateTimeOffset d) => d.ToLocalTime().ToString(Formats.Short, Loc.Culture);
    public static string DayHeader(DateTimeOffset d) => d.ToLocalTime().ToString(Formats.Day, Loc.Culture);
    public static string TimeOnly(DateTimeOffset d) => d.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture);

    public static string Date(DateTimeOffset? d)
    {
        if (d is not { } v) return "-";
        return v.ToLocalTime().Year == DateTime.Now.Year ? ShortDate(v) : FullDate(v);
    }

    /// "3시간 전", "2일 후" 같은 짧은 상대 시간
    public static string Relative(DateTimeOffset d)
    {
        var diff = (d - DateTimeOffset.Now).TotalSeconds;
        var past = diff < 0;
        var s = Math.Abs(diff);
        if (s < 60) return past ? L("방금 전") : L("곧");
        string amount;
        if (s < 3600) amount = L("{0}분", (int)(s / 60));
        else if (s < 86_400) amount = L("{0}시간", (int)(s / 3600));
        else if (s < 7 * 86_400) amount = L("{0}일", (int)(s / 86_400));
        else if (s < 30 * 86_400) amount = L("{0}주", (int)(s / (7 * 86_400)));
        else if (s < 365 * 86_400) amount = L("{0}개월", (int)(s / (30 * 86_400)));
        else amount = L("{0}년", (int)(s / (365 * 86_400)));
        return past ? L("{0} 전", amount) : L("{0} 후", amount);
    }

    /// 대시보드용 짧은 남은 시간 표시
    public static string DDay(DateTimeOffset d, DateTimeOffset? now = null)
    {
        var n = now ?? DateTimeOffset.Now;
        var diff = (d - n).TotalSeconds;
        if (diff < 0) return L("마감됨");
        if (diff < 3600) return L("{0}분 남음", Math.Max(1, (int)(diff / 60)));
        if (diff < 86_400) return L("{0}시간 남음", (int)(diff / 3600));
        var days = (d.ToLocalTime().Date - n.ToLocalTime().Date).Days;
        return $"D-{days}";
    }

    /// 확장 프로그램과 같은 실시간 카운트다운: "2일 03:04:05 남음" / "마감됨"
    public static string Countdown(DateTimeOffset d, DateTimeOffset now)
    {
        var diff = (long)(d - now).TotalSeconds;
        if (diff <= 0) return L("마감됨");
        var days = diff / 86_400;
        var h = (diff / 3600) % 24;
        var m = (diff / 60) % 60;
        var s = diff % 60;
        var hms = $"{h:00}:{m:00}:{s:00}";
        return days > 0 ? L("{0}일 {1} 남음", days, hms) : L("{0} 남음", hms);
    }

    public static Color CountdownColor(DateTimeOffset d, DateTimeOffset now)
    {
        var diff = (d - now).TotalSeconds;
        if (diff <= 0) return Palette.Hex(0xD32F2F);
        return diff < 86_400 ? Palette.Hex(0xD32F2F) : Palette.Hex(0xE65100);
    }

    public static string Bytes(long? n)
    {
        double v = n ?? 0;
        if (v <= 0) return "0 KB";
        if (v < 1000) return $"{v:0} bytes";
        if (v < 1_000_000) return $"{v / 1000:0} KB";
        if (v < 1_000_000_000) return $"{v / 1_000_000:0.#} MB";
        return $"{v / 1_000_000_000:0.##} GB";
    }

    public static string Score(double? v)
    {
        if (v is not { } x) return "-";
        return x == Math.Round(x) ? ((long)x).ToString(CultureInfo.InvariantCulture) : x.ToString("0.00", CultureInfo.InvariantCulture);
    }

    public static string Percent(double? v) => v is { } x ? x.ToString("0.0", CultureInfo.InvariantCulture) + "%" : "-";

    public static string Duration(double seconds)
    {
        var total = (long)seconds;
        long h = total / 3600, m = (total / 60) % 60;
        return h > 0 ? L("{0}시간 {1}분", h, m) : L("{0}분", m);
    }

    private static readonly string[] LooseFormats =
        { "yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm", "yyyy-MM-dd" };
    private static readonly TimeSpan Seoul = TimeSpan.FromHours(9);

    public static DateTimeOffset? ParseLooseDate(string? raw)
    {
        var s = raw?.Trim();
        if (string.IsNullOrEmpty(s)) return null;
        // ISO 8601 (시간대 포함)
        var hasZone = s.EndsWith("Z", StringComparison.OrdinalIgnoreCase) ||
                      (s.Length > 10 && (s.LastIndexOf('+') > 10 || s.LastIndexOf('-') > 10));
        if (hasZone && DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var iso)) return iso;
        // 시간대 없는 형식은 한국 시간으로 본다.
        if (DateTime.TryParseExact(s, LooseFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var loose))
            return new DateTimeOffset(loose, Seoul);
        if (DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var any)) return any;
        return null;
    }

    public static string IsoString(DateTimeOffset d) => d.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    /// 현지 시간대 ISO 8601 (MCP 출력용, 예: 2026-03-02T23:59:00+09:00)
    public static string IsoLocal(DateTimeOffset d) => d.ToLocalTime().ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);
}

// MARK: - 색상

public static class Palette
{
    public static Color Hex(uint hex, byte alpha = 255) =>
        Color.FromArgb(alpha, (byte)((hex >> 16) & 0xFF), (byte)((hex >> 8) & 0xFF), (byte)(hex & 0xFF));

    public static Color WithAlpha(Color c, double opacity) => Color.FromArgb((byte)Math.Clamp(opacity * 255, 0, 255), c.R, c.G, c.B);

    public static readonly Color LxVideo = Hex(0x18A2C1);
    public static readonly Color LxAssignment = Hex(0x2AA77E);
    public static readonly Color LxQuiz = Hex(0xBF8A00);
    public static readonly Color LxInactive = Hex(0x949494);

    // macOS 시스템 색과 같은 계열
    public static readonly Color Blue = Hex(0x0A84FF);
    public static readonly Color Green = Hex(0x30B158);
    public static readonly Color Red = Hex(0xE5413A);
    public static readonly Color Orange = Hex(0xF08A00);
    public static readonly Color Gray = Hex(0x8E8E93);
    public static readonly Color Purple = Hex(0xAF52DE);
    public static readonly Color Pink = Hex(0xFF2D55);
    public static readonly Color Indigo = Hex(0x5856D6);
    public static readonly Color Yellow = Hex(0xF5B800);
    public static readonly Color Secondary = Hex(0x8A8A8E);
    public static readonly Color White = Hex(0xFFFFFF);

    private static readonly Color[] CoursePalette =
    {
        Hex(0x3B82F6), Hex(0xEF4444), Hex(0x10B981), Hex(0xF59E0B), Hex(0x8B5CF6),
        Hex(0xEC4899), Hex(0x14B8A6), Hex(0xF97316), Hex(0x6366F1), Hex(0x84CC16)
    };

    public static Color Course(int id) => CoursePalette[Math.Abs(id) % CoursePalette.Length];

    public static Color Lx(LXItemType type) => type switch
    {
        LXItemType.Video => LxVideo,
        LXItemType.Assignment => LxAssignment,
        LXItemType.Quiz => LxQuiz,
        _ => Gray
    };

    public static Color Of(SubmissionStatus s) => s switch
    {
        SubmissionStatus.Graded => Blue,
        SubmissionStatus.Submitted => Green,
        SubmissionStatus.Excused => Gray,
        SubmissionStatus.Missing => Red,
        SubmissionStatus.Upcoming => Orange,
        _ => Secondary
    };
}

// MARK: - 앱 정보

public static class AppInfo
{
#if DEBUG
    public const string BuildType = "Debug";
#else
    public const string BuildType = "Release";
#endif

    /// 프로젝트 파일의 <Version> (예: 1.0.0)
    public static string Version
    {
        get
        {
            var v = typeof(AppInfo).Assembly.GetName().Version ?? new Version(0, 0, 0);
            return $"{v.Major}.{v.Minor}.{Math.Max(v.Build, 0)}";
        }
    }

    /// "v1.0.0 Release" 형식
    public static string VersionText => $"v{Version} {BuildType}";

    private static readonly Lazy<bool> _isPackaged = new(() =>
    {
        try { return Windows.ApplicationModel.Package.Current.Id.Name.Length > 0; }
        catch { return false; }
    });

    /// MSIX(appx) 패키지로 설치되어 실행 중인지
    public static bool IsPackaged => _isPackaged.Value;

    /// 패키지 설치 시 쓰는 실행 별칭 (Package.appxmanifest 의 lmsview.exe)
    public static string AliasPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "lmsview.exe");

    /// 바깥(MCP 클라이언트, 다른 프로세스)에서 이 앱을 실행할 때 쓸 경로.
    /// 패키지로 설치되면 설치 폴더(WindowsApps) 안 실행 파일은 직접 실행할 수 없으므로 실행 별칭을 쓴다.
    public static string LaunchPath =>
        IsPackaged && File.Exists(AliasPath) ? AliasPath : (Environment.ProcessPath ?? "LMSView.exe");
}

// MARK: - 저장 위치

public static class AppPaths
{
    /// %LOCALAPPDATA%\LearningXViewer
    public static string Base
    {
        get
        {
            // LMSVIEW_DATA_DIR 를 지정하면 그 폴더를 쓴다 (포터블 실행·테스트용)
            var custom = Environment.GetEnvironmentVariable("LMSVIEW_DATA_DIR");
            var dir = !string.IsNullOrWhiteSpace(custom)
                ? custom
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LearningXViewer");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string Sub(string name)
    {
        var dir = Path.Combine(Base, name);
        Directory.CreateDirectory(dir);
        return dir;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid rfid, uint flags, IntPtr token, out IntPtr path);

    /// 사용자 다운로드 폴더 (경로를 옮긴 경우도 따라간다)
    public static string Downloads
    {
        get
        {
            try
            {
                var folderDownloads = new Guid("374DE290-123F-4565-9164-39C4925E467B");
                if (SHGetKnownFolderPath(folderDownloads, 0, IntPtr.Zero, out var p) == 0)
                {
                    var s = Marshal.PtrToStringUni(p);
                    Marshal.FreeCoTaskMem(p);
                    if (!string.IsNullOrEmpty(s)) return s;
                }
            }
            catch { }
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        }
    }
}

// MARK: - 앱 설정 (앱과 MCP 프로세스가 함께 쓰는 JSON 파일)

public static class AppSettings
{
    public static readonly Dictionary<string, JsonNode> Defaults = new()
    {
        ["refreshMinutes"] = 30,
        ["notifyLX24h"] = true,
        ["notifyReminders"] = false,
        ["reminderLeadHours"] = "24,1",
        ["notifyAnnouncements"] = true,
        ["notifyGrades"] = true,
        ["notifyAttendance"] = true,
        ["showMenuBar"] = true,
        ["showPastCourses"] = false,
        ["debugMode"] = false,
        ["developerMode"] = false,
        ["todoFilterVideo"] = true,
        ["todoFilterAssignment"] = true,
        ["todoFilterQuiz"] = true,
        ["lastCourseTab"] = "개요",
        ["notifyLoginFailure"] = true,
        ["startupMode"] = "window",
        ["accentColor"] = "",
        ["bgImage"] = "",
        ["bgFit"] = "fill",
        ["bgOpacity"] = 80,
        ["cardOpacity"] = 85,
    };

    private static readonly object Gate = new();
    private static JsonObject _values = new();
    private static DateTime _loadedStamp = DateTime.MinValue;

    public static event Action<string>? Changed;

    private static string FilePath => Path.Combine(AppPaths.Base, "settings.json");

    private static void Reload()
    {
        try
        {
            var stamp = File.Exists(FilePath) ? File.GetLastWriteTimeUtc(FilePath) : DateTime.MinValue;
            if (stamp == _loadedStamp) return;
            _loadedStamp = stamp;
            if (stamp == DateTime.MinValue) { _values = new JsonObject(); return; }
            var text = File.ReadAllText(FilePath);
            _values = JsonNode.Parse(text) as JsonObject ?? new JsonObject();
        }
        catch { }
    }

    private static void Save()
    {
        try
        {
            var tmp = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(tmp, _values.ToJsonString(Json.NodeOptions(true)));
            File.Move(tmp, FilePath, true);
            _loadedStamp = File.GetLastWriteTimeUtc(FilePath);
        }
        catch (Exception e) { DebugLog.Log("설정 저장 실패: " + e.Message, LogLevel.Error); }
    }

    public static JsonNode? Get(string key)
    {
        lock (Gate)
        {
            Reload();
            if (_values.TryGetPropertyValue(key, out var v) && v != null) return v.DeepClone();
            return Defaults.TryGetValue(key, out var d) ? d.DeepClone() : null;
        }
    }

    public static bool Has(string key)
    {
        lock (Gate) { Reload(); return _values.ContainsKey(key); }
    }

    public static bool GetBool(string key)
    {
        var v = Get(key);
        try
        {
            if (v is JsonValue jv)
            {
                if (jv.TryGetValue(out bool b)) return b;
                if (jv.TryGetValue(out double d)) return d != 0;
                if (jv.TryGetValue(out string? s)) return s is "true" or "1" or "yes";
            }
        }
        catch { }
        return false;
    }

    public static int GetInt(string key)
    {
        var v = Get(key);
        try
        {
            if (v is JsonValue jv)
            {
                if (jv.TryGetValue(out int i)) return i;
                if (jv.TryGetValue(out double d)) return (int)d;
                if (jv.TryGetValue(out string? s) && int.TryParse(s, out var p)) return p;
            }
        }
        catch { }
        return 0;
    }

    public static string? GetString(string key)
    {
        var v = Get(key);
        try
        {
            if (v is JsonValue jv)
            {
                if (jv.TryGetValue(out string? s)) return s;
                return jv.ToJsonString();
            }
        }
        catch { }
        return null;
    }

    public static void Set(string key, JsonNode? value)
    {
        lock (Gate)
        {
            Reload();
            if (value == null) _values.Remove(key);
            else _values[key] = value.DeepClone();
            Save();
        }
        Changed?.Invoke(key);
    }

    public static void Set(string key, bool value) => Set(key, JsonValue.Create(value));

    /// 저장된 값을 모두 지워 기본값으로 되돌린다. keep 이 true 를 돌려주는 키는 남긴다.
    public static void Reset(Func<string, bool>? keep = null)
    {
        List<string> removed;
        lock (Gate)
        {
            Reload();
            removed = _values.Select(p => p.Key).Where(k => keep == null || !keep(k)).ToList();
            foreach (var k in removed) _values.Remove(k);
            Save();
        }
        foreach (var k in removed) Changed?.Invoke(k);
    }

    /// 설정이 아니라 앱이 기억하는 상태인 키: 로그인한 학교, 이미 보낸 알림 기록.
    /// (설정 → 일반 → 설정 초기화는 이것들을 남긴다. 지우면 다시 로그인해야 하거나 지난 알림이 다시 온다.)
    public static bool IsAppState(string key) =>
        key is "baseURL" or "schoolName" or "notifiedTasks" || key.StartsWith("seen.", StringComparison.Ordinal);

    /// 개발자 모드: 디버그 로그, 토큰 직접 입력 같은 문제 해결용 메뉴를 보인다 (설정 → 일반 → 표시).
    public static bool DeveloperMode => GetBool("developerMode");
    public static void Set(string key, int value) => Set(key, JsonValue.Create(value));
    public static void Set(string key, string? value) => Set(key, value == null ? null : JsonValue.Create(value));
}

// MARK: - 토큰 저장소

/// 토큰 저장소. Windows 데이터 보호(DPAPI, 현재 사용자 전용)로 암호화한 파일에 저장한다.
/// 앱과 MCP 모드 프로세스가 같은 파일을 읽는다.
public static class SecretStore
{
    private static readonly object Gate = new();
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("LearningXViewer.credentials");

    private static string FilePath => Path.Combine(AppPaths.Base, "credentials.dat");
    public static string Location => FilePath;

    private static Dictionary<string, string> ReadAll()
    {
        try
        {
            if (!File.Exists(FilePath)) return new();
            var plain = ProtectedData.Unprotect(File.ReadAllBytes(FilePath), Entropy, DataProtectionScope.CurrentUser);
            return JsonSerializer.Deserialize<Dictionary<string, string>>(plain) ?? new();
        }
        catch { return new(); }
    }

    private static void WriteAll(Dictionary<string, string> dict)
    {
        try
        {
            var data = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(dict), Entropy, DataProtectionScope.CurrentUser);
            var tmp = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllBytes(tmp, data);
            File.Move(tmp, FilePath, true);
        }
        catch (Exception e) { DebugLog.Log("토큰 저장 실패: " + e.Message, LogLevel.Error); }
    }

    public static string? Get(string account)
    {
        lock (Gate)
        {
            var dict = ReadAll();
            return dict.TryGetValue(account, out var v) && !string.IsNullOrEmpty(v) ? v : null;
        }
    }

    public static void Set(string? value, string account)
    {
        lock (Gate)
        {
            var dict = ReadAll();
            if (string.IsNullOrEmpty(value)) dict.Remove(account); else dict[account] = value;
            WriteAll(dict);
        }
    }
}

// MARK: - 디버그 로그 (확장 프로그램의 '디버그 로그 출력' 대응)

public enum LogLevel { Info, Error }

public sealed record LogEntry(Guid Id, DateTimeOffset Date, LogLevel Level, string Message);

public static class DebugLog
{
    private static readonly object Gate = new();
    private static readonly List<LogEntry> _entries = new();

    /// UI 갱신용 (아무 스레드에서나 불릴 수 있다)
    public static event Action? Changed;

    public static IReadOnlyList<LogEntry> Entries
    {
        get { lock (Gate) return _entries.ToList(); }
    }

    public static void Log(string message, LogLevel level = LogLevel.Info)
    {
        if (!AppSettings.GetBool("debugMode")) return;
        var entry = new LogEntry(Guid.NewGuid(), DateTimeOffset.Now, level, message);
        lock (Gate)
        {
            _entries.Add(entry);
            if (_entries.Count > 2000) _entries.RemoveRange(0, _entries.Count - 2000);
        }
        // stdout 은 MCP 모드에서 JSON-RPC 통로이므로 로그는 항상 stderr 로
        try { Console.Error.WriteLine($"[{level.ToString().ToLowerInvariant()}] {message}"); } catch { }
        Changed?.Invoke();
    }

    public static void Clear()
    {
        lock (Gate) _entries.Clear();
        Changed?.Invoke();
    }

    public static string Text
    {
        get
        {
            lock (Gate)
                return string.Join("\n", _entries.Select(e => $"{Fmt.FullDate(e.Date)} [{e.Level.ToString().ToLowerInvariant()}] {e.Message}"));
        }
    }
}

/// 디버그 모드와 상관없이 남기는 오류 기록 (%LOCALAPPDATA%\LearningXViewer\error.log)
public static class ErrorLog
{
    public static string FilePath => Path.Combine(AppPaths.Base, "error.log");

    public static void Write(string where, Exception e)
    {
        try { File.AppendAllText(FilePath, $"[{DateTimeOffset.Now:O}] {where}\n{e}\n\n"); } catch { }
        DebugLog.Log($"{where}: {e.Message}", LogLevel.Error);
    }
}

// MARK: - 오프라인 응답 캐시

public sealed class ResponseCache
{
    public string Directory { get; }

    public ResponseCache(string ns)
    {
        Directory = Path.Combine(AppPaths.Base, "Cache", ns);
        System.IO.Directory.CreateDirectory(Directory);
    }

    private string FileFor(string key)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))).ToLowerInvariant();
        return Path.Combine(Directory, hash + ".json");
    }

    public void Store<T>(T value, string key, JsonSerializerOptions options)
    {
        try
        {
            var path = FileFor(key);
            var tmp = path + ".tmp";
            File.WriteAllBytes(tmp, JsonSerializer.SerializeToUtf8Bytes(value, options));
            File.Move(tmp, path, true);
        }
        catch { }
    }

    public T? Load<T>(string key, JsonSerializerOptions options)
    {
        try
        {
            var path = FileFor(key);
            if (!File.Exists(path)) return default;
            return JsonSerializer.Deserialize<T>(File.ReadAllBytes(path), options);
        }
        catch { return default; }
    }

    public static void ClearAll()
    {
        try { System.IO.Directory.Delete(Path.Combine(AppPaths.Base, "Cache"), true); } catch { }
    }

    public static long TotalSize()
    {
        try
        {
            var dir = new DirectoryInfo(Path.Combine(AppPaths.Base, "Cache"));
            if (!dir.Exists) return 0;
            return dir.EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
        }
        catch { return 0; }
    }

    /// 네트워크가 끊겨 캐시를 쓴 경우 알림 (UI 에서 오프라인 표시)
    public static event Action? UsedCache;
    internal static void RaiseUsedCache() => UsedCache?.Invoke();
}

// MARK: - 셸 도우미

public static class Shell
{
    public static void Open(string? target)
    {
        if (string.IsNullOrWhiteSpace(target)) return;
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception e) { DebugLog.Log("열기 실패: " + target + " — " + e.Message, LogLevel.Error); }
    }

    public static void Open(Uri? uri) => Open(uri?.AbsoluteUri);

    /// 탐색기에서 파일을 선택한 상태로 보여준다.
    public static void Reveal(string path)
    {
        try
        {
            if (File.Exists(path))
                System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{path}\"");
            else if (System.IO.Directory.Exists(path))
                System.Diagnostics.Process.Start("explorer.exe", $"\"{path}\"");
            else
            {
                var dir = Path.GetDirectoryName(path);
                if (dir != null && System.IO.Directory.Exists(dir)) System.Diagnostics.Process.Start("explorer.exe", $"\"{dir}\"");
            }
        }
        catch { }
    }

    /// 폴더를 연다 (없으면 만든다)
    public static void OpenFolder(string path)
    {
        try { System.IO.Directory.CreateDirectory(path); } catch { }
        Open(path);
    }
}
