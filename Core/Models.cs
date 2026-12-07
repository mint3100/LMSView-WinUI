using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LMSView;

// MARK: - JSON 설정
// Canvas 응답은 snake_case 이므로 SnakeCaseLower 정책으로 읽고, 오프라인 캐시도 같은 형식으로 저장한다.
// LearningX 모델은 키를 명시적으로 지정한다.

public static class Json
{
    public static readonly JsonSerializerOptions Options = Create();

    /// JsonNode 를 문자열로 쓸 때 (한글을 이스케이프하지 않음)
    public static JsonSerializerOptions NodeOptions(bool indented) => new()
    {
        WriteIndented = indented,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver(),
    };

    private static JsonSerializerOptions Create()
    {
        var o = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
            PropertyNameCaseInsensitive = true,
            NumberHandling = JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.AllowNamedFloatingPointLiterals,
            IgnoreReadOnlyProperties = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };
        o.Converters.Add(new LooseDateConverter());
        o.Converters.Add(new FlexibleIDConverter());
        return o;
    }
}

/// 여러 형식의 날짜 문자열을 받아들이는 변환기 (못 읽으면 null)
public sealed class LooseDateConverter : JsonConverter<DateTimeOffset?>
{
    public override bool HandleNull => true;

    public override DateTimeOffset? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String) return Fmt.ParseLooseDate(reader.GetString());
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetDouble(out var d))
            return DateTimeOffset.FromUnixTimeMilliseconds((long)(d * 1000));
        reader.Skip();
        return null;
    }

    public override void Write(Utf8JsonWriter writer, DateTimeOffset? value, JsonSerializerOptions options)
    {
        if (value is { } v) writer.WriteStringValue(v.ToString("O")); else writer.WriteNullValue();
    }
}

// MARK: - Canvas REST API 모델

public sealed record CalendarLink
{
    public string? Ics { get; init; }
}

public sealed record UserProfile
{
    public int Id { get; init; }
    public string? Name { get; init; }
    public string? ShortName { get; init; }
    public string? PrimaryEmail { get; init; }
    public string? LoginId { get; init; }
    public string? AvatarUrl { get; init; }
    public CalendarLink? Calendar { get; init; }
}

public sealed record Term
{
    public int? Id { get; init; }
    public string? Name { get; init; }
    public DateTimeOffset? StartAt { get; init; }
    public DateTimeOffset? EndAt { get; init; }
}

public sealed record Teacher
{
    public int? Id { get; init; }
    public string? DisplayName { get; init; }
}

public sealed record Enrollment
{
    public string? Type { get; init; }
    public string? Role { get; init; }
    public string? EnrollmentState { get; init; }
    public double? ComputedCurrentScore { get; init; }
    public string? ComputedCurrentGrade { get; init; }
    public double? ComputedFinalScore { get; init; }
    public string? ComputedFinalGrade { get; init; }
}

public sealed record Course
{
    public int Id { get; init; }
    public string? Name { get; init; }
    public string? CourseCode { get; init; }
    public string? WorkflowState { get; init; }
    public Term? Term { get; init; }
    public List<Teacher>? Teachers { get; init; }
    public List<Enrollment>? Enrollments { get; init; }
    public string? ImageDownloadUrl { get; init; }
    public string? SyllabusBody { get; init; }
    public DateTimeOffset? StartAt { get; init; }
    public DateTimeOffset? EndAt { get; init; }
    public bool? AccessRestrictedByDate { get; init; }
    public bool? ApplyAssignmentGroupWeights { get; init; }

    public string DisplayName => Name ?? CourseCode ?? L("과목 {0}", Id);

    /// 확장 프로그램과 같은 규칙: "(2026-1) 과목명" 처럼 괄호로 시작하면 괄호 부분을 잘라낸다.
    public string CleanName => Clean(DisplayName);

    public static string Clean(string raw)
    {
        if (!raw.StartsWith('(')) return raw;
        var close = raw.IndexOf(')');
        if (close < 0) return raw;
        var rest = raw[(close + 1)..].Trim();
        return rest.Length == 0 ? raw : rest;
    }

    public Enrollment? StudentEnrollment =>
        Enrollments?.FirstOrDefault(e => e.Type is "student" or "StudentEnrollment") ?? Enrollments?.FirstOrDefault();

    public string TeacherNames
    {
        get
        {
            var names = (Teachers ?? new()).Select(t => t.DisplayName).Where(n => n != null).ToList();
            return names.Count == 0 ? "-" : string.Join(", ", names);
        }
    }
}

public sealed record Submission
{
    public int? Id { get; init; }
    public int? AssignmentId { get; init; }
    public double? Score { get; init; }
    public string? Grade { get; init; }
    public DateTimeOffset? SubmittedAt { get; init; }
    public DateTimeOffset? GradedAt { get; init; }
    public string? WorkflowState { get; init; }
    public bool? Late { get; init; }
    public bool? Missing { get; init; }
    public bool? Excused { get; init; }
    public int? Attempt { get; init; }
}

public enum SubmissionStatus { Graded, Submitted, Excused, Missing, Upcoming, NoDue, NotRequired }

public static class SubmissionStatusExt
{
    public static string Label(this SubmissionStatus s) => s switch
    {
        SubmissionStatus.Graded => L("채점 완료"),
        SubmissionStatus.Submitted => L("제출 완료"),
        SubmissionStatus.Excused => L("면제"),
        SubmissionStatus.Missing => L("미제출"),
        SubmissionStatus.Upcoming => L("제출 전"),
        SubmissionStatus.NoDue => L("기한 없음"),
        _ => L("제출 불필요")
    };
}

public sealed record Assignment
{
    public int Id { get; init; }
    public string? Name { get; init; }
    public string? Description { get; init; }
    public DateTimeOffset? DueAt { get; init; }
    public DateTimeOffset? UnlockAt { get; init; }
    public DateTimeOffset? LockAt { get; init; }
    public double? PointsPossible { get; init; }
    public string? HtmlUrl { get; init; }
    public int? CourseId { get; init; }
    public int? AssignmentGroupId { get; init; }
    public List<string>? SubmissionTypes { get; init; }
    public bool? LockedForUser { get; init; }
    public bool? IsQuizAssignment { get; init; }
    public bool? OmitFromFinalGrade { get; init; }
    public Submission? Submission { get; init; }

    public string Title => Name ?? L("제목 없음");

    public bool NeedsSubmission
    {
        get
        {
            var types = SubmissionTypes ?? new();
            if (types.Count == 0) return false;
            return !types.All(t => t is "none" or "on_paper" or "not_graded");
        }
    }

    public bool IsDone
    {
        get
        {
            if (Submission is not { } s) return false;
            if (s.Excused == true || s.SubmittedAt != null) return true;
            return s.WorkflowState switch
            {
                "submitted" or "pending_review" => true,
                "graded" => s.Score != null,
                _ => false
            };
        }
    }

    public bool IsGraded => Submission is { WorkflowState: "graded", Score: not null };

    public SubmissionStatus Status(DateTimeOffset? now = null)
    {
        var n = now ?? DateTimeOffset.Now;
        if (Submission?.Excused == true) return SubmissionStatus.Excused;
        if (IsGraded) return SubmissionStatus.Graded;
        if (IsDone) return SubmissionStatus.Submitted;
        if (!NeedsSubmission) return SubmissionStatus.NotRequired;
        if (DueAt is not { } due) return SubmissionStatus.NoDue;
        return due < n ? SubmissionStatus.Missing : SubmissionStatus.Upcoming;
    }
}

public sealed record Author
{
    public int? Id { get; init; }
    public string? DisplayName { get; init; }
    public string? AvatarImageUrl { get; init; }
}

public sealed record Attachment
{
    public int Id { get; init; }
    public string? DisplayName { get; init; }
    public string? Filename { get; init; }
    public string? Url { get; init; }
    public long? Size { get; init; }
    [JsonPropertyName("content-type")] public string? ContentType { get; init; }

    public string Name => DisplayName ?? Filename ?? L("첨부파일");
}

public sealed record DiscussionTopic
{
    public int Id { get; init; }
    public string? Title { get; init; }
    public string? Message { get; init; }
    public DateTimeOffset? PostedAt { get; init; }
    public DateTimeOffset? LastReplyAt { get; init; }
    public string? HtmlUrl { get; init; }
    public Author? Author { get; init; }
    public string? UserName { get; init; }
    public string? ReadState { get; init; }
    public int? UnreadCount { get; init; }
    public int? DiscussionSubentryCount { get; init; }
    public string? ContextCode { get; init; }
    public List<Attachment>? Attachments { get; init; }
    public bool? Pinned { get; init; }
    public bool? Locked { get; init; }

    public int? CourseId => ContextCode is { } c && c.StartsWith("course_", StringComparison.Ordinal) && int.TryParse(c["course_".Length..], out var id) ? id : null;
    public string AuthorName => Author?.DisplayName ?? UserName ?? "-";
    public bool IsUnread => ReadState == "unread";
}

public sealed record DiscussionEntry
{
    public int Id { get; init; }
    public string? UserName { get; init; }
    public string? Message { get; init; }
    public DateTimeOffset? CreatedAt { get; init; }
    public List<DiscussionEntry>? RecentReplies { get; init; }
    public bool? HasMoreReplies { get; init; }
}

public sealed record ModuleItemCompletion
{
    public string? Type { get; init; }
    public bool? Completed { get; init; }
}

public sealed record ModuleItemDetails
{
    public DateTimeOffset? DueAt { get; init; }
    public double? PointsPossible { get; init; }
    public bool? LockedForUser { get; init; }
    public DateTimeOffset? UnlockAt { get; init; }
    public DateTimeOffset? LockAt { get; init; }
}

public sealed record ModuleItem
{
    public int Id { get; init; }
    public string? Title { get; init; }
    public string? Type { get; init; }
    public string? HtmlUrl { get; init; }
    public string? Url { get; init; }
    public int? ContentId { get; init; }
    public string? PageUrl { get; init; }
    public string? ExternalUrl { get; init; }
    public int? Indent { get; init; }
    public ModuleItemCompletion? CompletionRequirement { get; init; }
    public ModuleItemDetails? ContentDetails { get; init; }
}

public sealed record CourseModule
{
    public int Id { get; init; }
    public string? Name { get; init; }
    public int? Position { get; init; }
    public DateTimeOffset? UnlockAt { get; init; }
    public string? State { get; init; }
    public DateTimeOffset? CompletedAt { get; init; }
    public int? ItemsCount { get; init; }
    public string? ItemsUrl { get; init; }
    public List<ModuleItem>? Items { get; set; }
}

public sealed record CanvasFile
{
    public int Id { get; init; }
    public string? DisplayName { get; init; }
    public string? Filename { get; init; }
    public long? Size { get; init; }
    public string? Url { get; init; }
    public DateTimeOffset? CreatedAt { get; init; }
    public DateTimeOffset? UpdatedAt { get; init; }
    [JsonPropertyName("content-type")] public string? ContentType { get; init; }
    public int? FolderId { get; init; }
    public bool? LockedForUser { get; init; }
    public string? MimeClass { get; init; }

    public string Name => DisplayName ?? Filename ?? L("파일 {0}", Id);
}

public sealed record Folder
{
    public int Id { get; init; }
    public string? Name { get; init; }
    public string? FullName { get; init; }
    public int? ParentFolderId { get; init; }
}

public sealed record Quiz
{
    public int Id { get; init; }
    public string? Title { get; init; }
    public string? HtmlUrl { get; init; }
    public string? Description { get; init; }
    public DateTimeOffset? DueAt { get; init; }
    public DateTimeOffset? UnlockAt { get; init; }
    public DateTimeOffset? LockAt { get; init; }
    public double? PointsPossible { get; init; }
    public int? QuestionCount { get; init; }
    public int? TimeLimit { get; init; }
    public int? AllowedAttempts { get; init; }
    public string? QuizType { get; init; }
    public bool? LockedForUser { get; init; }
}

public sealed record WikiPage
{
    public string Url { get; init; } = "";
    public string? Title { get; init; }
    public string? Body { get; init; }
    public DateTimeOffset? CreatedAt { get; init; }
    public DateTimeOffset? UpdatedAt { get; init; }
    public string? HtmlUrl { get; init; }
    public bool? FrontPage { get; init; }
}

public sealed record AssignmentGroup
{
    public int Id { get; init; }
    public string? Name { get; init; }
    public int? Position { get; init; }
    public double? GroupWeight { get; init; }
    public List<Assignment>? Assignments { get; init; }
}

public sealed record CalendarEventItem
{
    public FlexibleID Id { get; init; } = new("");
    public string? Title { get; init; }
    public DateTimeOffset? StartAt { get; init; }
    public DateTimeOffset? EndAt { get; init; }
    public bool? AllDay { get; init; }
    public string? Description { get; init; }
    public string? LocationName { get; init; }
    public string? ContextCode { get; init; }
    public string? HtmlUrl { get; init; }
    public string? Type { get; init; }
    public Assignment? Assignment { get; init; }

    public int? CourseId => ContextCode is { } c && c.StartsWith("course_", StringComparison.Ordinal) && int.TryParse(c["course_".Length..], out var id) ? id : null;
}

public sealed record Participant
{
    public int Id { get; init; }
    public string? Name { get; init; }
    public string? FullName { get; init; }
}

public sealed record ConversationMessage
{
    public int Id { get; init; }
    public DateTimeOffset? CreatedAt { get; init; }
    public string? Body { get; init; }
    public int? AuthorId { get; init; }
    public List<Attachment>? Attachments { get; init; }
}

public sealed record Conversation
{
    public int Id { get; init; }
    public string? Subject { get; init; }
    public string? LastMessage { get; init; }
    public DateTimeOffset? LastMessageAt { get; init; }
    public string? WorkflowState { get; init; }
    public int? MessageCount { get; init; }
    public string? ContextName { get; init; }
    public bool? Starred { get; init; }
    public List<Participant>? Participants { get; init; }
    public List<ConversationMessage>? Messages { get; init; }

    public bool IsUnread => WorkflowState == "unread";
}

/// 숫자/문자열 어느 쪽으로 와도 받아들이는 ID
[JsonConverter(typeof(FlexibleIDConverter))]
public sealed record FlexibleID(string Value)
{
    public int? Int => int.TryParse(Value, out var i) ? i : null;
    public override string ToString() => Value;
}

public sealed class FlexibleIDConverter : JsonConverter<FlexibleID>
{
    public override FlexibleID? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.Number:
                if (reader.TryGetInt64(out var l)) return new FlexibleID(l.ToString());
                return new FlexibleID(((long)reader.GetDouble()).ToString());
            case JsonTokenType.String:
                return new FlexibleID(reader.GetString() ?? "");
            case JsonTokenType.Null:
                return null;
            default:
                throw new JsonException("ID 형식 오류");
        }
    }

    public override void Write(Utf8JsonWriter writer, FlexibleID value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Value);
}
