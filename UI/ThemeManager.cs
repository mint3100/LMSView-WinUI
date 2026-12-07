using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace LMSView;

/// 앱 테마: 시스템 설정 따르기 / 라이트 / 다크 (설정 키 appTheme = "system" | "light" | "dark")
public static class ThemeManager
{
    private static readonly List<WeakReference<Window>> Windows = new();
    private static UISettings? _ui;
    private static DispatcherQueue? _dispatcher;

    /// 테마가 바뀐 뒤 (UI 스레드). 화면을 다시 그려야 하는 곳이 구독한다.
    public static event Action? Changed;

    public static string Mode
    {
        get
        {
            var m = AppSettings.GetString("appTheme");
            return m is "light" or "dark" ? m : "system";
        }
    }

    public static ElementTheme Element => Mode switch
    {
        "light" => ElementTheme.Light,
        "dark" => ElementTheme.Dark,
        _ => ElementTheme.Default,
    };

    /// 지금 실제로 보이는 테마가 다크인지
    public static bool IsDark => Mode switch
    {
        "dark" => true,
        "light" => false,
        _ => SystemIsDark(),
    };

    private static bool SystemIsDark()
    {
        try
        {
            _ui ??= new UISettings();
            var bg = _ui.GetColorValue(UIColorType.Background);
            return bg.R + bg.G + bg.B < 384;
        }
        catch { return false; }
    }

    public static void SetMode(string mode)
    {
        AppSettings.Set("appTheme", mode);
        ApplyAll();
    }

    /// 앱 시작 시 한 번: Windows 테마가 바뀌면 (시스템 설정 따르기일 때) 따라간다.
    public static void Start(DispatcherQueue dispatcher)
    {
        _dispatcher = dispatcher;
        try
        {
            _ui ??= new UISettings();
            _ui.ColorValuesChanged += (_, _) =>
            {
                // Windows 강조색이 바뀐 경우 (강조색을 '시스템'으로 둔 경우만 따라간다)
                if (CustomAccent == null) _dispatcher?.TryEnqueue(ApplyAccent);
                if (Mode == "system") _dispatcher?.TryEnqueue(ApplyAll);
            };
        }
        catch { }
    }

    /// 창을 등록하면 지금 테마를 적용하고, 이후 바뀔 때마다 다시 적용한다.
    public static void Register(Window w)
    {
        Windows.Add(new WeakReference<Window>(w));
        w.Closed += (_, _) => Windows.RemoveAll(r => !r.TryGetTarget(out var x) || x == w);
        // 생성자에서 Content 를 채운 뒤에 적용되도록 한 박자 늦춘다.
        w.DispatcherQueue.TryEnqueue(() => Apply(w));
    }

    public static void ApplyAll()
    {
        RepaintSurfaces();
        foreach (var r in Windows.ToList())
            if (r.TryGetTarget(out var w)) Apply(w);
        Changed?.Invoke();
    }

    private static void Apply(Window w)
    {
        // "시스템 설정" 도 지금 Windows 테마를 읽어 라이트/다크를 명시한다.
        // (Default 로 두면 앱 시작 때 정해진 앱 테마를 따라가서, 실행 중 바꾼 설정이 반영되지 않는다)
        if (w.Content is FrameworkElement root) root.RequestedTheme = IsDark ? ElementTheme.Dark : ElementTheme.Light;
        ApplyTitleBar(w);
    }

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr wParam, IntPtr lParam);
    private const int WM_NCACTIVATE = 0x0086;

    /// 기본 제목 표시줄을 테마에 맞춘다. Windows 10 에서도 되는 DWM 다크 모드 속성을 쓴다
    /// (20 = DWMWA_USE_IMMERSIVE_DARK_MODE, 1809~1909 는 19).
    private static void ApplyTitleBar(Window w)
    {
        try
        {
            var hwnd = WindowHelper.Hwnd(w);
            var dark = IsDark ? 1 : 0;
            if (DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int)) != 0)
                DwmSetWindowAttribute(hwnd, 19, ref dark, sizeof(int));
            // 속성만 바꾸면 Windows 10 은 다음에 창이 활성/비활성될 때까지 제목 표시줄을 다시 그리지 않는다.
            // 제목 표시줄에 지금 활성 상태를 다시 알려(WM_NCACTIVATE) 즉시 새 색으로 그리게 한다.
            var active = GetForegroundWindow() == hwnd;
            SendMessage(hwnd, WM_NCACTIVATE, active ? IntPtr.Zero : new IntPtr(1), IntPtr.Zero);
            SendMessage(hwnd, WM_NCACTIVATE, active ? new IntPtr(1) : IntPtr.Zero, IntPtr.Zero);
            // 테두리도 다시 그린다 (SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED)
            SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0004 | 0x0010 | 0x0020);
        }
        catch { }
    }

    // MARK: 테마를 따라가는 리소스 찾기

    /// 고른 테마 기준으로 리소스를 찾는다. (Application.Resources 를 그냥 읽으면 Windows 테마 기준 값이 나온다)
    public static object? Lookup(string key)
    {
        var resources = Application.Current.Resources;
        var names = IsDark ? new[] { "Dark", "Default" } : new[] { "Light" };
        foreach (var name in names)
            if (Find(resources, key, name) is { } v) return v;
        return resources.TryGetValue(key, out var any) ? any : null;
    }

    private static object? Find(ResourceDictionary d, string key, string theme)
    {
        if (d.ThemeDictionaries.TryGetValue(theme, out var td) && td is ResourceDictionary rd && rd.TryGetValue(key, out var v)) return v;
        foreach (var m in d.MergedDictionaries)
            if (Find(m, key, theme) is { } found) return found;
        return null;
    }

    // MARK: 강조색 (설정 키 accentColor = "" 시스템 | "#RRGGBB")

    public static readonly (string Name, Color Color)[] AccentPresets =
    {
        (K("파랑"), Palette.Hex(0x0078D4)), (K("남색"), Palette.Hex(0x3A47C9)), (K("보라"), Palette.Hex(0x8764B8)), (K("분홍"), Palette.Hex(0xC239B3)),
        (K("빨강"), Palette.Hex(0xD13438)), (K("주황"), Palette.Hex(0xCA5010)), (K("노랑"), Palette.Hex(0xB58A00)), (K("초록"), Palette.Hex(0x107C10)),
        (K("청록"), Palette.Hex(0x038387)), (K("회색"), Palette.Hex(0x69797E)),
    };

    public static Color? CustomAccent => ParseColor(AppSettings.GetString("accentColor"));

    public static Color? ParseColor(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var t = s.Trim().TrimStart('#');
        if (t.Length != 6 || !uint.TryParse(t, System.Globalization.NumberStyles.HexNumber, null, out var v)) return null;
        return Palette.Hex(v);
    }

    public static string ToHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    public static void SetAccent(Color? c)
    {
        AppSettings.Set("accentColor", c is { } v ? ToHex(v) : "");
        ApplyAccent();
        ApplyAll();
    }

    /// 강조색 7단계 (기본, 밝게 1~3, 어둡게 1~3)
    private static Color[] SystemShades()
    {
        try
        {
            _ui ??= new UISettings();
            return new[]
            {
                _ui.GetColorValue(UIColorType.Accent),
                _ui.GetColorValue(UIColorType.AccentLight1), _ui.GetColorValue(UIColorType.AccentLight2), _ui.GetColorValue(UIColorType.AccentLight3),
                _ui.GetColorValue(UIColorType.AccentDark1), _ui.GetColorValue(UIColorType.AccentDark2), _ui.GetColorValue(UIColorType.AccentDark3),
            };
        }
        catch { return Shades(Palette.Hex(0x0078D4)); }
    }

    /// 고른 색 하나로 Windows 처럼 밝은/어두운 단계를 만든다 (HSL 명도만 조정).
    public static Color[] Shades(Color c)
    {
        var (h, s, l) = ToHsl(c);
        // 밝은 단계는 채도를 조금 낮춰 형광색처럼 보이지 않게 한다 (Windows 강조색 단계와 비슷하게).
        Color L(double k) => FromHsl(h, s * (1 - 0.35 * k), l + (1 - l) * k);
        Color D(double k) => FromHsl(h, s, l * k);
        return new[] { c, L(0.18), L(0.45), L(0.68), D(0.78), D(0.58), D(0.40) };
    }

    private static readonly string[] ShadeKeys =
    {
        "SystemAccentColor", "SystemAccentColorLight1", "SystemAccentColorLight2", "SystemAccentColorLight3",
        "SystemAccentColorDark1", "SystemAccentColorDark2", "SystemAccentColorDark3",
    };

    /// 컨트롤들이 강조색으로 쓰는 붓 이름 (다른 컨트롤 리소스는 대부분 이 붓을 그대로 가리킨다)
    private static readonly string[] AccentBrushKeys =
    {
        "AccentFillColorDefaultBrush", "AccentFillColorSecondaryBrush", "AccentFillColorTertiaryBrush",
        "AccentTextFillColorPrimaryBrush", "AccentTextFillColorSecondaryBrush", "AccentTextFillColorTertiaryBrush",
        "SystemFillColorAttentionBrush", "SystemAccentColorBrush",
        "SystemControlHighlightAccentBrush", "SystemControlForegroundAccentBrush", "SystemControlBackgroundAccentBrush",
        "SystemControlHighlightAltAccentBrush", "SystemControlDisabledAccentBrush",
    };

    /// 강조색을 쓰는 붓(Brush) → (단계, 원래 알파). 처음 적용할 때 Windows 강조색과 같은 색인 붓을 모두 찾아 둔다.
    private static List<(SolidColorBrush Brush, int Shade, byte Alpha)>? _accentBrushes;
    private static Color[]? _appliedShades;

    /// 고른 강조색을 앱 전체에 적용한다. 컨트롤들이 함께 쓰는 붓의 색을 직접 바꿔 실행 중에도 바로 반영된다.
    public static void ApplyAccent()
    {
        try
        {
            var resources = Application.Current.Resources;
            if (_accentBrushes == null)
            {
                // 사전 전체를 훑으면(열거하면) 테마 사전이 고정되어 라이트/다크 전환이 깨진다.
                // 강조색을 쓰는 이름난 붓만 테마별로 찾아, 원래 색이 Windows 강조색의 몇 번째 단계인지 기억한다.
                var original = SystemShades();
                var found = new List<(SolidColorBrush, int, byte)>();
                var seen = new HashSet<SolidColorBrush>(ReferenceEqualityComparer.Instance);
                foreach (var theme in new[] { "Light", "Dark", "Default" })
                {
                    foreach (var key in AccentBrushKeys)
                    {
                        if (Find(resources, key, theme) is not SolidColorBrush b || !seen.Add(b)) continue;
                        var i = Array.FindIndex(original, o => o.R == b.Color.R && o.G == b.Color.G && o.B == b.Color.B);
                        if (i >= 0) found.Add((b, i, b.Color.A));
                    }
                }
                _accentBrushes = found;
                _appliedShades = original;
                DebugLog.Log($"강조색 붓 {found.Count}개");
            }

            var shades = CustomAccent is { } custom ? Shades(custom) : SystemShades();
            if (_appliedShades != null && shades.SequenceEqual(_appliedShades)) return;
            _appliedShades = shades;
            for (var i = 0; i < ShadeKeys.Length; i++) resources[ShadeKeys[i]] = shades[i];
            foreach (var (brush, shade, alpha) in _accentBrushes)
            {
                var c = shades[shade];
                brush.Color = Color.FromArgb(alpha, c.R, c.G, c.B);
            }
        }
        catch (Exception e) { DebugLog.Log("강조색 적용 실패: " + e.Message, LogLevel.Error); }
    }

    private static (double H, double S, double L) ToHsl(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        double l = (max + min) / 2, h = 0, s = 0;
        if (max != min)
        {
            var d = max - min;
            s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
            if (max == r) h = (g - b) / d + (g < b ? 6 : 0);
            else if (max == g) h = (b - r) / d + 2;
            else h = (r - g) / d + 4;
            h /= 6;
        }
        return (h, s, l);
    }

    private static Color FromHsl(double h, double s, double l)
    {
        l = Math.Clamp(l, 0, 1);
        double r, g, b;
        if (s == 0) r = g = b = l;
        else
        {
            double Hue(double p, double q, double t)
            {
                if (t < 0) t += 1;
                if (t > 1) t -= 1;
                if (t < 1.0 / 6) return p + (q - p) * 6 * t;
                if (t < 1.0 / 2) return q;
                if (t < 2.0 / 3) return p + (q - p) * (2.0 / 3 - t) * 6;
                return p;
            }
            var q = l < 0.5 ? l * (1 + s) : l + s - l * s;
            var p = 2 * l - q;
            r = Hue(p, q, h + 1.0 / 3); g = Hue(p, q, h); b = Hue(p, q, h - 1.0 / 3);
        }
        return Color.FromArgb(255, (byte)Math.Round(r * 255), (byte)Math.Round(g * 255), (byte)Math.Round(b * 255));
    }

    // MARK: 배경 이미지 (메인 내용 영역)

    /// 배경 이미지가 설정되어 있고 파일이 있는지
    public static string? BackgroundPath
    {
        get
        {
            var name = AppSettings.GetString("bgImage");
            if (string.IsNullOrWhiteSpace(name)) return null;
            var path = Path.Combine(AppPaths.Sub("theme"), Path.GetFileName(name));
            return File.Exists(path) ? path : null;
        }
    }

    public static bool HasBackground => BackgroundPath != null;

    /// 배경 이미지 진하기 (0~1)
    public static double BackgroundOpacity => Math.Clamp(AppSettings.GetInt("bgOpacity"), 5, 100) / 100.0;

    /// 배경 이미지가 있을 때 카드 불투명도 (0~1)
    public static double CardOpacity => Math.Clamp(AppSettings.GetInt("cardOpacity"), 0, 100) / 100.0;

    public static Stretch BackgroundStretch => AppSettings.GetString("bgFit") switch
    {
        "fit" => Stretch.Uniform,
        "stretch" => Stretch.Fill,
        "center" => Stretch.None,
        _ => Stretch.UniformToFill,
    };

    /// 배경 설정이 바뀌었을 때 (메인 창이 그림을 다시 읽는다)
    public static event Action? BackgroundChanged;

    /// 이미지 파일을 앱 데이터 폴더(theme)로 복사해 배경으로 쓴다. 이전 배경 파일은 지운다.
    public static void SetBackgroundImage(string? sourcePath)
    {
        var dir = AppPaths.Sub("theme");
        var old = BackgroundPath;
        if (sourcePath == null)
        {
            AppSettings.Set("bgImage", "");
        }
        else
        {
            var ext = Path.GetExtension(sourcePath).ToLowerInvariant();
            var name = "background-" + DateTime.Now.ToString("yyyyMMddHHmmss", System.Globalization.CultureInfo.InvariantCulture) + ext;
            File.Copy(sourcePath, Path.Combine(dir, name), true);
            AppSettings.Set("bgImage", name);
        }
        if (old != null && old != BackgroundPath) { try { File.Delete(old); } catch { } }
        BackgroundSettingsChanged();
    }

    /// 배경 관련 설정을 바꾼 뒤 호출: 이미지와 카드 색을 다시 그린다.
    public static void BackgroundSettingsChanged()
    {
        BackgroundChanged?.Invoke();
        ApplyAll();
    }

    /// 카드 바탕. 배경 이미지가 있으면 설정한 불투명도의 단색, 없으면 Windows 기본 카드 색.
    public static Brush? CardBrush()
    {
        if (!HasBackground) return null;
        var baseColor = IsDark ? Palette.Hex(0x2B2B2B) : Palette.Hex(0xFFFFFF);
        return new SolidColorBrush(Palette.WithAlpha(baseColor, CardOpacity));
    }

    // MARK: 창 바탕 (테마마다 직접 칠한다)

    private static readonly List<WeakReference<Panel>> Panels = new();
    private static readonly List<WeakReference<Border>> Borders = new();

    public static SolidColorBrush SurfaceBrush() => new(IsDark ? Palette.Hex(0x202020) : Palette.Hex(0xF3F3F3));

    /// 테마가 바뀌면 바탕색이 함께 바뀌는 Grid (창 바탕용)
    public static Grid SurfaceGrid()
    {
        var g = new Grid { Background = SurfaceBrush() };
        Panels.Add(new WeakReference<Panel>(g));
        return g;
    }

    /// 테마가 바뀌면 바탕색이 함께 바뀌는 Border
    public static Border SurfaceBorder()
    {
        var b = new Border { Background = SurfaceBrush() };
        Borders.Add(new WeakReference<Border>(b));
        return b;
    }

    private static void RepaintSurfaces()
    {
        Panels.RemoveAll(r => !r.TryGetTarget(out _));
        Borders.RemoveAll(r => !r.TryGetTarget(out _));
        foreach (var r in Panels) if (r.TryGetTarget(out var p)) p.Background = SurfaceBrush();
        foreach (var r in Borders) if (r.TryGetTarget(out var b)) b.Background = SurfaceBrush();
    }
}
