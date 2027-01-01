using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace Deskly;

/// Элементы интерфейса в стиле Deskly для Mac: плоско, чёрная основа, тонкие рамки,
/// коралловый и фиолетовый акценты. Интерфейс собирается кодом — ошибки видно при сборке.
public static class Ui
{
    public static readonly Brush Background = B(0x0D, 0x0D, 0x0D);
    public static readonly Brush Sidebar = B(0x1A, 0x1A, 0x1B);
    public static readonly Brush Card = B(0x17, 0x17, 0x17);
    public static readonly Brush CardOn = B(0x21, 0x21, 0x21);
    public static readonly Brush Border = new SolidColorBrush(Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF));
    public static readonly Brush Separator = new SolidColorBrush(Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF));
    public static readonly Brush Text = new SolidColorBrush(Color.FromRgb(0xF5, 0xF5, 0xF7));
    public static readonly Brush Secondary = new SolidColorBrush(Color.FromArgb(0x8C, 0xF5, 0xF5, 0xF7));
    public static readonly Brush Coral = new SolidColorBrush(Palette.Coral);
    public static readonly Brush Violet = new SolidColorBrush(Palette.Violet);
    public static readonly Brush Green = B(0x30, 0xD1, 0x58);
    public static readonly Brush Warning = B(0xFF, 0x9F, 0x0A);
    public static readonly Brush Danger = B(0xFF, 0x45, 0x3A);
    public static readonly Brush Fill = new SolidColorBrush(Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF));
    public static readonly Brush FillHover = new SolidColorBrush(Color.FromArgb(0x1E, 0xFF, 0xFF, 0xFF));
    public static readonly FontFamily Font = new("Segoe UI Variable Display, Segoe UI");
    public static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    static SolidColorBrush B(byte r, byte g, byte b) => new(Color.FromRgb(r, g, b));

    /// Выполнить на потоке интерфейса (события WinRT и звука приходят с фоновых)
    public static void Post(Action a) => System.Windows.Application.Current?.Dispatcher.InvokeAsync(a);

    public static TextBlock Label(string text, double size = 13, FontWeight? weight = null, Brush? color = null) => new()
    {
        Text = text, FontSize = size, FontWeight = weight ?? FontWeights.Normal, Foreground = color ?? Text,
        FontFamily = Font, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
    };

    public static TextBlock Wrap(string text, double size = 13, Brush? color = null) => new()
    {
        Text = text, FontSize = size, Foreground = color ?? Secondary, FontFamily = Font, TextWrapping = TextWrapping.Wrap, LineHeight = size + 5,
    };

    /// Мелкий заголовок прописными, вразрядку — как на Mac
    public static TextBlock Caps(string text, double size = 11, Brush? color = null) => new()
    {
        Text = Spaced(text.ToUpperInvariant()), FontSize = size, FontWeight = FontWeights.Bold, Foreground = color ?? Secondary,
        FontFamily = Font, VerticalAlignment = VerticalAlignment.Center,
    };

    /// WPF не умеет разрядку букв — добавляем тонкие пробелы
    static string Spaced(string s) => string.Join("\u200A", s.ToCharArray());

    public static TextBlock Icon(string glyph, double size = 14, Brush? color = null) => new()
    {
        Text = glyph, FontFamily = Icons, FontSize = size, Foreground = color ?? Text,
        VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
    };

    public static Border Spacer(double h) => new() { Height = h };

    /// Карточка с тонкой рамкой
    public static Border CardBox(UIElement child, double padding = 18, double radius = 18) => new()
    {
        Child = child, Background = Card, CornerRadius = new CornerRadius(radius),
        BorderBrush = Border, BorderThickness = new Thickness(1), Padding = new Thickness(padding),
    };

    /// Кнопка без системного оформления — содержимое и есть кнопка
    public static Button Plain(UIElement content, Action click, string? tip = null)
    {
        var b = new Button { Content = content, Cursor = Cursors.Hand, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(0), Focusable = false };
        b.Template = PlainTemplate;
        b.Click += (_, e) => { e.Handled = true; click(); };
        // выключенная кнопка (− / + на пределе) — заметно бледнее
        b.IsEnabledChanged += (_, _) => b.Opacity = b.IsEnabled ? 1 : 0.35;
        if (tip != null) b.ToolTip = tip;
        Press(b);
        return b;
    }

    // MARK: анимации — короткие, с плавным торможением, как в macOS

    public static readonly IEasingFunction Ease = new CubicEase { EasingMode = EasingMode.EaseOut };
    static readonly IEasingFunction Spring = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.35 };

    static Duration Ms(int ms) => new(TimeSpan.FromMilliseconds(ms));

    static ScaleTransform ScaleOf(UIElement e)
    {
        if (e.RenderTransform is ScaleTransform st && !st.IsFrozen) return st;
        st = new ScaleTransform(1, 1);
        e.RenderTransform = st;
        e.RenderTransformOrigin = new Point(0.5, 0.5);
        return st;
    }

    public static void ScaleTo(UIElement e, double to, int ms, IEasingFunction? ease = null)
    {
        var st = ScaleOf(e);
        var a = new DoubleAnimation(to, Ms(ms)) { EasingFunction = ease ?? Ease };
        st.BeginAnimation(ScaleTransform.ScaleXProperty, a);
        st.BeginAnimation(ScaleTransform.ScaleYProperty, a);
    }

    /// «Нажатие»: кнопка чуть сжимается и пружинит обратно
    static void Press(FrameworkElement b)
    {
        double Small() => b.ActualWidth > 220 ? 0.985 : b.ActualWidth > 80 ? 0.96 : 0.9;
        b.PreviewMouseLeftButtonDown += (_, _) => ScaleTo(b, Small(), 90);
        b.PreviewMouseLeftButtonUp += (_, _) => ScaleTo(b, 1, 260, Spring);
        b.MouseLeave += (_, _) => ScaleTo(b, 1, 200);
    }

    /// Плавная смена цвета фона
    public static void ColorTo(Border b, Color to, int ms = 160)
    {
        if (b.Background is not SolidColorBrush sb || sb.IsFrozen || ReferenceEquals(sb, Fill) || ReferenceEquals(sb, FillHover))
        {
            sb = new SolidColorBrush((b.Background as SolidColorBrush)?.Color ?? Colors.Transparent);
            b.Background = sb;
        }
        sb.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(to, Ms(ms)) { EasingFunction = Ease });
    }

    /// Подсветка при наведении — плавно
    public static void HoverFill(Border b, Brush normal, Brush hover)
    {
        var n = ((SolidColorBrush)normal).Color; var h = ((SolidColorBrush)hover).Color;
        b.Background = new SolidColorBrush(n);
        b.MouseEnter += (_, _) => ColorTo(b, h);
        b.MouseLeave += (_, _) => ColorTo(b, n, 240);
    }

    /// Появление: из прозрачного, чуть снизу
    public static void FadeIn(UIElement e, double dy = 10, int ms = 260)
    {
        var tt = new TranslateTransform(0, dy);
        e.RenderTransform = tt;
        e.Opacity = 0;
        e.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, Ms(ms)) { EasingFunction = Ease });
        tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(dy, 0, Ms(ms + 60)) { EasingFunction = Ease });
    }

    /// Плитка при наведении чуть приподнимается
    public static void Lift(FrameworkElement e)
    {
        e.MouseEnter += (_, _) => ScaleTo(e, 1.015, 180);
        e.MouseLeave += (_, _) => ScaleTo(e, 1, 220);
    }

    static readonly ControlTemplate PlainTemplate = BuildPlainTemplate();
    static ControlTemplate BuildPlainTemplate()
    {
        var t = new ControlTemplate(typeof(Button));
        t.VisualTree = new FrameworkElementFactory(typeof(ContentPresenter));
        return t;
    }

    /// Подсветка при наведении для тёмных кнопок
    static void Hover(Border b, Brush normal) => HoverFill(b, normal, FillHover);

    /// Круглая кнопка питания: включено — коралловая, выключено — тёмная
    public static Button Power(bool on, Action click, double size = 34)
    {
        var bg = new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(size / 2),
            Background = on ? Coral : Fill, BorderBrush = on ? Brushes.Transparent : Border, BorderThickness = new Thickness(1),
            Child = Icon("\uE7E8", size * 0.44, on ? Brushes.White : Text),
        };
        if (!on) Hover(bg, Fill);
        return Plain(bg, click, on ? "Выключить" : "Включить");
    }

    /// Круглая тёмная кнопка со значком
    public static Button Circle(string glyph, Action click, string? tip = null, double size = 34, Brush? iconColor = null)
    {
        var bg = new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Background = Fill,
            BorderBrush = Border, BorderThickness = new Thickness(1), Child = Icon(glyph, size * 0.4, iconColor ?? Text),
        };
        Hover(bg, Fill);
        return Plain(bg, click, tip);
    }

    /// Кнопка-капсула: основная — коралловая, второстепенная — тёмная
    public static Button Pill(string text, Action click, bool primary = false, string? glyph = null, double height = 34)
    {
        // по центру — кнопка может быть растянута на всю ширину
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        if (glyph != null) row.Children.Add(new Border { Margin = new Thickness(0, 0, 8, 0), Child = Icon(glyph, 14, primary ? Brushes.White : Coral) });
        row.Children.Add(Label(text, 13, FontWeights.SemiBold, primary ? Brushes.White : Text));
        var bg = new Border
        {
            Child = row, Height = height, Padding = new Thickness(16, 0, 16, 0), CornerRadius = new CornerRadius(height / 2),
            Background = primary ? Coral : Fill, BorderBrush = primary ? Brushes.Transparent : Border, BorderThickness = new Thickness(1),
        };
        if (!primary) Hover(bg, Fill);
        return Plain(bg, click);
    }

    /// Чип-сводка в шапке: «ОСВЕЩЕНИЕ / Горит 4»
    /// click = null — просто плашка, без наведения и нажатия
    public static FrameworkElement Chip(string glyph, Brush tint, string caption, string value, Action? click)
    {
        var text = new StackPanel { Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(Caps(caption, 9));
        text.Children.Add(Label(value, 15, FontWeights.Bold));
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(Icon(glyph, 17, tint));
        row.Children.Add(text);
        var bg = new Border
        {
            Child = row, Height = 44, Padding = new Thickness(14, 0, 18, 0), CornerRadius = new CornerRadius(22),
            Background = Fill, BorderBrush = Border, BorderThickness = new Thickness(1),
        };
        if (click == null) return bg;
        Hover(bg, Fill);
        return Plain(bg, click);
    }

    /// Поле ввода: скруглённое, без системной синей рамки; в фокусе рамка коралловая
    public static (Border box, TextBox input) Input(string placeholder = "", string text = "")
    {
        var input = new TextBox
        {
            Text = text, Background = Brushes.Transparent, Foreground = Text, CaretBrush = Coral, BorderThickness = new Thickness(0),
            FontFamily = Font, FontSize = 14, VerticalContentAlignment = VerticalAlignment.Center,
            SelectionBrush = Coral, FocusVisualStyle = null, Padding = new Thickness(0),
        };
        var hint = new TextBlock
        {
            Text = placeholder, Foreground = Secondary, FontFamily = Font, FontSize = 14, IsHitTestVisible = false,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 0, 0),
            Visibility = text.Length == 0 ? Visibility.Visible : Visibility.Collapsed,
        };
        var grid = new Grid();
        grid.Children.Add(hint); grid.Children.Add(input);
        var box = new Border
        {
            Child = grid, Background = Fill, CornerRadius = new CornerRadius(12), BorderBrush = Border,
            BorderThickness = new Thickness(1), Padding = new Thickness(12, 9, 12, 9), Cursor = Cursors.IBeam,
        };
        input.TextChanged += (_, _) => hint.Visibility = input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        input.GotKeyboardFocus += (_, _) => box.BorderBrush = Coral;
        input.LostKeyboardFocus += (_, _) => box.BorderBrush = Border;
        box.MouseLeftButtonDown += (_, _) => input.Focus();
        return (box, input);
    }

    /// Выпадающий список: капсула с выбранным значением и стрелкой, список — тёмная карточка
    public static FrameworkElement Dropdown(IList<(string Id, string Title)> options, string? selected, Action<string> pick, double width = 220)
    {
        var current = options.FirstOrDefault(o => o.Id == selected).Title ?? "Не выбрано";
        var row = new DockPanel();
        var chevron = Icon("\uE70D", 10, Secondary); DockPanel.SetDock(chevron, Dock.Right); row.Children.Add(chevron);
        row.Children.Add(Label(current, 13, FontWeights.Medium));
        var bg = new Border
        {
            Child = row, Width = width, Height = 32, Padding = new Thickness(12, 0, 12, 0), CornerRadius = new CornerRadius(10),
            Background = Fill, BorderBrush = Border, BorderThickness = new Thickness(1),
        };
        Hover(bg, Fill);
        var list = new StackPanel { Margin = new Thickness(6) };
        var popup = new Popup
        {
            PlacementTarget = bg, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, VerticalOffset = 4,
            PopupAnimation = PopupAnimation.Fade,
            Child = new Border
            {
                Child = new ScrollViewer { Content = list, MaxHeight = 320, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
                Background = B(0x22, 0x22, 0x23), CornerRadius = new CornerRadius(12), BorderBrush = Border, BorderThickness = new Thickness(1),
                MinWidth = width, Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, Opacity = 0.5, ShadowDepth = 6 },
            },
        };
        foreach (var (id, title) in options)
        {
            var isSel = id == selected;
            var item = new DockPanel();
            if (isSel) { var check = Icon("\uE73E", 12, Coral); DockPanel.SetDock(check, Dock.Right); item.Children.Add(check); }
            item.Children.Add(Label(title, 13, isSel ? FontWeights.SemiBold : FontWeights.Normal));
            var ib = new Border { Child = item, Height = 32, Padding = new Thickness(10, 0, 10, 0), CornerRadius = new CornerRadius(8), Background = Brushes.Transparent };
            HoverFill(ib, Brushes.Transparent, FillHover);
            list.Children.Add(Plain(ib, () => { popup.IsOpen = false; pick(id); }));
        }
        var grid = new Grid();
        grid.Children.Add(Plain(bg, () => popup.IsOpen = !popup.IsOpen));
        grid.Children.Add(popup);
        return grid;
    }

    /// Полоска-индикатор яркости на плитке, как на Mac: только показывает, не двигается
    static readonly Dictionary<string, double> lastLevel = new();

    /// key — чтобы при перерисовке полоска плавно доезжала от прежнего значения
    public static FrameworkElement LevelBar(double level, Color color, double height = 6, string? key = null)
    {
        var grid = new Grid { Height = height, IsHitTestVisible = false };
        grid.Children.Add(new Border { CornerRadius = new CornerRadius(height / 2), Background = Fill });
        var fill = new Border { CornerRadius = new CornerRadius(height / 2), Background = new SolidColorBrush(color), HorizontalAlignment = HorizontalAlignment.Left };
        grid.Children.Add(fill);
        double W(double lv) => lv > 0 ? Math.Max(height, grid.ActualWidth * Math.Clamp(lv, 0, 100) / 100) : 0;
        grid.SizeChanged += (_, e) =>
        {
            var from = key != null && lastLevel.TryGetValue(key, out var prev) ? prev : level;
            if (key != null) lastLevel[key] = level;
            if (e.PreviousSize.Width > 0 || Math.Abs(from - level) < 0.5) { fill.BeginAnimation(FrameworkElement.WidthProperty, null); fill.Width = W(level); return; }
            fill.Width = W(from);
            fill.BeginAnimation(FrameworkElement.WidthProperty, new DoubleAnimation(W(from), W(level), Ms(380)) { EasingFunction = Ease });
        };
        return grid;
    }

    /// Горизонтальная полоса яркости цветом света с круглой ручкой — тянуть мышью или щёлкнуть.
    /// Большая (в панели лампы) — со значком солнца и ручкой внутри полосы.
    public static FrameworkElement BrightnessBar(double level, Color color, Action<int> commit, double height = 6, Action<int>? live = null)
    {
        var big = height >= 30;
        var knobSize = big ? height - 12 : 16;
        var track = new Grid { Height = Math.Max(height, knobSize), Cursor = Cursors.Hand, Background = Brushes.Transparent, Tag = "slider" };
        var bg = new Border { Height = height, CornerRadius = new CornerRadius(height / 2), Background = Fill, VerticalAlignment = VerticalAlignment.Center };
        var fill = new Border { Height = height, CornerRadius = new CornerRadius(height / 2), Background = new SolidColorBrush(color), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        var knob = new Ellipse
        {
            Width = knobSize, Height = knobSize, Fill = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 6, ShadowDepth = 1, Opacity = 0.45 },
            RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(1, 1),
        };
        track.Children.Add(bg); track.Children.Add(fill);
        TextBlock? sun = null;
        if (big)
        {
            sun = Icon("\uE706", 16, Brushes.White);
            sun.HorizontalAlignment = HorizontalAlignment.Left; sun.Margin = new Thickness(16, 0, 0, 0);
            track.Children.Add(sun);
        }
        track.Children.Add(knob);
        double current = level;
        // отступ ручки от края: у большой полосы она внутри заливки
        double inset = big ? (height - knobSize) / 2 : 0;
        void Draw()
        {
            var w = track.ActualWidth;
            if (big)
            {
                var min = height;   // пустая полоса — только круглый «носик»
                var fw = current > 0 ? Math.Max(min, min + (w - min) * current / 100) : 0;
                fill.Width = fw;
                knob.Visibility = current > 0 ? Visibility.Visible : Visibility.Collapsed;
                knob.Margin = new Thickness(Math.Max(0, fw - knobSize - inset), 0, 0, 0);
                if (sun != null) sun.Foreground = current > 12 ? new SolidColorBrush(Color.FromArgb(0xCC, 0, 0, 0)) : Secondary;
                if (sun != null) sun.Visibility = fw > knobSize + 44 || current == 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            else
            {
                var x = (w - knobSize) * current / 100;
                fill.Width = current > 0 ? x + knobSize / 2 : 0;
                knob.Margin = new Thickness(x, 0, 0, 0);
                knob.Fill = current > 0 ? Brushes.White : new SolidColorBrush(Color.FromRgb(0x8A, 0x8A, 0x8E));
            }
        }
        void Grow(bool on) { var st = (ScaleTransform)knob.RenderTransform; st.ScaleX = st.ScaleY = on ? 1.2 : 1; }
        track.MouseEnter += (_, _) => Grow(true);
        track.MouseLeave += (_, _) => { if (!track.IsMouseCaptured) Grow(false); };
        track.SizeChanged += (_, _) => Draw();
        double Pos(MouseEventArgs e)
        {
            var w = Math.Max(1, track.ActualWidth - knobSize);
            var v = (e.GetPosition(track).X - knobSize / 2) / w * 100;
            v = Math.Clamp(Math.Round(v), 0, 100);
            return v >= 95 ? 100 : v;
        }
        track.MouseLeftButtonDown += (_, e) => { track.CaptureMouse(); current = Pos(e); Draw(); live?.Invoke((int)current); e.Handled = true; };
        track.MouseMove += (_, e) => { if (track.IsMouseCaptured) { current = Pos(e); Draw(); live?.Invoke((int)current); } };
        track.MouseLeftButtonUp += (_, e) =>
        {
            if (!track.IsMouseCaptured) return;
            track.ReleaseMouseCapture();
            if (!track.IsMouseOver) Grow(false);
            commit((int)current); e.Handled = true;
        };
        return track;
    }

    /// Полоса выбора: спектр цветов или белый от тёплого к холодному. Кольцо показывает текущий
    /// выбор (position 0…1, null — не показывать), тянется мышью; цвет применяется, когда отпустили.
    public static FrameworkElement Spectrum(bool hue, Action<Color> pickColor, Action<int>? pickKelvin = null, double height = 36, bool caption = true, double? position = null, int kMin = 1700, int kMax = 6500)
    {
        var stops = new GradientStopCollection();
        if (hue) for (int h = 0; h <= 360; h += 30) stops.Add(new GradientStop(Palette.FromHsv(h, 0.9, 1), h / 360.0));
        else
        {
            // градиент — по диапазону лампы: слева её самый тёплый белый, справа самый холодный
            for (int i = 0; i <= 8; i++) stops.Add(new GradientStop(WhiteOf(kMin + (kMax - kMin) * i / 8.0), i / 8.0));
        }
        int Kelvin(double pos) => (int)Math.Round(kMin + pos * (kMax - kMin));
        var grid = new Grid { Height = height, Cursor = Cursors.Hand, Tag = "slider", Background = Brushes.Transparent };
        grid.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(height / 2),
            Background = new LinearGradientBrush(stops, new Point(0, 0), new Point(1, 0)),
        });
        var ringSize = height - 6;
        var ring = new Ellipse
        {
            Width = ringSize, Height = ringSize, Stroke = Brushes.White, StrokeThickness = 3, HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center, Fill = Brushes.Transparent,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 6, ShadowDepth = 1, Opacity = 0.5 },
            Visibility = position.HasValue ? Visibility.Visible : Visibility.Collapsed, IsHitTestVisible = false,
        };
        grid.Children.Add(ring);
        double p = position ?? 0;
        void Draw()
        {
            var w = grid.ActualWidth;
            ring.Margin = new Thickness(3 + Math.Clamp(p, 0, 1) * Math.Max(0, w - ringSize - 6), 0, 0, 0);
            var c = hue ? Palette.FromHsv(p * 360, 0.9, 1) : WhiteOf(Kelvin(p));
            ring.Fill = new SolidColorBrush(c);
        }
        grid.SizeChanged += (_, _) => Draw();
        double Pos(MouseEventArgs e) => Math.Clamp((e.GetPosition(grid).X - height / 2) / Math.Max(1, grid.ActualWidth - height), 0, 1);
        grid.MouseLeftButtonDown += (_, e) => { grid.CaptureMouse(); p = Pos(e); ring.Visibility = Visibility.Visible; Draw(); e.Handled = true; };
        grid.MouseMove += (_, e) => { if (grid.IsMouseCaptured) { p = Pos(e); Draw(); } };
        grid.MouseLeftButtonUp += (_, e) =>
        {
            if (!grid.IsMouseCaptured) return;
            grid.ReleaseMouseCapture();
            if (hue) pickColor(Palette.FromHsv(p * 360, 0.9, 1));
            else pickKelvin?.Invoke(Kelvin(p));
            e.Handled = true;
        };
        if (!caption) return grid;
        var box = new StackPanel();
        var cap = Caps(hue ? "Цвет" : "Белый"); cap.Margin = new Thickness(0, 0, 0, 10);
        box.Children.Add(cap);
        box.Children.Add(grid);
        return box;
    }

    /// Положение на полосе для текущего цвета лампы: оттенок 0…1 или null
    public static double? HuePosition(Color c)
    {
        var sc = System.Drawing.Color.FromArgb(c.R, c.G, c.B);
        return sc.GetSaturation() < 0.2 ? null : sc.GetHue() / 360.0;
    }
    public static double KelvinPosition(int k, int kMin = 1700, int kMax = 6500) => Math.Clamp((k - kMin) / (double)Math.Max(1, kMax - kMin), 0, 1);

    /// Цвет белого света для полосы: 1700 K — янтарный, 4000 K — нейтральный, 6500 K — голубоватый
    static Color WhiteOf(double k)
    {
        (double K, Color C)[] pts =
        {
            (1700, Color.FromRgb(255, 146, 50)), (2700, Color.FromRgb(255, 190, 110)), (3500, Color.FromRgb(255, 222, 170)),
            (4500, Color.FromRgb(255, 244, 232)), (5500, Color.FromRgb(236, 240, 255)), (6500, Color.FromRgb(204, 222, 255)),
        };
        if (k <= pts[0].K) return pts[0].C;
        for (int i = 1; i < pts.Length; i++)
            if (k <= pts[i].K)
            {
                var t = (k - pts[i - 1].K) / (pts[i].K - pts[i - 1].K);
                byte L(byte a, byte b) => (byte)(a + (b - a) * t);
                return Color.FromRgb(L(pts[i - 1].C.R, pts[i].C.R), L(pts[i - 1].C.G, pts[i].C.G), L(pts[i - 1].C.B, pts[i].C.B));
            }
        return pts[^1].C;
    }

    /// Ряд любимых цветов; справа — карандаш для правки набора
    public static FrameworkElement Favorites(IEnumerable<int> colors, Action<Color> pick, double size = 36, Action? edit = null, double gap = 10)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var rgb in colors)
        {
            var c = Palette.FromRgb(rgb);
            var dot = new Ellipse { Width = size, Height = size, Fill = new SolidColorBrush(c), Stroke = Border, StrokeThickness = 1 };
            var b = Plain(dot, () => pick(c), "#" + rgb.ToString("X6"));
            b.Margin = new Thickness(0, 0, gap, 0);
            row.Children.Add(b);
        }
        if (edit != null) row.Children.Add(Circle("\uE70F", edit, "Изменить набор", size));
        return row;
    }

    /// Переключатель-«тумблер»
    public static FrameworkElement Switch(bool on, Action<bool> changed)
    {
        var shift = new TranslateTransform(on ? 20 : 0, 0);
        var knob = new Ellipse
        {
            Width = 20, Height = 20, Fill = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(3), RenderTransform = shift,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 4, ShadowDepth = 1, Opacity = 0.3 },
        };
        var track = new Border
        {
            Width = 46, Height = 26, CornerRadius = new CornerRadius(13), Child = knob, VerticalAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(((SolidColorBrush)(on ? Coral : FillHover)).Color),
        };
        var busy = false;
        // ручка доезжает, цвет перетекает — и только потом применяем
        return Plain(track, () =>
        {
            if (busy) return;
            busy = true;
            var a = new DoubleAnimation(on ? 0 : 20, Ms(170)) { EasingFunction = Ease };
            a.Completed += (_, _) => changed(!on);
            shift.BeginAnimation(TranslateTransform.XProperty, a);
            ColorTo(track, ((SolidColorBrush)(on ? FillHover : Coral)).Color, 170);
        });
    }

    // MARK: настройки — карточки со строками, как на Mac

    /// Заголовок раздела: значок и прописные
    public static FrameworkElement SectionHeader(string glyph, string title)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 0, 0, 10) };
        row.Children.Add(Icon(glyph, 13, Secondary));
        var t = Caps(title, 11); t.Margin = new Thickness(9, 0, 0, 0);
        row.Children.Add(t);
        return row;
    }

    /// Карточка раздела: строки через тонкие разделители
    public static Border Group(params UIElement[] rows)
    {
        var s = new StackPanel();
        for (int i = 0; i < rows.Length; i++)
        {
            if (i > 0) s.Children.Add(new Border { Height = 1, Background = Separator, Margin = new Thickness(16, 0, 0, 0) });
            s.Children.Add(rows[i]);
        }
        return new Border
        {
            Child = s, Background = Card, CornerRadius = new CornerRadius(14), BorderBrush = Border, BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 0, 26), ClipToBounds = true,
        };
    }

    /// Строка настроек: слева значок и название, справа — элемент
    public static FrameworkElement Row(string title, UIElement? right = null, string? glyph = null, Action? click = null, string? detail = null)
    {
        var d = new DockPanel { MinHeight = 50, Margin = new Thickness(16, 0, 14, 0), LastChildFill = true };
        if (click != null && right == null) right = Icon("\uE76C", 11, Secondary);
        if (right != null)
        {
            if (right is FrameworkElement fe) fe.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(right, Dock.Right); d.Children.Add(right);
        }
        if (glyph != null)
        {
            var ic = Icon(glyph, 15, Coral); ic.Width = 22; ic.Margin = new Thickness(0, 0, 12, 0);
            DockPanel.SetDock(ic, Dock.Left); d.Children.Add(ic);
        }
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 10, 12, 10) };
        text.Children.Add(Label(title, 14, FontWeights.SemiBold));
        if (detail != null) text.Children.Add(Wrap(detail, 12));
        d.Children.Add(text);
        if (click == null) return d;
        var bg = new Border { Child = d, Background = Brushes.Transparent, Cursor = Cursors.Hand };
        HoverFill(bg, Brushes.Transparent, Fill);
        return Plain(bg, click);
    }

    public static TextBlock Value(string text) => Label(text, 13, null, Secondary);

    /// Дуга-кольцо: доля от верха по часовой
    public static Shape Arc(double size, double fraction, Color color, double thickness = 5)
    {
        fraction = Math.Clamp(fraction, 0.02, 0.999);
        double r = size / 2 - thickness / 2, c = size / 2, a = fraction * 2 * Math.PI;
        var fig = new PathFigure { StartPoint = new Point(c, c - r) };
        fig.Segments.Add(new ArcSegment(new Point(c + r * Math.Sin(a), c - r * Math.Cos(a)), new Size(r, r), 0, fraction > 0.5, SweepDirection.Clockwise, true));
        var geo = new PathGeometry(); geo.Figures.Add(fig);
        return new Path { Data = geo, Stroke = new SolidColorBrush(color), StrokeThickness = thickness, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
    }

    /// Половина кольца от верха: справа (по часовой) или слева (против); fraction — доля половины
    public static Shape HalfArc(double size, double fraction, Color color, bool left, double thickness = 5)
    {
        fraction = Math.Clamp(fraction, 0.03, 1);
        double r = size / 2 - thickness / 2, c = size / 2;
        // как на Mac: небольшой зазор сверху и снизу между половинами
        double a0 = 0.012 * 2 * Math.PI, a = a0 + fraction * 0.476 * 2 * Math.PI;
        double sx = left ? -1 : 1;
        var fig = new PathFigure { StartPoint = new Point(c + sx * r * Math.Sin(a0), c - r * Math.Cos(a0)) };
        fig.Segments.Add(new ArcSegment(new Point(c + sx * r * Math.Sin(a), c - r * Math.Cos(a)), new Size(r, r), 0, false,
            left ? SweepDirection.Counterclockwise : SweepDirection.Clockwise, true));
        var geo = new PathGeometry(); geo.Figures.Add(fig);
        return new Path { Data = geo, Stroke = new SolidColorBrush(color), StrokeThickness = thickness, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
    }

    // MARK: окна

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    /// Тёмный заголовок окна (Windows 10/11) — без белой полосы над чёрным приложением
    public static void DarkTitleBar(Window w)
    {
        void Apply()
        {
            var h = new WindowInteropHelper(w).Handle;
            if (h == IntPtr.Zero) return;
            int on = 1;
            DwmSetWindowAttribute(h, 20, ref on, sizeof(int));          // тёмный режим
            int caption = 0x000D0D0D;                                  // цвет полосы заголовка (COLORREF, BGR)
            DwmSetWindowAttribute(h, 35, ref caption, sizeof(int));
            int text = 0x00F7F5F5;
            DwmSetWindowAttribute(h, 36, ref text, sizeof(int));
        }
        if (new WindowInteropHelper(w).Handle != IntPtr.Zero) Apply();
        else w.SourceInitialized += (_, _) => Apply();
    }
}

/// Сетка плиток, как на Mac: колонки растягиваются на всю ширину, число колонок — по ширине окна
public sealed class TileGrid : Panel
{
    public double MinTile { get; set; } = 270;
    public double Gap { get; set; } = 16;
    public double TileHeight { get; set; } = 150;

    int Columns(double width) => Math.Max(1, (int)((width + Gap) / (MinTile + Gap)));

    protected override Size MeasureOverride(Size available)
    {
        var w = double.IsInfinity(available.Width) ? MinTile * 3 + Gap * 2 : available.Width;
        var cols = Columns(w);
        var tw = (w - Gap * (cols - 1)) / cols;
        foreach (UIElement c in InternalChildren) c.Measure(new Size(tw, TileHeight));
        var rows = (InternalChildren.Count + cols - 1) / cols;
        return new Size(w, rows == 0 ? 0 : rows * TileHeight + (rows - 1) * Gap);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var cols = Columns(final.Width);
        var tw = (final.Width - Gap * (cols - 1)) / cols;
        for (int i = 0; i < InternalChildren.Count; i++)
        {
            int r = i / cols, c = i % cols;
            InternalChildren[i].Arrange(new Rect(c * (tw + Gap), r * (TileHeight + Gap), tw, TileHeight));
        }
        return final;
    }
}
