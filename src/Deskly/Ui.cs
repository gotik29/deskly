using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Deskly;

/// Элементы интерфейса в стиле Deskly: плоско, чёрно-белая основа, коралловый и фиолетовый акценты.
/// Интерфейс собирается кодом — так ошибки видно при сборке, а не при запуске.
public static class Ui
{
    public static readonly Brush Background = B(0x0D, 0x0D, 0x0D);
    public static readonly Brush Sidebar = B(0x13, 0x13, 0x13);
    public static readonly Brush Card = B(0x18, 0x18, 0x18);
    public static readonly Brush CardOn = B(0x22, 0x22, 0x22);
    public static readonly Brush Border = new SolidColorBrush(Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF));
    public static readonly Brush Text = Brushes.White;
    public static readonly Brush Secondary = new SolidColorBrush(Color.FromArgb(0x99, 0xFF, 0xFF, 0xFF));
    public static readonly Brush Coral = new SolidColorBrush(Palette.Coral);
    public static readonly Brush Violet = new SolidColorBrush(Palette.Violet);
    public static readonly Brush Fill = new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));
    public static readonly FontFamily Font = new("Segoe UI Variable Display, Segoe UI");
    public static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    static SolidColorBrush B(byte r, byte g, byte b) => new(Color.FromRgb(r, g, b));

    public static TextBlock Label(string text, double size = 13, FontWeight? weight = null, Brush? color = null) => new()
    {
        Text = text, FontSize = size, FontWeight = weight ?? FontWeights.Normal, Foreground = color ?? Text,
        FontFamily = Font, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
    };

    /// Мелкий заголовок раздела прописными
    public static TextBlock Caps(string text) => new()
    {
        Text = text.ToUpperInvariant(), FontSize = 11, FontWeight = FontWeights.Bold, Foreground = Secondary,
        FontFamily = Font, Margin = new Thickness(0, 0, 0, 8),
    };

    public static TextBlock Icon(string glyph, double size = 14, Brush? color = null) => new()
    {
        Text = glyph, FontFamily = Icons, FontSize = size, Foreground = color ?? Text,
        VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
    };

    /// Карточка с тонкой рамкой; у включённых устройств рамка — цветом их света
    public static Border CardBox(UIElement child, Color? glow = null, double padding = 14) => new()
    {
        Child = child, Background = glow.HasValue ? CardOn : Card, CornerRadius = new CornerRadius(16),
        BorderBrush = glow.HasValue ? new SolidColorBrush(glow.Value) : Border,
        BorderThickness = new Thickness(glow.HasValue ? 2 : 1), Padding = new Thickness(padding),
    };

    /// Круглая кнопка питания: включено — коралловая, выключено — тёмная
    public static Button Power(bool on, Action click, double size = 32)
    {
        var b = Plain(new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(size / 2),
            Background = on ? Coral : Fill, BorderBrush = on ? Brushes.Transparent : Border, BorderThickness = new Thickness(1),
            Child = Icon("\uE7E8", size * 0.42, on ? Brushes.White : Text),
        }, click);
        b.ToolTip = on ? "Выключить" : "Включить";
        return b;
    }

    /// Кнопка без системного оформления — содержимое и есть кнопка
    public static Button Plain(UIElement content, Action click)
    {
        var b = new Button { Content = content, Cursor = Cursors.Hand, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(0), Focusable = false };
        b.Template = PlainTemplate;
        b.Click += (_, _) => click();
        return b;
    }

    static readonly ControlTemplate PlainTemplate = BuildPlainTemplate();
    static ControlTemplate BuildPlainTemplate()
    {
        var t = new ControlTemplate(typeof(Button));
        var f = new FrameworkElementFactory(typeof(ContentPresenter));
        t.VisualTree = f;
        return t;
    }

    /// Кнопка-капсула: основная — коралловая, второстепенная — тёмная
    public static Button Pill(string text, Action click, bool primary = false, string? glyph = null)
    {
        // По центру — кнопка может быть растянута на всю ширину
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        if (glyph != null) row.Children.Add(new Border { Margin = new Thickness(0, 0, 8, 0), Child = Icon(glyph, 13, primary ? Brushes.White : Text) });
        row.Children.Add(Label(text, 13, FontWeights.SemiBold, primary ? Brushes.White : Text));
        return Plain(new Border
        {
            Child = row, Padding = new Thickness(14, 7, 14, 7), CornerRadius = new CornerRadius(16),
            Background = primary ? Coral : Fill, BorderBrush = primary ? Brushes.Transparent : Border, BorderThickness = new Thickness(1),
        }, click);
    }

    /// Поле ввода в стиле Deskly: скруглённое, без системной синей рамки; в фокусе рамка коралловая
    public static (Border box, TextBox input) Input(string placeholder = "")
    {
        var input = new TextBox
        {
            Background = Brushes.Transparent, Foreground = Text, CaretBrush = Coral, BorderThickness = new Thickness(0),
            FontFamily = Font, FontSize = 14, VerticalContentAlignment = VerticalAlignment.Center,
            SelectionBrush = Coral, FocusVisualStyle = null,
        };
        var hint = new TextBlock
        {
            Text = placeholder, Foreground = Secondary, FontFamily = Font, FontSize = 14, IsHitTestVisible = false,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 0, 0),
        };
        var grid = new Grid();
        grid.Children.Add(hint); grid.Children.Add(input);
        var box = new Border
        {
            Child = grid, Background = Card, CornerRadius = new CornerRadius(12), BorderBrush = Border,
            BorderThickness = new Thickness(1), Padding = new Thickness(12, 9, 12, 9), Cursor = Cursors.IBeam,
        };
        input.TextChanged += (_, _) => hint.Visibility = input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        input.GotKeyboardFocus += (_, _) => box.BorderBrush = Coral;
        input.LostKeyboardFocus += (_, _) => box.BorderBrush = Border;
        box.MouseLeftButtonDown += (_, _) => input.Focus();
        return (box, input);
    }

    /// Горизонтальная полоса яркости цветом света; тянуть мышью
    public static FrameworkElement BrightnessBar(double level, Color color, Action<int> commit, double height = 8)
    {
        var track = new Grid { Height = height, Cursor = Cursors.Hand, Background = Brushes.Transparent };
        var bg = new Border { CornerRadius = new CornerRadius(height / 2), Background = Fill };
        var fill = new Border { CornerRadius = new CornerRadius(height / 2), Background = new SolidColorBrush(color), HorizontalAlignment = HorizontalAlignment.Left };
        track.Children.Add(bg); track.Children.Add(fill);
        double current = level;
        void Draw() => fill.Width = Math.Max(current > 0 ? height : 0, track.ActualWidth * current / 100);
        track.SizeChanged += (_, _) => Draw();
        double Pos(MouseEventArgs e) { var v = e.GetPosition(track).X / Math.Max(1, track.ActualWidth) * 100; v = Math.Clamp(Math.Round(v), 0, 100); return v >= 95 ? 100 : v; }
        track.MouseLeftButtonDown += (_, e) => { track.CaptureMouse(); current = Pos(e); Draw(); };
        track.MouseMove += (_, e) => { if (track.IsMouseCaptured) { current = Pos(e); Draw(); } };
        track.MouseLeftButtonUp += (_, e) => { if (!track.IsMouseCaptured) return; track.ReleaseMouseCapture(); commit((int)current); };
        return track;
    }

    /// Полоса выбора: спектр цветов или белый от тёплого к холодному
    public static FrameworkElement Spectrum(bool hue, Action<Color> pickColor, Action<int>? pickKelvin = null)
    {
        var stops = new GradientStopCollection();
        if (hue) for (int h = 0; h <= 360; h += 30) stops.Add(new GradientStop(Palette.FromHsv(h, 0.9, 1), h / 360.0));
        else
        {
            stops.Add(new GradientStop(Color.FromRgb(255, 158, 69), 0));
            stops.Add(new GradientStop(Color.FromRgb(255, 214, 163), 0.35));
            stops.Add(new GradientStop(Color.FromRgb(255, 247, 237), 0.65));
            stops.Add(new GradientStop(Color.FromRgb(204, 224, 255), 1));
        }
        var bar = new Border
        {
            Height = 22, CornerRadius = new CornerRadius(11), Cursor = Cursors.Hand,
            Background = new LinearGradientBrush(stops, new Point(0, 0), new Point(1, 0)),
        };
        bar.MouseLeftButtonUp += (_, e) =>
        {
            var p = Math.Clamp(e.GetPosition(bar).X / Math.Max(1, bar.ActualWidth), 0, 1);
            if (hue) pickColor(Palette.FromHsv(p * 360, 0.9, 1));
            else pickKelvin?.Invoke(1700 + (int)(p * 4800));
        };
        var box = new StackPanel();
        box.Children.Add(Caps(hue ? "Цвет" : "Белый"));
        box.Children.Add(bar);
        return box;
    }

    /// Ряд любимых цветов
    public static FrameworkElement Favorites(IEnumerable<int> colors, Action<Color> pick, double size = 30)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var rgb in colors)
        {
            var c = Palette.FromRgb(rgb);
            row.Children.Add(Plain(new Ellipse
            {
                Width = size, Height = size, Fill = new SolidColorBrush(c), Margin = new Thickness(0, 0, 10, 0),
                Stroke = Border, StrokeThickness = 1,
            }, () => pick(c)));
        }
        return row;
    }

    /// Переключатель-«тумблер»
    public static FrameworkElement Switch(bool on, Action<bool> changed)
    {
        var knob = new Ellipse { Width = 18, Height = 18, Fill = Brushes.White, HorizontalAlignment = on ? HorizontalAlignment.Right : HorizontalAlignment.Left, Margin = new Thickness(3) };
        var track = new Border { Width = 44, Height = 24, CornerRadius = new CornerRadius(12), Background = on ? Coral : Fill, Child = knob };
        return Plain(track, () => changed(!on));
    }
}
