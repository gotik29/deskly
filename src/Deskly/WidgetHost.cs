using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Deskly;

/// Виджет на рабочем столе: окно без рамки под всеми окнами, перетаскивается и прилипает
/// к сетке, у каждого своя тема, прозрачность, цвет (можно — из обоев), свечение и размер.
/// Правый клик — настроить или убрать.
public abstract class DesktopWidget : Window
{
    protected readonly Home home = Home.Shared;
    public WidgetConfig Config { get; }
    bool queued;

    protected DesktopWidget(WidgetConfig cfg)
    {
        Config = cfg;
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
        ShowInTaskbar = false; ResizeMode = ResizeMode.NoResize; SizeToContent = SizeToContent.WidthAndHeight;
        Topmost = false; ShowActivated = false; Title = "Deskly — " + WidgetManager.Title(cfg.Kind);
        var vs = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        if (!double.IsNaN(cfg.Left) && vs.Contains(new Point(cfg.Left + 40, cfg.Top + 40))) { Left = cfg.Left; Top = cfg.Top; }
        else
        {
            var p = WidgetManager.FreeSpot();
            Left = p.X; Top = p.Y;
            cfg.Left = Left; cfg.Top = Top;
        }
        WindowStartupLocation = WindowStartupLocation.Manual;
        MouseLeftButtonDown += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject o && IsButton(o)) return;
            try { DragMove(); } catch { }
            Snap();
        };
        MouseRightButtonUp += (_, e) => { Menu(); e.Handled = true; };
        Loaded += (_, _) => SendToBottom();
        Activated += (_, _) => SendToBottom();
        home.Changed += QueueRender;
        Wallpaper.Changed += QueueRender;
        Closed += (_, _) => { home.Changed -= QueueRender; Wallpaper.Changed -= QueueRender; OnClosedWidget(); };
    }

    protected virtual void OnClosedWidget() { }

    /// Закрывать виджет может только WidgetManager (Alt+F4 по виджету — не убирает его насовсем)
    public bool AllowClose { get; set; }
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (!AllowClose) e.Cancel = true;
        base.OnClosing(e);
    }

    /// Поменяли настройки виджета (например, часам — секунды)
    public virtual void ConfigChanged() { }

    static bool IsButton(DependencyObject o)
    {
        for (var p = o; p != null; p = p is Visual ? VisualTreeHelper.GetParent(p) : null)
            if (p is Button || p is FrameworkElement { Tag: "slider" }) return true;
        return false;
    }

    /// Прилипание к сетке рабочего стола (в пределах экрана, где виджет)
    void Snap()
    {
        var s = home.Settings;
        if (s.SnapToGrid && s.GridSize > 1)
        {
            var wa = SystemParameters.WorkArea;
            var g = s.GridSize;
            Left = Math.Round((Left - wa.Left) / g) * g + wa.Left;
            Top = Math.Round((Top - wa.Top) / g) * g + wa.Top;
        }
        if (Config.Left != Left || Config.Top != Top) { Config.Left = Left; Config.Top = Top; s.Save(); }
    }

    public void QueueRender()
    {
        if (queued) return;
        queued = true;
        Dispatcher.InvokeAsync(() => { queued = false; Render(); }, System.Windows.Threading.DispatcherPriority.Background);
    }

    // MARK: оформление

    /// Цвет акцента: выбранный или из обоев
    protected Color Accent => Config.Accent >= 0 ? Palette.FromRgb(Config.Accent) : Wallpaper.Accent;
    protected bool Light => Config.Theme == "light";
    protected Brush Fore => Light ? new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1E)) : Brushes.White;
    protected Brush Dim => Light ? new SolidColorBrush(Color.FromArgb(0x99, 0x1C, 0x1C, 0x1E)) : new SolidColorBrush(Color.FromArgb(0xA6, 0xFF, 0xFF, 0xFF));
    protected Brush Track => Light ? new SolidColorBrush(Color.FromArgb(0x1A, 0, 0, 0)) : new SolidColorBrush(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF));

    protected TextBlock Text(string s, double size, FontWeight? w = null, Brush? color = null) => new()
    {
        Text = s, FontSize = size, FontWeight = w ?? FontWeights.Normal, Foreground = color ?? Fore, FontFamily = Ui.Font,
        TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
    };

    protected abstract UIElement Build();

    public void Render()
    {
        UIElement content;
        try { content = Build(); }
        catch (Exception e) { App.Trace($"виджет {Config.Kind}: {e.Message}"); content = Text("Не получилось показать", 12, null, Dim); }
        var a = Config.Opacity;
        Brush bg = Config.Theme switch
        {
            "light" => new SolidColorBrush(Color.FromArgb((byte)(a * 255), 0xF5, 0xF5, 0xF7)),
            // почти прозрачный, но не нулевой — иначе мышь «проваливается» сквозь виджет
            "clear" => new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)),
            _ => new SolidColorBrush(Color.FromArgb((byte)(a * 255), 0x12, 0x12, 0x14)),
        };
        // свечение — отдельным слоем под содержимым: изменения внутри (часы, диаграмма) не пересчитывают размытие
        var glow = new Border { CornerRadius = new CornerRadius(24), Background = bg, IsHitTestVisible = false };
        if (Config.Glow && Config.Theme != "clear")
            glow.Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = Accent, BlurRadius = 30, ShadowDepth = 0, Opacity = 0.55, RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance };
        var frame = new Border
        {
            Child = content, CornerRadius = new CornerRadius(24), Padding = new Thickness(18), Background = Config.Theme == "clear" ? bg : Brushes.Transparent,
            BorderBrush = Config.Theme == "clear" ? Brushes.Transparent
                : new SolidColorBrush(Config.Glow ? Color.FromArgb(0x66, Accent.R, Accent.G, Accent.B) : Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
        };
        // у «прозрачного» — мягкая тень у текста, чтобы он читался на обоях
        if (Config.Theme == "clear")
            content.Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = Colors.Black, BlurRadius = 10, ShadowDepth = 1, Opacity = 0.7 };
        var layers = new Grid { LayoutTransform = new ScaleTransform(Config.Scale, Config.Scale) };
        layers.Children.Add(glow); layers.Children.Add(frame);
        Content = new Border { Child = layers, Padding = new Thickness(26), Background = Brushes.Transparent };
    }

    /// Правый клик: настроить, убрать
    void Menu()
    {
        var list = new StackPanel { Margin = new Thickness(6) };
        var popup = new Popup
        {
            PlacementTarget = this, Placement = PlacementMode.MousePoint, StaysOpen = false, AllowsTransparency = true, PopupAnimation = PopupAnimation.Fade,
            Child = new Border { Child = list, Background = new SolidColorBrush(Color.FromRgb(0x22, 0x22, 0x23)), CornerRadius = new CornerRadius(12), BorderBrush = Ui.Border, BorderThickness = new Thickness(1) },
        };
        void Add(string glyph, string text, Action act)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(Ui.Icon(glyph, 13, Ui.Coral));
            var l = Ui.Label(text, 13); l.Margin = new Thickness(10, 0, 0, 0); row.Children.Add(l);
            var b = new Border { Child = row, Height = 32, Padding = new Thickness(10, 0, 14, 0), CornerRadius = new CornerRadius(8) };
            Ui.HoverFill(b, Brushes.Transparent, Ui.FillHover);
            list.Children.Add(Ui.Plain(b, () => { popup.IsOpen = false; act(); }));
        }
        Add("\uE713", "Настроить или добавить виджеты", () => App.Current.ShowWidgets());
        Add("\uE711", "Убрать с рабочего стола", () => WidgetManager.Remove(Config.Id));
        popup.IsOpen = true;
    }

    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    /// Держим под остальными окнами, как виджет рабочего стола
    void SendToBottom()
    {
        var h = new WindowInteropHelper(this).Handle;
        SetWindowPos(h, new IntPtr(1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
    }
}

/// Все виджеты: открыть по настройкам, добавить, убрать, обновить вид
public static class WidgetManager
{
    static readonly Dictionary<string, DesktopWidget> open = new();
    static Settings S => Home.Shared.Settings;

    public static readonly string[] Kinds = { "home", "clock", "music", "battery", "rgb" };

    public static string Title(string kind) => kind switch
    {
        "home" => "Умный дом", "clock" => "Часы", "music" => "Сейчас играет", "battery" => "Заряд устройств", "rgb" => "Подсветка ПК", _ => kind,
    };

    public static string Describe(string kind) => kind switch
    {
        "home" => "Кольца устройств Умного дома, температура в доме и «Один цвет».",
        "clock" => "Красивое время и дата: крупные цифры, строгие или стрелки.",
        "music" => "Что играет сейчас (любой плеер), обложка, кнопки и живая диаграмма звука.",
        "battery" => "Сколько заряда осталось у беспроводных наушников, мыши, клавиатуры, геймпада.",
        "rgb" => "Подсветка вентиляторов и комплектующих через OpenRGB: цвет, как лампа, цвета экрана.",
        _ => "",
    };

    public static string Glyph(string kind) => kind switch
    {
        "home" => "\uE80F", "clock" => "\uE823", "music" => "\uE8D6", "battery" => "\uE83F", "rgb" => "\uE790", _ => "\uE74C",
    };

    public static List<(int Value, string Title)> Styles(string kind) => kind switch
    {
        "clock" => new() { (0, "Крупные цифры"), (1, "Строгие"), (2, "Стрелки") },
        "music" => new() { (0, "Полный"), (1, "Только диаграмма") },
        _ => new(),
    };

    /// До 1.2 был один виджет «Умный дом» — переносим его в новый список
    public static void Migrate()
    {
        if (S.WidgetsMigrated) return;
        // переносим только у тех, кто уже пользовался Умным домом (новым пользователям не навязываем)
        if (S.ShowWidget && !string.IsNullOrWhiteSpace(S.Token)) S.Widgets.Add(new WidgetConfig { Kind = "home", Left = S.WidgetLeft, Top = S.WidgetTop });
        S.WidgetsMigrated = true;
        S.Save();
    }

    public static void Apply()
    {
        foreach (var id in open.Keys.ToList())
            if (S.WidgetsHidden || S.Widgets.All(w => w.Id != id) || open[id].Config.Kind == "home" && !Home.Shared.SmartHome)
            { var w = open[id]; open.Remove(id); w.AllowClose = true; try { w.Close(); } catch { } }
        if (S.WidgetsHidden) return;
        foreach (var cfg in S.Widgets)
        {
            if (open.ContainsKey(cfg.Id)) continue;
            if (cfg.Kind == "home" && !Home.Shared.SmartHome) continue;   // Умный дом выключен — его виджет не показываем
            DesktopWidget? w = cfg.Kind switch
            {
                "home" => new HomeWidget(cfg),
                "clock" => new ClockWidget(cfg),
                "music" => new MusicWidget(cfg),
                "battery" => new BatteryWidget(cfg),
                "rgb" => new RgbWidget(cfg),
                _ => null,
            };
            if (w == null) continue;
            open[cfg.Id] = w;
            w.Render();
            w.Show();
        }
    }

    public static void Add(string kind)
    {
        var cfg = new WidgetConfig { Kind = kind, Style = 0, Seconds = false };
        var p = FreeSpot();
        cfg.Left = p.X; cfg.Top = p.Y;
        S.Widgets.Add(cfg);
        S.WidgetsHidden = false;
        S.Save();
        Apply();
    }

    public static void Remove(string id)
    {
        S.Widgets.RemoveAll(w => w.Id == id);
        S.Save();
        Apply();
        Home.Shared.NotifyUi();
    }

    /// Поменяли настройки виджета — перерисовать его
    public static void Refresh(WidgetConfig cfg)
    {
        S.Save();
        if (open.TryGetValue(cfg.Id, out var w)) { w.Render(); w.ConfigChanged(); }
    }

    public static void RefreshAll() { foreach (var w in open.Values) w.Render(); }

    public static void CloseAll() { foreach (var w in open.Values.ToList()) { w.AllowClose = true; try { w.Close(); } catch { } } open.Clear(); }

    /// Свободное место у правого края: виджеты встают столбиком сверху вниз
    public static Point FreeSpot()
    {
        var wa = SystemParameters.WorkArea;
        var g = Math.Max(1, S.GridSize);
        double x = wa.Right - 420, y = wa.Top + 20;
        foreach (var w in open.Values)
            if (Math.Abs(w.Left - x) < 200) y = Math.Max(y, w.Top + w.ActualHeight + 4);
        if (y > wa.Bottom - 200) { x -= 420; y = wa.Top + 20; }
        return new Point(Math.Round(x / g) * g, Math.Round(y / g) * g);
    }
}

/// Цвет обоев рабочего стола — чтобы виджеты с ними сочетались
public static class Wallpaper
{
    static Color? accent;
    public static event Action? Changed;

    static Wallpaper()
    {
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category != Microsoft.Win32.UserPreferenceCategory.Desktop) return;
            accent = null;
            System.Windows.Application.Current?.Dispatcher.InvokeAsync(() => Changed?.Invoke());
        };
    }

    public static Color Accent => accent ??= Compute() ?? Palette.Coral;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool SystemParametersInfo(uint action, uint param, System.Text.StringBuilder value, uint winIni);

    /// Главный цвет обоев: яркие и насыщенные точки весят больше серых, как в «Цветах экрана»
    static Color? Compute()
    {
        try
        {
            var sb = new System.Text.StringBuilder(520);
            if (!SystemParametersInfo(0x0073, 520, sb, 0)) return null;   // SPI_GETDESKWALLPAPER
            var path = sb.ToString();
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            var img = new BitmapImage();
            img.BeginInit(); img.UriSource = new Uri(path); img.DecodePixelWidth = 64; img.CacheOption = BitmapCacheOption.OnLoad; img.EndInit();
            var bmp = new FormatConvertedBitmap(img, PixelFormats.Bgra32, null, 0);
            int w = bmp.PixelWidth, h = bmp.PixelHeight;
            var px = new byte[w * h * 4];
            bmp.CopyPixels(px, w * 4, 0);
            double sr = 0, sg = 0, sbl = 0, sw = 0;
            for (int i = 0; i < px.Length; i += 4)
            {
                double b = px[i] / 255.0, g = px[i + 1] / 255.0, r = px[i + 2] / 255.0;
                double mx = Math.Max(r, Math.Max(g, b)), mn = Math.Min(r, Math.Min(g, b));
                var wgt = 0.02 + (mx - mn) * mx * 4;
                sr += r * wgt; sg += g * wgt; sbl += b * wgt; sw += wgt;
            }
            if (sw <= 0) return null;
            double R = sr / sw, G = sg / sw, B = sbl / sw;
            // поднимаем до заметной яркости — акцент должен светиться, а не сливаться
            var top = Math.Max(R, Math.Max(G, B));
            if (top < 0.01) return null;
            var k = 0.92 / top;
            return Color.FromRgb((byte)Math.Min(255, R * k * 255), (byte)Math.Min(255, G * k * 255), (byte)Math.Min(255, B * k * 255));
        }
        catch { return null; }
    }
}
