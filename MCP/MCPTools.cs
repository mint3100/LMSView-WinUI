using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace LMSView;

/// MCP 로 노출하는 LMS 도구들. 모든 시간은 이 PC 의 시간대(ISO 8601, 예: +09:00)로 돌려준다.
public static class MCPTools
{
    public const string Instructions = """
    LMS View (LearningX Viewer): 사용자의 LearningX 2.0(Canvas 기반) LMS 계정에 연결된 도구입니다.
    - 과목, 마감(과제·동영상·퀴즈), 공지, 모듈, 파일, 성적, 출석, 캘린더, 메시지를 조회할 수 있습니다.
    - 무엇을 해야 하는지 물으면 get_upcoming_deadlines 와 get_learningx_todos 를 먼저 쓰세요.
    - course_id 는 list_courses 로 확인합니다. 과목 이름으로 요청받으면 list_courses 로 ID를 찾으세요.
    - 시간은 모두 사용자 현지 시간대(ISO 8601)입니다. remaining 필드는 남은 시간을 사람이 읽기 쉽게 적은 것입니다.
    - 강의 동영상은 '파일' 메뉴가 아니라 LearningX 강의 콘텐츠에 있습니다. 영상 관련 요청에는 list_lecture_videos, download_lecture_video, get_video_downloads, open_lecture_video 를 쓰세요.
    - 영상 다운로드는 시작만 하고 바로 응답합니다. 진행 상황은 get_video_downloads 로 확인하세요. 받은 영상은 개인 학습용이며, 다운로드한 영상 시청은 출석에 반영되지 않습니다.
    - reply_conversation 은 실제로 메시지를 보내고, download_file / download_lecture_video 는 이 PC 에 파일을 저장합니다. 사용자가 원할 때만 쓰세요.
    - 동영상 진도·출석은 LearningX 세션이 필요합니다. 만료되었다는 오류가 나면 사용자에게 LMS View 앱에서 LMS에 다시 로그인해 달라고 안내하세요.
    """;

    // MARK: - 도구 정의

    private static JsonObject Tool(string name, string title, string description, JsonObject? properties = null,
                                   string[]? required = null, bool readOnly = true, bool destructive = false)
    {
        var req = new JsonArray();
        foreach (var r in required ?? Array.Empty<string>()) req.Add(r);
        return new JsonObject
        {
            ["name"] = name,
            ["title"] = title,
            ["description"] = description,
            ["inputSchema"] = new JsonObject { ["type"] = "object", ["properties"] = properties ?? new JsonObject(), ["required"] = req },
            ["annotations"] = new JsonObject
            {
                ["title"] = title, ["readOnlyHint"] = readOnly, ["destructiveHint"] = destructive,
                ["idempotentHint"] = readOnly, ["openWorldHint"] = true
            }
        };
    }

    private static JsonObject IntP(string d) => new() { ["type"] = "integer", ["description"] = d };
    private static JsonObject StrP(string d) => new() { ["type"] = "string", ["description"] = d };
    private static JsonObject BoolP(string d) => new() { ["type"] = "boolean", ["description"] = d };
    private static JsonObject EnumP(string d, params string[] values)
    {
        var arr = new JsonArray();
        foreach (var v in values) arr.Add(v);
        return new JsonObject { ["type"] = "string", ["description"] = d, ["enum"] = arr };
    }
    private static JsonObject CourseIdP() => IntP("과목 ID (list_courses 로 확인)");
    private static JsonObject TermIdP() => IntP("LearningX 학기 ID (list_learningx_terms, 생략하면 현재 학기)");

    public static JsonArray Definitions() => new()
    {
        Tool("get_profile", "내 정보", "LMS 사용자 정보와 연결 상태(Canvas 토큰, LearningX 세션)를 확인합니다."),
        Tool("list_courses", "수강 과목", "수강 중인 과목 목록(ID, 이름, 학기, 교수, 현재 점수)을 가져옵니다.",
            new JsonObject { ["include_past"] = BoolP("지난 학기 과목 포함 (기본 false)") }),
        Tool("get_upcoming_deadlines", "다가오는 마감",
            "아직 하지 않은 과제·동영상 강의·퀴즈의 마감을 가까운 순으로 모아 보여줍니다. (LearningX 할 일 + Canvas 미제출 과제)",
            new JsonObject { ["days"] = IntP("앞으로 며칠까지 볼지 (기본 14)"), ["term_id"] = TermIdP() }),
        Tool("get_learningx_todos", "LearningX 할 일",
            "LearningX 할 일 목록(동영상/과제/퀴즈)을 과목별로 가져옵니다. 동영상은 바로 열 수 있는 링크를 포함합니다.",
            new JsonObject { ["term_id"] = TermIdP() }),
        Tool("list_assignments", "과제 목록", "과목의 과제 목록과 제출 상태·점수를 가져옵니다.",
            new JsonObject { ["course_id"] = CourseIdP(), ["status"] = EnumP("상태 필터 (기본 all)", "all", "upcoming", "missing", "submitted", "graded") },
            new[] { "course_id" }),
        Tool("get_assignment", "과제 상세", "과제 설명(본문), 마감, 배점, 제출 방식, 내 제출 상태를 가져옵니다.",
            new JsonObject { ["course_id"] = CourseIdP(), ["assignment_id"] = IntP("과제 ID") }, new[] { "course_id", "assignment_id" }),
        Tool("list_announcements", "공지 목록", "최근 공지를 가져옵니다. course_id 를 빼면 모든 과목의 공지를 모읍니다.",
            new JsonObject
            {
                ["course_id"] = IntP("과목 ID (생략하면 전체 과목)"), ["days"] = IntP("최근 며칠 (기본 30)"),
                ["limit"] = IntP("최대 개수 (기본 20)"), ["include_body"] = BoolP("본문 포함 (기본 false)")
            }),
        Tool("get_announcement", "공지 상세", "공지 본문(텍스트)과 첨부파일을 가져옵니다.",
            new JsonObject { ["course_id"] = CourseIdP(), ["announcement_id"] = IntP("공지 ID") }, new[] { "course_id", "announcement_id" }),
        Tool("list_modules", "모듈", "과목의 주차별 모듈과 학습 항목(완료 여부, 마감)을 가져옵니다.",
            new JsonObject { ["course_id"] = CourseIdP() }, new[] { "course_id" }),
        Tool("get_page", "페이지", "과목 페이지 본문을 가져옵니다. page_url 을 빼면 과목 홈(첫 페이지)을 가져옵니다.",
            new JsonObject { ["course_id"] = CourseIdP(), ["page_url"] = StrP("페이지 URL 이름(slug)") }, new[] { "course_id" }),
        Tool("get_syllabus", "강의계획서", "과목 강의계획서 본문을 가져옵니다.", new JsonObject { ["course_id"] = CourseIdP() }, new[] { "course_id" }),
        Tool("list_files", "파일 목록", "과목 파일(강의자료) 목록을 가져옵니다.",
            new JsonObject { ["course_id"] = CourseIdP(), ["query"] = StrP("파일 이름 검색어") }, new[] { "course_id" }),
        Tool("download_file", "파일 다운로드",
            "LMS 파일을 이 PC 의 다운로드 폴더(Downloads\\LearningX\\<과목>\\)에 저장하고 경로를 돌려줍니다.",
            new JsonObject { ["file_id"] = IntP("파일 ID"), ["course_id"] = IntP("과목 ID (폴더 이름에 사용, 선택)") },
            new[] { "file_id" }, readOnly: false),
        Tool("get_grades", "성적",
            "성적을 가져옵니다. course_id 를 빼면 과목별 현재 점수, 넣으면 과제 그룹별 비중과 과제별 점수를 보여줍니다.",
            new JsonObject { ["course_id"] = IntP("과목 ID (선택)") }),
        Tool("get_attendance", "출석 현황",
            "LearningX 동영상 강의 출석 현황을 가져옵니다. course_id 를 빼면 과목별 출석률·지각·결석과 지금 들어야 할 강의, 넣으면 주차별 강의 목록을 보여줍니다.",
            new JsonObject { ["course_id"] = IntP("과목 ID (선택)"), ["term_id"] = TermIdP() }),
        Tool("get_video_progress", "동영상 진도율", "동영상 강의 하나의 시청 진도율을 조회합니다.",
            new JsonObject { ["course_id"] = CourseIdP(), ["item_id"] = StrP("출석 항목 ID (get_attendance 의 item_id)") },
            new[] { "course_id", "item_id" }),
        Tool("list_calendar_events", "캘린더", "과목 일정과 과제 마감 일정을 가져옵니다.",
            new JsonObject { ["days"] = IntP("앞으로 며칠 (기본 14)"), ["past_days"] = IntP("지난 며칠도 포함 (기본 0)") }),
        Tool("list_conversations", "받은 메시지", "LMS 받은 편지함의 대화 목록을 가져옵니다.",
            new JsonObject { ["scope"] = EnumP("범위 (기본 inbox)", "inbox", "unread", "starred", "sent"), ["limit"] = IntP("최대 개수 (기본 20)") }),
        Tool("get_conversation", "메시지 내용", "대화 하나의 모든 메시지를 가져옵니다.",
            new JsonObject { ["conversation_id"] = IntP("대화 ID") }, new[] { "conversation_id" }),
        Tool("reply_conversation", "메시지 답장",
            "대화에 답장을 보냅니다. 실제로 상대방(교수·조교 등)에게 메시지가 전송되므로 사용자가 내용을 확인한 뒤에만 사용하세요.",
            new JsonObject { ["conversation_id"] = IntP("대화 ID"), ["body"] = StrP("보낼 내용") },
            new[] { "conversation_id", "body" }, readOnly: false),
        Tool("list_lecture_videos", "강의 영상 목록",
            "LearningX 동영상 강의 목록을 가져옵니다. 출석이 끝난 영상도 포함하며, 이미 이 PC 에 저장된 영상은 경로를 함께 보여줍니다. course_id 를 빼면 이번 학기 전체 과목.",
            new JsonObject { ["course_id"] = IntP("과목 ID (선택)"), ["query"] = StrP("제목 검색어 (선택)"), ["term_id"] = TermIdP() }),
        Tool("download_lecture_video", "강의 영상 다운로드",
            "강의 영상을 Downloads\\LearningX\\<과목>\\강의 영상\\ 에 저장하기 시작합니다. 바로 응답하고 다운로드는 백그라운드에서 진행되므로 get_video_downloads 로 확인하세요. 이미 저장된 영상은 건너뜁니다. 개인 학습용으로만 사용해야 합니다.",
            new JsonObject
            {
                ["course_id"] = CourseIdP(),
                ["item_ids"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" }, ["description"] = "받을 영상의 item_id 목록 (list_lecture_videos 의 item_id)" },
                ["all"] = BoolP("true 면 이 과목의 공개된 영상을 모두 받음")
            },
            new[] { "course_id" }, readOnly: false),
        Tool("get_video_downloads", "영상 다운로드 상태", "진행 중이거나 끝난 강의 영상 다운로드의 상태(진행률, 저장 경로)를 보여줍니다."),
        Tool("open_lecture_video", "강의 영상 열기",
            "강의 영상을 엽니다. mode=app: LMS View 앱 안 공식 플레이어 창(진도·출석 기록), mode=lms: 기본 브라우저의 공식 플레이어(진도·출석 기록), mode=app_speed: 앱의 배속 플레이어(출석 미반영, 저장된 파일이 있으면 그것을 재생), mode=file: 저장된 파일을 기본 영상 앱으로 엽니다.",
            new JsonObject { ["course_id"] = CourseIdP(), ["item_id"] = StrP("영상 item_id"), ["mode"] = EnumP("열기 방식 (기본 app)", "app", "lms", "app_speed", "file") },
            new[] { "course_id", "item_id" }, readOnly: false),
        Tool("list_learningx_terms", "LearningX 학기 목록", "LearningX 학기 목록과 현재 선택된 학기를 보여줍니다."),
        Tool("select_learningx_term", "LearningX 학기 선택",
            "이 대화에서 LearningX 할 일·출석·영상 도구가 기본으로 쓸 학기를 바꿉니다.",
            new JsonObject { ["term_id"] = IntP("학기 ID (list_learningx_terms)") }, new[] { "term_id" }),
        Tool("list_quizzes", "퀴즈 목록", "과목의 퀴즈 목록(마감, 문항 수, 제한 시간, 응시 횟수, 배점)을 가져옵니다.",
            new JsonObject { ["course_id"] = CourseIdP() }, new[] { "course_id" }),
        Tool("get_quiz", "퀴즈 상세", "퀴즈 안내문과 설정, 내 응시 기록(점수)을 가져옵니다.",
            new JsonObject { ["course_id"] = CourseIdP(), ["quiz_id"] = IntP("퀴즈 ID") }, new[] { "course_id", "quiz_id" }),
        Tool("list_discussions", "토론 목록", "과목의 토론 게시판 글 목록을 가져옵니다. (공지 제외)",
            new JsonObject { ["course_id"] = CourseIdP() }, new[] { "course_id" }),
        Tool("get_discussion", "토론 상세", "토론 글 본문과 댓글·답글을 가져옵니다.",
            new JsonObject { ["course_id"] = CourseIdP(), ["topic_id"] = IntP("토론 ID") }, new[] { "course_id", "topic_id" }),
        Tool("list_pages", "페이지 목록", "과목의 페이지 목록을 가져옵니다. 본문은 get_page 로 읽습니다.",
            new JsonObject { ["course_id"] = CourseIdP() }, new[] { "course_id" }),
        Tool("calculate_grade", "예상 점수 계산",
            "아직 채점되지 않은 과제에 가정 점수를 넣어 최종 점수를 계산합니다. (과제 그룹 비중 반영, 최저점 제외 규칙은 미반영)",
            new JsonObject
            {
                ["course_id"] = CourseIdP(),
                ["what_if"] = new JsonObject { ["type"] = "object", ["additionalProperties"] = new JsonObject { ["type"] = "number" }, ["description"] = "과제 ID → 가정 점수. 예: {\"275112\": 9}" }
            },
            new[] { "course_id" }),
        Tool("download_course_files", "과목 파일 전체 다운로드",
            "과목 파일(강의자료)을 폴더 구조 그대로 Downloads\\LearningX\\<과목>\\ 에 저장하기 시작합니다. 바로 응답하고 백그라운드에서 진행되므로 get_file_downloads 로 확인하세요. 같은 크기의 파일이 이미 있으면 건너뜁니다.",
            new JsonObject { ["course_id"] = CourseIdP(), ["query"] = StrP("파일 이름 검색어 (일부만 받을 때)") },
            new[] { "course_id" }, readOnly: false),
        Tool("get_file_downloads", "파일 다운로드 상태", "download_course_files 로 시작한 파일 다운로드의 진행 상황을 보여줍니다."),
        Tool("cancel_video_download", "영상 다운로드 취소", "진행 중이거나 대기 중인 강의 영상 다운로드를 취소합니다.",
            new JsonObject { ["course_id"] = IntP("과목 ID"), ["item_id"] = StrP("영상 item_id"), ["all"] = BoolP("true 면 모든 영상 다운로드 취소") },
            readOnly: false),
        Tool("export_calendar", "캘린더 내보내기",
            "mode=ics: 다가오는 마감을 .ics 파일로 Downloads\\LearningX\\ 에 저장합니다. mode=subscribe: LMS 캘린더 피드를 기본 캘린더 앱(webcal)으로 엽니다. mode=feed_url: 구독 주소만 돌려줍니다.",
            new JsonObject { ["mode"] = EnumP("방식 (기본 ics)", "ics", "subscribe", "feed_url"), ["days"] = IntP("ics 에 넣을 기간(일, 기본 60)") },
            readOnly: false),
        Tool("get_settings", "앱 설정 보기", "LMS View 앱 설정(알림, 자동 새로고침, 다운로드 폴더 등)을 보여줍니다."),
        Tool("update_settings", "앱 설정 바꾸기",
            "LMS View 앱 설정을 바꿉니다. 바꿀 항목만 settings 에 넣으세요. 항목 이름과 의미는 get_settings 로 확인합니다.",
            new JsonObject { ["settings"] = new JsonObject { ["type"] = "object", ["description"] = "예: {\"notifyReminders\": true, \"reminderLeadHours\": \"24,3,1\"}" } },
            new[] { "settings" }, readOnly: false),
        Tool("open_in_app", "앱에서 열기",
            "LMS View 앱을 앞으로 가져와 특정 화면을 엽니다. (앱이 꺼져 있으면 실행)",
            new JsonObject
            {
                ["screen"] = EnumP("화면", "dashboard", "todos", "attendance", "videos", "calendar", "grades", "inbox", "course"),
                ["course_id"] = IntP("screen=course 일 때 과목 ID"),
                ["tab"] = EnumP("screen=course 일 때 탭", "overview", "announcements", "assignments", "modules", "attendance",
                    "files", "quizzes", "discussions", "pages", "grades")
            },
            new[] { "screen" }, readOnly: false),
        Tool("open_learningx_login", "LearningX 로그인 열기",
            "LearningX 세션이 만료되었을 때 LMS View 앱의 LMS 로그인 창을 엽니다. 사용자가 직접 로그인해야 하며, 로그인하면 이 MCP 도구들도 자동으로 새 세션을 씁니다.",
            readOnly: false),
        Tool("search", "LMS 검색", "과목들의 과제·공지·파일·모듈 항목 제목에서 검색어를 찾습니다.",
            new JsonObject { ["query"] = StrP("검색어"), ["course_id"] = IntP("과목 ID (생략하면 수강 중인 전체 과목)") }, new[] { "query" }),
    };

    // MARK: - 실행

    public static async Task<string> Call(string name, MCPArgs args)
    {
        try
        {
            return await Route(name, args).ConfigureAwait(false);
        }
        catch (LMSException e) when (e.Kind is LMSErrorKind.LXExpired or LMSErrorKind.NoLXToken)
        {
            InvalidateLXToken();
            throw;
        }
    }

    private static void InvalidateLXToken()
    {
        lock (TokenLock)
        {
            _cachedLXToken = null;
            _lxCheckedAt = null;
        }
    }

    private static Task<string> Route(string name, MCPArgs a)
    {
        var c = Client();
        return name switch
        {
            "get_profile" => GetProfile(c),
            "list_courses" => ListCourses(c, a),
            "get_upcoming_deadlines" => UpcomingDeadlines(c, a),
            "get_learningx_todos" => LearningXTodos(c, a),
            "list_assignments" => ListAssignments(c, a),
            "get_assignment" => GetAssignment(c, a),
            "list_announcements" => ListAnnouncements(c, a),
            "get_announcement" => GetAnnouncement(c, a),
            "list_modules" => ListModules(c, a),
            "get_page" => GetPage(c, a),
            "get_syllabus" => GetSyllabus(c, a),
            "list_files" => ListFiles(c, a),
            "download_file" => DownloadFile(c, a),
            "get_grades" => GetGrades(c, a),
            "get_attendance" => GetAttendance(c, a),
            "get_video_progress" => VideoProgress(c, a),
            "list_calendar_events" => CalendarEvents(c, a),
            "list_conversations" => ListConversations(c, a),
            "get_conversation" => GetConversation(c, a),
            "reply_conversation" => Reply(c, a),
            "search" => Search(c, a),
            "list_lecture_videos" => ListLectureVideos(c, a),
            "download_lecture_video" => DownloadLectureVideo(c, a),
            "get_video_downloads" => Task.FromResult(VideoDownloadsStatus()),
            "open_lecture_video" => OpenLectureVideo(c, a),
            "list_learningx_terms" => ListTerms(c),
            "select_learningx_term" => SelectTerm(c, a),
            "list_quizzes" => ListQuizzes(c, a),
            "get_quiz" => GetQuiz(c, a),
            "list_discussions" => ListDiscussions(c, a),
            "get_discussion" => GetDiscussion(c, a),
            "list_pages" => ListPages(c, a),
            "calculate_grade" => CalculateGrade(c, a),
            "download_course_files" => DownloadCourseFiles(c, a),
            "get_file_downloads" => Task.FromResult(FileDownloadsStatus()),
            "cancel_video_download" => Task.FromResult(CancelVideoDownload(a)),
            "export_calendar" => ExportCalendar(c, a),
            "get_settings" => Task.FromResult(GetSettings()),
            "update_settings" => Task.FromResult(UpdateSettings(a)),
            "open_in_app" => OpenInApp(a),
            "open_learningx_login" => OpenLogin(),
            _ => throw new MCPToolError("알 수 없는 도구: " + name, unknownTool: true)
        };
    }

    public static string Describe(Exception error) => error switch
    {
        LMSException { Kind: LMSErrorKind.LXExpired or LMSErrorKind.NoLXToken } =>
            "LearningX 세션이 없거나 만료되었습니다. LMS View 앱을 열고 [설정 → LearningX]에서 LMS에 다시 로그인해 주세요.",
        LMSException { Kind: LMSErrorKind.InvalidToken } =>
            "Canvas API 토큰이 유효하지 않습니다. LMS View 앱에서 토큰을 다시 등록해 주세요.",
        _ => error.Message
    };

    /// 토큰은 프로세스당 한 번만 읽는다.
    /// LearningX 토큰은 만료되었을 때만 다시 읽어 앱이 갱신한 세션을 가져온다.
    private static readonly object TokenLock = new();
    private static string? _cachedCanvasToken;
    private static string? _cachedLXToken;
    private static DateTimeOffset? _lxCheckedAt;
    private static LMSClient? _cachedClient;

    private static LMSClient Client()
    {
        lock (TokenLock)
        {
            var url = LMSClient.Normalize(AppSettings.GetString("baseURL"))
                      ?? throw new MCPToolError("LMS View 앱에서 먼저 학교 LMS 주소와 API 토큰을 등록해 주세요.");
            _cachedCanvasToken ??= SecretStore.Get("canvasToken");
            var token = _cachedCanvasToken ?? throw new MCPToolError("LMS View 앱에서 먼저 LMS 주소와 API 토큰을 등록해 주세요.");
            var lxStale = _cachedLXToken == null || JWT.IsExpired(_cachedLXToken);
            if (lxStale && (DateTimeOffset.Now - (_lxCheckedAt ?? DateTimeOffset.MinValue)).TotalSeconds > 60)
            {
                _cachedLXToken = SecretStore.Get("lxToken");
                _lxCheckedAt = DateTimeOffset.Now;
            }
            if (_cachedClient is { } c && c.BaseURL == url && c.CanvasToken == token && c.LXToken == _cachedLXToken) return c;
            var client = new LMSClient(url, token, _cachedLXToken);
            _cachedClient = client;
            ClientStore.Current = client;
            return client;
        }
    }

    // MARK: - JSON 출력

    private sealed class LocalDateConverter : JsonConverter<DateTimeOffset>
    {
        public override DateTimeOffset Read(ref Utf8JsonReader reader, Type t, JsonSerializerOptions o) => DateTimeOffset.Parse(reader.GetString()!, CultureInfo.InvariantCulture);
        public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions o) => writer.WriteStringValue(Fmt.IsoLocal(value));
    }

    private static readonly JsonSerializerOptions OutOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new LocalDateConverter() },
    };

    private static string J(object value) => JsonSerializer.Serialize(value, value.GetType(), OutOptions);

    private static string Count(int n, object list) => J(new Dictionary<string, int> { ["count"] = n }) + "\n" + J(list);

    /// HTML 본문을 읽기 좋은 텍스트로
    public static string? Text(string? html)
    {
        if (string.IsNullOrEmpty(html)) return null;
        var s = html;
        s = Regex.Replace(s, "(?i)<br\\s*/?>", "\n");
        s = Regex.Replace(s, "(?i)</(p|div|h[1-6]|tr|li|blockquote)>", "\n");
        s = Regex.Replace(s, "(?i)<li[^>]*>", "• ");
        s = Regex.Replace(s, "(?i)<img[^>]*>", "[이미지]");
        s = Regex.Replace(s, "<[^>]+>", "");
        foreach (var (k, v) in new[] { ("&nbsp;", " "), ("&lt;", "<"), ("&gt;", ">"), ("&quot;", "\""), ("&#39;", "'"), ("&apos;", "'"), ("&amp;", "&") })
            s = s.Replace(k, v);
        s = Regex.Replace(s, "&#(\\d+);", m => int.TryParse(m.Groups[1].Value, out var code) && code is > 0 and < 0x110000 ? char.ConvertFromUtf32(code) : m.Value);
        s = Regex.Replace(s, "[ \\t]+\n", "\n");
        s = Regex.Replace(s, "\n{3,}", "\n\n");
        var o = s.Trim();
        return o.Length == 0 ? null : o;
    }

    private static string? Remaining(DateTimeOffset? d) => d is { } v ? Fmt.DDay(v) : null;

    // MARK: - 공통 데이터

    private static async Task<List<Course>> Courses(LMSClient c, bool includePast = false)
    {
        var q = LMSClient.Q(("include[]", "term"), ("include[]", "teachers"), ("include[]", "total_scores"));
        if (includePast) { q.Add(("state[]", "available")); q.Add(("state[]", "completed")); }
        else q.Add(("enrollment_state", "active"));
        var list = await c.GetAll<Course>("/api/v1/courses", q).ConfigureAwait(false);
        return list.Where(x => x.Name != null && x.AccessRestrictedByDate != true).ToList();
    }

    private static async Task<Dictionary<int, string>> CourseNames(LMSClient c)
    {
        try
        {
            var list = await Courses(c, includePast: true).ConfigureAwait(false);
            return list.GroupBy(x => x.Id).ToDictionary(g => g.Key, g => g.First().CleanName);
        }
        catch { return new(); }
    }

    private sealed record LXData(string? TermName, Dictionary<int, string> CourseNames, List<LXTodoGroup> Todos);

    /// 학기를 고르지 않으면 이번 MCP 세션에서 select 한 학기, 그것도 없으면 LMS 기본 학기
    private static int? _selectedTermId;

    private static async Task<List<LXTerm>> LxTerms(LMSClient c)
    {
        if (c.LXToken is not { } token || JWT.UserLogin(token) is not { } studentId) throw new LMSException(LMSErrorKind.NoLXToken);
        if (JWT.IsExpired(token)) throw new LMSException(LMSErrorKind.LXExpired);
        var terms = await c.LxGet<LXTermsResponse>($"/users/{studentId}/terms", LMSClient.Q(("include_invited_course_contained", "true"))).ConfigureAwait(false);
        return terms.EnrollmentTerms;
    }

    private static async Task<LXData> LearningX(LMSClient c, int? termId = null)
    {
        var terms = await LxTerms(c).ConfigureAwait(false);
        var wanted = termId ?? _selectedTermId;
        var term = terms.FirstOrDefault(t => t.Id == wanted) ?? terms.FirstOrDefault(t => t.IsDefault == true) ?? terms.FirstOrDefault();
        if (term == null) return new LXData(null, new(), new());
        var q = LMSClient.Q(("term_ids[]", term.Id.ToString()));
        var cs = c.LxGet<List<LXCourse>>("/learn_activities/courses", q);
        var td = c.LxGet<LXTodosResponse>("/learn_activities/to_dos", q);
        await Task.WhenAll(cs, td).ConfigureAwait(false);
        var names = cs.Result.GroupBy(x => x.Id).ToDictionary(g => g.Key, g => Course.Clean(g.First().Name ?? $"과목 {g.Key}"));
        return new LXData(term.Name, names, td.Result.ToDos);
    }

    private static Task<Dictionary<int, List<AttendanceItem>>> Attendance(LMSClient c, IEnumerable<int> courseIds) =>
        AppState.LoadModuleDetails(c, courseIds);

    private static string LectureURL(LMSClient c, string courseId, string? moduleItemId) =>
        moduleItemId is { } mid ? c.WebURL($"/courses/{courseId}/modules/items/{mid}").AbsoluteUri : c.WebURL($"/courses/{courseId}/modules").AbsoluteUri;

    // MARK: - 도구 구현

    private static async Task<string> GetProfile(LMSClient c)
    {
        var p = await c.Get<UserProfile>("/api/v1/users/self/profile", cache: false).ConfigureAwait(false);
        var tok = c.LXToken;
        return J(new
        {
            name = p.Name, loginId = p.LoginId, email = p.PrimaryEmail, lms = c.BaseURL.AbsoluteUri,
            learningxConnected = tok != null && !JWT.IsExpired(tok),
            learningxStudentId = JWT.UserLogin(tok), learningxSessionExpires = JWT.Expiry(tok)
        });
    }

    private static object CourseOut(Course c) => new
    {
        id = c.Id, name = c.CleanName, code = c.CourseCode, term = c.Term?.Name, teachers = c.TeacherNames,
        currentScore = c.StudentEnrollment?.ComputedCurrentScore,
        currentGrade = c.StudentEnrollment?.ComputedCurrentGrade,
        finalScore = c.StudentEnrollment?.ComputedFinalScore
    };

    private static async Task<string> ListCourses(LMSClient c, MCPArgs a)
    {
        var list = await Courses(c, a.Bool("include_past") ?? false).ConfigureAwait(false);
        return Count(list.Count, list.Select(CourseOut).ToList());
    }

    private sealed record DeadlineOut(string Title, string Kind, string Course, int CourseId, DateTimeOffset DueAt, string Remaining, string? Url, string Source);

    private static async Task<string> UpcomingDeadlines(LMSClient c, MCPArgs a)
    {
        var days = a.Int("days") ?? 14;
        var (items, notes) = await DeadlineItems(c, days, a.Int("term_id")).ConfigureAwait(false);
        return J(new { now = DateTimeOffset.Now, days, count = items.Count, notes = notes.Count == 0 ? null : notes, deadlines = items });
    }

    private static async Task<(List<DeadlineOut>, List<string>)> DeadlineItems(LMSClient c, double days, int? termId)
    {
        var now = DateTimeOffset.Now;
        var limit = now.AddDays(days);
        var list = await Courses(c).ConfigureAwait(false);
        var items = new List<DeadlineOut>();
        var notes = new List<string>();

        // LearningX 할 일
        LXData? lx = null;
        try { lx = await LearningX(c, termId).ConfigureAwait(false); } catch { }
        if (lx != null)
        {
            var att = await Attendance(c, lx.Todos.Where(g => g.TodoList.Count > 0).Select(g => g.CourseId.Int).Where(i => i != null).Select(i => i!.Value)).ConfigureAwait(false);
            foreach (var g in lx.Todos)
            {
                var cid = g.CourseId.Int ?? 0;
                var name = lx.CourseNames.TryGetValue(cid, out var n) ? n : list.FirstOrDefault(x => x.Id == cid)?.CleanName ?? $"과목 {cid}";
                foreach (var t in g.TodoList)
                {
                    if (t.Due is not { } due || due <= now || due > limit) continue;
                    var url = t.HtmlUrl;
                    if (t.Kind == LXItemType.Video && t.TargetId is { } tid)
                        url = LectureURL(c, g.CourseId.Value, att.TryGetValue(cid, out var al) ? al.FirstOrDefault(x => x.ItemId == tid)?.ModuleItemId : null);
                    items.Add(new DeadlineOut(t.DisplayTitle, t.Kind.Label(), name, cid, due, Fmt.DDay(due), url, "learningx"));
                }
            }
        }
        else if (c.LXToken != null) notes.Add("LearningX 세션이 만료되어 동영상 할 일은 빠졌습니다. 앱에서 다시 로그인하면 포함됩니다.");
        else notes.Add("LearningX 가 연결되지 않아 동영상 할 일은 빠졌습니다.");

        // Canvas 미제출 과제
        var seen = items.Select(i => $"{i.CourseId}|{i.Title}").ToHashSet();
        var parts = await Task.WhenAll(list.Select(async course =>
        {
            List<Assignment> asg;
            try
            {
                asg = await c.GetAll<Assignment>($"/api/v1/courses/{course.Id}/assignments",
                    LMSClient.Q(("include[]", "submission"), ("bucket", "upcoming"))).ConfigureAwait(false);
            }
            catch { asg = new(); }
            return asg.Where(x => x.Status(now) == SubmissionStatus.Upcoming && x.DueAt is { } d && d <= limit)
                .Select(x => new DeadlineOut(x.Title, x.IsQuizAssignment == true ? "퀴즈" : "과제", course.CleanName, course.Id,
                    x.DueAt!.Value, Fmt.DDay(x.DueAt!.Value), x.HtmlUrl, "canvas"))
                .ToList();
        })).ConfigureAwait(false);
        foreach (var part in parts) items.AddRange(part.Where(d => !seen.Contains($"{d.CourseId}|{d.Title}")));
        items.Sort((x, y) => x.DueAt.CompareTo(y.DueAt));
        return (items, notes);
    }

    private static async Task<string> LearningXTodos(LMSClient c, MCPArgs a)
    {
        var lx = await LearningX(c, a.Int("term_id")).ConfigureAwait(false);
        var active = lx.Todos.Where(g => g.TodoList.Count > 0).ToList();
        var att = await Attendance(c, active.Select(g => g.CourseId.Int).Where(i => i != null).Select(i => i!.Value)).ConfigureAwait(false);
        var counts = new Dictionary<string, int> { ["동영상"] = 0, ["과제"] = 0, ["퀴즈"] = 0 };
        var groups = active.Select(g =>
        {
            var cid = g.CourseId.Int ?? 0;
            var items = g.TodoList.OrderBy(t => t.Due ?? DateTimeOffset.MaxValue).Select(t =>
            {
                counts[t.Kind.SummaryLabel()] = counts.GetValueOrDefault(t.Kind.SummaryLabel()) + 1;
                var url = t.HtmlUrl;
                if (t.Kind == LXItemType.Video && t.TargetId is { } tid)
                    url = LectureURL(c, g.CourseId.Value, att.TryGetValue(cid, out var al) ? al.FirstOrDefault(x => x.ItemId == tid)?.ModuleItemId : null);
                return new { type = t.Kind.Label(), title = t.DisplayTitle, dueAt = t.Due, remaining = Remaining(t.Due), url, itemId = t.TargetId };
            }).ToList();
            return new { course = lx.CourseNames.TryGetValue(cid, out var n) ? n : $"과목 {g.CourseId.Value}", courseId = g.CourseId.Value, items };
        }).ToList();
        return J(new { term = lx.TermName, counts, groups });
    }

    private static object AssignmentOut(Assignment a)
    {
        var s = a.Status();
        return new
        {
            id = a.Id, name = a.Title, dueAt = a.DueAt,
            remaining = s == SubmissionStatus.Upcoming ? Remaining(a.DueAt) : null,
            pointsPossible = a.PointsPossible, status = s.Label(), score = a.Submission?.Score,
            submittedAt = a.Submission?.SubmittedAt, late = a.Submission?.Late == true ? (bool?)true : null, url = a.HtmlUrl
        };
    }

    private static async Task<string> ListAssignments(LMSClient c, MCPArgs a)
    {
        var cid = a.RequireInt("course_id");
        var list = await c.GetAll<Assignment>($"/api/v1/courses/{cid}/assignments",
            LMSClient.Q(("include[]", "submission"), ("order_by", "due_at"))).ConfigureAwait(false);
        var filter = a.String("status") ?? "all";
        var filtered = list.Where(x => filter switch
        {
            "upcoming" => x.Status() == SubmissionStatus.Upcoming,
            "missing" => x.Status() == SubmissionStatus.Missing,
            "submitted" => x.Status() is SubmissionStatus.Submitted or SubmissionStatus.Graded,
            "graded" => x.Status() == SubmissionStatus.Graded,
            _ => true
        }).ToList();
        return Count(filtered.Count, filtered.Select(AssignmentOut).ToList());
    }

    private static async Task<string> GetAssignment(LMSClient c, MCPArgs a)
    {
        int cid = a.RequireInt("course_id"), aid = a.RequireInt("assignment_id");
        var x = await c.Get<Assignment>($"/api/v1/courses/{cid}/assignments/{aid}", LMSClient.Q(("include[]", "submission")), cache: false).ConfigureAwait(false);
        return J(new
        {
            assignment = AssignmentOut(x), unlockAt = x.UnlockAt, lockAt = x.LockAt, submissionTypes = x.SubmissionTypes,
            grade = x.Submission?.Grade, attempt = x.Submission?.Attempt, description = Text(x.Description)
        });
    }

    private static object AttachmentOut(Attachment at) => new { fileId = at.Id, name = at.Name, size = Fmt.Bytes(at.Size) };

    private static object AnnouncementOut(DiscussionTopic t, int? courseId, string? course, bool includeBody, bool alwaysAttachments = false) => new
    {
        id = t.Id, courseId, course, title = t.Title ?? "", author = t.AuthorName, postedAt = t.PostedAt, unread = t.IsUnread,
        attachments = (t.Attachments ?? new()).Count == 0 && !alwaysAttachments ? null : (t.Attachments ?? new()).Select(AttachmentOut).ToList(),
        body = includeBody ? Text(t.Message) : null, url = t.HtmlUrl
    };

    private static async Task<string> ListAnnouncements(LMSClient c, MCPArgs a)
    {
        var days = a.Int("days") ?? 30;
        var limit = a.Int("limit") ?? 20;
        var includeBody = a.Bool("include_body") ?? false;
        var names = await CourseNames(c).ConfigureAwait(false);
        List<int> ids = a.Int("course_id") is { } one ? new() { one } : (await Courses(c).ConfigureAwait(false)).Select(x => x.Id).ToList();
        var start = Fmt.IsoString(DateTimeOffset.Now.AddDays(-days));
        var end = Fmt.IsoString(DateTimeOffset.Now.AddDays(1));
        var all = new List<DiscussionTopic>();
        foreach (var chunk in ids.Chunk(10))
        {
            var q = chunk.Select(id => ("context_codes[]", $"course_{id}")).ToList();
            q.Add(("start_date", start));
            q.Add(("end_date", end));
            all.AddRange(await c.GetAll<DiscussionTopic>("/api/v1/announcements", q, maxPages: 5).ConfigureAwait(false));
        }
        var outList = all.OrderByDescending(t => t.PostedAt ?? DateTimeOffset.MinValue).Take(limit)
            .Select(t => AnnouncementOut(t, t.CourseId, t.CourseId is { } id && names.TryGetValue(id, out var n) ? n : null, includeBody))
            .ToList();
        return Count(outList.Count, outList);
    }

    private static async Task<string> GetAnnouncement(LMSClient c, MCPArgs a)
    {
        int cid = a.RequireInt("course_id"), tid = a.RequireInt("announcement_id");
        var t = await c.Get<DiscussionTopic>($"/api/v1/courses/{cid}/discussion_topics/{tid}", cache: false).ConfigureAwait(false);
        var names = await CourseNames(c).ConfigureAwait(false);
        return J(AnnouncementOut(t, cid, names.TryGetValue(cid, out var n) ? n : null, true, alwaysAttachments: true));
    }

    private static async Task<List<CourseModule>> ModulesWithItems(LMSClient c, int cid)
    {
        var modules = await c.GetAll<CourseModule>($"/api/v1/courses/{cid}/modules",
            LMSClient.Q(("include[]", "items"), ("include[]", "content_details"))).ConfigureAwait(false);
        foreach (var m in modules.Where(m => m.Items == null))
        {
            try
            {
                m.Items = await c.GetAll<ModuleItem>($"/api/v1/courses/{cid}/modules/{m.Id}/items", LMSClient.Q(("include[]", "content_details"))).ConfigureAwait(false);
            }
            catch { }
        }
        return modules;
    }

    private static async Task<string> ListModules(LMSClient c, MCPArgs a)
    {
        var cid = a.RequireInt("course_id");
        var modules = await ModulesWithItems(c, cid).ConfigureAwait(false);
        var outList = modules.Select(m => new
        {
            id = m.Id, name = m.Name, state = m.State,
            items = (m.Items ?? new()).Select(i => new
            {
                type = i.Type, title = i.Title, dueAt = i.ContentDetails?.DueAt, completed = i.CompletionRequirement?.Completed,
                contentId = i.ContentId, pageUrl = i.PageUrl, url = i.ExternalUrl ?? i.HtmlUrl
            }).ToList()
        }).ToList();
        return J(outList);
    }

    private static async Task<string> GetPage(LMSClient c, MCPArgs a)
    {
        var cid = a.RequireInt("course_id");
        var path = a.String("page_url") is { } slug ? $"/api/v1/courses/{cid}/pages/{slug}" : $"/api/v1/courses/{cid}/front_page";
        var p = await c.Get<WikiPage>(path, cache: false).ConfigureAwait(false);
        return J(new { title = p.Title, updatedAt = p.UpdatedAt, url = p.HtmlUrl, body = Text(p.Body) });
    }

    private static async Task<string> GetSyllabus(LMSClient c, MCPArgs a)
    {
        var cid = a.RequireInt("course_id");
        var course = await c.Get<Course>($"/api/v1/courses/{cid}", LMSClient.Q(("include[]", "syllabus_body")), cache: false).ConfigureAwait(false);
        return J(new { course = course.CleanName, syllabus = Text(course.SyllabusBody) ?? "(강의계획서가 비어 있습니다)" });
    }

    private static async Task<List<Folder>> FoldersSafe(LMSClient c, int cid)
    {
        try { return await c.GetAll<Folder>($"/api/v1/courses/{cid}/folders").ConfigureAwait(false); }
        catch { return new(); }
    }

    private static async Task<string> ListFiles(LMSClient c, MCPArgs a)
    {
        var cid = a.RequireInt("course_id");
        var q = LMSClient.Q(("sort", "updated_at"), ("order", "desc"));
        if (a.String("query") is { } s) q.Add(("search_term", s));
        var filesTask = c.GetAll<CanvasFile>($"/api/v1/courses/{cid}/files", q);
        var foldersTask = FoldersSafe(c, cid);
        await Task.WhenAll(filesTask, foldersTask).ConfigureAwait(false);
        var folderNames = foldersTask.Result.GroupBy(f => f.Id).ToDictionary(g => g.Key, g => (g.First().FullName ?? g.First().Name ?? "").Replace("course files", "파일"));
        var outList = filesTask.Result.Select(f => new
        {
            fileId = f.Id, name = f.Name, folder = f.FolderId is { } fid && folderNames.TryGetValue(fid, out var fn) ? fn : null,
            size = Fmt.Bytes(f.Size), updatedAt = f.UpdatedAt, locked = f.LockedForUser == true ? (bool?)true : null
        }).ToList();
        return Count(outList.Count, outList);
    }

    private static async Task<string> DownloadFile(LMSClient c, MCPArgs a)
    {
        var fid = a.RequireInt("file_id");
        var file = await c.Get<CanvasFile>($"/api/v1/files/{fid}", cache: false).ConfigureAwait(false);
        var courseName = "파일";
        if (a.Int("course_id") is { } cid && (await CourseNames(c).ConfigureAwait(false)).TryGetValue(cid, out var n)) courseName = n;
        var dest = FileLocations.Destination(courseName, null, file.Name);
        await c.Download(file, dest).ConfigureAwait(false);
        return J(new { saved = true, path = dest, name = file.Name, size = Fmt.Bytes(file.Size) });
    }

    private static Task<List<AssignmentGroup>> Groups(LMSClient c, int cid) =>
        c.GetAll<AssignmentGroup>($"/api/v1/courses/{cid}/assignment_groups", LMSClient.Q(("include[]", "assignments"), ("include[]", "submission")));

    private static async Task<string> GetGrades(LMSClient c, MCPArgs a)
    {
        if (a.Int("course_id") is not { } cid)
            return J((await Courses(c).ConfigureAwait(false)).Select(CourseOut).ToList());
        var groups = await Groups(c, cid).ConfigureAwait(false);
        var course = (await Courses(c, includePast: true).ConfigureAwait(false)).FirstOrDefault(x => x.Id == cid);
        var weighted = course?.ApplyAssignmentGroupWeights == true;
        var calc = GradeCalculator.Compute(groups, weighted, new Dictionary<int, double>());
        var gs = groups.OrderBy(g => g.Position ?? 0).Select(g => new
        {
            name = g.Name, weight = weighted ? g.GroupWeight : null, percent = calc.GroupPercent(g.Id),
            assignments = (g.Assignments ?? new()).Select(x => new
            {
                name = x.Title, score = x.Submission?.WorkflowState == "graded" ? x.Submission?.Score : null,
                pointsPossible = x.PointsPossible, status = x.Status().Label()
            }).ToList()
        }).ToList();
        return J(new
        {
            course = course?.CleanName, lmsCurrentScore = course?.StudentEnrollment?.ComputedCurrentScore,
            lmsCurrentGrade = course?.StudentEnrollment?.ComputedCurrentGrade, calculatedScore = calc.Total,
            weightedGroups = weighted, groups = gs
        });
    }

    private static object Lecture(LMSClient c, AttendanceItem i)
    {
        var s = i.Status();
        return new
        {
            itemId = i.ItemId, title = i.Title, week = i.Week, lesson = i.Lesson, status = s.Label, completed = i.Completed,
            dueAt = i.DueAt, lateUntil = i.LateAt, remaining = s.Kind == AttendanceKind.Pending ? Remaining(i.FinalDeadline) : null,
            duration = i.Duration is { } d ? Fmt.Duration(d) : null,
            url = LectureURL(c, i.CourseId.ToString(), i.ModuleItemId)
        };
    }

    private static async Task<string> GetAttendance(LMSClient c, MCPArgs a)
    {
        var lx = await LearningX(c, a.Int("term_id")).ConfigureAwait(false);
        var ids = a.Int("course_id") is { } one ? new List<int> { one } : lx.CourseNames.Keys.ToList();
        var att = await Attendance(c, ids).ConfigureAwait(false);
        string NameOf(int id) => lx.CourseNames.TryGetValue(id, out var n) ? n : $"과목 {id}";

        if (a.Int("course_id") is { } cid)
        {
            var items = (att.TryGetValue(cid, out var l) ? l : new()).OrderBy(x => x.Week ?? 99).ThenBy(x => x.Lesson ?? 99).ToList();
            var s = new AttendanceSummary(items);
            return J(new
            {
                course = NameOf(cid), attendanceRate = s.Rate, attended = s.Attended + s.Excused, late = s.Late, absent = s.Absent,
                pending = s.Pending, lectures = items.Select(x => Lecture(c, x)).ToList()
            });
        }

        var all = att.Values.SelectMany(v => v).ToList();
        var total = new AttendanceSummary(all);
        var rows = att.Keys.OrderBy(k => k).Select(k =>
        {
            var s = new AttendanceSummary(att[k]);
            return new { courseId = k, course = NameOf(k), attendanceRate = s.Rate, attended = s.Attended + s.Excused, late = s.Late, absent = s.Absent, pending = s.Pending };
        }).ToList();
        var toWatch = all.Where(x => x.NeedsWatching).OrderBy(x => x.FinalDeadline ?? DateTimeOffset.MaxValue).Select(x => Lecture(c, x)).ToList();
        return J(new
        {
            term = lx.TermName, overallRate = total.Rate, attended = total.Attended + total.Excused, late = total.Late,
            absent = total.Absent, lecturesToWatch = toWatch, courses = rows
        });
    }

    private static async Task<string> VideoProgress(LMSClient c, MCPArgs a)
    {
        var cid = a.RequireInt("course_id");
        var iid = a.RequireString("item_id");
        var data = await c.LxGet<JsonElement>($"/courses/{cid}/attendance_items/{iid}", cache: false).ConfigureAwait(false);
        if (data.Get("item_content_type").Str() != "commons") throw new MCPToolError("동영상 콘텐츠가 아닙니다.");
        var duration = data.Get("item_content_data").Get("duration").Dbl() ?? 0;
        var progress = data.Get("attendance_data").Get("progress").Dbl() ?? 0;
        var completed = data.Get("attendance_data").Get("completed").Bool() ?? false;
        return J(new
        {
            percent = duration > 0 ? Math.Min(100, (int)(progress / duration * 100)) : 0,
            watched = Fmt.Duration(progress), total = Fmt.Duration(duration), completed
        });
    }

    private static async Task<string> CalendarEvents(LMSClient c, MCPArgs a)
    {
        var now = DateTimeOffset.Now;
        var start = now.AddDays(-(a.Int("past_days") ?? 0));
        var end = now.AddDays(a.Int("days") ?? 14);
        var list = await Courses(c).ConfigureAwait(false);
        var names = list.GroupBy(x => x.Id).ToDictionary(g => g.Key, g => g.First().CleanName);
        UserProfile? profile = null;
        try { profile = await c.Get<UserProfile>("/api/v1/users/self/profile").ConfigureAwait(false); } catch { }
        var codes = list.Select(x => $"course_{x.Id}").ToList();
        if (profile?.Id is { } pid) codes.Add($"user_{pid}");
        var events = new List<CalendarEventItem>();
        foreach (var chunk in codes.Chunk(10))
        {
            foreach (var type in new[] { "event", "assignment" })
            {
                var q = chunk.Select(code => ("context_codes[]", code)).ToList();
                q.Add(("type", type));
                q.Add(("start_date", Fmt.IsoString(start)));
                q.Add(("end_date", Fmt.IsoString(end)));
                events.AddRange(await c.GetAll<CalendarEventItem>("/api/v1/calendar_events", q, maxPages: 10).ConfigureAwait(false));
            }
        }
        var outList = events.Where(e => (e.StartAt ?? e.Assignment?.DueAt) != null).Select(e => new
        {
            title = e.Title, type = e.Type == "assignment" ? "과제 마감" : "일정",
            course = e.CourseId is { } id && names.TryGetValue(id, out var n) ? n : null,
            startAt = e.StartAt ?? e.Assignment?.DueAt, endAt = e.EndAt, allDay = e.AllDay, location = e.LocationName, url = e.HtmlUrl
        }).OrderBy(e => e.startAt ?? DateTimeOffset.MaxValue).ToList();
        return Count(outList.Count, outList);
    }

    private static async Task<string> ListConversations(LMSClient c, MCPArgs a)
    {
        var q = new List<(string, string)>();
        if (a.String("scope") is { } scope && scope != "inbox") q.Add(("scope", scope));
        var list = await c.GetAll<Conversation>("/api/v1/conversations", q, maxPages: 2).ConfigureAwait(false);
        var outList = list.Take(a.Int("limit") ?? 20).Select(x => new
        {
            id = x.Id, subject = x.Subject, participants = string.Join(", ", (x.Participants ?? new()).Select(p => p.Name).Where(n => n != null)),
            lastMessage = x.LastMessage, lastMessageAt = x.LastMessageAt, unread = x.IsUnread, context = x.ContextName
        }).ToList();
        return J(outList);
    }

    private static async Task<string> GetConversation(LMSClient c, MCPArgs a)
    {
        var id = a.RequireInt("conversation_id");
        var conv = await c.Get<Conversation>($"/api/v1/conversations/{id}", cache: false).ConfigureAwait(false);
        var names = (conv.Participants ?? new()).GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.First().Name ?? "");
        var msgs = (conv.Messages ?? new()).OrderBy(m => m.CreatedAt ?? DateTimeOffset.MinValue).Select(m => new
        {
            from = names.TryGetValue(m.AuthorId ?? -1, out var n) ? n : "?", at = m.CreatedAt, body = m.Body,
            attachments = (m.Attachments ?? new()).Count == 0 ? null : m.Attachments!.Select(AttachmentOut).ToList()
        }).ToList();
        return J(new
        {
            subject = conv.Subject, context = conv.ContextName,
            participants = string.Join(", ", (conv.Participants ?? new()).Select(p => p.Name).Where(n => n != null)), messages = msgs
        });
    }

    private static async Task<string> Reply(LMSClient c, MCPArgs a)
    {
        var id = a.RequireInt("conversation_id");
        var body = a.RequireString("body");
        await c.Post<Conversation>($"/api/v1/conversations/{id}/add_message", new[] { ("body", body) }).ConfigureAwait(false);
        return J(new Dictionary<string, string> { ["sent"] = "true", ["conversation_id"] = id.ToString() });
    }

    // MARK: - 강의 영상

    private static async Task<(LXData, Dictionary<int, List<AttendanceItem>>)> VideoItems(LMSClient c, int? courseId, int? termId = null)
    {
        var lx = await LearningX(c, termId).ConfigureAwait(false);
        var ids = courseId is { } one ? new List<int> { one } : lx.CourseNames.Keys.ToList();
        var att = await Attendance(c, ids).ConfigureAwait(false);
        return (lx, att.ToDictionary(p => p.Key, p => p.Value
            .Where(i => i.IsVideo && i.Status().Kind != AttendanceKind.Upcoming)
            .OrderBy(i => i.Week ?? 99).ThenBy(i => i.Lesson ?? 99).ToList()));
    }

    private static string? DownloadingLabel(DownloadJob? job) => job?.State switch
    {
        DownloadState.Downloading d when d.Total > 0 => $"{(int)((double)d.Received / d.Total * 100)}%",
        DownloadState.Resolving => "준비 중",
        _ => null
    };

    private static async Task<string> ListLectureVideos(LMSClient c, MCPArgs a)
    {
        var (lx, videos) = await VideoItems(c, a.Int("course_id"), a.Int("term_id")).ConfigureAwait(false);
        var query = a.String("query");
        var dl = VideoDownloads.Shared;
        var outList = new List<object>();
        foreach (var cid in videos.Keys.OrderBy(k => k))
        {
            var name = lx.CourseNames.TryGetValue(cid, out var n) ? n : $"과목 {cid}";
            var list = videos[cid].Where(v => query == null || v.Title.ContainsCI(query)).ToList();
            if (list.Count == 0) continue;
            var rows = list.Select(item =>
            {
                var saved = dl.ExistingFiles(item, name);
                return new
                {
                    itemId = item.ItemId, title = item.Title, week = item.Week, lesson = item.Lesson,
                    duration = item.Duration is { } d ? Fmt.Duration(d) : null,
                    size = item.FileSize is { } fs ? Fmt.Bytes((long)fs) : null,
                    attendance = item.Status().Label, savedFiles = saved.Count == 0 ? null : saved,
                    downloading = DownloadingLabel(dl.JobFor(item))
                };
            }).ToList();
            outList.Add(new { courseId = cid, course = name, folder = VideoDownloads.Folder(name), videos = rows });
        }
        return J(new Dictionary<string, int> { ["courses"] = outList.Count }) + "\n" + J(outList);
    }

    private static async Task<string> DownloadLectureVideo(LMSClient c, MCPArgs a)
    {
        var cid = a.RequireInt("course_id");
        var (lx, videos) = await VideoItems(c, cid).ConfigureAwait(false);
        var name = lx.CourseNames.TryGetValue(cid, out var n) ? n : $"과목 {cid}";
        var all = videos.TryGetValue(cid, out var l) ? l : new();
        if (all.Count == 0) throw new MCPToolError("이 과목에는 받을 수 있는 강의 영상이 없습니다.");
        List<AttendanceItem> wanted;
        if (a.Bool("all") == true) wanted = all;
        else
        {
            var ids = new List<string>();
            if (a.Raw["item_ids"] is JsonArray arr)
            {
                foreach (var x in arr)
                {
                    if (x != null) ids.Add(x is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : x.ToJsonString());
                }
            }
            else if (a.String("item_id") is { } single)
            {
                ids.Add(single);
            }
            if (ids.Count == 0) throw new MCPToolError("item_ids 를 주거나 all=true 로 호출하세요.");
            wanted = all.Where(x => ids.Contains(x.ItemId)).ToList();
            var missing = ids.Except(wanted.Select(w => w.ItemId)).OrderBy(s => s).ToList();
            if (missing.Count > 0) throw new MCPToolError($"찾을 수 없는 item_id: {string.Join(", ", missing)} — list_lecture_videos 로 확인하세요.");
        }
        var dl = VideoDownloads.Shared;
        var rows = new List<object>();
        var queue = new List<AttendanceItem>();
        foreach (var item in wanted)
        {
            var saved = dl.ExistingFiles(item, name);
            var size = item.FileSize is { } fs ? Fmt.Bytes((long)fs) : null;
            if (saved.Count > 0) rows.Add(new { itemId = item.ItemId, title = item.Title, size, state = "이미 저장됨", path = saved[0] });
            else
            {
                queue.Add(item);
                rows.Add(new { itemId = item.ItemId, title = item.Title, size, state = "다운로드 대기열에 추가", path = (string?)null });
            }
        }
        dl.Enqueue(queue, name);
        return J(new
        {
            course = name, folder = VideoDownloads.Folder(name),
            note = "다운로드는 백그라운드에서 하나씩 진행됩니다. get_video_downloads 로 진행 상황을 확인하세요. MCP 클라이언트를 종료하면 진행 중인 다운로드가 멈춥니다.",
            items = rows
        });
    }

    private static string VideoDownloadsStatus()
    {
        var rows = VideoDownloads.Shared.OrderedJobs.Select(job => job.State switch
        {
            DownloadState.Resolving => new { title = job.Title, course = job.CourseName, state = "준비 중", progress = (string?)null, files = (List<string>?)null },
            DownloadState.Downloading d => new
            {
                title = job.Title, course = job.CourseName, state = "다운로드 중",
                progress = (string?)string.Join(" · ", new[]
                {
                    d.Total > 0 ? $"{(int)((double)d.Received / d.Total * 100)}%" : null,
                    $"{Fmt.Bytes(d.Received)} / {Fmt.Bytes(d.Total)}",
                    d.Parts > 1 ? $"파트 {d.Part}/{d.Parts}" : null
                }.Where(x => x != null)),
                files = (List<string>?)null
            },
            DownloadState.Done done => new { title = job.Title, course = job.CourseName, state = "완료", progress = (string?)null, files = (List<string>?)done.Files },
            DownloadState.Failed f => new { title = job.Title, course = job.CourseName, state = "실패: " + f.Message, progress = (string?)null, files = (List<string>?)null },
            _ => new { title = job.Title, course = job.CourseName, state = "취소됨", progress = (string?)null, files = (List<string>?)null },
        }).ToList();
        if (rows.Count == 0)
            return J(new { downloads = Array.Empty<object>(), note = "이 세션에서 시작한 영상 다운로드가 없습니다. 이미 저장된 영상은 list_lecture_videos 의 saved_files 로 확인하세요." });
        return J(new { downloads = rows });
    }

    private static async Task<string> OpenLectureVideo(LMSClient c, MCPArgs a)
    {
        var cid = a.RequireInt("course_id");
        var iid = a.RequireString("item_id");
        var (lx, videos) = await VideoItems(c, cid).ConfigureAwait(false);
        var item = (videos.TryGetValue(cid, out var l) ? l : new()).FirstOrDefault(x => x.ItemId == iid)
                   ?? throw new MCPToolError("영상을 찾을 수 없습니다. list_lecture_videos 의 item_id 를 확인하세요.");
        var name = lx.CourseNames.TryGetValue(cid, out var n) ? n : $"과목 {cid}";
        var mode = a.String("mode") ?? "app";
        var files = VideoDownloads.Shared.ExistingFiles(item, name);
        var url = LectureURL(c, cid.ToString(), item.ModuleItemId);
        switch (mode)
        {
            case "file":
                if (files.Count == 0) throw new MCPToolError("저장된 파일이 없습니다. download_lecture_video 로 먼저 받으세요.");
                Shell.Open(files[0]);
                return J(new { opened = files[0], mode = "file", note = "저장된 파일 재생은 출석에 반영되지 않습니다." });
            case "lms":
                Shell.Open(url);
                return J(new { opened = url, mode = "lms", note = "기본 브라우저에서 LMS 공식 플레이어로 열었습니다. 브라우저에 LMS 로그인이 되어 있어야 하며, 시청하면 진도·출석이 기록됩니다." });
            case "app_speed":
                VideoTarget target;
                if (files.Count > 0) target = new VideoTarget(item.Title, files, null);
                else
                {
                    var media = await VideoService.Resolve(item).ConfigureAwait(false);
                    target = new VideoTarget(item.Title, media.Urls.Select(u => u.AbsoluteUri).ToList(), media.Referer);
                }
                var r1 = await AppBridge.Send(new AppRequest { Action = AppAction.Video, Video = target }).ConfigureAwait(false);
                return J(new { result = r1, mode = "app_speed", note = "앱의 배속 플레이어 창으로 열었습니다 (0.75~2배속). 출석에는 반영되지 않습니다." });
            default:
                var r2 = await AppBridge.Send(new AppRequest { Action = AppAction.Lecture, Lecture = new LectureTarget(item.Title, url, cid, item.ItemId) }).ConfigureAwait(false);
                return J(new { result = r2, mode = "app", note = "LMS View 앱 안의 공식 플레이어 창으로 열었습니다. 시청하면 진도·출석이 기록됩니다." });
        }
    }

    // MARK: - 학기

    private static async Task<string> ListTerms(LMSClient c)
    {
        var terms = await LxTerms(c).ConfigureAwait(false);
        var current = (terms.FirstOrDefault(t => t.Id == _selectedTermId) ?? terms.FirstOrDefault(t => t.IsDefault == true) ?? terms.FirstOrDefault())?.Id;
        return J(terms.Select(t => new { termId = t.Id, name = t.Name, isDefault = t.IsDefault == true, selected = t.Id == current }).ToList());
    }

    private static async Task<string> SelectTerm(LMSClient c, MCPArgs a)
    {
        var id = a.RequireInt("term_id");
        var terms = await LxTerms(c).ConfigureAwait(false);
        var t = terms.FirstOrDefault(x => x.Id == id) ?? throw new MCPToolError("없는 학기 ID 입니다. list_learningx_terms 로 확인하세요.");
        _selectedTermId = id;
        return J(new Dictionary<string, string> { ["selected"] = t.Name ?? id.ToString(), ["note"] = "이 대화에서 LearningX 할 일·출석·영상 도구가 이 학기를 씁니다." });
    }

    // MARK: - 퀴즈

    private static object QuizOut(Quiz q) => new
    {
        quizId = q.Id, title = q.Title, dueAt = q.DueAt,
        remaining = (q.DueAt ?? DateTimeOffset.MinValue) > DateTimeOffset.Now ? Remaining(q.DueAt) : null,
        unlockAt = q.UnlockAt, lockAt = q.LockAt, questionCount = q.QuestionCount, timeLimitMinutes = q.TimeLimit,
        allowedAttempts = q.AllowedAttempts is { } n ? (n < 0 ? "무제한" : $"{n}회") : null,
        points = q.PointsPossible, locked = q.LockedForUser == true ? (bool?)true : null, url = q.HtmlUrl
    };

    private static async Task<string> ListQuizzes(LMSClient c, MCPArgs a)
    {
        var cid = a.RequireInt("course_id");
        var list = await c.GetAll<Quiz>($"/api/v1/courses/{cid}/quizzes").ConfigureAwait(false);
        var outList = list.OrderBy(q => q.DueAt ?? DateTimeOffset.MaxValue).Select(QuizOut).ToList();
        return Count(outList.Count, outList);
    }

    private static async Task<string> GetQuiz(LMSClient c, MCPArgs a)
    {
        int cid = a.RequireInt("course_id"), qid = a.RequireInt("quiz_id");
        var q = await c.Get<Quiz>($"/api/v1/courses/{cid}/quizzes/{qid}", cache: false).ConfigureAwait(false);
        List<object>? attempts = null;
        try
        {
            var sub = await c.Get<JsonElement>($"/api/v1/courses/{cid}/quizzes/{qid}/submissions", cache: false).ConfigureAwait(false);
            var list = sub.Get("quiz_submissions");
            if (list is { ValueKind: JsonValueKind.Array })
            {
                attempts = list.Items().Select(s => (object)new
                {
                    attempt = s.Get("attempt").Dbl() is { } d ? (int?)d : null, score = s.Get("score").Dbl(),
                    keptScore = s.Get("kept_score").Dbl(), finishedAt = s.Get("finished_at").Str(), state = s.Get("workflow_state").Str()
                }).ToList();
            }
        }
        catch { }
        return J(new { quiz = QuizOut(q), quizType = q.QuizType, description = Text(q.Description), myAttempts = attempts });
    }

    // MARK: - 토론

    private static async Task<string> ListDiscussions(LMSClient c, MCPArgs a)
    {
        var cid = a.RequireInt("course_id");
        var list = await c.GetAll<DiscussionTopic>($"/api/v1/courses/{cid}/discussion_topics").ConfigureAwait(false);
        var outList = list.Select(t => new
        {
            topicId = t.Id, title = t.Title, author = t.AuthorName, postedAt = t.PostedAt, lastReplyAt = t.LastReplyAt,
            replies = t.DiscussionSubentryCount, unread = (t.UnreadCount ?? 0) > 0 ? t.UnreadCount : null, url = t.HtmlUrl
        }).ToList();
        return Count(outList.Count, outList);
    }

    private sealed record EntryOut(string? Author, DateTimeOffset? At, string? Message, List<EntryOut>? Replies)
    {
        public static EntryOut From(DiscussionEntry e)
        {
            var r = (e.RecentReplies ?? new()).AsEnumerable().Reverse().Select(From).ToList();
            return new EntryOut(e.UserName, e.CreatedAt, Text(e.Message), r.Count == 0 ? null : r);
        }
    }

    private static async Task<string> GetDiscussion(LMSClient c, MCPArgs a)
    {
        int cid = a.RequireInt("course_id"), tid = a.RequireInt("topic_id");
        var topicTask = c.Get<DiscussionTopic>($"/api/v1/courses/{cid}/discussion_topics/{tid}", cache: false);
        var entriesTask = Task.Run(async () =>
        {
            try { return await c.GetAll<DiscussionEntry>($"/api/v1/courses/{cid}/discussion_topics/{tid}/entries").ConfigureAwait(false); }
            catch { return new List<DiscussionEntry>(); }
        });
        await Task.WhenAll(topicTask, entriesTask).ConfigureAwait(false);
        var t = topicTask.Result;
        return J(new
        {
            title = t.Title, author = t.AuthorName, postedAt = t.PostedAt, message = Text(t.Message),
            attachments = (t.Attachments ?? new()).Count == 0 ? null : t.Attachments!.Select(AttachmentOut).ToList(),
            entries = entriesTask.Result.OrderBy(e => e.CreatedAt ?? DateTimeOffset.MinValue).Select(EntryOut.From).ToList(),
            url = t.HtmlUrl
        });
    }

    // MARK: - 페이지 목록

    private static async Task<string> ListPages(LMSClient c, MCPArgs a)
    {
        var cid = a.RequireInt("course_id");
        var list = await c.GetAll<WikiPage>($"/api/v1/courses/{cid}/pages", LMSClient.Q(("sort", "updated_at"), ("order", "desc"))).ConfigureAwait(false);
        var outList = list.Select(p => new { pageUrl = p.Url, title = p.Title, updatedAt = p.UpdatedAt, frontPage = p.FrontPage == true ? (bool?)true : null }).ToList();
        return Count(outList.Count, outList);
    }

    // MARK: - 예상 점수

    private static async Task<string> CalculateGrade(LMSClient c, MCPArgs a)
    {
        var cid = a.RequireInt("course_id");
        var overrides = new Dictionary<int, double>();
        if (a.Raw["what_if"] is JsonObject dict)
        {
            foreach (var (k, v) in dict)
            {
                if (!int.TryParse(k, out var id) || v is not JsonValue jv) continue;
                if (jv.GetValueKind() == JsonValueKind.Number) overrides[id] = jv.GetValue<double>();
                else if (jv.GetValueKind() == JsonValueKind.String && double.TryParse(jv.GetValue<string>(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) overrides[id] = d;
            }
        }
        var groups = await Groups(c, cid).ConfigureAwait(false);
        var course = (await Courses(c, includePast: true).ConfigureAwait(false)).FirstOrDefault(x => x.Id == cid);
        var weighted = course?.ApplyAssignmentGroupWeights == true;
        var actual = GradeCalculator.Compute(groups, weighted, new Dictionary<int, double>());
        var simulated = GradeCalculator.Compute(groups, weighted, overrides);
        var ungraded = groups.SelectMany(g => (g.Assignments ?? new())
            .Where(x => x.OmitFromFinalGrade != true && (x.PointsPossible ?? 0) > 0 && !x.IsGraded)
            .Select(x => new { assignmentId = x.Id, name = x.Title, pointsPossible = x.PointsPossible, group = g.Name, whatIf = overrides.TryGetValue(x.Id, out var w) ? (double?)w : null }))
            .ToList();
        return J(new
        {
            course = course?.CleanName, weightedGroups = weighted, lmsCurrentScore = course?.StudentEnrollment?.ComputedCurrentScore,
            calculatedCurrent = actual.Total, whatIfTotal = overrides.Count == 0 ? null : simulated.Total,
            groups = groups.OrderBy(g => g.Position ?? 0).Select(g => new
            {
                name = g.Name, weight = weighted ? g.GroupWeight : null, currentPercent = actual.GroupPercent(g.Id),
                whatIfPercent = overrides.Count == 0 ? null : simulated.GroupPercent(g.Id)
            }).ToList(),
            ungradedAssignments = ungraded,
            note = "채점된 과제만으로 계산합니다. what_if 에 과제 ID와 가정 점수를 넣으면 whatIfTotal 이 계산됩니다. 최저점 제외 같은 규칙은 반영하지 않습니다."
        });
    }

    // MARK: - 과목 파일 전체 다운로드

    private sealed class FileJob
    {
        public string Course = "", Folder = "";
        public int Total, Done, Skipped;
        public List<string> Failed = new();
        public string? Current;
        public bool Finished;
        public DateTimeOffset Started;
    }

    private static readonly Dictionary<int, FileJob> FileJobs = new();

    private static async Task<string> DownloadCourseFiles(LMSClient c, MCPArgs a)
    {
        var cid = a.RequireInt("course_id");
        lock (FileJobs)
        {
            if (FileJobs.TryGetValue(cid, out var j) && !j.Finished)
                return J(new Dictionary<string, string> { ["note"] = "이 과목 파일을 이미 받는 중입니다. get_file_downloads 로 확인하세요." });
        }
        var names = await CourseNames(c).ConfigureAwait(false);
        var name = names.TryGetValue(cid, out var n) ? n : $"과목 {cid}";
        var filesTask = c.GetAll<CanvasFile>($"/api/v1/courses/{cid}/files");
        var foldersTask = FoldersSafe(c, cid);
        await Task.WhenAll(filesTask, foldersTask).ConfigureAwait(false);
        var folderNames = foldersTask.Result.GroupBy(f => f.Id).ToDictionary(g => g.Key, g => g.First().FullName ?? g.First().Name ?? "");
        var query = a.String("query");
        var files = filesTask.Result.Where(f => f.LockedForUser != true && (query == null || f.Name.ContainsCI(query))).ToList();
        if (files.Count == 0) throw new MCPToolError("받을 파일이 없습니다.");
        var root = FileLocations.CourseFolder(name);
        var totalSize = files.Sum(f => f.Size ?? 0);
        var job = new FileJob { Course = name, Folder = root, Total = files.Count, Started = DateTimeOffset.Now };
        lock (FileJobs) FileJobs[cid] = job;
        _ = Task.Run(async () =>
        {
            foreach (var f in files)
            {
                var dest = FileLocations.Destination(name, f.FolderId is { } fid && folderNames.TryGetValue(fid, out var fp) ? fp : null, f.Name);
                lock (FileJobs) job.Current = f.Name;
                long? existing = File.Exists(dest) ? new FileInfo(dest).Length : null;
                if (existing != null && existing == f.Size)
                {
                    lock (FileJobs) { job.Skipped++; job.Done++; }
                    continue;
                }
                try
                {
                    await c.Download(f, dest).ConfigureAwait(false);
                    lock (FileJobs) job.Done++;
                }
                catch (Exception e)
                {
                    lock (FileJobs) { job.Failed.Add($"{f.Name}: {e.Message}"); job.Done++; }
                }
            }
            lock (FileJobs) { job.Finished = true; job.Current = null; }
        });
        return J(new
        {
            course = name, folder = root, files = files.Count, totalSize = Fmt.Bytes(totalSize),
            note = "백그라운드에서 하나씩 받습니다. get_file_downloads 로 진행 상황을 확인하세요. MCP 클라이언트를 종료하면 멈춥니다."
        });
    }

    private static string FileDownloadsStatus()
    {
        List<object> rows;
        lock (FileJobs)
        {
            rows = FileJobs.Values.OrderByDescending(j => j.Started).Select(j => (object)new
            {
                course = j.Course, folder = j.Folder, total = j.Total, done = j.Done, skipped = j.Skipped,
                failed = j.Failed.ToList(), current = j.Current, finished = j.Finished, started = j.Started
            }).ToList();
        }
        if (rows.Count == 0) return J(new { downloads = Array.Empty<object>(), note = "이 세션에서 시작한 파일 다운로드가 없습니다." });
        return J(new { downloads = rows });
    }

    // MARK: - 영상 다운로드 취소

    private static string CancelVideoDownload(MCPArgs a)
    {
        var dl = VideoDownloads.Shared;
        var active = dl.OrderedJobs.Where(j => j.State.IsActive).ToList();
        List<DownloadJob> targets;
        if (a.Bool("all") == true) targets = active;
        else if (a.Int("course_id") is { } cid && a.String("item_id") is { } iid) targets = active.Where(j => j.Id == $"{cid}_{iid}").ToList();
        else targets = new();
        foreach (var t in targets) dl.Cancel(t.Id);
        if (targets.Count == 0 && a.Bool("all") != true && a.Int("course_id") == null)
            throw new MCPToolError("course_id 와 item_id 를 주거나 all=true 로 호출하세요.");
        return J(new
        {
            cancelled = targets.Select(t => t.Title).ToList(),
            note = new[] { targets.Count == 0 ? "진행 중인 해당 다운로드가 없습니다." : "취소했습니다. 대기 중이던 다음 영상들도 함께 멈춥니다." }
        });
    }

    // MARK: - 캘린더 내보내기

    private static async Task<string> ExportCalendar(LMSClient c, MCPArgs a)
    {
        var mode = a.String("mode") ?? "ics";
        if (mode is "subscribe" or "feed_url")
        {
            var p = await c.Get<UserProfile>("/api/v1/users/self/profile", cache: false).ConfigureAwait(false);
            if (p.Calendar?.Ics is not { } ics || !Uri.TryCreate(ics, UriKind.Absolute, out var u))
                throw new MCPToolError("LMS 가 캘린더 피드 주소를 주지 않았습니다.");
            var webcal = new UriBuilder(u) { Scheme = "webcal", Port = -1 }.Uri.AbsoluteUri;
            if (mode == "subscribe")
            {
                Shell.Open(webcal);
                return J(new Dictionary<string, string>
                {
                    ["opened"] = webcal,
                    ["note"] = "기본 캘린더 앱(webcal)으로 구독 주소를 열었습니다. 캘린더 앱이 webcal 을 지원하지 않으면 feed_url 을 Outlook·Google 캘린더의 'URL로 추가'에 넣으세요."
                });
            }
            return J(new Dictionary<string, string>
            {
                ["feed_url"] = ics, ["webcal_url"] = webcal,
                ["note"] = "이 주소를 캘린더 앱에 구독으로 추가하면 LMS 일정이 자동으로 동기화됩니다. 개인 주소이니 공유하지 마세요."
            });
        }
        var (items, _) = await DeadlineItems(c, a.Int("days") ?? 60, null).ConfigureAwait(false);
        var deadlineItems = items.Select(d => new DeadlineItem
        {
            Id = $"{d.Source}.{d.CourseId}.{d.DueAt.ToUnixTimeSeconds()}.{System.Text.Encoding.UTF8.GetByteCount(d.Title)}",
            Title = d.Title, CourseId = d.CourseId, CourseName = d.Course, Due = d.DueAt,
            LearningXType = d.Source == "learningx" ? d.Kind switch { "영상" => LXItemType.Video, "퀴즈" => LXItemType.Quiz, _ => LXItemType.Assignment } : null,
            Url = d.Url
        }).ToList();
        var dir = FileLocations.DownloadsRoot;
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "LearningX-마감.ics");
        await File.WriteAllTextAsync(file, ICSExporter.Make(deadlineItems), new System.Text.UTF8Encoding(false)).ConfigureAwait(false);
        return J(new Dictionary<string, string>
        {
            ["saved"] = file, ["events"] = deadlineItems.Count.ToString(),
            ["note"] = "파일을 열면 캘린더 앱(Outlook 등)에 마감 일정이 추가됩니다. (각 일정 1시간 전 알림 포함)"
        });
    }

    // MARK: - 앱 설정

    private static readonly (string Key, string Type, string Description)[] SettingSpecs =
    {
        ("refreshMinutes", "int", "자동 새로고침 주기(분). 0 = 끄기"),
        ("notifyLX24h", "bool", "24시간 이내 마감 항목 알림 (항목당 1회)"),
        ("notifyReminders", "bool", "마감 전 예약 알림 사용 (앱이 켜져 있을 때)"),
        ("reminderLeadHours", "string", "예약 알림 시점(시간, 쉼표 구분). 예: \"72,24,1,0.5\""),
        ("notifyAnnouncements", "bool", "새 공지 알림"),
        ("notifyGrades", "bool", "새 성적 알림"),
        ("notifyAttendance", "bool", "지각·결석 처리 알림"),
        ("showMenuBar", "bool", "알림 영역(트레이) 아이콘 표시 — 창을 닫아도 앱이 트레이에서 계속 동작"),
        ("showPastCourses", "bool", "지난 학기 과목도 표시"),
        ("downloadFolder", "string", "다운로드 폴더 경로. 빈 문자열 = 기본(Downloads\\LearningX)")
    };

    private static string GetSettings()
    {
        var outList = SettingSpecs.Select(spec => new
        {
            key = spec.Key,
            value = spec.Type switch
            {
                "bool" => AppSettings.GetBool(spec.Key) ? "true" : "false",
                "int" => AppSettings.GetInt(spec.Key).ToString(),
                _ => AppSettings.GetString(spec.Key) ?? ""
            },
            type = spec.Type, description = spec.Description
        }).ToList();
        return J(new { settings = outList }) + "\n" + J(new Dictionary<string, string> { ["download_folder_effective"] = FileLocations.DownloadsRoot });
    }

    private static string UpdateSettings(MCPArgs a)
    {
        if (a.Raw["settings"] is not JsonObject changes || changes.Count == 0)
            throw new MCPToolError("settings 에 바꿀 항목을 넣어 주세요. 예: {\"notifyGrades\": false}");
        var applied = new List<string>();
        foreach (var (key, raw) in changes)
        {
            var spec = SettingSpecs.FirstOrDefault(s => s.Key == key);
            if (spec.Key == null) throw new MCPToolError($"알 수 없는 설정: {key}. get_settings 로 항목을 확인하세요.");
            var jv = raw as JsonValue;
            switch (spec.Type)
            {
                case "bool":
                    bool? b = jv?.GetValueKind() switch
                    {
                        JsonValueKind.True => true,
                        JsonValueKind.False => false,
                        JsonValueKind.String => (jv.GetValue<string>() ?? "").ToLowerInvariant() is "true" or "1" or "yes",
                        _ => null
                    };
                    if (b is not { } bv) throw new MCPToolError($"{key} 는 true/false 여야 합니다.");
                    AppSettings.Set(key, bv);
                    applied.Add($"{key}={(bv ? "true" : "false")}");
                    break;
                case "int":
                    int? iv = jv?.GetValueKind() switch
                    {
                        JsonValueKind.Number => (int)jv.GetValue<double>(),
                        JsonValueKind.String => int.TryParse(jv.GetValue<string>(), out var p) ? p : null,
                        _ => null
                    };
                    if (iv is not { } i || i < 0) throw new MCPToolError($"{key} 는 0 이상의 정수여야 합니다.");
                    AppSettings.Set(key, i);
                    applied.Add($"{key}={i}");
                    break;
                default:
                    var v = jv?.GetValueKind() == JsonValueKind.String ? jv.GetValue<string>() : raw?.ToJsonString() ?? "";
                    if (key == "reminderLeadHours" && v.Split(',').Any(s => !double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out _)))
                        throw new MCPToolError("reminderLeadHours 는 \"24,1\" 처럼 숫자를 쉼표로 구분해야 합니다.");
                    AppSettings.Set(key, v);
                    applied.Add($"{key}={v}");
                    break;
            }
        }
        return J(new { applied, note = new[] { "앱에 저장했습니다. 알림 예약과 자동 새로고침 주기는 앱의 다음 새로고침부터 적용됩니다." } });
    }

    // MARK: - 앱 제어

    private static readonly Dictionary<string, string> TabNames = new()
    {
        ["overview"] = "개요", ["announcements"] = "공지", ["assignments"] = "과제", ["modules"] = "모듈", ["attendance"] = "출석",
        ["files"] = "파일", ["quizzes"] = "퀴즈", ["discussions"] = "토론", ["pages"] = "페이지", ["grades"] = "성적"
    };

    private static async Task<string> OpenInApp(MCPArgs a)
    {
        var screen = a.RequireString("screen");
        if (screen == "course" && a.Int("course_id") == null) throw new MCPToolError("screen=course 에는 course_id 가 필요합니다.");
        var request = new AppRequest
        {
            Action = AppAction.Show, Screen = screen, CourseId = a.Int("course_id"),
            Tab = a.String("tab") is { } t && TabNames.TryGetValue(t, out var tn) ? tn : null
        };
        var result = await AppBridge.Send(request).ConfigureAwait(false);
        return J(new Dictionary<string, string> { ["result"] = result, ["screen"] = screen });
    }

    private static async Task<string> OpenLogin()
    {
        var result = await AppBridge.Send(new AppRequest { Action = AppAction.LxLogin }).ConfigureAwait(false);
        InvalidateLXToken();
        return J(new Dictionary<string, string>
        {
            ["result"] = result,
            ["note"] = "앱에 LMS 로그인 창을 띄웠습니다. 사용자가 로그인을 마치면 1분 안에 MCP 도구들도 새 세션을 씁니다."
        });
    }

    private static async Task<string> Search(LMSClient c, MCPArgs a)
    {
        var query = a.RequireString("query");
        var list = await Courses(c).ConfigureAwait(false);
        var targets = a.Int("course_id") is { } id ? list.Where(x => x.Id == id).ToList() : list;
        var since = DateTimeOffset.Now.AddDays(-180);
        bool Match(string? s) => s.ContainsCI(query);
        var parts = await Task.WhenAll(targets.Select(async course =>
        {
            var hits = new List<SearchHit>();
            try
            {
                var asg = await c.GetAll<Assignment>($"/api/v1/courses/{course.Id}/assignments").ConfigureAwait(false);
                hits.AddRange(asg.Where(x => Match(x.Name)).Select(x => new SearchHit("과제", course.CleanName, course.Id, x.Title, x.Id, x.DueAt, x.HtmlUrl)));
            }
            catch { }
            try
            {
                var anns = await c.GetAll<DiscussionTopic>($"/api/v1/courses/{course.Id}/discussion_topics", LMSClient.Q(("only_announcements", "true"))).ConfigureAwait(false);
                hits.AddRange(anns.Where(x => (x.PostedAt ?? DateTimeOffset.MinValue) > since && (Match(x.Title) || Match(Text(x.Message))))
                    .Select(x => new SearchHit("공지", course.CleanName, course.Id, x.Title ?? "", x.Id, x.PostedAt, x.HtmlUrl)));
            }
            catch { }
            try
            {
                var files = await c.GetAll<CanvasFile>($"/api/v1/courses/{course.Id}/files", LMSClient.Q(("search_term", query))).ConfigureAwait(false);
                hits.AddRange(files.Select(x => new SearchHit("파일", course.CleanName, course.Id, x.Name, x.Id, x.UpdatedAt, null)));
            }
            catch { }
            try
            {
                var mods = await c.GetAll<CourseModule>($"/api/v1/courses/{course.Id}/modules", LMSClient.Q(("include[]", "items"))).ConfigureAwait(false);
                foreach (var m in mods)
                    hits.AddRange((m.Items ?? new()).Where(x => Match(x.Title))
                        .Select(x => new SearchHit($"모듈 항목({x.Type ?? ""})", course.CleanName, course.Id, x.Title ?? "", x.ContentId, null, x.HtmlUrl)));
            }
            catch { }
            return hits;
        })).ConfigureAwait(false);
        var all = parts.SelectMany(p => p).OrderByDescending(h => h.Date ?? DateTimeOffset.MinValue).ToList();
        return Count(all.Count, all);
    }

    private sealed record SearchHit(string Type, string Course, int CourseId, string Title, int? Id, DateTimeOffset? Date, string? Url);
}
