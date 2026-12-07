using System.Xml;
using System.Xml.Linq;

namespace LMSView;

/// LearningX 를 쓰는 학교 하나 (공식 LearningX Student 앱이 쓰는 학교 목록과 같은 출처)
public sealed record School(string Id, string Name, string Domain)
{
    public string Host => Uri.TryCreate(Domain, UriKind.Absolute, out var u) ? u.Host : Domain;
}

/// 학교 목록: https://www.xinics.com/learningX/site_list_2.xml
/// 받아 온 원문은 %LOCALAPPDATA%\LearningXViewer\site_list.xml 에 저장해 두고, 네트워크가 안 되면 그것을 쓴다.
public static class SchoolDirectory
{
    public const string SourceUrl = "https://www.xinics.com/learningX/site_list_2.xml";

    private static List<School>? _cached;

    private static string CacheFile => Path.Combine(AppPaths.Base, "site_list.xml");

    public static async Task<List<School>> Load(bool refresh = false)
    {
        if (_cached != null && !refresh) return _cached;
        string? xml = null;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, SourceUrl);
            using var response = await LMSClient.DownloadHttp.SendAsync(request, new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token);
            response.EnsureSuccessStatusCode();
            xml = await response.Content.ReadAsStringAsync();
            var parsed = Parse(xml);
            if (parsed.Count > 0)
            {
                try { File.WriteAllText(CacheFile, xml); } catch { }
                return _cached = parsed;
            }
        }
        catch (Exception e)
        {
            DebugLog.Log("학교 목록 받기 실패: " + e.Message, LogLevel.Error);
        }
        // 네트워크가 안 되면 마지막으로 받은 목록
        if (File.Exists(CacheFile))
        {
            var cached = Parse(File.ReadAllText(CacheFile));
            if (cached.Count > 0) return _cached = cached;
        }
        throw new InvalidOperationException(L("학교 목록을 받지 못했습니다. 인터넷 연결을 확인하거나 LMS 주소를 직접 입력하세요."));
    }

    public static List<School> Parse(string xml)
    {
        var list = new List<School>();
        try
        {
            using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore });
            var doc = XDocument.Load(reader);
            foreach (var site in doc.Descendants("site"))
            {
                var name = site.Elements("name").FirstOrDefault(n => (string?)n.Attribute("lang") is null or "ko")?.Value.Trim();
                var domain = site.Element("domain")?.Value.Trim();
                if (string.IsNullOrEmpty(name) || LMSClient.Normalize(domain) is not { } url) continue;
                // Xinics 내부 개발·테스트 서버는 뺀다.
                if (url.Host.EndsWith(".xinics.kr", StringComparison.OrdinalIgnoreCase)) continue;
                list.Add(new School((string?)site.Attribute("id") ?? url.Host, name, url.AbsoluteUri.TrimEnd('/')));
            }
        }
        catch (Exception e)
        {
            DebugLog.Log("학교 목록 해석 실패: " + e.Message, LogLevel.Error);
        }
        return list.OrderBy(s => s.Name, StringComparer.Create(Fmt.Ko, false)).ToList();
    }

    /// 저장된 LMS 주소에 해당하는 학교 이름 (목록을 이미 받은 경우)
    public static string? NameFor(Uri? baseUrl)
    {
        if (baseUrl == null) return null;
        var saved = AppSettings.GetString("schoolName");
        if (!string.IsNullOrEmpty(saved)) return saved;
        return _cached?.FirstOrDefault(s => string.Equals(s.Host, baseUrl.Host, StringComparison.OrdinalIgnoreCase))?.Name;
    }
}
