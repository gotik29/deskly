using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Deskly;

/// Редактор подсветки: схема корпуса с вентиляторами (сверху, спереди, сбоку…), на которой видно,
/// как светится каждый. Можно раскрасить каждый вентилятор, выбрать эффект и направление по корпусу,
/// привязать вентиляторы к светодиодам OpenRGB и «мигнуть», чтобы найти нужный.
public sealed class LightEditor : Window
{
    static LightEditor? open;

    public static void Open(Window? owner)
    {
        if (open != null) { if (open.WindowState == WindowState.Minimized) open.WindowState = WindowState.Normal; open.Activate(); return; }
        var w = new LightEditor();
        if (owner != null) w.Owner = owner; else { w.WindowStartupLocation = WindowStartupLocation.CenterScreen; w.ShowInTaskbar = true; }
        open = w;
        w.Show(); w.Activate();
    }

    Settings S => Home.Shared.Settings;
    Rgb R => Rgb.Shared;

    // схема корпуса: логический размер, масштабируется под окно
    const double CW = 640, CH = 540;
    const double X0 = 46, Y0 = 34, X1 = 594, Y1 = 506;   // стенки корпуса
    readonly Canvas canvas = new() { Width = CW, Height = CH };
    readonly ContentControl side = new();
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    readonly DateTime t0 = DateTime.Now;

    /// Выбранные вентиляторы: (группа, номер)
    readonly List<(RgbGroup G, int F)> sel = new();
    RgbGroup? focus;   // группа, чьё подключение показываем

    sealed class FanView { public RgbGroup G = null!; public int Gi, F, N; public Ellipse[] Dots = Array.Empty<Ellipse>(); public Ellipse Glow = null!; public Ellipse Ring = null!; }
    readonly List<FanView> fans = new();

    LightEditor()
    {
        Title = "Редактор подсветки";
        Width = 1180; Height = 780; MinWidth = 980; MinHeight = 640;
        Background = Ui.Background; ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Ui.DarkTitleBar(this);
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };

        var grid = new Grid { Margin = new Thickness(24) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(420) });

        var left = new DockPanel { Margin = new Thickness(0, 0, 20, 0) };
        var head = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
        head.Children.Add(Ui.Label("Редактор подсветки", 24, FontWeights.Bold));
        head.Children.Add(Ui.Label("Нажмите на вентилятор, чтобы выбрать его; Ctrl — несколько. Двойной клик — мигнуть им в корпусе.", 12.5, null, Ui.Secondary));
        DockPanel.SetDock(head, Dock.Top); left.Children.Add(head);
        var caseBox = Ui.CardBox(new Viewbox { Child = canvas, Stretch = Stretch.Uniform }, 14, 22);
        left.Children.Add(caseBox);
        grid.Children.Add(left);

        var scroll = new ScrollViewer { Content = side, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Grid.SetColumn(scroll, 1); grid.Children.Add(scroll);
        Content = grid;

        R.Changed += OnRgb;
        timer.Tick += (_, _) => Animate();
        timer.Start();
        Closed += (_, _) => { timer.Stop(); R.Changed -= OnRgb; open = null; };

        focus = S.RgbGroups.FirstOrDefault();
        BuildCase();
        Render();
    }

    void OnRgb() { BuildCase(); Render(); }

    // MARK: схема корпуса

    void BuildCase()
    {
        canvas.Children.Clear();
        fans.Clear();
        // корпус и стекло
        var body = new Rectangle { Width = X1 - X0, Height = Y1 - Y0, RadiusX = 26, RadiusY = 26, Fill = new SolidColorBrush(Color.FromRgb(0x14, 0x14, 0x15)), Stroke = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)), StrokeThickness = 2 };
        Canvas.SetLeft(body, X0); Canvas.SetTop(body, Y0); canvas.Children.Add(body);
        var glass = new Rectangle { Width = X1 - X0 - 150, Height = Y1 - Y0 - 150, RadiusX = 16, RadiusY = 16, Fill = new SolidColorBrush(Color.FromArgb(0x0A, 0xFF, 0xFF, 0xFF)), Stroke = new SolidColorBrush(Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF)), StrokeThickness = 1 };
        Canvas.SetLeft(glass, X0 + 75); Canvas.SetTop(glass, Y0 + 75); canvas.Children.Add(glass);
        // подписи сторон
        void Caption(string text, double x, double y, double angle = 0)
        {
            var c = Ui.Caps(text, 10, Ui.Secondary);
            c.RenderTransform = new RotateTransform(angle);
            Canvas.SetLeft(c, x); Canvas.SetTop(c, y); canvas.Children.Add(c);
        }
        Caption("ПЕРЕД", CW - 22, CH / 2 - 20, 90);
        Caption("ЗАД", 20, CH / 2 + 12, -90);
        Caption("ВЕРХ", CW / 2 - 14, 10);
        // плата — ориентир внутри корпуса
        var board = new Rectangle { Width = 150, Height = 190, RadiusX = 8, RadiusY = 8, Fill = new SolidColorBrush(Color.FromArgb(0x10, 0xFF, 0xFF, 0xFF)) };
        Canvas.SetLeft(board, X0 + 90); Canvas.SetTop(board, Y0 + 100); canvas.Children.Add(board);

        if (S.RgbGroups.All(g => g.Fans == 0))
        {
            var hint = Ui.Wrap("Добавьте вентиляторы справа в разделе «Корпус» — например, 3 сверху, 3 спереди и 2 сбоку.", 15, Ui.Secondary);
            hint.Width = 320; hint.TextAlignment = TextAlignment.Center;
            Canvas.SetLeft(hint, CW / 2 - 160); Canvas.SetTop(hint, CH / 2 - 24); canvas.Children.Add(hint);
            return;
        }

        var groups = S.RgbGroups;
        for (int gi = 0; gi < groups.Count; gi++)
        {
            var g = groups[gi];
            for (int f = 0; f < g.Fans; f++) AddFan(g, gi, f);
        }
    }

    void AddFan(RgbGroup g, int gi, int f)
    {
        var (nx, ny) = Rgb.FanCenter(g.Place, f, g.Fans);
        var cx = X0 + nx * (X1 - X0); var cy = Y0 + ny * (Y1 - Y0);
        var r = g.Place == "side" ? 46.0 : 36.0;
        var mapped = R.FanLeds(g, f);
        var n = Math.Clamp(mapped?.Count ?? 12, 4, 40);

        var v = new FanView { G = g, Gi = gi, F = f, N = n };
        // мягкое свечение вокруг — цветом вентилятора
        v.Glow = new Ellipse { Width = r * 3.2, Height = r * 3.2, IsHitTestVisible = false, Opacity = 0.55,
            Fill = new RadialGradientBrush(Colors.Transparent, Colors.Transparent) };   // цвета меняем на месте, без новых кистей
        Canvas.SetLeft(v.Glow, cx - r * 1.6); Canvas.SetTop(v.Glow, cy - r * 1.6); canvas.Children.Add(v.Glow);

        var frame = new Ellipse { Width = r * 2, Height = r * 2, Fill = new SolidColorBrush(Color.FromRgb(0x0E, 0x0E, 0x0F)), Stroke = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)), StrokeThickness = 1.5 };
        Canvas.SetLeft(frame, cx - r); Canvas.SetTop(frame, cy - r); canvas.Children.Add(frame);
        // лопасти — намёк на крыльчатку
        for (int b = 0; b < 7; b++)
        {
            var blade = new Ellipse { Width = r * 0.42, Height = r * 0.9, Fill = new SolidColorBrush(Color.FromArgb(0x16, 0xFF, 0xFF, 0xFF)), IsHitTestVisible = false,
                RenderTransformOrigin = new Point(0.5, 1), RenderTransform = new RotateTransform(b * 360.0 / 7 + 20) };
            Canvas.SetLeft(blade, cx - r * 0.21); Canvas.SetTop(blade, cy - r * 0.9); canvas.Children.Add(blade);
        }
        var hub = new Ellipse { Width = r * 0.5, Height = r * 0.5, Fill = new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1E)), IsHitTestVisible = false };
        Canvas.SetLeft(hub, cx - r * 0.25); Canvas.SetTop(hub, cy - r * 0.25); canvas.Children.Add(hub);

        // светодиоды по кольцу
        v.Dots = new Ellipse[n];
        var dot = Math.Clamp(r * 2.6 / n + 3, 4, 10);
        for (int k = 0; k < n; k++)
        {
            var a = k / (double)n * 2 * Math.PI;
            var e = new Ellipse { Width = dot, Height = dot, Fill = new SolidColorBrush(Colors.Black), IsHitTestVisible = false };
            Canvas.SetLeft(e, cx + Math.Cos(a) * (r - 7) - dot / 2); Canvas.SetTop(e, cy + Math.Sin(a) * (r - 7) - dot / 2);
            canvas.Children.Add(e); v.Dots[k] = e;
        }
        // рамка выбора
        v.Ring = new Ellipse { Width = r * 2 + 12, Height = r * 2 + 12, Stroke = Ui.Coral, StrokeThickness = 2.5, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        Canvas.SetLeft(v.Ring, cx - r - 6); Canvas.SetTop(v.Ring, cy - r - 6); canvas.Children.Add(v.Ring);

        // номер
        var num = Ui.Label((f + 1).ToString(), 11, FontWeights.SemiBold, Ui.Secondary);
        num.IsHitTestVisible = false;
        Canvas.SetLeft(num, cx - 3.5); Canvas.SetTop(num, cy - 8); canvas.Children.Add(num);

        var place = Rgb.Places.First(p => p.Id == g.Place).Title;
        frame.ToolTip = $"{place} · {f + 1}" + (mapped is { } m ? $"\n{m.Dev.Name}, светодиоды {m.Start + 1}–{m.Start + m.Count}" : "\nне подключён к OpenRGB");
        frame.Cursor = Cursors.Hand;
        frame.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) { R.Identify(g, f); return; }
            var multi = Keyboard.Modifiers.HasFlag(ModifierKeys.Control) || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
            var i = sel.FindIndex(s => s.G == g && s.F == f);
            if (multi) { if (i >= 0) sel.RemoveAt(i); else sel.Add((g, f)); }
            else { sel.Clear(); sel.Add((g, f)); }
            focus = g;
            Render();
        };
        fans.Add(v);
    }

    void Animate()
    {
        var t = (DateTime.Now - t0).TotalSeconds;
        foreach (var v in fans)
        {
            int rs = 0, gs = 0, bs = 0;
            for (int k = 0; k < v.N; k++)
            {
                var c = R.FanLed(t, v.G, v.Gi, v.F, k, v.N);
                var col = Palette.FromRgb(Bright(c));
                ((SolidColorBrush)v.Dots[k].Fill).Color = col;
                rs += col.R; gs += col.G; bs += col.B;
            }
            var avg = Color.FromRgb((byte)(rs / v.N), (byte)(gs / v.N), (byte)(bs / v.N));
            var glow = (RadialGradientBrush)v.Glow.Fill;
            glow.GradientStops[0].Color = Color.FromArgb(0x70, avg.R, avg.G, avg.B); glow.GradientStops[1].Color = Color.FromArgb(0, avg.R, avg.G, avg.B);
            v.Ring.Visibility = sel.Any(s => s.G == v.G && s.F == v.F) ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    int Bright(int c)
    {
        var k = Math.Max(0.15, S.RgbBrightness / 100.0);   // на схеме совсем не гасим — чтобы было видно цвет
        return ((int)(((c >> 16) & 255) * k) << 16) | ((int)(((c >> 8) & 255) * k) << 8) | (int)((c & 255) * k);
    }

    // MARK: панель справа

    UIElement Section(string caption)
    {
        var c = Ui.Caps(caption); c.Margin = new Thickness(0, 18, 0, 10);
        return c;
    }

    Border Chip(string title, bool on, Action click, double h = 32)
    {
        var b = new Border
        {
            Height = h, Padding = new Thickness(14, 0, 14, 0), CornerRadius = new CornerRadius(h / 2), Margin = new Thickness(0, 0, 8, 8),
            Background = on ? Ui.Coral : Ui.Fill, BorderBrush = on ? Brushes.Transparent : Ui.Border, BorderThickness = new Thickness(1),
            Child = Ui.Label(title, 12.5, FontWeights.SemiBold, on ? Brushes.White : Ui.Text),
        };
        ((TextBlock)b.Child).VerticalAlignment = VerticalAlignment.Center;
        return new Border { Child = Ui.Plain(b, click) };
    }

    FrameworkElement Stepper(int value, int min, int max, Action<int> set, string? text = null)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal };
        var minus = Ui.Circle("\uE738", () => set(Math.Max(min, value - 1)), null, 28); minus.IsEnabled = value > min;
        var plus = Ui.Circle("\uE710", () => set(Math.Min(max, value + 1)), null, 28); plus.IsEnabled = value < max;
        var v = Ui.Label(text ?? value.ToString(), 14, FontWeights.SemiBold);
        v.MinWidth = 44; v.TextAlignment = TextAlignment.Center; v.VerticalAlignment = VerticalAlignment.Center;
        p.Children.Add(minus); p.Children.Add(v); p.Children.Add(plus);
        return p;
    }

    UIElement Line(string label, UIElement right, string? detail = null)
    {
        var d = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        if (right is FrameworkElement fe) fe.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(right, Dock.Right); d.Children.Add(right);
        var l = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        l.Children.Add(Ui.Label(label, 13.5, FontWeights.Medium));
        if (detail != null) l.Children.Add(Ui.Label(detail, 11.5, null, Ui.Secondary));
        d.Children.Add(l);
        return d;
    }

    void Render()
    {
        var p = new StackPanel { Margin = new Thickness(0, 0, 6, 10) };

        // состояние OpenRGB
        var status = R.Connected ? $"OpenRGB подключён · {R.Devices.Count} {Words.Plural(R.Devices.Count, "устройство", "устройства", "устройств")}" : "OpenRGB не подключён — схему и цвета можно настроить сейчас, светиться начнёт после подключения";
        p.Children.Add(Ui.Wrap(status, 12, R.Connected ? Ui.Secondary : Ui.Warning));

        // режим
        p.Children.Add(Section("Что показывать"));
        var modes = new WrapPanel();
        modes.Children.Add(Chip("Свои цвета", S.RgbMode == "custom", () => { R.SetMode("custom"); Render(); }));
        modes.Children.Add(Chip("Эффект", S.RgbMode == "effect", () => { R.SetMode("effect"); Render(); }));
        foreach (var (id, title) in new[] { ("color", "Один цвет"), ("screen", "Экран"), ("off", "Выкл") })
            modes.Children.Add(Chip(title, S.RgbMode == id, () => { R.SetMode(id); Render(); }));
        p.Children.Add(modes);

        if (S.RgbMode == "effect")
        {
            var fx = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            foreach (var (id, title) in Rgb.Effects) fx.Children.Add(Chip(title, S.RgbEffect == id, () => { R.SetEffect(id); Render(); }, 28));
            p.Children.Add(fx);
            p.Children.Add(Line("Направление", Ui.Dropdown(new[] { ("air", "Как поток воздуха"), ("up", "Снизу вверх"), ("round", "По кругу"), ("chain", "По цепочке OpenRGB") },
                S.RgbFlow, v => { S.RgbFlow = v; R.LayoutChanged(); Render(); }, 190), "Куда бежит эффект по корпусу"));
            var speed = new StackPanel { Margin = new Thickness(0, 2, 0, 8) };
            speed.Children.Add(Ui.Label("Скорость", 13.5, FontWeights.Medium));
            var bar = Ui.BrightnessBar(S.RgbSpeed, Palette.Violet, v => R.SetSpeed(v), 8, v => R.SetSpeed(v));
            ((FrameworkElement)bar).Margin = new Thickness(0, 8, 0, 0);
            speed.Children.Add(bar);
            p.Children.Add(speed);
            if (S.RgbEffect is "breath" or "fill" or "spin") PaletteRow(p, c => { S.RgbColor = c; S.Save(); R.LayoutChanged(false); Render(); });
        }

        if (S.RgbMode == "custom") CustomColors(p);
        if (S.RgbMode == "color") PaletteRow(p, c => { R.SetColor(c); Render(); });

        var bright = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
        bright.Children.Add(Ui.Label("Яркость", 13.5, FontWeights.Medium));
        var bb = Ui.BrightnessBar(S.RgbBrightness, Palette.Coral, v => R.SetBrightness(v), 8);
        ((FrameworkElement)bb).Margin = new Thickness(0, 8, 0, 0);
        bright.Children.Add(bb);
        p.Children.Add(bright);

        Layout(p);
        if (focus != null && S.RgbGroups.Contains(focus)) Connection(p, focus);

        side.Content = p;
    }

    void PaletteRow(StackPanel p, Action<int> pick)
    {
        var fav = Ui.Favorites(S.FavoriteColors, c => pick(Palette.ToRgb(c)), 30, null, 8);
        ((FrameworkElement)fav).Margin = new Thickness(0, 8, 0, 10);
        p.Children.Add(fav);
        p.Children.Add(Ui.Spectrum(true, c => pick(Palette.ToRgb(c)), null, 30, false));
    }

    /// «Свои цвета»: раскраска выбранных вентиляторов
    void CustomColors(StackPanel p)
    {
        p.Children.Add(Section("Цвета вентиляторов"));
        var all = S.RgbGroups.SelectMany(g => Enumerable.Range(0, g.Fans).Select(f => (G: g, F: f))).ToList();
        var target = sel.Count > 0 ? sel : all;
        string Name((RgbGroup G, int F) s) => $"{Rgb.Places.First(x => x.Id == s.G.Place).Title.ToLowerInvariant()} {s.F + 1}";
        var caption = sel.Count == 0 ? "Цвет получат все вентиляторы — или выберите нужные на схеме"
            : sel.Count == 1 ? $"Выбран: {Name(sel[0])}" : $"Выбрано {sel.Count}: " + string.Join(", ", sel.Select(Name));
        p.Children.Add(Ui.Wrap(caption, 12.5, Ui.Secondary));

        var actions = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        actions.Children.Add(Chip("Выбрать все", false, () => { sel.Clear(); sel.AddRange(all); Render(); }, 28));
        if (sel.Count > 0) actions.Children.Add(Chip("Снять выбор", false, () => { sel.Clear(); Render(); }, 28));
        if (target.Count >= 3)
            actions.Children.Add(Chip("Плавный переход", false, () =>
            {
                // от цвета первого к цвету последнего — промежуточные смешиваем
                var a = target[0].G.ColorOf(target[0].F, S.RgbColor); var b = target[^1].G.ColorOf(target[^1].F, S.RgbColor);
                for (int i = 0; i < target.Count; i++) target[i].G.SetColor(target[i].F, Mix(a, b, i / (double)(target.Count - 1)));
                R.LayoutChanged();
            }, 28));
        if (target.Count >= 2)
            actions.Children.Add(Chip("Радугой", false, () =>
            {
                for (int i = 0; i < target.Count; i++) target[i].G.SetColor(target[i].F, Palette.ToRgb(Palette.FromHsv(i * 360.0 / target.Count, 1, 1)));
                R.LayoutChanged();
            }, 28));
        p.Children.Add(actions);

        PaletteRow(p, c =>
        {
            foreach (var (g, f) in target) g.SetColor(f, c);
            R.LayoutChanged();
        });

        // остальное: плата, память и всё, что не вентиляторы
        var rest = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        rest.Children.Add(Chip("Как основной цвет", S.RgbRest == -1, () => { S.RgbRest = -1; R.LayoutChanged(); Render(); }, 28));
        rest.Children.Add(Chip("Погасить", S.RgbRest == 0, () => { S.RgbRest = 0; R.LayoutChanged(); Render(); }, 28));
        rest.Children.Add(Chip("Как вентиляторы", S.RgbRest > 0, () =>
        {
            S.RgbRest = all.Count > 0 ? Math.Max(1, all[0].G.ColorOf(all[0].F, S.RgbColor)) : S.RgbColor; R.LayoutChanged(); Render();
        }, 28));
        p.Children.Add(Line("Остальная подсветка", new Border(), "Плата, память и всё, что не вентиляторы"));
        p.Children.Add(rest);
    }

    static int Mix(int a, int b, double k)
    {
        int M(int sh) => (int)(((a >> sh) & 255) * (1 - k) + ((b >> sh) & 255) * k);
        return (M(16) << 16) | (M(8) << 8) | M(0);
    }

    /// Корпус: сколько вентиляторов где
    void Layout(StackPanel p)
    {
        p.Children.Add(Section("Корпус"));
        if (S.RgbGroups.Count == 0)
        {
            var quick = new WrapPanel();
            quick.Children.Add(Chip("3 сверху · 3 спереди · 2 сбоку", false, () => Preset(("top", 3), ("front", 3), ("side", 2)), 30));
            quick.Children.Add(Chip("3 спереди · 1 сзади", false, () => Preset(("front", 3), ("rear", 1)), 30));
            quick.Children.Add(Chip("2 сверху · 3 спереди · 1 сзади", false, () => Preset(("top", 2), ("front", 3), ("rear", 1)), 30));
            p.Children.Add(quick);
        }
        foreach (var (id, title) in Rgb.Places)
        {
            var g = S.RgbGroups.FirstOrDefault(x => x.Place == id);
            var n = g?.Fans ?? 0;
            p.Children.Add(Line(title, Stepper(n, 0, 6, v => SetFans(id, v))));
        }
    }

    void Preset(params (string Place, int Fans)[] items)
    {
        S.RgbGroups.Clear();
        foreach (var (place, n) in items) S.RgbGroups.Add(new RgbGroup { Place = place, Fans = n });
        focus = S.RgbGroups[0]; sel.Clear();
        if (S.RgbMode is "none" or "off") R.SetMode("custom");
        R.LayoutChanged(); BuildCase(); Render();
    }

    void SetFans(string place, int n)
    {
        var g = S.RgbGroups.FirstOrDefault(x => x.Place == place);
        if (g == null) { if (n == 0) return; g = new RgbGroup { Place = place, Fans = 0 }; S.RgbGroups.Add(g); }
        g.Fans = n;
        if (n == 0) { S.RgbGroups.Remove(g); if (focus == g) focus = S.RgbGroups.FirstOrDefault(); }
        else focus = g;
        sel.RemoveAll(s => s.G == g && s.F >= n || !S.RgbGroups.Contains(s.G));
        R.LayoutChanged(); BuildCase(); Render();
    }

    /// Подключение группы к светодиодам OpenRGB
    void Connection(StackPanel p, RgbGroup g)
    {
        var title = Rgb.Places.First(x => x.Id == g.Place).Title;
        p.Children.Add(Section("Подключение"));
        // переключатель групп
        var tabs = new WrapPanel();
        foreach (var x in S.RgbGroups) tabs.Children.Add(Chip(Rgb.Places.First(pl => pl.Id == x.Place).Title, x == g, () => { focus = x; Render(); }, 28));
        p.Children.Add(tabs);

        if (!R.Connected || R.Devices.Count == 0)
        {
            p.Children.Add(Ui.Wrap("Когда OpenRGB подключится, здесь можно будет указать, к какому разъёму подключены вентиляторы.", 12.5, Ui.Secondary));
            return;
        }
        var options = new List<(string Id, string Title)> { ("", "Не подключены") };
        foreach (var d in R.Devices.Where(d => d.Leds > 0))
        {
            if (d.Zones.Count <= 1) options.Add((d.Name + "\t", $"{d.Name} ({d.Leds})"));
            else foreach (var z in d.Zones.Where(z => z.Count > 0)) options.Add((d.Name + "\t" + z.Name, $"{z.Name} · {d.Name} ({z.Count})"));
        }
        var cur = g.Device == null ? "" : g.Device + "\t" + (R.Devices.FirstOrDefault(d => d.Name == g.Device)?.Zones.Count > 1 ? g.Zone : "");
        p.Children.Add(Line("Разъём", Ui.Dropdown(options, cur, v =>
        {
            if (v == "") { g.Device = null; g.Zone = null; }
            else { var parts = v.Split('\t'); g.Device = parts[0]; g.Zone = parts[1].Length > 0 ? parts[1] : null; }
            g.Start = 0; g.PerFan = 0;
            R.LayoutChanged(); BuildCase(); Render();
        }, 230), $"{title}: к какой зоне OpenRGB подключены"));

        if (g.Device != null)
        {
            var dev = R.Devices.FirstOrDefault(d => d.Name == g.Device);
            var zone = dev?.Zones.FirstOrDefault(z => z.Name == g.Zone);
            var zoneCount = zone?.Count ?? dev?.Leds ?? 0;
            var auto = Math.Max(1, (zoneCount - g.Start) / Math.Max(1, g.Fans));
            p.Children.Add(Line("С какого светодиода", Stepper(g.Start, 0, Math.Max(0, zoneCount - 1), v => { g.Start = v; R.LayoutChanged(); BuildCase(); Render(); }, (g.Start + 1).ToString()),
                "Если на разъёме сначала идут другие вентиляторы"));
            p.Children.Add(Line("На один вентилятор", Stepper(g.PerFan, 0, 64, v => { g.PerFan = v; R.LayoutChanged(); BuildCase(); Render(); }, g.PerFan == 0 ? $"авто {auto}" : g.PerFan.ToString()),
                "Авто — поровну на всю зону"));
            p.Children.Add(Line("Порядок наоборот", Ui.Switch(g.Reverse, v => { g.Reverse = v; R.LayoutChanged(); BuildCase(); Render(); }), "Если мигает не тот по счёту"));
            if (zoneCount < 2) p.Children.Add(Ui.Wrap("У этой зоны меньше двух светодиодов — задайте её размер в OpenRGB (Resize), иначе вентиляторы не раскрасить по отдельности.", 12, Ui.Warning));
        }

        var row = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        row.Children.Add(Ui.Pill("Мигнуть группой", () => R.Identify(g), false, "\uE7B3", 34));
        var one = sel.FirstOrDefault(s => s.G == g);
        if (one.G != null) { var b = Ui.Pill($"Мигнуть {one.F + 1}-м", () => R.Identify(g, one.F), false, "\uE7B3", 34); b.Margin = new Thickness(8, 0, 0, 0); row.Children.Add(b); }
        p.Children.Add(row);
        p.Children.Add(Ui.Wrap("Мигнёт белым в корпусе — так видно, правильно ли подключено. Двойной клик по вентилятору на схеме делает то же.", 11.5, Ui.Secondary));
    }
}
