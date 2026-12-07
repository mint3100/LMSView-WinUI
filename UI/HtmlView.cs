using System.Text.RegularExpressions;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using Windows.Storage.Streams;

namespace LMSView;

/// Canvas 본문(HTML)을 표시한다. 링크는 기본 브라우저로 열고,
/// 본문 속 Canvas 파일 이미지는 API 토큰으로 받아와 보여준다(https://lxfile.lmsview.invalid/file/<id>).
public sealed class HtmlView : Grid
{
    private const string FileHost = "lxfile.lmsview.invalid";
    private readonly WebView2 _web = new();
    private readonly string _html;
    private bool _initialized;

    public HtmlView(string html)
    {
        _html = html;
        Children.Add(_web);
        Loaded += async (_, _) => await Init();
    }

    private async Task Init()
    {
        if (_initialized) return;
        _initialized = true;
        try
        {
            var core = await WebViewHost.Init(_web);
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = true;
            core.NavigationStarting += (_, e) =>
            {
                if (e.IsUserInitiated && (e.Uri.StartsWith("http", StringComparison.OrdinalIgnoreCase) || e.Uri.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)))
                {
                    e.Cancel = true;
                    Shell.Open(e.Uri);
                }
            };
            core.NewWindowRequested += (_, e) =>
            {
                e.Handled = true;
                Shell.Open(e.Uri);
            };
            core.AddWebResourceRequestedFilter($"https://{FileHost}/*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += OnResource;
            _web.NavigateToString(Document(_html));
        }
        catch (Exception e)
        {
            Children.Clear();
            Children.Add(UI.Empty(L("본문을 표시하지 못했습니다"), Icons.Warning,
                L("Microsoft Edge WebView2 런타임이 필요합니다.\n") + e.Message));
        }
    }

    private async void OnResource(CoreWebView2 sender, CoreWebView2WebResourceRequestedEventArgs args)
    {
        var deferral = args.GetDeferral();
        try
        {
            var uri = new Uri(args.Request.Uri);
            if (ClientStore.Current is not { } client || !int.TryParse(uri.Segments.LastOrDefault()?.Trim('/'), out var fileId))
            {
                args.Response = sender.Environment.CreateWebResourceResponse(null, 404, "Not Found", "");
                return;
            }
            var file = await client.Get<CanvasFile>($"/api/v1/files/{fileId}");
            if (string.IsNullOrEmpty(file.Url)) throw new LMSException(LMSErrorKind.MissingDownloadURL);
            var (data, type) = await client.Fetch(new Uri(file.Url));
            var stream = new InMemoryRandomAccessStream();
            using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
            {
                writer.WriteBytes(data);
                await writer.StoreAsync();
                await writer.FlushAsync();
                writer.DetachStream();
            }
            stream.Seek(0);
            args.Response = sender.Environment.CreateWebResourceResponse(stream, 200, "OK",
                $"Content-Type: {file.ContentType ?? type ?? "application/octet-stream"}\nAccess-Control-Allow-Origin: *");
        }
        catch (Exception e)
        {
            DebugLog.Log("본문 이미지 불러오기 실패: " + e.Message, LogLevel.Error);
            args.Response = sender.Environment.CreateWebResourceResponse(null, 502, "Bad Gateway", "");
        }
        finally
        {
            deferral.Complete();
        }
    }

    public static string Document(string body)
    {
        var rewritten = RewriteFileSources(body);
        var baseHref = ClientStore.Current?.BaseURL.AbsoluteUri ?? "";
        return $$"""
        <!doctype html><html><head><meta charset="utf-8">
        <base href="{{baseHref}}">
        <meta name="viewport" content="width=device-width, initial-scale=1">
        <style>
          :root { color-scheme: light dark; }
          body { font: 14px "Segoe UI Variable Text", "Segoe UI", "Malgun Gothic", sans-serif; line-height: 1.6;
                 margin: 16px 20px; word-break: keep-all; overflow-wrap: anywhere; background: transparent; }
          img, video, iframe { max-width: 100%; height: auto; border-radius: 6px; }
          table { border-collapse: collapse; max-width: 100%; }
          td, th { border: 1px solid rgba(128,128,128,.35); padding: 4px 8px; }
          a { color: #2f7cf6; }
          pre, code { background: rgba(128,128,128,.12); border-radius: 4px; padding: 2px 4px; white-space: pre-wrap; }
          .entry { border-top: 1px solid rgba(128,128,128,.3); padding-top: 12px; margin-top: 16px; }
          .entry.reply { margin-left: 24px; border-left: 3px solid rgba(128,128,128,.3); border-top: none; padding-left: 12px; }
          .meta { color: gray; font-size: 12px; margin-bottom: 6px; }
          .empty { color: gray; }
        </style></head><body>{{(string.IsNullOrWhiteSpace(rewritten) ? "<p class='empty'>" + System.Net.WebUtility.HtmlEncode(L("내용이 없습니다.")) + "</p>" : rewritten)}}</body></html>
        """;
    }

    /// src="/courses/1/files/2/preview" 같은 Canvas 파일 이미지를 가상 주소로 바꾼다.
    public static string RewriteFileSources(string html)
    {
        var host = ClientStore.Current?.BaseURL.Host ?? "";
        return Regex.Replace(html, "src=\"([^\"]*?/files/(\\d+)[^\"]*)\"", m =>
        {
            var src = m.Groups[1].Value;
            if (!(src.StartsWith('/') || (host.Length > 0 && src.Contains(host)))) return m.Value;
            return $"src=\"https://{FileHost}/file/{m.Groups[2].Value}\"";
        });
    }
}

/// 제목/메타 정보 + HTML 본문 + 첨부파일을 보여주는 공통 상세 화면
public sealed class HtmlDetailView : PageView
{
    private readonly string _title;

    public HtmlDetailView(string title, string? subtitle, string html, string? url = null,
                          IReadOnlyList<Attachment>? attachments = null, string? courseName = null, UIElement? header = null, UIElement? footer = null)
    {
        _title = title;
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var top = UI.V(6,
            UI.Row(12,
                UI.Fill(UI.V(6,
                    UI.T(title, F.Title2, bold: true, select: true),
                    subtitle != null ? UI.Secondary(subtitle, F.Body, 2) : null)),
                url != null ? UI.Btn(L("브라우저에서 열기"), () => Shell.Open(url), Icons.Globe).With(b => b.VerticalAlignment = VerticalAlignment.Top) : null),
            header,
            attachments is { Count: > 0 } ? AttachmentList.Create(attachments, courseName).Pad(0, 8, 0, 0) : null,
            UI.Divider().Pad(0, 12, 0, 0));
        top.Margin = new Thickness(20, 14, 20, 0);
        grid.Children.Add(top);

        var body = new HtmlView(html);
        Grid.SetRow(body, 1);
        grid.Children.Add(body);

        if (footer != null)
        {
            Grid.SetRow((FrameworkElement)footer, 2);
            grid.Children.Add(footer);
        }
        Content = grid;
    }

    public override string Title => _title;
}

public static class AttachmentList
{
    public static FrameworkElement Create(IEnumerable<Attachment> attachments, string? courseName)
    {
        return UI.V(4, attachments.Select(a => (UIElement)UI.H(8,
            UI.Icon(Icons.Attach, brush: Theme.Secondary),
            UI.LinkButton(a.Name, async () => await FileActions.OpenAttachment(a)),
            UI.Secondary(Fmt.Bytes(a.Size)),
            UI.Btn(null, async () => await FileActions.SaveAttachment(a, courseName ?? L("첨부파일")), Icons.Download, L("다운로드 폴더에 저장"))
                .With(b => { b.Padding = new Thickness(6, 3, 6, 3); b.Background = null; b.BorderThickness = new Thickness(0); })
        )));
    }
}

// MARK: - 파일 열기/저장

public static class FileActions
{
    public static async Task Open(CanvasFile file)
    {
        if (ClientStore.Current is not { } client) return;
        var dest = Path.Combine(FileLocations.PreviewCache, $"{file.Id}_{FileLocations.Sanitize(file.Name)}");
        try
        {
            if (!File.Exists(dest)) await client.Download(file, dest);
            Shell.Open(dest);
        }
        catch (Exception e) { await Dialogs.Error(e); }
    }

    public static async Task<string> Save(CanvasFile file, string course, string? folderPath, bool reveal = true)
    {
        var client = ClientStore.Current ?? throw new LMSException(LMSErrorKind.InvalidToken);
        var dest = FileLocations.Destination(course, folderPath, file.Name);
        await client.Download(file, dest);
        if (reveal) Shell.Reveal(dest);
        return dest;
    }

    public static async Task OpenFile(int id)
    {
        if (ClientStore.Current is not { } client) return;
        try
        {
            var file = await client.Get<CanvasFile>($"/api/v1/files/{id}", cache: false);
            await Open(file);
        }
        catch (Exception e) { await Dialogs.Error(e); }
    }

    private static CanvasFile AsFile(Attachment a) => new()
    {
        Id = a.Id, DisplayName = a.DisplayName, Filename = a.Filename, Size = a.Size, Url = a.Url, ContentType = a.ContentType
    };

    public static Task OpenAttachment(Attachment a) => Open(AsFile(a));

    public static async Task SaveAttachment(Attachment a, string course)
    {
        try { await Save(AsFile(a), course, null); }
        catch (Exception e) { await Dialogs.Error(e); }
    }
}
