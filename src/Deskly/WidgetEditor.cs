using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Deskly;

/// Настройки виджета (по шестерёнке): вид, шрифт, фон и его цвет, плотность, свечение и цвет,
/// размер. Всё применяется сразу — виджет на столе меняется на глазах.
public sealed class WidgetEditor : Window
{
    readonly string kind;
    string? currentId;

    static readonly Dictionary<string, WidgetEditor> open = new();

    /// Одно окно на вид виджета: повторный вызов — поднять его и переключить на нужный виджет
    public static void Open(Window? owner, string kind, string? id = null)
    {
        if (open.TryGetValue(kind, out var existing))
        {
            if (id != null) existing.currentId = id;
            existing.Render();
            if (existing.WindowState == WindowState.Minimized) existing.WindowState = WindowState.Normal;
            existing.Activate();
            return;
        }
        var w = new WidgetEditor(kind) { currentId = id };
        if (owner != null) w.Owner = owner;
        else { w.WindowStartupLocation = WindowStartupLocation.CenterScreen; w.ShowInTaskbar = true; }   // без владельца — видно в панели задач
        open[kind] = w;
        w.Closed += (_, _) => open.Remove(kind);
        w.Render();
        w.Show(); w.Activate();
    }

    WidgetEditor(string kind)
    {
        this.kind = kind;
        Title = "Настройки виджета — " + WidgetManager.Title(kind);
        Width = 460; SizeToContent = SizeToContent.Height; MaxHeight = SystemParameters.WorkArea.Height - 40;
        ResizeMode = ResizeMode.NoResize; Background = Ui.Background; ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Ui.DarkTitleBar(this);
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    Settings S => Home.Shared.Settings;

    void Render()
    {
        var list = S.Widgets.Where(w => w.Kind == kind).ToList();
        var p = new StackPanel { Margin = new Thickness(24, 20, 24, 24) };
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
        var t = new StackPanel { Orientation = Orientation.Horizontal };
        t.Children.Add(Ui.Icon(WidgetManager.Glyph(kind), 18, Ui.Coral));
        var tl = Ui.Label(WidgetManager.Title(kind), 22, FontWeights.Bold); tl.Margin = new Thickness(10, 0, 0, 0); t.Children.Add(tl);
        head.Children.Add(t);
        p.Children.Add(head);

        if (list.Count == 0)
        {
            p.Children.Add(Ui.Wrap("Этого виджета ещё нет на рабочем столе.", 13));
            var add = Ui.Pill("Добавить на рабочий стол", () => { WidgetManager.Add(kind); Render(); }, true, "\uE710", 38);
            add.HorizontalAlignment = HorizontalAlignment.Left; add.Margin = new Thickness(0, 14, 0, 0);
            p.Children.Add(add);
            Content = new ScrollViewer { Content = p, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            return;
        }
        var cfg = list.FirstOrDefault(w => w.Id == currentId) ?? list[0];
        currentId = cfg.Id;

        // несколько одинаковых виджетов — переключатель
        if (list.Count > 1)
        {
            var chips = new WrapPanel { Margin = new Thickness(0, 0, 0, 16) };
            for (int i = 0; i < list.Count; i++)
            {
                var c = list[i]; var sel = c.Id == cfg.Id;
                var b = new Border
                {
                    Height = 30, Padding = new Thickness(14, 0, 14, 0), CornerRadius = new CornerRadius(15), Margin = new Thickness(0, 0, 8, 8),
                    Background = sel ? Ui.Coral : Ui.Fill, Child = Ui.Label($"{WidgetManager.Title(kind)} {i + 1}", 12.5, FontWeights.SemiBold, sel ? Brushes.White : Ui.Text),
                };
                chips.Children.Add(Ui.Plain(b, () => { currentId = c.Id; Render(); }));
            }
            p.Children.Add(chips);
        }

        void Apply(bool rerender = false) { WidgetManager.Refresh(cfg); if (rerender) Render(); }

        UIElement Line(string label, UIElement right)
        {
            var d = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
            if (right is FrameworkElement fe) fe.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(right, Dock.Right); d.Children.Add(right);
            d.Children.Add(Ui.Label(label, 13.5, FontWeights.Medium));
            return d;
        }
        UIElement Section(string caption)
        {
            var c = Ui.Caps(caption); c.Margin = new Thickness(0, 10, 0, 12);
            return c;
        }

        // готовые стили в один клик
        p.Children.Add(Section("Готовые стили"));
        var presets = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        void Preset(string title, Action<WidgetConfig> set)
        {
            var b = new Border { Height = 32, Padding = new Thickness(14, 0, 14, 0), CornerRadius = new CornerRadius(16), Margin = new Thickness(0, 0, 8, 8),
                Background = Ui.Fill, BorderBrush = Ui.Border, BorderThickness = new Thickness(1), Child = Ui.Label(title, 12.5, FontWeights.SemiBold) };
            presets.Children.Add(Ui.Plain(b, () => { set(cfg); cfg.BgColor = -1; Apply(true); }));
        }
        Preset("Адаптивный", c => { c.Theme = "auto"; c.Font = "regular"; c.Opacity = 0.55; c.Glow = false; c.Corners = "round"; c.Accent = -1; });
        Preset("Минимал", c => { c.Theme = "clear"; c.Font = "light"; c.Glow = false; c.Corners = "round"; });
        Preset("Стекло", c => { c.Theme = "glass"; c.Font = "regular"; c.Opacity = 0.6; c.Glow = true; c.Corners = "round"; });
        Preset("Неон", c => { c.Theme = "neon"; c.Font = "mono"; c.Opacity = 0.85; c.Corners = "soft"; });
        Preset("Пастель", c => { c.Theme = "light"; c.Font = "bold"; c.Opacity = 0.8; c.Glow = false; c.Corners = "round"; });
        Preset("Журнал", c => { c.Theme = "clear"; c.Font = "bold"; c.Glow = false; c.Scale = Math.Max(c.Scale, 1.3); });
        p.Children.Add(presets);

        // вид и размер — раздел есть всегда
        p.Children.Add(Section("Вид и размер"));
        var styles = WidgetManager.Styles(kind);
        if (styles.Count > 0)
        {
            p.Children.Add(Line("Стиль", Ui.Dropdown(styles.Select(x => (x.Value.ToString(), x.Title)).ToList(), cfg.Style.ToString(), v => { cfg.Style = int.Parse(v); Apply(true); }, 200)));
            if (kind == "clock" && cfg.Style is 0 or 3) p.Children.Add(Line("Секунды", Ui.Switch(cfg.Seconds, v => { cfg.Seconds = v; Apply(true); })));
        }
        p.Children.Add(Line("Шрифт", Ui.Dropdown(new List<(string, string)> { ("light", "Тонкий"), ("regular", "Обычный"), ("bold", "Жирный"), ("mono", "Моноширинный") },
            cfg.Font, v => { cfg.Font = v; Apply(); }, 200)));

        // размер — плавно
        var sizeLbl = Ui.Label($"Размер · {Math.Round(cfg.Scale * 100)}%", 13.5, FontWeights.Medium);
        var size = Ui.BrightnessBar((cfg.Scale - 0.6) / 1.4 * 100, Palette.Coral,
            v => { cfg.Scale = Math.Round(0.6 + v / 100.0 * 1.4, 2); Apply(); }, 8,
            v => sizeLbl.Text = $"Размер · {Math.Round((0.6 + v / 100.0 * 1.4) * 100)}%");
        size.Width = 200;
        p.Children.Add(Row(sizeLbl, size));

        // фон
        p.Children.Add(Section("Фон"));
        p.Children.Add(Line("Фон", Ui.Dropdown(new List<(string, string)>
        {
            ("auto", "Адаптивный (по обоям)"), ("dark", "Тёмный"), ("light", "Светлый"), ("glass", "Стекло"), ("tint", "В тон акцента"), ("neon", "Чёрный с неоновой рамкой"), ("clear", "Без фона"),
        }, cfg.Theme, v => { cfg.Theme = v; Apply(true); }, 200)));
        if (cfg.Theme != "clear")
        {
            var opLbl = Ui.Label($"Плотность фона · {Math.Round(cfg.Opacity * 100)}%", 13.5, FontWeights.Medium);
            var op = Ui.BrightnessBar(cfg.Opacity * 100, Palette.Coral, v => { cfg.Opacity = Math.Clamp(v, 0, 100) / 100.0; Apply(); }, 8,
                v => opLbl.Text = $"Плотность фона · {v}%");
            op.Width = 200;
            p.Children.Add(Row(opLbl, op));
            if (cfg.Theme is not ("tint" or "auto"))
            {
                var bgLbl = Ui.Label("Свой цвет фона", 13.5, FontWeights.Medium);
                p.Children.Add(Row(bgLbl, Ui.Switch(cfg.BgColor >= 0, v => { cfg.BgColor = v ? 0x1E1B2E : -1; Apply(true); })));
                if (cfg.BgColor >= 0)
                    p.Children.Add(ColorPicker(cfg.BgColor, false, false, c => { cfg.BgColor = c; Apply(); }));
            }
        }

        // свечение и цвет акцента
        p.Children.Add(Section("Цвет и свечение"));
        if (cfg.Theme is not ("neon" or "clear"))
            p.Children.Add(Line("Свечение", Ui.Switch(cfg.Glow, v => { cfg.Glow = v; Apply(); })));
        p.Children.Add(Ui.Wrap("Цвет акцента — для цифр, полосок и свечения. «По обоям» подстраивается под картинку рабочего стола.", 12));
        p.Children.Add(Ui.Spacer(10));
        p.Children.Add(ColorPicker(cfg.Accent, true, cfg.Accent < 0, c => { cfg.Accent = c; Apply(); }));

        // внизу
        var bottom = new DockPanel { Margin = new Thickness(0, 24, 0, 0) };
        var done = Ui.Pill("Готово", Close, true, null, 36); DockPanel.SetDock(done, Dock.Right); bottom.Children.Add(done);
        var rm = Ui.Pill("Убрать с рабочего стола", () => { WidgetManager.Remove(cfg.Id); currentId = null; Render(); }, false, "\uE74D", 36);
        rm.HorizontalAlignment = HorizontalAlignment.Left; bottom.Children.Add(rm);
        p.Children.Add(bottom);

        Content = new ScrollViewer { Content = p, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    static UIElement Row(UIElement left, FrameworkElement right)
    {
        var d = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
        right.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(right, Dock.Right); d.Children.Add(right);
        d.Children.Add(left);
        return d;
    }

    static readonly int[] Palette12 =
        { 0xFF6B4A, 0xFF4FA3, 0xFF453A, 0xFF9F0A, 0xFFD60A, 0x30D158, 0x2EF2A0, 0x5AC8FA, 0x2F7BFF, 0x8B5CF6, 0xFFFFFF, 0x1C1C1E };

    /// Выбор цвета: «из обоев» (если можно), готовые цвета, любимые, HEX и спектр
    static UIElement ColorPicker(int current, bool wallpaper, bool isWallpaper, Action<int> set)
    {
        var box = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        var dots = new WrapPanel();
        void Dot(Color c, bool sel, string tip, Action act, string? glyph = null)
        {
            var g = new Grid { Width = 30, Height = 30, Margin = new Thickness(0, 0, 8, 8) };
            g.Children.Add(new Ellipse { Fill = new SolidColorBrush(c), Stroke = sel ? Brushes.White : Ui.Border, StrokeThickness = sel ? 2.5 : 1 });
            if (glyph != null) g.Children.Add(Ui.Icon(glyph, 12, Brushes.White));
            dots.Children.Add(Ui.Plain(g, act, tip));
        }
        if (wallpaper) Dot(Wallpaper.Accent, isWallpaper, "По обоям", () => set(-1), "\uE91B");
        var all = Palette12.Concat(Home.Shared.Settings.FavoriteColors).Distinct();
        foreach (var rgb in all) Dot(Palette.FromRgb(rgb), !isWallpaper && current == rgb, "#" + rgb.ToString("X6"), () => set(rgb));
        box.Children.Add(dots);

        // свой цвет: HEX и спектр
        var row = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
        var cur = current >= 0 ? current : Palette.ToRgb(Wallpaper.Accent);
        var swatch = new Border { Width = 36, Height = 36, CornerRadius = new CornerRadius(10), Background = new SolidColorBrush(Palette.FromRgb(cur)), BorderBrush = Ui.Border, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 10, 0) };
        DockPanel.SetDock(swatch, Dock.Left); row.Children.Add(swatch);
        var (hexBox, hex) = Ui.Input("#RRGGBB", "#" + cur.ToString("X6"));
        hexBox.Width = 130; hexBox.Padding = new Thickness(10, 6, 10, 6);
        var initial = hex.Text;
        void ApplyHex()
        {
            if (hex.Text == initial) return;   // просто зашли в поле и вышли — «По обоям» не сбрасываем
            var tx = hex.Text.Trim().TrimStart('#');
            if (tx.Length == 3) tx = string.Concat(tx.Select(ch => $"{ch}{ch}"));
            if (tx.Length == 6 && int.TryParse(tx, System.Globalization.NumberStyles.HexNumber, null, out var v))
            { swatch.Background = new SolidColorBrush(Palette.FromRgb(v)); set(v); }
        }
        hex.KeyDown += (_, e) => { if (e.Key == Key.Enter) ApplyHex(); };
        hex.LostFocus += (_, _) => ApplyHex();
        DockPanel.SetDock(hexBox, Dock.Left); row.Children.Add(hexBox);
        box.Children.Add(row);
        var spec = Ui.Spectrum(true, c => { var v = Palette.ToRgb(c); hex.Text = "#" + v.ToString("X6"); swatch.Background = new SolidColorBrush(c); set(v); }, null, 26, false, Ui.HuePosition(Palette.FromRgb(cur)));
        ((FrameworkElement)spec).Margin = new Thickness(0, 10, 0, 0);
        box.Children.Add(spec);
        return box;
    }
}

/// Сетка на рабочем столе: видна, пока расставляете виджеты. Сквозь неё можно кликать.
public sealed class GridOverlay : Window
{
    public GridOverlay()
    {
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
        ShowInTaskbar = false; ShowActivated = false; Topmost = false; ResizeMode = ResizeMode.NoResize;
        // на всех мониторах сразу
        Left = SystemParameters.VirtualScreenLeft; Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth; Height = SystemParameters.VirtualScreenHeight;
        IsHitTestVisible = false;
        SourceInitialized += (_, _) =>
        {
            // сквозь окно идут все клики: WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE
            var h = new WindowInteropHelper(this).Handle;
            SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x20 | 0x80000 | 0x80 | 0x08000000);
        };
        Draw();
    }

    public void Draw()
    {
        var g = Math.Max(10, Home.Shared.Settings.GridSize);
        var canvas = new Canvas { Width = Width, Height = Height };
        var line = new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF));
        var major = new SolidColorBrush(Color.FromArgb(0x55, Palette.Coral.R, Palette.Coral.G, Palette.Coral.B));
        int i = 0;
        for (double x = 0; x <= Width; x += g, i++)
            canvas.Children.Add(new Line { X1 = x, Y1 = 0, X2 = x, Y2 = Height, Stroke = i % 5 == 0 ? major : line, StrokeThickness = i % 5 == 0 ? 1 : 0.6 });
        i = 0;
        for (double y = 0; y <= Height; y += g, i++)
            canvas.Children.Add(new Line { X1 = 0, Y1 = y, X2 = Width, Y2 = y, Stroke = i % 5 == 0 ? major : line, StrokeThickness = i % 5 == 0 ? 1 : 0.6 });
        Content = canvas;
    }

    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);
}

/// Режим «Расставить на столе»: сетка, окно Deskly свёрнуто, сверху — подсказка и «Готово»
public sealed class ArrangeBar : Window
{
    public ArrangeBar(Action done)
    {
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
        ShowInTaskbar = false; Topmost = true; ResizeMode = ResizeMode.NoResize; SizeToContent = SizeToContent.WidthAndHeight;
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(Ui.Icon("\uE8A9", 16, Ui.Coral));
        var t = Ui.Label("Перетаскивайте виджеты — они прилипают к сетке. Правый клик — настроить.", 13.5, FontWeights.Medium);
        t.Margin = new Thickness(12, 0, 18, 0); row.Children.Add(t);
        row.Children.Add(Ui.Pill("Готово", done, true, null, 34));
        Content = new Border
        {
            Child = row, Padding = new Thickness(18, 10, 12, 10), CornerRadius = new CornerRadius(24), Margin = new Thickness(20),
            Background = new SolidColorBrush(Color.FromArgb(0xF0, 0x16, 0x16, 0x18)), BorderBrush = Ui.Border, BorderThickness = new Thickness(1),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, Opacity = 0.5, ShadowDepth = 4 },
        };
        Loaded += (_, _) =>
        {
            var wa = SystemParameters.WorkArea;
            Left = wa.Left + (wa.Width - ActualWidth) / 2; Top = wa.Top + 8;
        };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) done(); };
    }
}
