using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;

namespace LMSView;

/// 숨겨진 기능: 설정 → 일반 → 버전을 세 번 누르면 열리는 블록 쌓기 게임 (앱 내장 브라우저로 실행)
public sealed class GameWindow : Window
{
    private const string Host = "lmsview-game.local";
    private static GameWindow? _open;
    private readonly WebView2 _web = new();

    public static void Open()
    {
        if (_open != null) { WindowHelper.Activate(_open); return; }
        _open = new GameWindow();
        _open.Activate();
    }

    private GameWindow()
    {
        Title = L("블록 쌓기");
        WindowHelper.Prepare(this);
        WindowHelper.Size(this, 640, 720);
        var root = ThemeManager.SurfaceGrid();
        root.Children.Add(_web);
        Content = root;
        Closed += (_, _) =>
        {
            _open = null;
            try { _web.Close(); } catch { }
        };
        var started = false;
        _web.Loaded += async (_, _) =>
        {
            if (started) return;
            started = true;
            await Init();
        };
    }

    private async Task Init()
    {
        try
        {
            var core = await WebViewHost.Init(_web);
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            var folder = Path.Combine(AppContext.BaseDirectory, "Assets", "game");
            core.SetVirtualHostNameToFolderMapping(Host, folder, CoreWebView2HostResourceAccessKind.Deny);
            core.Navigate($"https://{Host}/blocks.html");
            _web.Focus(FocusState.Programmatic);
        }
        catch (Exception e)
        {
            Content = UI.Empty(L("게임을 열지 못했습니다"), Icons.Warning, e.Message);
        }
    }
}
