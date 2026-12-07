using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Graphics;
using Windows.UI;
using Windows.UI.Text;

namespace LMSView;

/// Segoe MDL2 Assets / Segoe Fluent Icons 공통 글리프
public static class Icons
{
    public const string Dashboard = "\uE8A9";
    public const string CheckList = "\uE9D5";
    public const string Contact = "\uE77B";
    public const string People = "\uE716";
    public const string Video = "\uE714";
    public const string Calendar = "\uE787";
    public const string Chart = "\uE9D2";
    public const string Mail = "\uE715";
    public const string Bug = "\uEBE8";
    public const string Settings = "\uE713";
    public const string Refresh = "\uE72C";
    public const string Globe = "\uE774";
    public const string Play = "\uE768";
    public const string PlaySolid = "\uE768";
    public const string Download = "\uE896";
    public const string Folder = "\uE8B7";
    public const string FolderOpen = "\uE838";
    public const string Check = "\uE73E";
    public const string Completed = "\uE930";
    public const string CompletedSolid = "\uEC61";
    public const string Cancel = "\uE711";
    public const string Warning = "\uE7BA";
    public const string ErrorBadge = "\uE783";
    public const string Info = "\uE946";
    public const string Clock = "\uE823";
    public const string Lock = "\uE72E";
    public const string Link = "\uE71B";
    public const string Document = "\uE8A5";
    public const string Page = "\uE7C3";
    public const string OpenExternal = "\uE8A7";
    public const string Attach = "\uE723";
    public const string Megaphone = "\uE789";
    public const string Question = "\uE9CE";
    public const string Message = "\uE8BD";
    public const string Copy = "\uE8C8";
    public const string Send = "\uE724";
    public const string Pin = "\uE718";
    public const string Star = "\uE735";
    public const string Education = "\uE7BE";
    public const string Home = "\uE80F";
    public const string Library = "\uE8F1";
    public const string Shield = "\uEA18";
    public const string Remove = "\uE738";
    public const string Calculator = "\uE8EF";
    public const string Speed = "\uEC4A";
    public const string Back = "\uE72B";
    public const string ChevronRight = "\uE76C";
    public const string Search = "\uE721";
    public const string Discussion = "\uE8F2";
    public const string Photo = "\uEB9F";
    public const string Zip = "\uE7B8";
    public const string Ics = "\uE787";
    public const string Share = "\uE72D";
    public const string Key = "\uE8D7";
    public const string Checkmark = "\uE73E";
    public const string Save = "\uE74E";
    public const string Wifi = "\uE701";
    public const string HardDrive = "\uEDA2";
    public const string Account = "\uE77B";
    public const string Bell = "\uEA8F";
    public const string Plug = "\uE83E";
}

/// 테마에 따라 바뀌는 색. 설정에서 고른 테마(라이트/다크/시스템) 기준으로 리소스를 읽는다.
public static class Theme
{
    public static Brush Res(string key, Color fallback) =>
        ThemeManager.Lookup(key) is Brush b ? b : new SolidColorBrush(fallback);

    public static Brush WindowBackground => Res("SolidBackgroundFillColorBaseBrush", ThemeManager.IsDark ? Palette.Hex(0x202020) : Palette.Hex(0xF3F3F3));

    public static Brush Primary => Res("TextFillColorPrimaryBrush", Colors.Black);
    public static Brush Secondary => Res("TextFillColorSecondaryBrush", Colors.Gray);
    public static Brush Tertiary => Res("TextFillColorTertiaryBrush", Colors.Gray);
    /// 카드 바탕. 배경 이미지를 쓰면 이미지 위에서도 글자가 읽히도록 설정한 불투명도의 단색이 된다.
    public static Brush Card => ThemeManager.CardBrush() ?? Res("CardBackgroundFillColorDefaultBrush", Color.FromArgb(20, 128, 128, 128));
    public static Brush CardStroke => Res("CardStrokeColorDefaultBrush", Color.FromArgb(30, 0, 0, 0));
    public static Brush Divider => Res("DividerStrokeColorDefaultBrush", Color.FromArgb(30, 128, 128, 128));
    public static Brush Accent => Res("AccentFillColorDefaultBrush", Palette.Blue);
    public static Brush Subtle => Res("SubtleFillColorSecondaryBrush", Color.FromArgb(15, 128, 128, 128));
    public static Brush Layer => Res("LayerFillColorDefaultBrush", Color.FromArgb(10, 255, 255, 255));

    public static Color AccentColor =>
        Application.Current.Resources.TryGetValue("SystemAccentColor", out var v) && v is Color c ? c : Palette.Blue;

    public static SolidColorBrush B(Color c) => new(c);
    public static SolidColorBrush B(Color c, double opacity) => new(Palette.WithAlpha(c, opacity));
}

/// 글자 크기 (macOS 텍스트 스타일과 비슷한 단계)
public static class F
{
    public const double LargeTitle = 28, Title = 24, Title2 = 20, Title3 = 17, Headline = 14, Body = 14, Callout = 13, Caption = 12, Caption2 = 11;
}

/// 가로 줄에서 남은 공간을 차지하는 항목 표시
public sealed class Fill
{
    public UIElement? Element { get; }
    public Fill(UIElement? element) { Element = element; }
    public static readonly Fill Spacer = new(null);
}

public static class UI
{
    // MARK: 텍스트

    public static TextBlock T(string? text, double size = F.Body, bool bold = false, Brush? fg = null, int lines = 0,
                              bool wrap = true, bool select = false, bool semibold = false, bool mono = false)
    {
        var t = new TextBlock
        {
            Text = text ?? "",
            FontSize = size,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            IsTextSelectionEnabled = select,
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (bold) t.FontWeight = FontWeights.Bold;
        else if (semibold) t.FontWeight = FontWeights.SemiBold;
        if (fg != null) t.Foreground = fg;
        if (lines > 0) { t.MaxLines = lines; if (lines == 1) t.TextWrapping = TextWrapping.NoWrap; }
        if (mono) t.FontFamily = new FontFamily("Cascadia Mono, Consolas");
        else if (Loc.TextFont is { } font) t.FontFamily = font;
        return t;
    }

    public static TextBlock Secondary(string? text, double size = F.Caption, int lines = 0) => T(text, size, fg: Theme.Secondary, lines: lines);

    public static TextBlock Colored(string? text, Color c, double size = F.Caption, bool semibold = false, int lines = 0) =>
        T(text, size, fg: Theme.B(c), semibold: semibold, lines: lines);

    // MARK: 레이아웃

    public static StackPanel V(double spacing, params UIElement?[] children)
    {
        var s = new StackPanel { Orientation = Orientation.Vertical, Spacing = spacing };
        foreach (var c in children) if (c != null) s.Children.Add(c);
        return s;
    }

    public static StackPanel V(double spacing, IEnumerable<UIElement?> children) => V(spacing, children.ToArray());

    public static StackPanel H(double spacing, params UIElement?[] children)
    {
        var s = new StackPanel { Orientation = Orientation.Horizontal, Spacing = spacing };
        foreach (var c in children)
        {
            if (c == null) continue;
            if (c is FrameworkElement fe && fe.ReadLocalValue(FrameworkElement.VerticalAlignmentProperty) == DependencyProperty.UnsetValue)
                fe.VerticalAlignment = VerticalAlignment.Center;
            s.Children.Add(c);
        }
        return s;
    }

    public static StackPanel H(double spacing, IEnumerable<UIElement?> children) => H(spacing, children.ToArray());

    /// 가로 줄: Fill 로 감싼 항목(또는 Fill.Spacer)이 남은 공간을 차지한다.
    public static Grid Row(double spacing, params object?[] items)
    {
        var g = new Grid { ColumnSpacing = spacing };
        var col = 0;
        foreach (var item in items)
        {
            if (item == null) continue;
            UIElement? el;
            GridLength width;
            if (item is Fill f) { el = f.Element; width = new GridLength(1, GridUnitType.Star); }
            else { el = item as UIElement; width = GridLength.Auto; if (el == null) continue; }
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
            if (el != null)
            {
                if (el is FrameworkElement fe && fe.ReadLocalValue(FrameworkElement.VerticalAlignmentProperty) == DependencyProperty.UnsetValue)
                    fe.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn((FrameworkElement)el, col);
                g.Children.Add(el);
            }
            col++;
        }
        return g;
    }

    public static Fill Fill(UIElement? e) => new(e);

    /// 설정 줄 오른쪽에 두는 스위치. 기본 템플릿은 켬/끔 글자 칸(오른쪽 12px)과 위아래 여백(10px)이 있어
    /// 버튼·글자와 오른쪽 끝, 줄 높이가 어긋나므로 그만큼 바깥 여백으로 덜어 낸다 (보이는 스위치는 40×20).
    public static ToggleSwitch Switch(bool isOn = false, string? name = null)
    {
        var t = new ToggleSwitch { IsOn = isOn, OnContent = "", OffContent = "", MinWidth = 0, Margin = new Thickness(0, -6, -12, -6) };
        if (name != null) Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(t, name);
        return t;
    }

    /// 너비에 맞춰 칸 수가 바뀌는 격자 (SwiftUI 의 adaptive grid)
    public static FrameworkElement AdaptiveGrid(double minItemWidth, double spacing, IEnumerable<UIElement> items)
    {
        var list = items.ToList();
        var grid = new Grid { ColumnSpacing = spacing, RowSpacing = spacing };
        var lastCols = -1;
        void Layout(double width)
        {
            var cols = Math.Max(1, (int)((width + spacing) / (minItemWidth + spacing)));
            if (cols == lastCols) return;
            lastCols = cols;
            grid.Children.Clear();
            grid.ColumnDefinitions.Clear();
            grid.RowDefinitions.Clear();
            for (var c = 0; c < cols; c++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var rows = (list.Count + cols - 1) / cols;
            for (var r = 0; r < rows; r++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (var i = 0; i < list.Count; i++)
            {
                var el = (FrameworkElement)list[i];
                el.VerticalAlignment = VerticalAlignment.Stretch;
                Grid.SetColumn(el, i % cols);
                Grid.SetRow(el, i / cols);
                grid.Children.Add(el);
            }
        }
        grid.SizeChanged += (_, e) => Layout(e.NewSize.Width);
        grid.Loaded += (_, _) => Layout(grid.ActualWidth > 0 ? grid.ActualWidth : 800);
        return grid;
    }

    public static ScrollViewer Scroll(UIElement content, double padding = 20)
    {
        if (content is FrameworkElement fe && padding > 0) fe.Margin = new Thickness(padding);
        return new ScrollViewer
        {
            Content = content,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
    }

    public static Border Divider(double vertical = 0) => new()
    {
        Height = 1,
        Background = Theme.Divider,
        Margin = new Thickness(0, vertical, 0, vertical),
        HorizontalAlignment = HorizontalAlignment.Stretch,
    };

    public static Border VDivider(double height = 14) => new()
    {
        Width = 1,
        Height = height,
        Background = Theme.Divider,
        Margin = new Thickness(2, 0, 2, 0),
        VerticalAlignment = VerticalAlignment.Center,
    };

    /// 목록 항목 사이에 구분선을 넣는다.
    public static StackPanel Separated(IEnumerable<UIElement> items, double spacing = 0)
    {
        var s = new StackPanel { Spacing = spacing };
        var first = true;
        foreach (var i in items)
        {
            if (!first) s.Children.Add(Divider());
            s.Children.Add(i);
            first = false;
        }
        return s;
    }

    // MARK: 장식

    public static FontIcon Icon(string glyph, Color? color = null, double size = 14, Brush? brush = null)
    {
        var i = new FontIcon
        {
            Glyph = glyph,
            FontSize = size,
            FontFamily = (FontFamily)Application.Current.Resources["SymbolThemeFontFamily"],
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (brush != null) i.Foreground = brush;
        else if (color is { } c) i.Foreground = Theme.B(c);
        return i;
    }

    public static Ellipse Dot(Color c, double size = 8) => new()
    {
        Width = size, Height = size, Fill = Theme.B(c), VerticalAlignment = VerticalAlignment.Center
    };

    public static Border Card(UIElement content, double padding = 14, double radius = 12) => new()
    {
        Child = content,
        Padding = new Thickness(padding),
        CornerRadius = new CornerRadius(radius),
        Background = Theme.Card,
        BorderBrush = Theme.CardStroke,
        BorderThickness = new Thickness(1),
        HorizontalAlignment = HorizontalAlignment.Stretch,
    };

    /// 제목 + 아이콘 + (오른쪽 요소) + 내용으로 이루어진 카드
    public static Border SectionCard(string title, string? glyph, UIElement content, UIElement? trailing = null)
    {
        var header = Row(8,
            glyph != null ? Icon(glyph, brush: Theme.Secondary) : null,
            T(title, F.Headline, semibold: true),
            Fill(null),
            trailing);
        return Card(V(10, header, content));
    }

    /// 캡슐 배지 (옅은 배경 + 색 글자)
    public static Border Badge(string text, Color color) => new()
    {
        Child = new TextBlock { Text = text, FontSize = F.Caption2, FontWeight = FontWeights.SemiBold, Foreground = Theme.B(color) },
        Background = Theme.B(color, 0.15),
        CornerRadius = new CornerRadius(8),
        Padding = new Thickness(6, 1, 6, 2),
        VerticalAlignment = VerticalAlignment.Center,
    };

    public static Border DDayBadge(DateTimeOffset due)
    {
        var diff = (due - DateTimeOffset.Now).TotalSeconds;
        var color = diff < 86_400 ? Palette.Red : diff < 3 * 86_400 ? Palette.Orange : Palette.Secondary;
        return Badge(Fmt.DDay(due), color);
    }

    public static Border StatTile(string title, string value, string glyph, Color color) =>
        Card(Row(12,
            Icon(glyph, color, 22).With(i => i.Width = 36),
            Fill(V(2, T(value, F.Title2, bold: true), Secondary(title, F.Caption, 2)))), 12);

    /// 오른쪽 위 화살표 아이콘이 붙은 제목 버튼 (브라우저로 열기)
    public static Button LinkRow(UIElement content, Action onClick, string? tooltip = null)
    {
        var b = new Button
        {
            Content = content,
            Background = new SolidColorBrush(Colors.Transparent),
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
        };
        b.Click += (_, _) => onClick();
        if (tooltip != null) ToolTipService.SetToolTip(b, tooltip);
        return b;
    }

    // MARK: 버튼

    public static Button Btn(string? text, Action onClick, string? glyph = null, string? tooltip = null, bool accent = false, bool enabled = true)
    {
        object content = glyph == null ? text ?? "" :
            text == null ? Icon(glyph) : H(6, Icon(glyph, size: 13), T(text, F.Body, wrap: false));
        var b = new Button { Content = content, IsEnabled = enabled };
        if (accent) b.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
        b.Click += (_, _) => onClick();
        if (tooltip != null) ToolTipService.SetToolTip(b, tooltip);
        return b;
    }

    /// 테두리 없는 아이콘 버튼 (머리글·도구 막대용, 모두 같은 크기). 이름은 커서를 올리면 툴팁으로 뜬다.
    public static Button IconBtn(string glyph, string name, Action onClick, bool enabled = true)
    {
        var b = new Button
        {
            Content = Icon(glyph, size: 16),
            Style = (Style)Application.Current.Resources["IconButtonStyle"],
            IsEnabled = enabled,
        };
        ToolTipService.SetToolTip(b, name);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, name);
        b.Click += (_, _) => onClick();
        return b;
    }

    public static Button AsyncBtn(string text, Func<Task> work, string? glyph = null, string? tooltip = null, bool accent = false, bool enabled = true)
    {
        Button? b = null;
        b = Btn(text, async () =>
        {
            var original = b!.Content;
            b.IsEnabled = false;
            b.Content = H(6, new ProgressRing { IsActive = true, Width = 14, Height = 14 }, T(text, F.Body, wrap: false));
            try { await work(); }
            catch (Exception e) { await Dialogs.Error(e); }
            finally { b.Content = original; b.IsEnabled = true; }
        }, glyph, tooltip, accent, enabled);
        return b;
    }

    public static HyperlinkButton LinkButton(string text, Action onClick, string? tooltip = null)
    {
        var b = new HyperlinkButton { Content = T(text, F.Body, lines: 1), Padding = new Thickness(2, 0, 2, 0) };
        b.Click += (_, _) => onClick();
        if (tooltip != null) ToolTipService.SetToolTip(b, tooltip);
        return b;
    }

    /// 캡슐형 버튼. filled = 강조(채움), 아니면 옅은 색 배경.
    public static Button Pill(string? text, Color tint, Action onClick, string? glyph = null, bool filled = false, string? tooltip = null, UIElement? leading = null, bool enabled = true)
    {
        var fg = filled ? Theme.B(Palette.White) : Theme.B(tint);
        var content = H(4,
            leading,
            glyph != null ? Icon(glyph, size: 11, brush: fg) : null,
            text != null ? new TextBlock { Text = text, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = fg, VerticalAlignment = VerticalAlignment.Center } : null);
        var b = new Button
        {
            Content = content,
            Padding = new Thickness(10, 4, 10, 5),
            CornerRadius = new CornerRadius(12),
            MinHeight = 0,
            Background = filled ? Theme.B(tint) : Theme.B(tint, 0.12),
            BorderBrush = Theme.B(tint, filled ? 0 : 0.22),
            BorderThickness = new Thickness(1),
            Foreground = fg,
            IsEnabled = enabled,
            VerticalAlignment = VerticalAlignment.Center,
        };
        // 마우스를 올렸을 때 기본 스타일의 회색 배경 대신 같은 색을 조금 진하게
        b.Resources["ButtonBackgroundPointerOver"] = filled ? Theme.B(tint, 0.88) : Theme.B(tint, 0.2);
        b.Resources["ButtonBackgroundPressed"] = filled ? Theme.B(tint, 0.7) : Theme.B(tint, 0.28);
        b.Resources["ButtonForegroundPointerOver"] = fg;
        b.Resources["ButtonForegroundPressed"] = fg;
        b.Resources["ButtonBorderBrushPointerOver"] = Theme.B(tint, filled ? 0 : 0.3);
        b.Resources["ButtonBorderBrushPressed"] = Theme.B(tint, filled ? 0 : 0.3);
        b.Click += (_, _) => onClick();
        if (tooltip != null) ToolTipService.SetToolTip(b, tooltip);
        return b;
    }

    /// 버튼은 아니지만 같은 모양의 캡슐 (진행 상태 표시용)
    public static Border PillLabel(Color tint, params UIElement?[] content) => new()
    {
        Child = H(5, content),
        Padding = new Thickness(10, 4, 10, 5),
        CornerRadius = new CornerRadius(12),
        Background = Theme.B(tint, 0.12),
        BorderBrush = Theme.B(tint, 0.22),
        BorderThickness = new Thickness(1),
        VerticalAlignment = VerticalAlignment.Center,
    };

    public static TextBlock PillText(string text, Color tint) => new()
    {
        Text = text, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = Theme.B(tint), VerticalAlignment = VerticalAlignment.Center
    };

    public static ProgressRing Spinner(double size = 14) => new() { IsActive = true, Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };

    /// 작은 원형 진행률
    public static FrameworkElement Ring(double value, Color tint, double size = 12)
    {
        var r = new ProgressRing
        {
            IsIndeterminate = false,
            Minimum = 0, Maximum = 1,
            Value = Math.Max(0.001, Math.Min(value, 1)),
            Width = size, Height = size,
            Foreground = Theme.B(tint),
            Background = Theme.B(tint, 0.25),
            VerticalAlignment = VerticalAlignment.Center,
        };
        return r;
    }

    // MARK: 상태 화면

    public static FrameworkElement Empty(string title, string glyph = Icons.Mail, string? message = null, UIElement? action = null)
    {
        var s = V(10,
            Icon(glyph, size: 40, brush: Theme.Tertiary).With(i => i.HorizontalAlignment = HorizontalAlignment.Center),
            T(title, F.Title3, semibold: true).With(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.TextAlignment = TextAlignment.Center; }),
            message != null ? Secondary(message, F.Body).With(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.TextAlignment = TextAlignment.Center; t.MaxWidth = 520; }) : null,
            action);
        if (action is FrameworkElement fa) fa.HorizontalAlignment = HorizontalAlignment.Center;
        s.HorizontalAlignment = HorizontalAlignment.Center;
        s.VerticalAlignment = VerticalAlignment.Center;
        s.Margin = new Thickness(40);
        return s;
    }

    public static FrameworkElement Loading(string? text = null) =>
        V(10, new ProgressRing { IsActive = true, Width = 32, Height = 32 }, Secondary(text ?? L("불러오는 중…"), F.Body).With(t => t.HorizontalAlignment = HorizontalAlignment.Center))
            .With(s => { s.HorizontalAlignment = HorizontalAlignment.Center; s.VerticalAlignment = VerticalAlignment.Center; s.Margin = new Thickness(40); });

    public static FrameworkElement ErrorState(Exception error, Action? retry)
    {
        var permission = error is LMSException { IsPermissionProblem: true };
        return Empty(permission ? L("볼 수 없는 메뉴") : L("불러오지 못했습니다"), permission ? Icons.Lock : Icons.Warning, error.Message,
            retry != null ? Btn(L("다시 시도"), retry) : null);
    }

    // MARK: 도우미

    public static T With<T>(this T element, Action<T> configure)
    {
        configure(element);
        return element;
    }

    public static T Tip<T>(this T element, string? tip) where T : DependencyObject
    {
        if (!string.IsNullOrEmpty(tip)) ToolTipService.SetToolTip(element, tip);
        return element;
    }

    public static T Pad<T>(this T element, double l, double t, double r, double b) where T : FrameworkElement
    {
        element.Margin = new Thickness(l, t, r, b);
        return element;
    }

    public static MenuFlyout Menu(params (string Text, Action Action)[] items)
    {
        var m = new MenuFlyout();
        foreach (var (text, action) in items)
        {
            var mi = new MenuFlyoutItem { Text = text };
            mi.Click += (_, _) => action();
            m.Items.Add(mi);
        }
        return m;
    }

    /// 세그먼트 컨트롤 (SwiftUI segmented Picker 대응)
    public static FrameworkElement Segmented<TValue>(IReadOnlyList<(string Label, TValue Value)> options, TValue selected, Action<TValue> onChange)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 0, VerticalAlignment = VerticalAlignment.Center };
        var buttons = new List<ToggleButton>();
        for (var i = 0; i < options.Count; i++)
        {
            var (label, value) = options[i];
            var b = new ToggleButton
            {
                Content = label,
                IsChecked = EqualityComparer<TValue>.Default.Equals(value, selected),
                Padding = new Thickness(10, 3, 10, 4),
                MinWidth = 0,
                CornerRadius = new CornerRadius(i == 0 ? 4 : 0, i == options.Count - 1 ? 4 : 0, i == options.Count - 1 ? 4 : 0, i == 0 ? 4 : 0),
                Margin = new Thickness(i == 0 ? 0 : -1, 0, 0, 0),
            };
            b.Click += (_, _) =>
            {
                foreach (var other in buttons) other.IsChecked = other == b;
                onChange(value);
            };
            buttons.Add(b);
            panel.Children.Add(b);
        }
        return panel;
    }
}

// MARK: - 상태가 바뀌면 다시 그리는 영역

/// AppState(와 선택적으로 영상 다운로드/디버그 로그)가 바뀔 때마다 builder 로 내용을 다시 만든다.
public sealed class Reactive : ContentControl
{
    private readonly Func<UIElement?> _builder;
    private readonly bool _downloads, _log;
    private bool _pending, _attached;
    private int _builtVersion;

    public Reactive(Func<UIElement?> builder, bool downloads = false, bool log = false)
    {
        _builder = builder;
        _downloads = downloads;
        _log = log;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        IsTabStop = false;
        _builtVersion = AppState.Shared.Version;
        Content = _builder();
        Loaded += (_, _) => Attach();
        Unloaded += (_, _) => Detach();
    }

    private void Attach()
    {
        if (_attached) return;
        _attached = true;
        AppState.Shared.Changed += OnChanged;
        if (_downloads) VideoDownloads.Shared.Changed += OnChangedAnyThread;
        if (_log) DebugLog.Changed += OnChangedAnyThread;
        // 화면에 없던 동안(말풍선이 닫혀 있거나 뒤로 가기 전) 상태가 바뀌었으면 다시 그린다.
        if (_builtVersion != AppState.Shared.Version || _log) Rebuild();
    }

    private void Detach()
    {
        if (!_attached) return;
        _attached = false;
        AppState.Shared.Changed -= OnChanged;
        VideoDownloads.Shared.Changed -= OnChangedAnyThread;
        DebugLog.Changed -= OnChangedAnyThread;
    }

    private void OnChangedAnyThread()
    {
        if (_pending) return;
        _pending = true;
        DispatcherQueue?.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            _pending = false;
            Rebuild();
        });
    }

    private void OnChanged() => Rebuild();

    public void Rebuild()
    {
        if (!_attached) return;
        var old = Content as ScrollViewer;
        var offset = old?.VerticalOffset ?? 0;
        _builtVersion = AppState.Shared.Version;
        var next = _builder();
        Content = next;
        // 다시 그려도 스크롤 위치를 유지한다.
        if (old != null && offset > 0 && next is ScrollViewer sv && !ReferenceEquals(old, sv))
        {
            void Restore(object? s, object e)
            {
                sv.LayoutUpdated -= Restore;
                sv.ChangeView(null, offset, null, true);
            }
            sv.LayoutUpdated += Restore;
        }
    }
}

// MARK: - 1초마다 갱신되는 카운트다운

public static class Countdown
{
    private static readonly List<(WeakReference<TextBlock> Ref, DateTimeOffset Due)> Items = new();
    private static DispatcherQueueTimer? _timer;

    /// 확장 프로그램과 동일한 표시 규칙: "[2일 03:04:05 남음]"
    public static TextBlock Text(DateTimeOffset due, double size = F.Caption)
    {
        var t = new TextBlock { FontSize = size, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
        Update(t, due, DateTimeOffset.Now);
        Items.Add((new WeakReference<TextBlock>(t), due));
        EnsureTimer();
        return t;
    }

    private static void Update(TextBlock t, DateTimeOffset due, DateTimeOffset now)
    {
        t.Text = $"[{Fmt.Countdown(due, now)}]";
        var c = Fmt.CountdownColor(due, now);
        if (t.Foreground is not SolidColorBrush b || b.Color != c) t.Foreground = Theme.B(c);
    }

    private static void EnsureTimer()
    {
        if (_timer != null) return;
        _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(1);
        _timer.Tick += (_, _) =>
        {
            var now = DateTimeOffset.Now;
            for (var i = Items.Count - 1; i >= 0; i--)
            {
                if (Items[i].Ref.TryGetTarget(out var t) && t.XamlRoot != null) Update(t, Items[i].Due, now);
                else if (!Items[i].Ref.TryGetTarget(out _)) Items.RemoveAt(i);
            }
            // 화면에서 사라진 항목은 주기적으로 정리
            if (Items.Count > 500) Items.RemoveAll(x => !x.Ref.TryGetTarget(out var t) || t.XamlRoot == null);
        };
        _timer.Start();
    }
}

// MARK: - 비동기 로더

/// 탭을 다시 열 때 바로 보여주기 위한 메모리 캐시 (뒤에서 다시 받아와 갱신)
public static class ViewCache
{
    public static readonly Dictionary<string, object> Store = new();
}

/// 데이터를 불러와 표시하는 공통 뷰. AppState.ReloadToken 이 바뀌면 자동으로 다시 불러온다.
public sealed class AsyncContent<TData> : ContentControl
{
    private readonly string _key;
    private readonly Func<Task<TData>> _load;
    private readonly Func<TData, UIElement> _content;
    private int _loadedToken = -1;
    private bool _hasValue, _attached, _running;

    public AsyncContent(string key, Func<Task<TData>> load, Func<TData, UIElement> content)
    {
        _key = key;
        _load = load;
        _content = content;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        IsTabStop = false;
        if (ViewCache.Store.TryGetValue(key, out var cached) && cached is TData v)
        {
            _hasValue = true;
            Content = content(v);
        }
        else Content = UI.Loading();
        Loaded += (_, _) =>
        {
            if (!_attached) { _attached = true; AppState.Shared.Changed += OnChanged; }
            if (_loadedToken != AppState.Shared.ReloadToken) _ = Run();
        };
        Unloaded += (_, _) =>
        {
            if (_attached) { _attached = false; AppState.Shared.Changed -= OnChanged; }
        };
    }

    private void OnChanged()
    {
        if (_loadedToken != AppState.Shared.ReloadToken && !_running) _ = Run();
    }

    public async Task Run()
    {
        _running = true;
        _loadedToken = AppState.Shared.ReloadToken;
        if (!_hasValue) Content = UI.Loading();
        try
        {
            var value = await _load();
            if (value != null) ViewCache.Store[_key] = value;
            _hasValue = true;
            Content = _content(value);
            Navigator.RefreshHeader();
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            if (!_hasValue) Content = UI.ErrorState(e, () => _ = Run());
            else DebugLog.Log($"다시 불러오기 실패 {_key}: {e.Message}", LogLevel.Error);
        }
        finally { _running = false; }
    }
}

public static class AsyncContent
{
    public static AsyncContent<TData> Create<TData>(string key, Func<Task<TData>> load, Func<TData, UIElement> content) => new(key, load, content);
}

// MARK: - 대화상자

public static class Dialogs
{
    private static bool _open;

    private static XamlRoot? Root => App.Current?.MainXamlRoot;

    public static async Task<ContentDialogResult> Show(ContentDialog dialog)
    {
        if (Root is not { } root || _open) return ContentDialogResult.None;
        dialog.XamlRoot = root;
        var theme = (App.Current?.MainWindowContent as FrameworkElement)?.ActualTheme ?? ElementTheme.Default;
        dialog.RequestedTheme = theme;
        Loc.ApplyTo(dialog);
        // 대화상자 스타일의 배경(Background 세터)만 앱이 시작할 때의 테마로 정해진다 (나머지는 템플릿이라 RequestedTheme 를 따른다).
        // 실행 중 테마를 바꿨다면 밝은 배경에 흰 글자처럼 섞여 보이므로, 지금 테마의 배경색을 직접 넣는다.
        // (WinUI 의 SolidBackgroundFillColorBase: 다크 #202020, 라이트 #F3F3F3)
        if (theme != ElementTheme.Default)
            dialog.Background = new SolidColorBrush(theme == ElementTheme.Dark
                ? Color.FromArgb(0xFF, 0x20, 0x20, 0x20)
                : Color.FromArgb(0xFF, 0xF3, 0xF3, 0xF3));
        _open = true;
        try { return await dialog.ShowAsync(); }
        catch { return ContentDialogResult.None; }
        finally { _open = false; }
    }

    public static Task Error(Exception e) => Message(L("오류"), e.Message);

    public static async Task Message(string title, string message)
    {
        await Show(new ContentDialog { Title = title, Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap }, CloseButtonText = L("확인") });
    }

    public static async Task<bool> Confirm(string title, string message, string primary, string? cancel = null, bool destructive = false)
    {
        var d = new ContentDialog
        {
            Title = title,
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = primary,
            CloseButtonText = cancel ?? L("취소"),
            DefaultButton = destructive ? ContentDialogButton.Close : ContentDialogButton.Primary,
        };
        return await Show(d) == ContentDialogResult.Primary;
    }

    public static string VideoNotice =>
        L("강의 영상의 저작권은 교수자와 학교에 있습니다. 개인 학습용으로만 사용하고 공유·재배포하지 마세요.\n\n다운로드한 영상을 보는 것은 LMS 출석에 반영되지 않습니다.");

    /// 처음 영상을 받을 때 한 번 안내한다. 동의하면 true.
    public static async Task<bool> AcceptVideoNotice(string? primary = null)
    {
        if (AppSettings.GetBool("videoDownloadNoticeAccepted")) return true;
        var ok = await Confirm(L("강의 영상 다운로드"), VideoNotice, primary ?? L("동의하고 다운로드"));
        if (ok) AppSettings.Set("videoDownloadNoticeAccepted", true);
        return ok;
    }

    public static void CopyText(string text)
    {
        var dp = new Windows.ApplicationModel.DataTransfer.DataPackage();
        dp.SetText(text);
        Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(dp);
    }
}

// MARK: - 창 도우미

public static class WindowHelper
{
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hwnd, int cmd);

    public static IntPtr Hwnd(Window w) => WinRT.Interop.WindowNative.GetWindowHandle(w);

    public static double Scale(Window w)
    {
        try { return GetDpiForWindow(Hwnd(w)) / 96.0; } catch { return 1; }
    }

    /// 논리 크기(DIP)로 창 크기를 정하고 화면 가운데에 놓는다.
    public static void Size(Window w, double width, double height, bool center = true)
    {
        var s = Scale(w);
        var size = new SizeInt32((int)(width * s), (int)(height * s));
        w.AppWindow.Resize(size);
        if (!center) return;
        var area = DisplayArea.GetFromWindowId(w.AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
        w.AppWindow.Move(new PointInt32(area.X + Math.Max(0, (area.Width - size.Width) / 2), area.Y + Math.Max(0, (area.Height - size.Height) / 2)));
    }

    /// 모든 창의 공통 준비: 아이콘 + 앱 테마 적용(이후 테마가 바뀌면 함께 바뀐다)
    public static void Prepare(Window w)
    {
        try
        {
            var ico = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
            if (File.Exists(ico)) w.AppWindow.SetIcon(ico);
        }
        catch { }
        ThemeManager.Register(w);
    }

    public static void Activate(Window w)
    {
        w.AppWindow.Show();
        if (w.AppWindow.Presenter is OverlappedPresenter p && p.State == OverlappedPresenterState.Minimized) p.Restore();
        w.Activate();
        SetForegroundWindow(Hwnd(w));
    }

    /// Mica 배경을 켠다 (Windows 11). 켰으면 true.
    public static bool Backdrop(Window w)
    {
        try
        {
            if (Microsoft.UI.Composition.SystemBackdrops.MicaController.IsSupported())
            {
                w.SystemBackdrop = new MicaBackdrop();
                return true;
            }
        }
        catch { }
        return false;
    }
}

/// 가로로 늘어놓다가 폭이 모자라면 다음 줄로 넘기는 패널 (번역 문구 길이가 언어마다 달라 한 줄에 다 안 들어갈 때)
public sealed class WrapPanel : Panel
{
    public double Spacing { get; set; } = 10;
    public double LineSpacing { get; set; } = 4;

    protected override Windows.Foundation.Size MeasureOverride(Windows.Foundation.Size available)
    {
        double x = 0, y = 0, line = 0, width = 0;
        foreach (var child in Children)
        {
            child.Measure(available);
            var d = child.DesiredSize;
            if (x > 0 && x + d.Width > available.Width) { y += line + LineSpacing; x = 0; line = 0; }
            x += d.Width + Spacing;
            line = Math.Max(line, d.Height);
            width = Math.Max(width, x - Spacing);
        }
        return new Windows.Foundation.Size(width, y + line);
    }

    protected override Windows.Foundation.Size ArrangeOverride(Windows.Foundation.Size final)
    {
        double x = 0, y = 0, line = 0;
        foreach (var child in Children)
        {
            var d = child.DesiredSize;
            if (x > 0 && x + d.Width > final.Width) { y += line + LineSpacing; x = 0; line = 0; }
            child.Arrange(new Windows.Foundation.Rect(x, y, d.Width, d.Height));
            x += d.Width + Spacing;
            line = Math.Max(line, d.Height);
        }
        return final;
    }
}
