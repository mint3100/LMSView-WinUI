using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LMSView;

// MARK: - LearningX 전용 API (/learningx/api/v1) 모델
// 기존 크롬 확장 프로그램(LMS 요약)이 사용하던 엔드포인트와 같은 구조.

public sealed record LXTermsResponse
{
    [JsonPropertyName("enrollment_terms")] public List<LXTerm> EnrollmentTerms { get; init; } = new();
}

public sealed record LXTerm
{
    [JsonPropertyName("id")] public int Id { get; init; }
    [JsonPropertyName("name")] public string? Name { get; init; }
    [JsonPropertyName("default")] public bool? IsDefault { get; init; }
}

public sealed record LXCourse
{
    [JsonPropertyName("id")] public int Id { get; init; }
    [JsonPropertyName("name")] public string? Name { get; init; }
}

public sealed record LXTodosResponse
{
    [JsonPropertyName("to_dos")] public List<LXTodoGroup> ToDos { get; init; } = new();
}

public sealed record LXTodoGroup
{
    [JsonPropertyName("course_id")] public FlexibleID CourseId { get; init; } = new("");
    [JsonPropertyName("todo_list")] public List<LXTodoItem> TodoList { get; init; } = new();
}

public enum LXItemType { Video, Assignment, Quiz, Other }

public static class LXItemTypeExt
{
    public static LXItemType Parse(string? raw) => raw switch
    {
        "commons" => LXItemType.Video,
        "assignment" => LXItemType.Assignment,
        "quiz" => LXItemType.Quiz,
        _ => LXItemType.Other
    };

    public static string Label(this LXItemType t) => t switch
    {
        LXItemType.Video => L("영상"),
        LXItemType.Assignment => L("과제"),
        LXItemType.Quiz => L("퀴즈"),
        _ => L("기타")
    };

    public static string SummaryLabel(this LXItemType t) => t == LXItemType.Video ? L("동영상") : t.Label();

    public static string Icon(this LXItemType t) => t switch
    {
        LXItemType.Video => Icons.Video,
        LXItemType.Assignment => Icons.Document,
        LXItemType.Quiz => Icons.Question,
        _ => Icons.Pin
    };

    public static readonly LXItemType[] Summary = { LXItemType.Video, LXItemType.Assignment, LXItemType.Quiz };
}

public sealed record LXTodoItem
{
    [JsonPropertyName("id")] public FlexibleID? Id { get; init; }
    [JsonPropertyName("component_id")] public FlexibleID? ComponentId { get; init; }
    [JsonPropertyName("component_type")] public string? ComponentType { get; init; }
    [JsonPropertyName("title")] public string? Title { get; init; }
    [JsonPropertyName("due_date")] public string? DueDate { get; init; }
    [JsonPropertyName("html_url")] public string? HtmlUrl { get; init; }

    public LXItemType Kind => LXItemTypeExt.Parse(ComponentType);
    public DateTimeOffset? Due => Fmt.ParseLooseDate(DueDate);
    /// 확장 프로그램과 동일: component_id 가 우선, 없으면 id
    public string? TargetId => (ComponentId ?? Id)?.Value;
    public string DisplayTitle => Title ?? L("제목 없음");
}

/// 동영상 진도율 (attendance_items/{id})
public sealed record LXProgress(double Duration, double Progress, bool Completed)
{
    public int Percent => Duration > 0 ? Math.Min(100, (int)(Progress / Duration * 100)) : 0;
}

public abstract record LXProgressState
{
    public sealed record Loading : LXProgressState;
    public sealed record Loaded(LXProgress Value) : LXProgressState;
    public sealed record Failed(string Message) : LXProgressState;
}

/// 기간이 있는 할 일 하나를 화면/알림에서 공통으로 다루기 위한 형태
public sealed record DeadlineItem
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public int CourseId { get; init; }
    public required string CourseName { get; init; }
    public DateTimeOffset Due { get; init; }
    /// null 이면 Canvas 과제
    public LXItemType? LearningXType { get; init; }
    public string? Url { get; init; }

    public string KindLabel => LearningXType?.Label() ?? L("과제");
    public string Icon => LearningXType?.Icon() ?? Icons.Document;
    public Windows.UI.Color IconColor => LearningXType is { } t ? Palette.Lx(t) : Palette.LxAssignment;
}

// MARK: - 범용 JSON 값 읽기

public static class JsonExt
{
    public static JsonElement? Get(this JsonElement e, string key) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) ? v : null;

    public static JsonElement? Get(this JsonElement? e, string key) => e is { } v ? v.Get(key) : null;

    public static string? Str(this JsonElement? e)
    {
        if (e is not { } v) return null;
        return v.ValueKind switch
        {
            JsonValueKind.String => v.GetString(),
            JsonValueKind.Number => v.TryGetInt64(out var l) ? l.ToString(CultureInfo.InvariantCulture)
                                    : v.GetDouble() is var d && d == Math.Round(d) ? ((long)d).ToString(CultureInfo.InvariantCulture)
                                    : v.GetDouble().ToString(CultureInfo.InvariantCulture),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => null
        };
    }

    public static double? Dbl(this JsonElement? e)
    {
        if (e is not { } v) return null;
        return v.ValueKind switch
        {
            JsonValueKind.Number => v.GetDouble(),
            JsonValueKind.String => double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null,
            JsonValueKind.True => 1,
            JsonValueKind.False => 0,
            _ => null
        };
    }

    public static bool? Bool(this JsonElement? e)
    {
        if (e is not { } v) return null;
        return v.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number => v.GetDouble() != 0,
            JsonValueKind.String => (v.GetString() ?? "").ToLowerInvariant() is "true" or "1" or "y" or "yes",
            _ => null
        };
    }

    public static bool IsNullOrMissing(this JsonElement? e) => e is not { } v || v.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined;

    public static IEnumerable<JsonElement> Items(this JsonElement? e) =>
        e is { ValueKind: JsonValueKind.Array } v ? v.EnumerateArray() : Enumerable.Empty<JsonElement>();
}

// MARK: - JWT (xn_api_token)

public static class JWT
{
    public static JsonElement? Payload(string token)
    {
        var parts = token.Split('.');
        if (parts.Length < 2) return null;
        var b64 = parts[1].Replace('-', '+').Replace('_', '/');
        while (b64.Length % 4 != 0) b64 += "=";
        try
        {
            var data = Convert.FromBase64String(b64);
            using var doc = JsonDocument.Parse(data);
            return doc.RootElement.Clone();
        }
        catch { return null; }
    }

    /// 확장 프로그램과 동일하게 토큰 안의 user_login(학번)을 꺼낸다.
    public static string? UserLogin(string? token) => token == null ? null : Payload(token).Get("user_login").Str();

    public static DateTimeOffset? Expiry(string? token)
    {
        if (token == null || Payload(token).Get("exp").Dbl() is not { } exp) return null;
        return DateTimeOffset.FromUnixTimeSeconds((long)exp);
    }

    public static bool IsExpired(string token) => Expiry(token) is { } e && e < DateTimeOffset.Now;
}

// MARK: - 출석 (modules?include_detail=true 의 attendance_item)

public enum AttendanceKind { Attended, Late, Absent, Excused, Pending, Upcoming, Undecided, NotTracked, Other }

public readonly record struct AttendanceStatus(AttendanceKind Kind, string? Raw = null)
{
    public static readonly AttendanceStatus Attended = new(AttendanceKind.Attended);
    public static readonly AttendanceStatus Late = new(AttendanceKind.Late);
    public static readonly AttendanceStatus Absent = new(AttendanceKind.Absent);
    public static readonly AttendanceStatus Excused = new(AttendanceKind.Excused);
    public static readonly AttendanceStatus Pending = new(AttendanceKind.Pending);
    public static readonly AttendanceStatus Upcoming = new(AttendanceKind.Upcoming);
    public static readonly AttendanceStatus Undecided = new(AttendanceKind.Undecided);
    public static readonly AttendanceStatus NotTracked = new(AttendanceKind.NotTracked);

    /// 저장에 쓰는 고정 이름 (한국어 원문, 화면 언어와 관계없음)
    public string Key => Kind switch
    {
        AttendanceKind.Attended => K("출석"),
        AttendanceKind.Late => K("지각"),
        AttendanceKind.Absent => K("결석"),
        AttendanceKind.Excused => K("공결"),
        AttendanceKind.Pending => K("수강 필요"),
        AttendanceKind.Upcoming => K("공개 전"),
        AttendanceKind.Undecided => K("미판정"),
        AttendanceKind.NotTracked => K("출석 미반영"),
        _ => Raw ?? "-"
    };

    /// 화면에 보이는 이름
    public string Label => Kind switch
    {
        AttendanceKind.Other => Raw ?? "-",
        AttendanceKind.Attended => L("출석#상태"), // 과목 탭 '출석'(Attendance) 과 다른 뜻 (Present)
        _ => L(Key),
    };

    /// 주차 요약에서 더 나쁜 상태가 우선하도록 하는 순위
    public int Severity => Kind switch
    {
        AttendanceKind.Absent => 6,
        AttendanceKind.Late => 5,
        AttendanceKind.Pending => 4,
        AttendanceKind.Undecided or AttendanceKind.Other => 3,
        AttendanceKind.Excused => 2,
        AttendanceKind.Attended => 1,
        AttendanceKind.Upcoming => 0,
        _ => -1
    };

    /// 출석률 계산에 들어가는 판정 완료 상태인지
    public bool IsJudged => Kind is AttendanceKind.Attended or AttendanceKind.Late or AttendanceKind.Absent or AttendanceKind.Excused;

    public Windows.UI.Color Color => Kind switch
    {
        AttendanceKind.Attended => Palette.LxAssignment,
        AttendanceKind.Late => Palette.Orange,
        AttendanceKind.Absent => Palette.Red,
        AttendanceKind.Excused => Palette.Blue,
        AttendanceKind.Pending => Palette.LxVideo,
        AttendanceKind.Upcoming => Palette.WithAlpha(Palette.Gray, 0.35),
        AttendanceKind.NotTracked => Palette.WithAlpha(Palette.Gray, 0.2),
        _ => Palette.Gray
    };

    /// 배지 등 글자색으로 쓸 진한 색
    public Windows.UI.Color SolidColor => Kind is AttendanceKind.Upcoming or AttendanceKind.NotTracked ? Palette.Gray : Color;

    public string Icon => Kind switch
    {
        AttendanceKind.Attended => Icons.CompletedSolid,
        AttendanceKind.Late => Icons.Clock,
        AttendanceKind.Absent => Icons.ErrorBadge,
        AttendanceKind.Excused => Icons.Shield,
        AttendanceKind.Pending => Icons.PlaySolid,
        AttendanceKind.Upcoming => Icons.Lock,
        AttendanceKind.NotTracked => Icons.Remove,
        _ => Icons.Question
    };
}

public sealed record AttendanceItem
{
    public int CourseId { get; init; }
    public string ItemId { get; init; } = "";
    public string? ModuleItemId { get; init; }
    public string? ModuleTitle { get; init; }
    public string Title { get; init; } = "";
    public int? Week { get; init; }
    public int? Lesson { get; init; }
    public DateTimeOffset? UnlockAt { get; init; }
    public DateTimeOffset? DueAt { get; init; }
    public DateTimeOffset? LateAt { get; init; }
    public string? PeriodStatus { get; init; }
    public string? RawStatus { get; init; }
    public bool Completed { get; init; }
    public bool UseAttendance { get; init; }
    public string? ContentType { get; init; }
    public double? Duration { get; init; }
    /// 강의 콘텐츠 종류 (commons = 동영상 등 Commons 콘텐츠)
    public string? ItemContentType { get; init; }
    /// Commons 콘텐츠 ID 와 뷰어 주소 (영상 재생/다운로드용)
    public string? MediaContentId { get; init; }
    public string? ViewUrl { get; init; }
    public double? FileSize { get; init; }

    public string Id => $"{CourseId}_{ItemId}";

    public bool IsVideo => ItemContentType == "commons" && MediaContentId != null && ViewUrl != null;

    /// 저장 파일 이름: "03주차 2차시 - 제목"
    public string FileBaseName
    {
        get
        {
            var prefix = "";
            if (Week is { } w) prefix = L("{0:00}주차", w) + (Lesson is { } l ? L(" {0}차시", l) : "") + " - ";
            return FileLocations.Sanitize(prefix + Title);
        }
    }

    public AttendanceStatus Status(DateTimeOffset? now = null)
    {
        var n = now ?? DateTimeOffset.Now;
        if (!UseAttendance) return AttendanceStatus.NotTracked;
        switch (RawStatus)
        {
            case "attendance": return AttendanceStatus.Attended;
            case "late" or "tardy": return AttendanceStatus.Late;
            case "absent" or "absence": return AttendanceStatus.Absent;
            case "excused" or "official": return AttendanceStatus.Excused;
            case null or "none" or "": break;
            default: return new AttendanceStatus(AttendanceKind.Other, RawStatus);
        }
        if (UnlockAt is { } u && u > n) return AttendanceStatus.Upcoming;
        switch (PeriodStatus)
        {
            case "open" or "late": return Completed ? AttendanceStatus.Undecided : AttendanceStatus.Pending;
            case "before" or "not_open" or "unopened" or "ready": return AttendanceStatus.Upcoming;
            default:
                if ((LateAt ?? DueAt) is { } late && late > n) return Completed ? AttendanceStatus.Undecided : AttendanceStatus.Pending;
                return AttendanceStatus.Undecided;
        }
    }

    public string PeriodLabel => PeriodStatus switch
    {
        "open" => L("출석 인정 기간"),
        "late" => L("지각 인정 기간"),
        "late_after" => L("기간 종료"),
        "before" or "not_open" or "unopened" or "ready" => L("공개 전"),
        null => "-",
        var s => s
    };

    /// 지금 들어야 하는 강의인지 (수강/지각 기간 중이고 미완료)
    public bool NeedsWatching => Status().Kind == AttendanceKind.Pending;

    /// 출석으로 인정받을 수 있는 마지막 시각 (지각 기간 포함)
    public DateTimeOffset? FinalDeadline => LateAt ?? DueAt;

    /// modules?include_detail=true 응답의 한 항목에서 만든다.
    public static AttendanceItem? Parse(int courseId, string? moduleTitle, JsonElement item)
    {
        if (item.Get("content_type").Str() != "attendance_item") return null;
        var data = item.Get("content_data");
        var itemId = item.Get("content_id").Str() ?? data.Get("item_id").Str();
        if (itemId == null) return null;
        var contentData = data.Get("item_content_data");
        static int? AsInt(JsonElement? v) => v.Dbl() is { } d ? (int)d : null;
        return new AttendanceItem
        {
            CourseId = courseId,
            ItemId = itemId,
            ModuleItemId = item.Get("module_item_id").Str(),
            ModuleTitle = moduleTitle,
            Title = item.Get("title").Str() ?? data.Get("title").Str() ?? L("제목 없음"),
            Week = AsInt(data.Get("week_position")),
            Lesson = AsInt(data.Get("lesson_position")),
            UnlockAt = Fmt.ParseLooseDate(data.Get("unlock_at").Str()),
            DueAt = Fmt.ParseLooseDate(data.Get("due_at").Str()),
            LateAt = Fmt.ParseLooseDate(data.Get("late_at").Str()),
            PeriodStatus = data.Get("lecture_period_status").Str(),
            RawStatus = item.Get("attendance_status").Str(),
            Completed = item.Get("completed").Bool() ?? false,
            UseAttendance = data.Get("use_attendance").Bool() ?? true,
            ContentType = contentData.Get("content_type").Str() ?? data.Get("item_content_type").Str(),
            Duration = contentData.Get("duration").Dbl(),
            ItemContentType = data.Get("item_content_type").Str(),
            MediaContentId = contentData.Get("content_id").Str(),
            ViewUrl = contentData.Get("view_url").Str(),
            FileSize = contentData.Get("total_file_size").Dbl(),
        };
    }

    /// 주차·차시 순 정렬 키
    public static int Compare(AttendanceItem a, AttendanceItem b)
    {
        var c = (a.Week ?? int.MaxValue).CompareTo(b.Week ?? int.MaxValue);
        if (c != 0) return c;
        c = (a.Lesson ?? int.MaxValue).CompareTo(b.Lesson ?? int.MaxValue);
        if (c != 0) return c;
        return (a.DueAt ?? DateTimeOffset.MaxValue).CompareTo(b.DueAt ?? DateTimeOffset.MaxValue);
    }
}

public sealed class AttendanceSummary
{
    public int Attended, Late, Absent, Excused, Pending, Upcoming, Undecided, Tracked;

    public AttendanceSummary(IEnumerable<AttendanceItem> items, DateTimeOffset? now = null)
    {
        foreach (var item in items)
        {
            var s = item.Status(now);
            if (s.Kind != AttendanceKind.NotTracked) Tracked++;
            switch (s.Kind)
            {
                case AttendanceKind.Attended: Attended++; break;
                case AttendanceKind.Late: Late++; break;
                case AttendanceKind.Absent: Absent++; break;
                case AttendanceKind.Excused: Excused++; break;
                case AttendanceKind.Pending: Pending++; break;
                case AttendanceKind.Upcoming: Upcoming++; break;
                case AttendanceKind.Undecided or AttendanceKind.Other: Undecided++; break;
            }
        }
    }

    public int Judged => Attended + Late + Absent + Excused;

    /// 출석 + 공결을 출석으로, 지각은 출석으로 세지 않은 비율 (판정된 항목 기준)
    public double? Rate => Judged > 0 ? (double)(Attended + Excused) / Judged * 100 : null;
}

/// 모듈 상세(JSON 배열)에서 출석 항목을 꺼낸다.
public static class AttendanceParser
{
    public static List<AttendanceItem> FromModules(int courseId, JsonElement modules)
    {
        var items = new List<AttendanceItem>();
        if (modules.ValueKind != JsonValueKind.Array) return items;
        foreach (var m in modules.EnumerateArray())
        {
            var title = m.Get("title").Str();
            foreach (var mi in m.Get("module_items").Items())
            {
                if (AttendanceItem.Parse(courseId, title, mi) is { } a) items.Add(a);
            }
        }
        return items;
    }
}

public static class StringExt
{
    public static bool ContainsCI(this string? s, string? q) =>
        s != null && q != null && s.Contains(q, StringComparison.CurrentCultureIgnoreCase);

    /// HTML 태그를 지운 짧은 미리보기
    public static string StrippedHTML(this string s)
    {
        var t = System.Text.RegularExpressions.Regex.Replace(s, "<[^>]+>", " ");
        foreach (var (k, v) in new[] { ("&nbsp;", " "), ("&amp;", "&"), ("&lt;", "<"), ("&gt;", ">"), ("&quot;", "\""), ("&#39;", "'") })
            t = t.Replace(k, v);
        return System.Text.RegularExpressions.Regex.Replace(t, "\\s+", " ").Trim();
    }

    public static string HtmlEscaped(this string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    /// 숫자가 들어간 이름을 사람 순서로 비교 (Finder 정렬과 비슷하게)
    public static int NaturalCompare(string a, string b) => StrCmpLogicalW(a, b);

    [System.Runtime.InteropServices.DllImport("shlwapi.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int StrCmpLogicalW(string x, string y);
}
