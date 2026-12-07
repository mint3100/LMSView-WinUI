using System.IO.Compression;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;

namespace LMSView;

/// 테마 파일 (.lvtheme) 내보내기·불러오기.
/// zip 파일이며 안에 theme.json (설정)과 배경 이미지(있으면 background.확장자)가 들어 있다.
///
/// theme.json
/// {
///   "format": 1, "app": "LMS View", "name": "테마 이름",
///   "appTheme": "system" | "light" | "dark",
///   "accentColor": "#RRGGBB" | "",          // "" = Windows 강조색
///   "background": { "image": "background.png", "fit": "fill" | "fit" | "stretch" | "center",
///                   "opacity": 80, "cardOpacity": 85 } | null
/// }
public static class ThemeFiles
{
    public const string Extension = ".lvtheme";
    private const int Format = 1;
    private const long MaxFileBytes = 40L * 1024 * 1024;
    private const long MaxImageBytes = 32L * 1024 * 1024;
    private const long MaxJsonBytes = 64 * 1024;

    private static readonly string[] ImageExtensions = { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp" };

    public sealed record Package(string Name, string Mode, string Accent, string? ImageExt, byte[]? Image, string Fit, int Opacity, int CardOpacity);

    // MARK: 내보내기

    public static async Task Export(Window owner)
    {
        try
        {
            var picker = new Windows.Storage.Pickers.FileSavePicker { SuggestedFileName = L("내 테마") };
            picker.FileTypeChoices.Add(L("LMS View 테마"), new List<string> { Extension });
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WindowHelper.Hwnd(owner));
            var file = await picker.PickSaveFileAsync();
            if (file == null) return;
            Write(file.Path, Path.GetFileNameWithoutExtension(file.Path));
            Shell.Reveal(file.Path);
        }
        catch (Exception e) { await Dialogs.Error(e); }
    }

    /// 지금 테마 설정을 파일로 쓴다.
    public static void Write(string path, string name)
    {
        var bg = ThemeManager.BackgroundPath;
        var json = new JsonObject
        {
            ["format"] = Format,
            ["app"] = "LMS View",
            ["name"] = name,
            ["appTheme"] = ThemeManager.Mode,
            ["accentColor"] = ThemeManager.CustomAccent is { } c ? ThemeManager.ToHex(c) : "",
            ["background"] = bg == null ? null : new JsonObject
            {
                ["image"] = "background" + Path.GetExtension(bg).ToLowerInvariant(),
                ["fit"] = AppSettings.GetString("bgFit") ?? "fill",
                ["opacity"] = AppSettings.GetInt("bgOpacity"),
                ["cardOpacity"] = AppSettings.GetInt("cardOpacity"),
            },
        };
        var tmp = path + ".tmp";
        using (var fs = File.Create(tmp))
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            var entry = zip.CreateEntry("theme.json", CompressionLevel.Optimal);
            using (var w = new StreamWriter(entry.Open(), new System.Text.UTF8Encoding(false)))
                w.Write(json.ToJsonString(Json.NodeOptions(true)));
            if (bg != null)
            {
                // 이미지는 이미 압축된 형식이 대부분이라 다시 압축하지 않는다.
                var img = zip.CreateEntry("background" + Path.GetExtension(bg).ToLowerInvariant(), CompressionLevel.NoCompression);
                using var s = img.Open();
                using var src = File.OpenRead(bg);
                src.CopyTo(s);
            }
        }
        File.Move(tmp, path, true);
    }

    // MARK: 불러오기

    public static async Task PickAndImport(Window owner)
    {
        try
        {
            var picker = new Windows.Storage.Pickers.FileOpenPicker();
            picker.FileTypeFilter.Add(Extension);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WindowHelper.Hwnd(owner));
            var file = await picker.PickSingleFileAsync();
            if (file == null) return;
            await ImportWithConfirm(file.Path);
        }
        catch (Exception e) { await Dialogs.Error(e); }
    }

    /// 파일 내용을 보여 주고 확인을 받은 뒤 적용한다 (파일을 두 번 눌러 연 경우에도 쓴다).
    public static async Task ImportWithConfirm(string path)
    {
        Package p;
        try { p = Read(path); }
        catch (Exception e)
        {
            await Dialogs.Message(L("테마를 불러올 수 없습니다"), e.Message);
            return;
        }
        var mode = p.Mode switch { "light" => L("라이트"), "dark" => L("다크"), _ => L("시스템 설정") };
        var details = string.Join(Environment.NewLine, new[]
        {
            L("모드: {0}", mode),
            L("강조색: {0}", (p.Accent == "" ? L("Windows 강조색") : p.Accent)),
            L("배경 이미지: {0}", (p.Image == null ? L("없음") : L("있음 ({0})", Fmt.Bytes(p.Image.LongLength)))),
            "",
            L("지금 테마 설정(배경 이미지 포함)이 이 테마로 바뀝니다."),
        });
        if (!await Dialogs.Confirm(L("'{0}' 테마를 적용할까요?", p.Name), details, L("적용"))) return;
        try { Apply(p); }
        catch (Exception e) { await Dialogs.Error(e); }
    }

    /// 파일을 읽어 검사한다. 정해진 항목(theme.json, 배경 이미지 1개)만 읽고 나머지는 무시한다.
    public static Package Read(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists) throw new FileNotFoundException(L("파일이 없습니다."), path);
        if (info.Length > MaxFileBytes) throw new InvalidDataException(L("테마 파일이 너무 큽니다 (최대 40MB)."));

        using var zip = ZipFile.OpenRead(path);
        var jsonEntry = zip.GetEntry("theme.json") ?? throw new InvalidDataException(L("LMS View 테마 파일이 아닙니다 (theme.json 없음)."));
        if (jsonEntry.Length > MaxJsonBytes) throw new InvalidDataException(L("theme.json 이 너무 큽니다."));
        JsonObject json;
        using (var r = new StreamReader(jsonEntry.Open()))
            json = JsonNode.Parse(r.ReadToEnd()) as JsonObject ?? throw new InvalidDataException(L("theme.json 형식이 잘못되었습니다."));

        var format = json["format"]?.GetValue<int>() ?? 0;
        if (format < 1) throw new InvalidDataException(L("theme.json 형식이 잘못되었습니다."));
        if (format > Format) throw new InvalidDataException(L("더 새로운 버전의 LMS View 에서 만든 테마입니다. 앱을 업데이트하세요."));

        var name = (json["name"]?.GetValue<string>() ?? Path.GetFileNameWithoutExtension(path)).Trim();
        if (name.Length > 60) name = name[..60];
        var mode = json["appTheme"]?.GetValue<string>() is "light" or "dark" ? json["appTheme"]!.GetValue<string>() : "system";
        var accentRaw = json["accentColor"]?.GetValue<string>() ?? "";
        var accent = ThemeManager.ParseColor(accentRaw) is { } ac ? ThemeManager.ToHex(ac) : "";

        string? ext = null;
        byte[]? image = null;
        string fit = "fill";
        int opacity = 80, card = 85;
        if (json["background"] is JsonObject bg)
        {
            var file = Path.GetFileName(bg["image"]?.GetValue<string>() ?? "");
            ext = Path.GetExtension(file).ToLowerInvariant();
            if (!ImageExtensions.Contains(ext)) throw new InvalidDataException(L("배경 이미지 형식을 지원하지 않습니다: ") + ext);
            var entry = zip.GetEntry(file) ?? throw new InvalidDataException(L("배경 이미지가 테마 파일 안에 없습니다."));
            if (entry.Length > MaxImageBytes) throw new InvalidDataException(L("배경 이미지가 너무 큽니다 (최대 32MB)."));
            using (var s = entry.Open())
            using (var ms = new MemoryStream())
            {
                s.CopyTo(ms);
                image = ms.ToArray();
            }
            if (!LooksLikeImage(image)) throw new InvalidDataException(L("배경 이미지 파일이 손상되었거나 이미지가 아닙니다."));
            fit = bg["fit"]?.GetValue<string>() is "fit" or "stretch" or "center" ? bg["fit"]!.GetValue<string>() : "fill";
            opacity = Math.Clamp(Int(bg["opacity"], 80), 5, 100);
            card = Math.Clamp(Int(bg["cardOpacity"], 85), 0, 100);
        }
        return new Package(name, mode, accent, ext, image, fit, opacity, card);
    }

    private static int Int(JsonNode? n, int fallback)
    {
        try { return n?.GetValue<int>() ?? fallback; } catch { }
        try { return (int)(n?.GetValue<double>() ?? fallback); } catch { return fallback; }
    }

    /// 파일 머리 바이트로 이미지 형식 확인 (PNG, JPEG, GIF, BMP, WebP)
    private static bool LooksLikeImage(byte[] b)
    {
        if (b.Length < 12) return false;
        if (b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) return true;              // PNG
        if (b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return true;                              // JPEG
        if (b[0] == 'G' && b[1] == 'I' && b[2] == 'F') return true;                                 // GIF
        if (b[0] == 'B' && b[1] == 'M') return true;                                                // BMP
        if (b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F' && b[8] == 'W' && b[9] == 'E' && b[10] == 'B' && b[11] == 'P') return true; // WebP
        return false;
    }

    /// 읽은 테마를 적용한다.
    public static void Apply(Package p)
    {
        var dir = AppPaths.Sub("theme");
        var old = ThemeManager.BackgroundPath;
        if (p.Image != null && p.ImageExt != null)
        {
            var name = "background-" + DateTime.Now.ToString("yyyyMMddHHmmss", System.Globalization.CultureInfo.InvariantCulture) + p.ImageExt;
            File.WriteAllBytes(Path.Combine(dir, name), p.Image);
            AppSettings.Set("bgImage", name);
            AppSettings.Set("bgFit", p.Fit);
            AppSettings.Set("bgOpacity", p.Opacity);
            AppSettings.Set("cardOpacity", p.CardOpacity);
        }
        else AppSettings.Set("bgImage", "");
        if (old != null && old != ThemeManager.BackgroundPath) { try { File.Delete(old); } catch { } }

        AppSettings.Set("accentColor", p.Accent);
        AppSettings.Set("appTheme", p.Mode);
        ThemeManager.ApplyAccent();
        ThemeManager.BackgroundSettingsChanged();   // 배경을 다시 읽고 전체 테마(모드 포함)를 다시 적용
    }

    /// 테마 설정을 모두 기본값으로
    public static void Reset()
    {
        var old = ThemeManager.BackgroundPath;
        foreach (var key in new[] { "appTheme", "accentColor", "bgImage", "bgFit", "bgOpacity", "cardOpacity" })
            AppSettings.Set(key, (JsonNode?)null);
        if (old != null) { try { File.Delete(old); } catch { } }
        ThemeManager.ApplyAccent();
        ThemeManager.BackgroundSettingsChanged();
    }
}
