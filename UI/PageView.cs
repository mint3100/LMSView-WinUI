using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LMSView;

/// 메인 창 오른쪽에 표시되는 화면. 제목과 (선택) 도구 막대 항목을 가진다.
public abstract class PageView : UserControl
{
    protected static AppState App => AppState.Shared;

    public virtual string Title => "";

    /// 머리글 오른쪽에 놓을 화면 전용 도구들 (한 번만 만든다)
    public virtual IEnumerable<UIElement> ToolbarItems() => Array.Empty<UIElement>();

    protected PageView()
    {
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        IsTabStop = false;
    }
}

/// 사이드바 선택 아래에서 상세 화면을 쌓아 올리는 탐색 (SwiftUI NavigationStack 대응)
public static class Navigator
{
    private static readonly List<PageView> Stack = new();
    public static event Action? Changed;
    /// 상세 화면이 불러온 뒤 제목이 바뀌었을 때
    public static event Action? HeaderChanged;

    public static void RefreshHeader() => HeaderChanged?.Invoke();

    public static PageView? Top => Stack.Count > 0 ? Stack[^1] : null;
    public static bool CanGoBack => Stack.Count > 1;

    public static void SetRoot(PageView page)
    {
        Stack.Clear();
        Stack.Add(page);
        Changed?.Invoke();
    }

    public static void Push(PageView page)
    {
        Stack.Add(page);
        Changed?.Invoke();
    }

    public static void Back()
    {
        if (Stack.Count <= 1) return;
        Stack.RemoveAt(Stack.Count - 1);
        Changed?.Invoke();
    }

    /// 사이드바 항목으로 이동 (대시보드 타일, 출석 → 과목 등)
    public static void Select(SidebarItem s) => LMSView.App.Current?.MainWindow?.Select(s);

    /// 내용만 있는 화면을 제목과 함께 쌓는다.
    public static void Push(string title, UIElement content) => Push(new SimplePage(title, content));

    private sealed class SimplePage : PageView
    {
        private readonly string _title;
        public SimplePage(string title, UIElement content) { _title = title; Content = content; }
        public override string Title => _title;
    }
}
