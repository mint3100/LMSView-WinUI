using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace LMSView;

/// 화면 문구 번역. 코드에는 한국어 원문을 그대로 쓰고 `L("원문")` 으로 감싼다.
/// 번역표는 Strings/{en,ja,zh}.json (한국어 원문 → 번역) 이며 프로그램에 포함된다. 표에 없으면 원문을 보여 준다.
/// 서식이 있는 문구는 `L("{0}개 남음", n)` 처럼 string.Format 자리표시를 쓴다.
public static class Loc
{
    /// 설정에서 고를 수 있는 언어 (코드, 그 언어로 쓴 이름)
    public static readonly (string Code, string Name)[] Languages =
    {
        ("ko", "한국어"), ("en", "English"), ("ja", "日本語"), ("zh", "简体中文"),
    };

    private static Dictionary<string, string>? _table;
    private static string _current = "ko";
    private static CultureInfo _culture = new("ko-KR");

    /// 지금 화면 언어 (ko / en / ja / zh)
    public static string Current { get { EnsureLoaded(); return _current; } }

    /// 날짜·요일 표시용 문화권
    public static CultureInfo Culture { get { EnsureLoaded(); return _culture; } }

    /// 설정 값: "system"(Windows 표시 언어를 따름) 또는 언어 코드
    public static string Setting => AppSettings.GetString("language") is { Length: > 0 } s ? s : "system";

    /// 언어를 바꾼 뒤 (화면을 다시 그려야 할 때)
    public static event Action? Changed;

    private static bool _loaded;

    private static void EnsureLoaded()
    {
        if (!_loaded) Load();
    }

    public static void Load()
    {
        _loaded = true;
        _current = Resolve(Setting);
        _culture = new CultureInfo(_current switch { "en" => "en-US", "ja" => "ja-JP", "zh" => "zh-CN", _ => "ko-KR" });
        _table = _current == "ko" ? null : ReadTable(_current);
        // 앱 언어: 새로 만드는 창·컨트롤의 기본 Language(언어별 글꼴 선택)와 기본 컨트롤 문구(NavigationView 등)를 맞춘다.
        try { Microsoft.Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = _culture.Name; }
        catch (Exception e) { DebugLog.Log($"앱 언어를 지정하지 못했습니다: {e.Message}", LogLevel.Info); }
    }

    /// 화면 글꼴. 한국어·영어는 WinUI 기본(XamlAutoFontFamily)을 그대로 쓰고, 일본어·중국어는
    /// 가나·한자가 한국어 글꼴(맑은 고딕)로 대신 그려지지 않도록 그 언어의 Windows 글꼴을 앞에 둔다.
    /// 과목 이름 같은 한국어 데이터는 맨 뒤의 맑은 고딕으로 그린다.
    private static string FontFamilyName => Current switch
    {
        "ja" => "Segoe UI, Yu Gothic UI, Meiryo UI, Malgun Gothic",
        "zh" => "Segoe UI, Microsoft YaHei UI, Malgun Gothic",
        _ => "XamlAutoFontFamily",
    };

    /// 코드로 만드는 글자(UI.T)에 직접 줄 글꼴. 기본 글꼴을 쓰는 언어면 null.
    /// (컨트롤 밖 패널에 바로 놓인 TextBlock 은 글꼴 자원을 따르지 않으므로 따로 준다)
    public static Microsoft.UI.Xaml.Media.FontFamily? TextFont =>
        FontFamilyName == "XamlAutoFontFamily" ? null : new Microsoft.UI.Xaml.Media.FontFamily(FontFamilyName);

    /// 앱 전체 기본 글꼴 자원을 지금 언어에 맞춘다 (UI 스레드에서, 화면을 새로 만들기 전에).
    public static void ApplyFonts()
    {
        if (Microsoft.UI.Xaml.Application.Current is { } app)
            app.Resources["ContentControlThemeFontFamily"] = new Microsoft.UI.Xaml.Media.FontFamily(FontFamilyName);
    }

    /// 이미 만들어진 화면에 지금 언어(글꼴 선택용 Language, 컨트롤이면 글꼴)를 적용한다.
    public static void ApplyTo(Microsoft.UI.Xaml.FrameworkElement? element)
    {
        if (element == null) return;
        element.Language = Culture.Name;
        if (element is Microsoft.UI.Xaml.Controls.Control control)
            control.FontFamily = new Microsoft.UI.Xaml.Media.FontFamily(FontFamilyName);
    }

    /// Windows 표시 언어가 지원 언어가 아니면 영어로 보여 준다.
    public static string SystemLanguage()
    {
        var two = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        return Languages.Any(l => l.Code == two) ? two : "en";
    }

    private static string Resolve(string setting) =>
        Languages.Any(l => l.Code == setting) ? setting : SystemLanguage();

    public static void Set(string setting)
    {
        AppSettings.Set("language", setting);
        Load();
        Changed?.Invoke();
    }

    /// 설정이 바깥에서 바뀐 뒤 (설정 초기화 등) 다시 읽고 화면을 다시 그리게 한다.
    public static void Reload()
    {
        var before = _current;
        Load();
        if (before != _current) Changed?.Invoke();
    }

    private static Dictionary<string, string>? ReadTable(string code)
    {
        try
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream($"LMSView.Strings.{code}.json");
            if (stream == null) return null;
            return JsonSerializer.Deserialize<Dictionary<string, string>>(stream);
        }
        catch (Exception e)
        {
            DebugLog.Log($"번역표를 읽지 못했습니다 ({code}): {e.Message}", LogLevel.Error);
            return null;
        }
    }

    /// 번역표에 넣을 원문 표시만 한다 (나중에 L(값) 으로 바꿔 보여 주는 고정 이름·정적 목록용). 값은 그대로 돌려준다.
    public static string K(string ko) => ko;

    /// 한국어 원문을 지금 언어로 바꾼다. 같은 한국어가 다른 뜻으로 쓰일 때는 "원문#뜻" 으로 구분하며,
    /// 번역이 없으면(한국어 화면 포함) '#' 뒤를 떼고 보여 준다.
    public static string L(string ko)
    {
        EnsureLoaded();
        if (_table != null && _table.TryGetValue(ko, out var t) && t.Length > 0) return t;
        var mark = ko.IndexOf('#');
        return mark > 0 ? ko[..mark] : ko;
    }

    /// 자리표시({0}, {1:0.0} …)가 있는 문구
    public static string L(string ko, params object?[] args)
    {
        var format = L(ko);
        try { return string.Format(Culture, format, args); }
        catch (FormatException) { return string.Format(CultureInfo.InvariantCulture, ko, args); }
    }
}
