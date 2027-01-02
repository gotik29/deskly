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
            // пока тянем — на рабочем столе видна сетка
            WidgetManager.ShowGrid(true);
            try { DragMove(); } catch { }
            Snap();
            WidgetManager.ShowGrid(false);
            WidgetManager.FocusBar();   // в режиме «Расставить» Esc/«Готово» снова работают
            if (Config.Theme == "auto") Render();   // новое место — новый цвет под виджетом
        };
        MouseRightButtonUp += (_, e) => { Menu(); e.Handled = true; };
        Loaded += (_, _) => SendToBottom();
        Activated += (_, _) => SendToBottom();
        // изменения дома нужны только виджетам, которые его показывают
        if (WantsHome) home.Changed += QueueRender;
        Wallpaper.Changed += QueueRender;
        Closed += (_, _) => { if (WantsHome) home.Changed -= QueueRender; Wallpaper.Changed -= QueueRender; OnClosedWidget(); };
    }

    protected virtual void OnClosedWidget() { }

    /// Перерисовываться при изменениях Умного дома и лампы
    protected virtual bool WantsHome => false;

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
            // сетка — от левого верхнего угла всех мониторов, как рисуется на столе
            double ox = SystemParameters.VirtualScreenLeft, oy = SystemParameters.VirtualScreenTop;
            var g = s.GridSize;
            Left = Math.Round((Left - ox) / g) * g + ox;
            Top = Math.Round((Top - oy) / g) * g + oy;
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
    /// Адаптивный фон: что на обоях под виджетом (обновляется при каждой перерисовке и после перетаскивания)
    (Color Avg, double Luma, Color Vivid)? under;
    protected Color Accent => Config.Accent >= 0 ? Palette.FromRgb(Config.Accent) : Config.Theme == "auto" && under is { } u ? u.Vivid : Wallpaper.Accent;
    protected bool Light => Config.Theme == "light" || Config.Theme == "auto" && under is { Luma: > 0.58 };
    /// Шрифт виджета: тонкий, обычный, жирный, моноширинный
    protected FontFamily WFont => Config.Font switch
    {
        "light" => new FontFamily("Segoe UI Variable Display Light, Segoe UI Light, Segoe UI"),
        "bold" => new FontFamily("Segoe UI Variable Display Semibold, Segoe UI Semibold, Segoe UI"),
        "mono" => new FontFamily("Cascadia Mono, Consolas, Courier New"),
        _ => Ui.Font,
    };
    double Radius => Config.Corners switch { "soft" => 14, "square" => 4, _ => 24 };
    protected Brush Fore => Light ? new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1E)) : Brushes.White;
    protected Brush Dim => Light ? new SolidColorBrush(Color.FromArgb(0x99, 0x1C, 0x1C, 0x1E)) : new SolidColorBrush(Color.FromArgb(0xA6, 0xFF, 0xFF, 0xFF));
    protected Brush Track => Light ? new SolidColorBrush(Color.FromArgb(0x1A, 0, 0, 0)) : new SolidColorBrush(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF));

    protected TextBlock Text(string s, double size, FontWeight? w = null, Brush? color = null) => new()
    {
        Text = s, FontSize = size, FontWeight = Config.Font == "bold" && (w ?? FontWeights.Normal).ToOpenTypeWeight() < 600 ? FontWeights.SemiBold : w ?? FontWeights.Normal,
        Foreground = color ?? Fore, FontFamily = WFont,
        TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
    };

    protected abstract UIElement Build();

    Border? frameCache;
    string? lookKey;

    public void Render()
    {
        if (Config.Theme == "auto")
            under = Wallpaper.Under(new Rect(Left, Top, Math.Max(ActualWidth, 200), Math.Max(ActualHeight, 120)));
        UIElement content;
        try { content = Build(); }
        catch (Exception e) { App.Trace($"виджет {Config.Kind}: {e.Message}"); content = Text("Не получилось показать", 12, null, Dim); }
        var ac = Accent;
        // оформление не менялось — меняем только содержимое, свечение и фон не пересоздаём
        var key = $"{Config.Theme}|{Config.Opacity}|{Config.Glow}|{Config.Corners}|{Config.Scale}|{ac}|{Config.BgColor}|{Light}";
        if (key == lookKey && frameCache != null)
        {
            if (Config.Theme == "clear")
                content.Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = Colors.Black, BlurRadius = 10, ShadowDepth = 1, Opacity = 0.7 };
            frameCache.Child = content;
            return;
        }
        lookKey = key;
        var a = Config.Opacity;
        // свой цвет фона: тёмный, светлый, стекло и неон берут его вместо своего
        Color? own = Config.BgColor >= 0 ? Palette.FromRgb(Config.BgColor) : null;
        Brush bg = own is { } oc && Config.Theme != "clear" && Config.Theme != "tint"
            ? (Config.Theme == "glass"
                ? new LinearGradientBrush(Color.FromArgb((byte)(a * 200), oc.R, oc.G, oc.B), Color.FromArgb((byte)(a * 110), (byte)(oc.R * 0.5), (byte)(oc.G * 0.5), (byte)(oc.B * 0.5)), 90)
                : new SolidColorBrush(Color.FromArgb((byte)(a * 255), oc.R, oc.G, oc.B)))
            : Config.Theme switch
        {
            "light" => new SolidColorBrush(Color.FromArgb((byte)(a * 255), 0xF5, 0xF5, 0xF7)),
            // почти прозрачный, но не нулевой — иначе мышь «проваливается» сквозь виджет
            "clear" => new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)),
            // стекло: светлый блик сверху, темнее книзу — как матовое стекло на обоях
            "glass" => new LinearGradientBrush(
                Color.FromArgb((byte)(a * 110), 0xFF, 0xFF, 0xFF), Color.FromArgb((byte)(a * 70), 0x20, 0x20, 0x28), 90),
            // адаптивный: под светлыми обоями — светлое стекло, под тёмными — тёмное; оттенок — из обоев под виджетом
            "auto" => under is { } uu
                ? (uu.Luma > 0.58
                    ? new SolidColorBrush(Color.FromArgb((byte)(a * 150), (byte)Math.Min(255, uu.Avg.R + 40), (byte)Math.Min(255, uu.Avg.G + 40), (byte)Math.Min(255, uu.Avg.B + 40)))
                    : new SolidColorBrush(Color.FromArgb((byte)(a * 170), (byte)(uu.Avg.R * 0.45), (byte)(uu.Avg.G * 0.45), (byte)(uu.Avg.B * 0.45))))
                : new SolidColorBrush(Color.FromArgb((byte)(a * 255), 0x12, 0x12, 0x14)),
            // в тон акцента: тёмная версия цвета обоев
            "tint" => new SolidColorBrush(Color.FromArgb((byte)(a * 255), (byte)(ac.R * 0.28), (byte)(ac.G * 0.28), (byte)(ac.B * 0.28))),
            // неон: почти чёрный, яркая рамка и сильное свечение
            "neon" => new SolidColorBrush(Color.FromArgb((byte)(a * 255), 0x07, 0x07, 0x0A)),
            _ => new SolidColorBrush(Color.FromArgb((byte)(a * 255), 0x12, 0x12, 0x14)),
        };
        // свечение — отдельным слоем под содержимым: изменения внутри (часы, диаграмма) не пересчитывают размытие
        var neon = Config.Theme == "neon";
        var glow = new Border { CornerRadius = new CornerRadius(Radius), Background = bg, IsHitTestVisible = false };
        if ((Config.Glow || neon) && Config.Theme != "clear")
        {
            glow.Effect = new System.Windows.Media.Effects.DropShadowEffect
            {
                Color = ac, BlurRadius = neon ? 42 : 30, ShadowDepth = 0, Opacity = neon ? 0.9 : 0.55, RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance,
            };
            // размытие считаем один раз и храним картинкой — при смене содержимого оно не пересчитывается
            glow.CacheMode = new BitmapCache();
        }
        Brush border = Config.Theme switch
        {
            "clear" => Brushes.Transparent,
            "neon" => new SolidColorBrush(ac),
            "glass" => new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF)),
            _ => new SolidColorBrush(Config.Glow ? Color.FromArgb(0x66, ac.R, ac.G, ac.B) : Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)),
        };
        var frame = new Border
        {
            Child = content, CornerRadius = new CornerRadius(Radius), Padding = new Thickness(18), Background = Config.Theme == "clear" ? bg : Brushes.Transparent,
            BorderBrush = border, BorderThickness = new Thickness(neon ? 2 : 1),
        };
        // у «прозрачного» — мягкая тень у текста, чтобы он читался на обоях
        if (Config.Theme == "clear")
            content.Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = Colors.Black, BlurRadius = 10, ShadowDepth = 1, Opacity = 0.7 };
        frameCache = frame;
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
        Add("\uE713", "Настроить этот виджет", () => WidgetEditor.Open(null, Config.Kind, Config.Id));
        Add("\uE8A9", "Расставить на столе", () => { if (System.Windows.Application.Current.MainWindow is Window mw) WidgetManager.Arrange(mw); else App.Current.ShowWidgets(); });
        Add("\uE80F", "Все виджеты…", () => App.Current.ShowWidgets());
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

    public static readonly string[] Kinds = { "home", "clock", "music", "system", "fans", "battery", "rgb" };

    public static string Title(string kind) => kind switch
    {
        "home" => "Умный дом", "clock" => "Часы", "music" => "Сейчас играет", "battery" => "Заряд устройств", "rgb" => "Подсветка ПК",
        "system" => "Компьютер", "fans" => "Вентиляторы", _ => kind,
    };

    public static string Describe(string kind) => kind switch
    {
        "home" => "Кольца устройств Умного дома, температура в доме и «Один цвет».",
        "clock" => "Красивое время и дата: крупные цифры, строгие или стрелки.",
        "music" => "Что играет сейчас (любой плеер), обложка, кнопки и живая диаграмма звука.",
        "battery" => "Сколько заряда осталось у беспроводных наушников, мыши, клавиатуры, геймпада.",
        "rgb" => "Подсветка вентиляторов и комплектующих через OpenRGB: цвет, как лампа, цвета экрана.",
        "system" => "Нагрузка процессора, видеокарты и памяти, температуры и сеть: кольца, полоски, график или строка.",
        "fans" => "Обороты вентиляторов и управление скоростью: тихо, баланс, максимум или авто.",
        _ => "",
    };

    public static string Glyph(string kind) => kind switch
    {
        "home" => "\uE80F", "clock" => "\uE823", "music" => "\uE8D6", "battery" => "\uE83F", "rgb" => "\uE790",
        "system" => "\uE9D9", "fans" => "\uE9F3", _ => "\uE74C",
    };

    public static List<(int Value, string Title)> Styles(string kind) => kind switch
    {
        "clock" => new() { (0, "Крупные цифры"), (1, "Строгие"), (2, "Стрелки"), (3, "Неоновые цифры"), (4, "День недели"), (5, "Одной строкой"), (6, "Типографика"), (7, "Карточка даты") },
        "music" => new() { (0, "Полный"), (1, "Только диаграмма"), (2, "Мини-строка"), (3, "Крупная обложка") },
        "system" => new() { (0, "Кольца"), (1, "Полоски"), (2, "График"), (3, "Строка") },
        "fans" => new() { (0, "С режимами"), (1, "Компактный") },
        "battery" => new() { (0, "Список"), (1, "Кольца") },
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
                "system" => new SystemWidget(cfg),
                "fans" => new FansWidget(cfg),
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

    static GridOverlay? grid;
    static ArrangeBar? bar;
    static bool arranging;

    /// Сетка на рабочем столе: при перетаскивании виджета и в режиме «Расставить»
    public static void ShowGrid(bool show)
    {
        if (!show && arranging) return;
        if (show && S.SnapToGrid)
        {
            grid ??= new GridOverlay();
            grid.Draw();
            grid.Show();
        }
        else { grid?.Close(); grid = null; }
    }

    public static void FocusBar() { if (arranging) bar?.Activate(); }

    /// Режим «Расставить на столе»: окно Deskly сворачивается, видна сетка, сверху — «Готово»
    public static void Arrange(Window main)
    {
        if (arranging) return;
        arranging = true;
        S.WidgetsHidden = false; S.Save(); Apply();
        main.WindowState = WindowState.Minimized;
        var prev = S.SnapToGrid;
        S.SnapToGrid = true;
        grid ??= new GridOverlay(); grid.Draw(); grid.Show();
        void Done()
        {
            arranging = false;
            S.SnapToGrid = prev; S.Save();
            bar?.Close(); bar = null;
            ShowGrid(false);
            main.WindowState = WindowState.Normal; main.Activate();
        }
        bar = new ArrangeBar(Done);
        bar.Show(); bar.Activate();
    }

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
            accent = null; image = null;
            System.Windows.Application.Current?.Dispatcher.InvokeAsync(() => Changed?.Invoke());
        };
    }

    public static Color Accent => accent ??= Compute() ?? Palette.Coral;

    static (byte[] Px, int W, int H)? image;

    /// Обои уменьшенной картинкой — для адаптивных виджетов (что под виджетом)
    static (byte[] Px, int W, int H)? Image()
    {
        if (image != null) return image;
        try
        {
            var sb = new System.Text.StringBuilder(520);
            if (!SystemParametersInfo(0x0073, 520, sb, 0) || !File.Exists(sb.ToString())) return null;
            var img = new BitmapImage();
            img.BeginInit(); img.UriSource = new Uri(sb.ToString()); img.DecodePixelWidth = 192; img.CacheOption = BitmapCacheOption.OnLoad; img.EndInit();
            var bmp = new FormatConvertedBitmap(img, PixelFormats.Bgra32, null, 0);
            var px = new byte[bmp.PixelWidth * bmp.PixelHeight * 4];
            bmp.CopyPixels(px, bmp.PixelWidth * 4, 0);
            image = (px, bmp.PixelWidth, bmp.PixelHeight);
        }
        catch { image = null; }
        return image;
    }

    /// Средний цвет и яркость обоев под прямоугольником экрана (обои считаем «заполнить», как по умолчанию в Windows)
    public static (Color Avg, double Luma, Color Vivid)? Under(Rect r)
    {
        if (Image() is not { } im) return null;
        double sw = SystemParameters.PrimaryScreenWidth, sh = SystemParameters.PrimaryScreenHeight;
        var scale = Math.Max(sw / im.W, sh / im.H);
        double ox = (sw - im.W * scale) / 2, oy = (sh - im.H * scale) / 2;
        int x0 = (int)Math.Clamp((r.Left - ox) / scale, 0, im.W - 1), x1 = (int)Math.Clamp((r.Right - ox) / scale, 0, im.W - 1);
        int y0 = (int)Math.Clamp((r.Top - oy) / scale, 0, im.H - 1), y1 = (int)Math.Clamp((r.Bottom - oy) / scale, 0, im.H - 1);
        double R = 0, G = 0, B = 0, n = 0, vr = 0, vg = 0, vb = 0, vw = 0;
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                int i = (y * im.W + x) * 4;
                double b = im.Px[i] / 255.0, g = im.Px[i + 1] / 255.0, rr = im.Px[i + 2] / 255.0;
                R += rr; G += g; B += b; n++;
                double mx = Math.Max(rr, Math.Max(g, b)), mn = Math.Min(rr, Math.Min(g, b));
                var w = 0.02 + (mx - mn) * mx * 4; vr += rr * w; vg += g * w; vb += b * w; vw += w;
            }
        if (n == 0) return null;
        R /= n; G /= n; B /= n;
        var luma = 0.2126 * R + 0.7152 * G + 0.0722 * B;
        var top = Math.Max(vr, Math.Max(vg, vb)) / vw;
        var k = top > 0.01 ? 0.92 / top : 1;
        var vivid = Color.FromRgb((byte)Math.Min(255, vr / vw * k * 255), (byte)Math.Min(255, vg / vw * k * 255), (byte)Math.Min(255, vb / vw * k * 255));
        return (Color.FromRgb((byte)(R * 255), (byte)(G * 255), (byte)(B * 255)), luma, vivid);
    }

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
