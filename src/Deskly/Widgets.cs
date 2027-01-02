using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Deskly;

// Виды виджетов рабочего стола. Оформление (тема, прозрачность, свечение) — в DesktopWidget.

/// Умный дом: шапка как на Mac (температура, сколько горит), кольца устройств, «Один цвет»
public sealed class HomeWidget : DesktopWidget
{
    public HomeWidget(WidgetConfig cfg) : base(cfg) { }
    protected override bool WantsHome => true;

    protected override UIElement Build()
    {
        var p = new StackPanel();
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
        var on = home.Lights.Count(d => home.IsOn(d));
        var right = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
        var bulb = Ui.Icon("\uEA80", 13, on > 0 ? new SolidColorBrush(Accent) : Fore);
        bulb.HorizontalAlignment = HorizontalAlignment.Right; bulb.Margin = new Thickness(0, 2, 0, 4);
        right.Children.Add(bulb);
        var lit = Text(on > 0 ? $"Горит {on} {Words.Plural(on, "лампа", "лампы", "ламп")}" : "Свет выключен", 13, FontWeights.SemiBold);
        lit.HorizontalAlignment = HorizontalAlignment.Right;
        right.Children.Add(lit);
        if (home.Humidity is { } hum) { var h = Text($"Влажность {hum:0}%", 12, FontWeights.Medium, Dim); h.HorizontalAlignment = HorizontalAlignment.Right; right.Children.Add(h); }
        DockPanel.SetDock(right, Dock.Right); head.Children.Add(right);
        var left = new StackPanel();
        left.Children.Add(Text("Умный дом", 13, FontWeights.SemiBold));
        left.Children.Add(Text(home.Temperature is { } t ? $"{Math.Round(t):0}°" : "—", 38));
        head.Children.Add(left);
        p.Children.Add(head);

        var ids = home.Settings.WidgetDeviceIds;
        var devices = home.Controllable.Where(d => ids.Count == 0 || ids.Contains(d.Id)).Take(12).ToList();
        var wrap = new WrapPanel { Width = 4 * 82 };
        foreach (var d in devices) wrap.Children.Add(Ring(d));
        if (devices.Count == 0)
            wrap.Children.Add(Text(!home.HasToken ? "Умный дом Яндекса не подключён" : home.Info == null ? "Загружаю…" : "Нет устройств — выберите их в настройках", 12, null, Dim));
        p.Children.Add(wrap);

        if (home.HasToken)
        {
            p.Children.Add(new Border { Height = 12 });
            var colors = new DockPanel();
            colors.Children.Add(Text("ОДИН ЦВЕТ", 9, FontWeights.Bold, Dim));
            var fav = Ui.Favorites(home.Settings.FavoriteColors, c => _ = home.ApplyToAll(c), 22);
            fav.HorizontalAlignment = HorizontalAlignment.Right;
            colors.Children.Add(fav);
            p.Children.Add(new Border { Child = colors, Padding = new Thickness(12, 6, 2, 6), CornerRadius = new CornerRadius(17), Background = Track });
        }
        return p;
    }

    /// Панель устройства без главного окна — по центру экрана
    static void OpenPanel(Device d)
    {
        PanelWindow w = d.IsAC ? new ACPanel(d) : new LightPanel(d);
        w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        w.Show();
        w.Activate();
    }

    UIElement Ring(Device d)
    {
        var live = home.BarLive(d);
        var lamp = home.Lamp;
        var on = home.IsOn(d) || live && lamp.BgOn;
        var size = 56.0;
        var grid = new Grid { Width = size, Height = size };
        grid.Children.Add(new Ellipse { Stroke = Track, StrokeThickness = 5 });
        string label;
        if (live)
        {
            if (lamp.BgOn) grid.Children.Add(Ui.HalfArc(size, lamp.BgBright / 100.0, lamp.BgColor, false));
            if (lamp.MainOn) grid.Children.Add(Ui.HalfArc(size, lamp.MainBright / 100.0, Color.FromRgb(255, 247, 230), true));
            label = on ? $"{(lamp.MainOn ? lamp.MainBright : 0)} · {(lamp.BgOn ? lamp.BgBright : 0)}%" : "Выкл";
        }
        else if (d.IsAC)
        {
            var mode = d.Mode("thermostat");
            if (on && d.TargetTemp is { } tt)
            {
                var (mn, mx) = d.TargetTempRange;
                grid.Children.Add(Ui.Arc(size, Math.Max(0.08, (tt - mn) / (double)Math.Max(1, mx - mn)), mode != null ? AC.ModeColor(mode) : Palette.Violet));
            }
            label = on ? (d.TargetTemp is { } t2 ? $"{t2}°" : "Вкл") : "Выкл";
        }
        else
        {
            if (on) grid.Children.Add(Ui.Arc(size, (home.BrightnessOf(d) ?? 100) / 100.0, d.LightColor));
            label = on ? (home.BrightnessOf(d) is { } b ? $"{b}%" : "Вкл") : "Выкл";
        }
        if (DeviceImages.For(d, home.IsBar(d)) is { } pic)
        {
            var img = new Image { Source = pic, Width = 32, Height = 32, Opacity = on || !d.CanToggle ? 1 : 0.5 };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            grid.Children.Add(img);
        }
        else grid.Children.Add(Ui.Icon(d.Glyph, 20, on ? Fore : Dim));
        var button = Ui.Plain(grid, () => _ = home.Toggle(d, !on), on ? "Выключить" : "Включить");
        // «•••» на кольце, как на Mac: панель лампы или кондиционера прямо с рабочего стола
        var ringBox = new Grid { Width = size + 8, Height = size, HorizontalAlignment = HorizontalAlignment.Center };
        ringBox.Children.Add(button);
        if (d.IsLight || d.IsAC)
        {
            var dots = new Border
            {
                Width = 30, Height = 18, CornerRadius = new CornerRadius(9), Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x1C, 0x1C, 0x20)),
                BorderBrush = Track, BorderThickness = new Thickness(1),
                Child = new TextBlock { Text = "•••", FontSize = 10, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -2, 0, 0) },
            };
            var more = Ui.Plain(dots, () => OpenPanel(d), "Настроить");
            more.HorizontalAlignment = HorizontalAlignment.Right; more.VerticalAlignment = VerticalAlignment.Top; more.Margin = new Thickness(0, 2, -4, 0);
            ringBox.Children.Add(more);
        }
        var col = new StackPanel { Width = 82, Margin = new Thickness(0, 0, 0, 10) };
        col.Children.Add(ringBox);
        var l1 = Text(label, 13, FontWeights.SemiBold); l1.HorizontalAlignment = HorizontalAlignment.Center; l1.Margin = new Thickness(0, 6, 0, 0);
        var l2 = Text(d.Name, 11, null, Dim); l2.HorizontalAlignment = HorizontalAlignment.Center; l2.MaxWidth = 78;
        col.Children.Add(l1); col.Children.Add(l2);
        return col;
    }
}

/// Часы: крупные цифры, строгие (часы и минуты друг под другом, минуты — цветом) или стрелки
public sealed class ClockWidget : DesktopWidget
{
    readonly DispatcherTimer timer = new();
    static readonly System.Globalization.CultureInfo Ru = new("ru-RU");

    public ClockWidget(WidgetConfig cfg) : base(cfg)
    {
        timer.Tick += (_, _) => { Render(); Align(); };
        Align();
        timer.Start();
    }

    /// Тикаем ровно на смене секунды (или минуты, если секунды не показываем)
    void Align()
    {
        var now = DateTime.Now;
        var perSecond = Config.Seconds && Config.Style is 0 or 3 || Config.Style == 2;
        var ms = perSecond ? 1000 - now.Millisecond : (60 - now.Second) * 1000 - now.Millisecond;
        timer.Interval = TimeSpan.FromMilliseconds(Math.Max(50, ms + 15));
    }

    protected override void OnClosedWidget() => timer.Stop();

    public override void ConfigChanged() => Align();

    protected override UIElement Build()
    {
        var now = DateTime.Now;
        var date = now.ToString("dddd, d MMMM", Ru);
        date = char.ToUpper(date[0]) + date[1..];
        // у вида свой шрифт, но если в настройках выбран другой — берём выбранный
        var light = Config.Font == "regular" ? new FontFamily("Segoe UI Variable Display Light, Segoe UI Light, Segoe UI") : WFont;
        switch (Config.Style)
        {
            case 1:
            {
                // строгие: часы над минутами, минуты — цветом акцента
                var p = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
                var hh = Text(now.ToString("HH"), 92, FontWeights.SemiBold); hh.LineHeight = 86; hh.LineStackingStrategy = LineStackingStrategy.BlockLineHeight; hh.HorizontalAlignment = HorizontalAlignment.Center;
                var mm = Text(now.ToString("mm"), 92, FontWeights.SemiBold, new SolidColorBrush(Accent)); mm.LineHeight = 86; mm.LineStackingStrategy = LineStackingStrategy.BlockLineHeight; mm.HorizontalAlignment = HorizontalAlignment.Center;
                p.Children.Add(hh); p.Children.Add(mm);
                var d = Text(now.ToString("ddd, d MMM", Ru).ToUpper(), 12, FontWeights.Bold, Dim); d.HorizontalAlignment = HorizontalAlignment.Center; d.Margin = new Thickness(0, 8, 0, 0);
                p.Children.Add(d);
                return p;
            }
            case 2:
                return Analog(now, date);
            case 6:
            {
                // типографика: огромные контурные часы, минуты — залитые цветом акцента
                var p = new StackPanel();
                var ft = new FormattedText(now.ToString("HH"), Ru, FlowDirection.LeftToRight,
                    new Typeface(Config.Font == "regular" ? new FontFamily("Segoe UI Variable Display, Segoe UI") : WFont, FontStyles.Normal, FontWeights.Black, FontStretches.Normal),
                    150, Brushes.White, 1.0);
                var geo = ft.BuildGeometry(new Point(0, 0));
                p.Children.Add(new Path { Data = geo, Stroke = Fore, StrokeThickness = 2, Fill = Brushes.Transparent, Margin = new Thickness(0, -28, 0, -40) });
                var mm = Text(now.ToString("mm"), 64, FontWeights.Black, new SolidColorBrush(Accent));
                mm.HorizontalAlignment = HorizontalAlignment.Right; mm.Margin = new Thickness(0, -10, 0, 0);
                p.Children.Add(mm);
                var d = Text(now.ToString("dddd", Ru).ToUpper(), 11, FontWeights.Bold, Dim); d.HorizontalAlignment = HorizontalAlignment.Right;
                p.Children.Add(d);
                return p;
            }
            case 7:
            {
                // карточка даты: крупное число, справа месяц, день недели и время
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                var day = Text(now.Day.ToString(), 96, FontWeights.Black, new SolidColorBrush(Accent)); day.Margin = new Thickness(0, -14, 14, -14);
                row.Children.Add(day);
                var col = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                col.Children.Add(Text(now.ToString("MMMM", Ru).ToUpper(), 16, FontWeights.Bold));
                col.Children.Add(Text(now.ToString("dddd", Ru), 14, FontWeights.Medium, Dim));
                var tm = Text(now.ToString("HH:mm"), 26, FontWeights.SemiBold); tm.Margin = new Thickness(0, 6, 0, 0);
                col.Children.Add(tm);
                row.Children.Add(col);
                return row;
            }
            case 3:
            {
                // неон: цифры светятся цветом акцента
                var p = new StackPanel();
                var t = Text(now.ToString(Config.Seconds ? "HH:mm:ss" : "HH:mm"), 70, FontWeights.SemiBold, new SolidColorBrush(Accent));
                t.FontFamily = Config.Font == "regular" ? new FontFamily("Cascadia Mono, Consolas") : WFont; t.HorizontalAlignment = HorizontalAlignment.Center;
                t.Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = Accent, BlurRadius = 24, ShadowDepth = 0, Opacity = 1 };
                p.Children.Add(t);
                var d = Text(date.ToUpper(), 12, FontWeights.Bold, Dim); d.HorizontalAlignment = HorizontalAlignment.Center; d.Margin = new Thickness(0, 4, 0, 0);
                p.Children.Add(d);
                return p;
            }
            case 4:
            {
                // день недели крупно, дата и время под ним
                var p = new StackPanel();
                var day = now.ToString("dddd", Ru); day = char.ToUpper(day[0]) + day[1..];
                var w = Text(day, 46, FontWeights.SemiBold); w.FontFamily = light;
                p.Children.Add(w);
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 2, 0, 0) };
                row.Children.Add(Text(now.ToString("d MMMM", Ru), 17, FontWeights.Medium, Dim));
                var tm = Text("  ·  " + now.ToString("HH:mm"), 17, FontWeights.SemiBold, new SolidColorBrush(Accent));
                row.Children.Add(tm);
                p.Children.Add(row);
                return p;
            }
            case 5:
            {
                // минимал: одна строка
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                var t = Text(now.ToString("HH:mm"), 28, FontWeights.SemiBold);
                row.Children.Add(t);
                var bar = new Border { Width = 2, Height = 22, Background = new SolidColorBrush(Accent), Margin = new Thickness(12, 0, 12, 0), CornerRadius = new CornerRadius(1) };
                row.Children.Add(bar);
                row.Children.Add(Text(now.ToString("ddd, d MMM", Ru), 15, FontWeights.Medium, Dim));
                return row;
            }
            default:
            {
                var p = new StackPanel();
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                var t = Text(now.ToString("HH:mm"), 76); t.FontFamily = light;
                row.Children.Add(t);
                if (Config.Seconds) { var s = Text(now.ToString(":ss"), 30, null, new SolidColorBrush(Accent)); s.FontFamily = light; s.VerticalAlignment = VerticalAlignment.Bottom; s.Margin = new Thickness(2, 0, 0, 14); row.Children.Add(s); }
                p.Children.Add(row);
                var d = Text(date, 16, FontWeights.Medium, Dim); d.Margin = new Thickness(4, -6, 0, 0);
                p.Children.Add(d);
                return p;
            }
        }
    }

    UIElement Analog(DateTime now, string date)
    {
        const double S = 170;
        var face = new Canvas { Width = S, Height = S };
        face.Children.Add(new Ellipse { Width = S, Height = S, Stroke = Track, StrokeThickness = 2 });
        for (int i = 0; i < 60; i++)
        {
            var big = i % 5 == 0;
            var a = i * Math.PI / 30;
            double r1 = S / 2 - (big ? 14 : 8), r2 = S / 2 - 4;
            face.Children.Add(new Line
            {
                X1 = S / 2 + r1 * Math.Sin(a), Y1 = S / 2 - r1 * Math.Cos(a), X2 = S / 2 + r2 * Math.Sin(a), Y2 = S / 2 - r2 * Math.Cos(a),
                Stroke = big ? Fore : Track, StrokeThickness = big ? 3 : 1.5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            });
        }
        void Hand(double angle, double len, double width, Brush b)
        {
            face.Children.Add(new Line
            {
                X1 = S / 2 - 10 * Math.Sin(angle), Y1 = S / 2 + 10 * Math.Cos(angle), X2 = S / 2 + len * Math.Sin(angle), Y2 = S / 2 - len * Math.Cos(angle),
                Stroke = b, StrokeThickness = width, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            });
        }
        var h = (now.Hour % 12 + now.Minute / 60.0) * Math.PI / 6;
        var m = (now.Minute + now.Second / 60.0) * Math.PI / 30;
        var sec = now.Second * Math.PI / 30;
        Hand(h, S * 0.26, 6, Fore);
        Hand(m, S * 0.38, 4, Fore);
        Hand(sec, S * 0.42, 1.8, new SolidColorBrush(Accent));
        var dot = new Ellipse { Width = 10, Height = 10, Fill = new SolidColorBrush(Accent) };
        Canvas.SetLeft(dot, S / 2 - 5); Canvas.SetTop(dot, S / 2 - 5);
        face.Children.Add(dot);
        var p = new StackPanel();
        p.Children.Add(face);
        var d = Text(date, 13, FontWeights.Medium, Dim); d.HorizontalAlignment = HorizontalAlignment.Center; d.Margin = new Thickness(0, 10, 0, 0);
        p.Children.Add(d);
        return p;
    }
}

/// Сейчас играет: обложка, название, кнопки и живая диаграмма звука
public sealed class MusicWidget : DesktopWidget
{
    readonly DispatcherTimer frames = new() { Interval = TimeSpan.FromMilliseconds(33) };
    Rectangle[] bars = Array.Empty<Rectangle>();
    const double BarHeight = 56;

    public MusicWidget(WidgetConfig cfg) : base(cfg)
    {
        Media.Shared.Changed += QueueRender;
        Media.Shared.Start();
        frames.Tick += (_, _) => Animate();
    }

    protected override void OnClosedWidget()
    {
        frames.Stop();
        Media.Shared.Changed -= QueueRender;
        if (visSubscribed) { Visualizer.Shared.Unsubscribe(); visSubscribed = false; }
    }

    bool visSubscribed;

    void Animate()
    {
        if (bars.Length == 0) return;
        var lv = Visualizer.Shared.Levels;
        if (lv.Length == 0) return;
        // звук пропал (плеер «играет», а тишина) — опускаем столбики
        if ((DateTime.Now - Visualizer.Shared.LastData).TotalMilliseconds > 150)
        {
            foreach (var b in bars) { var st = (ScaleTransform)b.RenderTransform; st.ScaleY = Math.Max(4 / BarHeight, st.ScaleY * 0.85); }
            return;
        }
        // высоту меняем трансформом — без пересчёта раскладки на каждом кадре
        for (int i = 0; i < bars.Length; i++)
        {
            var v = lv[Math.Min(lv.Length - 1, i * lv.Length / bars.Length)];
            ((ScaleTransform)bars[i].RenderTransform).ScaleY = Math.Max(4 / BarHeight, v);
        }
    }

    protected override UIElement Build()
    {
        var m = Media.Shared;
        var compact = Config.Style == 1;
        // анимация — только пока играет: в тишине виджет не тратит процессор
        // анимация и захват звука — только если диаграмма видна и что-то играет
        var showBars = Config.Style != 2;
        if (m.Playing && showBars) frames.Start(); else frames.Stop();
        if (showBars && !visSubscribed) { Visualizer.Shared.Subscribe(); visSubscribed = true; }
        else if (!showBars && visSubscribed) { Visualizer.Shared.Unsubscribe(); visSubscribed = false; }
        var p = new StackPanel { Width = 300 };

        // диаграмма: столбики цветом акцента, снизу вверх светлее
        var n = compact ? 32 : 24;
        var barsRow = new Grid { Height = BarHeight, Margin = new Thickness(0, compact ? 0 : 14, 0, 0) };
        var stack = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom };
        var grad = new LinearGradientBrush(Color.FromArgb(0xFF, Accent.R, Accent.G, Accent.B), Color.FromArgb(0x99, Accent.R, Accent.G, Accent.B), 90);
        grad.Freeze();
        bars = new Rectangle[n];
        var w = (300 - (n - 1) * 3.0) / n;
        for (int i = 0; i < n; i++)
        {
            bars[i] = new Rectangle
            {
                Width = w, Height = BarHeight, RadiusX = w / 2, RadiusY = w / 2, Fill = grad, Margin = new Thickness(i == 0 ? 0 : 3, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Bottom, RenderTransformOrigin = new Point(0.5, 1), RenderTransform = new ScaleTransform(1, 4 / BarHeight),
            };
            stack.Children.Add(bars[i]);
        }
        barsRow.Children.Add(stack);

        if (!m.HasSession)
        {
            if (compact) { p.Children.Add(barsRow); p.Children.Add(Text("Сейчас ничего не играет", 12, null, Dim)); return p; }
            var row0 = new StackPanel { Orientation = Orientation.Horizontal };
            row0.Children.Add(new Border { Width = 56, Height = 56, CornerRadius = new CornerRadius(12), Background = Track, Child = Ui.Icon("\uE8D6", 22, Dim) });
            var t0 = new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            t0.Children.Add(Text("Сейчас ничего не играет", 15, FontWeights.SemiBold));
            t0.Children.Add(Text("Включите музыку в любом плеере", 12, null, Dim));
            row0.Children.Add(t0);
            p.Children.Add(row0);
            p.Children.Add(barsRow);
            return p;
        }

        if (Config.Style == 2)
        {
            // мини-строка: обложка, название и кнопка
            var mini = new DockPanel { Width = 300 };
            FrameworkElement c2 = m.Cover != null
                ? new Border { Width = 42, Height = 42, CornerRadius = new CornerRadius(9), Background = new ImageBrush(m.Cover) { Stretch = Stretch.UniformToFill } }
                : new Border { Width = 42, Height = 42, CornerRadius = new CornerRadius(9), Background = Track, Child = Ui.Icon("\uE8D6", 16, Dim) };
            DockPanel.SetDock(c2, Dock.Left); mini.Children.Add(c2);
            var play = Ui.Plain(new Border { Width = 36, Height = 36, CornerRadius = new CornerRadius(18), Background = new SolidColorBrush(Accent), Child = Ui.Icon(m.Playing ? "\uE769" : "\uE768", 13, Brushes.White) }, () => _ = m.PlayPause());
            DockPanel.SetDock(play, Dock.Right); mini.Children.Add(play);
            var tx = new StackPanel { Margin = new Thickness(12, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            tx.Children.Add(Text(m.Title, 13.5, FontWeights.SemiBold));
            if (!string.IsNullOrEmpty(m.Artist)) tx.Children.Add(Text(m.Artist, 11.5, null, Dim));
            mini.Children.Add(tx);
            bars = Array.Empty<Rectangle>();
            return mini;
        }
        if (Config.Style == 3)
        {
            // крупная обложка, диаграмма поверх её низа
            var big = new Grid { Width = 240, Height = 240 };
            big.Children.Add(m.Cover != null
                ? new Border { CornerRadius = new CornerRadius(18), Background = new ImageBrush(m.Cover) { Stretch = Stretch.UniformToFill } }
                : new Border { CornerRadius = new CornerRadius(18), Background = Track, Child = Ui.Icon("\uE8D6", 48, Dim) });
            var shade = new Border { CornerRadius = new CornerRadius(0, 0, 18, 18), Height = 90, VerticalAlignment = VerticalAlignment.Bottom,
                Background = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(0xB0, 0, 0, 0), 90) };
            big.Children.Add(shade);
            stack.Width = 220; stack.Margin = new Thickness(0, 0, 0, 12);
            foreach (var r in bars) r.Width = (220 - (bars.Length - 1) * 3.0) / bars.Length;
            barsRow.Margin = new Thickness(0); barsRow.VerticalAlignment = VerticalAlignment.Bottom;
            big.Children.Add(barsRow);
            var p3 = new StackPanel { Width = 240 };
            p3.Children.Add(big);
            var tt = Text(m.Title, 15, FontWeights.SemiBold); tt.Margin = new Thickness(2, 12, 0, 0); p3.Children.Add(tt);
            if (!string.IsNullOrEmpty(m.Artist)) { var ar = Text(m.Artist, 12.5, null, Dim); ar.Margin = new Thickness(2, 0, 0, 0); p3.Children.Add(ar); }
            return p3;
        }

        if (compact)
        {
            p.Children.Add(barsRow);
            var t = Text(m.Title + (string.IsNullOrEmpty(m.Artist) ? "" : " — " + m.Artist), 12, FontWeights.Medium, Dim);
            t.Margin = new Thickness(0, 8, 0, 0); t.HorizontalAlignment = HorizontalAlignment.Center; t.MaxWidth = 300;
            p.Children.Add(t);
            return p;
        }

        var row = new DockPanel();
        FrameworkElement cover = m.Cover != null
            ? new Border { Width = 64, Height = 64, CornerRadius = new CornerRadius(12), ClipToBounds = true, Background = new ImageBrush(m.Cover) { Stretch = Stretch.UniformToFill } }
            : new Border { Width = 64, Height = 64, CornerRadius = new CornerRadius(12), Background = Track, Child = Ui.Icon("\uE8D6", 24, Dim) };
        DockPanel.SetDock(cover, Dock.Left); row.Children.Add(cover);
        var text = new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(Text(m.Title, 15, FontWeights.SemiBold));
        if (!string.IsNullOrEmpty(m.Artist)) text.Children.Add(Text(m.Artist, 13, null, Dim));
        if (!string.IsNullOrEmpty(m.Source)) text.Children.Add(Text(m.Source, 11, null, Dim));
        row.Children.Add(text);
        p.Children.Add(row);
        p.Children.Add(barsRow);

        var controls = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 12, 0, 0) };
        Button Ctl(string glyph, Action act, bool main = false)
        {
            var b = new Border
            {
                Width = main ? 44 : 36, Height = main ? 44 : 36, CornerRadius = new CornerRadius(main ? 22 : 18),
                Background = main ? new SolidColorBrush(Accent) : Track, Child = Ui.Icon(glyph, main ? 16 : 13, main ? Brushes.White : Fore),
                Margin = new Thickness(8, 0, 8, 0),
            };
            return Ui.Plain(b, act);
        }
        controls.Children.Add(Ctl("\uE892", () => _ = m.Previous()));
        controls.Children.Add(Ctl(m.Playing ? "\uE769" : "\uE768", () => _ = m.PlayPause(), true));
        controls.Children.Add(Ctl("\uE893", () => _ = m.Next()));
        p.Children.Add(controls);
        return p;
    }
}

/// Заряд беспроводных устройств (Bluetooth: наушники, мыши, клавиатуры, геймпады) и батареи ноутбука
public sealed class BatteryWidget : DesktopWidget
{
    public BatteryWidget(WidgetConfig cfg) : base(cfg)
    {
        Batteries.Shared.Changed += QueueRender;
        Batteries.Shared.Start();
    }

    protected override void OnClosedWidget() { Batteries.Shared.Changed -= QueueRender; Batteries.Shared.Stop(); }

    protected override UIElement Build()
    {
        var p = new StackPanel { Width = 280 };
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        head.Children.Add(Text("Заряд устройств", 13, FontWeights.SemiBold));
        p.Children.Add(head);
        var list = Batteries.Shared.Visible;
        if (list.Count == 0)
        {
            p.Children.Add(Text(Batteries.Shared.Loaded ? "Нет устройств с данными о заряде" : "Ищу устройства…", 13, null, Dim));
            if (Batteries.Shared.Loaded)
            {
                var hint = new TextBlock { Text = "Windows знает заряд подключённых по Bluetooth наушников, мышей, клавиатур и геймпадов.", TextWrapping = TextWrapping.Wrap, Foreground = Dim, FontFamily = WFont, FontSize = 11, Margin = new Thickness(0, 6, 0, 0) };
                p.Children.Add(hint);
            }
            return p;
        }
        if (Config.Style == 1)
        {
            // кольца: заряд по кругу, значок в центре
            var wrap = new WrapPanel { Width = 280 };
            foreach (var b in list.Take(8))
            {
                var low = b.Percent <= 20;
                var c = low ? Color.FromRgb(0xFF, 0x45, 0x3A) : Accent;
                var g = new Grid { Width = 58, Height = 58 };
                g.Children.Add(new Ellipse { Stroke = Track, StrokeThickness = 5 });
                g.Children.Add(Ui.Arc(58, Math.Max(0.03, b.Percent / 100.0), c, 5));
                g.Children.Add(Ui.Icon(b.Glyph, 18, Fore));
                var col = new StackPanel { Width = 70, Margin = new Thickness(0, 0, 0, 10) };
                col.Children.Add(g);
                var pc = Text($"{b.Percent}%", 13, FontWeights.SemiBold, low ? new SolidColorBrush(c) : Fore); pc.HorizontalAlignment = HorizontalAlignment.Center; pc.Margin = new Thickness(0, 6, 0, 0);
                var nm = Text(b.Name, 10.5, null, Dim); nm.HorizontalAlignment = HorizontalAlignment.Center; nm.MaxWidth = 68;
                col.Children.Add(pc); col.Children.Add(nm);
                wrap.Children.Add(col);
            }
            p.Children.Add(wrap);
            return p;
        }
        foreach (var b in list)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var low = b.Percent <= 20;
            var color = low ? Color.FromRgb(0xFF, 0x45, 0x3A) : Accent;
            row.Children.Add(Ui.Icon(b.Glyph, 18, Fore));
            var mid = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            mid.Children.Add(Text(b.Name, 13, FontWeights.Medium));
            var track = new Grid { Height = 6, Margin = new Thickness(0, 5, 0, 0) };
            track.Children.Add(new Border { CornerRadius = new CornerRadius(3), Background = Track });
            var fill = new Border { CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(color), HorizontalAlignment = HorizontalAlignment.Left };
            track.SizeChanged += (_, _) => fill.Width = Math.Max(6, track.ActualWidth * b.Percent / 100.0);
            track.Children.Add(fill);
            mid.Children.Add(track);
            Grid.SetColumn(mid, 1); row.Children.Add(mid);
            var pct = Text((b.Charging ? "⚡ " : "") + $"{b.Percent}%", 15, FontWeights.SemiBold, low ? new SolidColorBrush(color) : Fore);
            Grid.SetColumn(pct, 2); row.Children.Add(pct);
            p.Children.Add(row);
        }
        return p;
    }
}

/// Подсветка компьютера (OpenRGB): режим и цвет в один клик
public sealed class RgbWidget : DesktopWidget
{
    protected override bool WantsHome => true;
    public RgbWidget(WidgetConfig cfg) : base(cfg)
    {
        Rgb.Shared.Changed += QueueRender;
        Rgb.Shared.Start();
    }

    protected override void OnClosedWidget() => Rgb.Shared.Changed -= QueueRender;

    protected override UIElement Build()
    {
        var r = Rgb.Shared;
        var s = home.Settings;
        var p = new StackPanel { Width = 300 };
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var ok = r.Connected || Mchose.DockPresent;
        var status = Text(r.Connected ? $"{r.Devices.Count} {Words.Plural(r.Devices.Count, "устройство", "устройства", "устройств")}" + (Mchose.DockPresent ? " + док" : "") : Mchose.DockPresent ? "док MCHOSE" : "OpenRGB не запущен", 12, null, Dim);
        DockPanel.SetDock(status, Dock.Right); head.Children.Add(status);
        head.Children.Add(Text("Подсветка ПК", 13, FontWeights.SemiBold));
        p.Children.Add(head);

        var modeList = new List<(string, string)> { ("off", "Выкл"), ("color", "Цвет"), ("effect", "Эффект"), ("lamp", "Лампа"), ("screen", "Экран") };
        if (s.RgbGroups.Any(g => g.Fans > 0)) modeList.Insert(3, ("custom", "Свой"));
        var modes = new UniformGrid { Columns = modeList.Count, Margin = new Thickness(0, 0, -6, 12) };
        foreach (var (id, title) in modeList)
        {
            var sel = s.RgbMode == id;
            var b = new Border
            {
                Height = 30, CornerRadius = new CornerRadius(15), Margin = new Thickness(0, 0, 6, 0),
                Background = sel ? new SolidColorBrush(Accent) : Track,
                Child = new TextBlock { Text = title, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = sel ? Brushes.White : Fore, FontFamily = WFont, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                Opacity = ok ? 1 : 0.4,
            };
            var btn = Ui.Plain(b, () => r.SetMode(id)); btn.IsEnabled = ok;
            modes.Children.Add(btn);
        }
        p.Children.Add(modes);
        // без OpenRGB кнопки ничего не сделают — говорим, что нужно
        if (s.RgbMode == "effect" && ok)
        {
            // эффект — короткий ряд выбора
            var fx = new WrapPanel();
            foreach (var (id, title) in Rgb.Effects)
            {
                var sel = s.RgbEffect == id;
                var b = new Border { Height = 26, Padding = new Thickness(10, 0, 10, 0), CornerRadius = new CornerRadius(13), Margin = new Thickness(0, 0, 6, 6),
                    Background = sel ? new SolidColorBrush(Accent) : Track,
                    Child = new TextBlock { Text = title, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = sel ? Brushes.White : Fore, FontFamily = WFont, VerticalAlignment = VerticalAlignment.Center } };
                fx.Children.Add(Ui.Plain(b, () => r.SetEffect(id)));
            }
            p.Children.Add(fx);
            return p;
        }
        if (!ok)
        {
            p.Children.Add(new TextBlock { Text = "Запустите OpenRGB и включите SDK Server — Deskly подключится сам.", TextWrapping = TextWrapping.Wrap, Foreground = Dim, FontFamily = WFont, FontSize = 11, Margin = new Thickness(0, 0, 0, 8) });
            return p;
        }
        var dots = Ui.Favorites(s.FavoriteColors, c => { r.SetColor(Palette.ToRgb(c)); }, 28, null, 8);
        p.Children.Add(dots);
        return p;
    }
}

public static class Words
{
    public static string Plural(int n, string one, string few, string many)
    {
        var m10 = n % 10; var m100 = n % 100;
        return m10 == 1 && m100 != 11 ? one : m10 is >= 2 and <= 4 && (m100 < 12 || m100 > 14) ? few : many;
    }
}
