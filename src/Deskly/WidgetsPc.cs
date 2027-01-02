using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Deskly;

/// Компьютер: нагрузка, температуры, сеть. Виды: кольца, полоски, график, строка.
public sealed class SystemWidget : DesktopWidget
{
    public SystemWidget(WidgetConfig cfg) : base(cfg)
    {
        SysMon.Shared.Changed += QueueRender;
        SysMon.Shared.Subscribe();
    }

    protected override void OnClosedWidget() { SysMon.Shared.Changed -= QueueRender; SysMon.Shared.Unsubscribe(); }

    /// Цвет по нагрузке или температуре: спокойно — акцент, много — оранжевый, опасно — красный.
    /// Пороги одинаковые во всех видах и на странице «Рабочее место».
    Color Heat(double v, double warn, double hot) =>
        v >= hot ? Color.FromRgb(0xFF, 0x45, 0x3A) : v >= warn ? Color.FromRgb(0xFF, 0x9F, 0x0A) : Accent;
    Color CpuHeat(SysMon m) => m.CpuTemp is { } t ? Heat(t, 75, 90) : Heat(m.Cpu, 80, 95);
    Color GpuHeat(SysMon m) => m.GpuTemp is { } t ? Heat(t, 75, 85) : Heat(m.Gpu, 85, 97);

    static string T(double? t) => t is { } v ? $"{v:0}°" : "";

    protected override UIElement Build()
    {
        var m = SysMon.Shared;
        return Config.Style switch
        {
            1 => Bars(m),
            2 => Graph(m),
            3 => Line(m),
            _ => Rings(m),
        };
    }

    UIElement Ring(string title, double value, string big, string small, Color c)
    {
        const double S = 84;
        var g = new Grid { Width = S, Height = S };
        g.Children.Add(new Ellipse { Stroke = Track, StrokeThickness = 7 });
        if (value > 0.5) g.Children.Add(Ui.Arc(S, value / 100, c, 7));
        var mid = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        var b = Text(big, 19, FontWeights.SemiBold); b.HorizontalAlignment = HorizontalAlignment.Center; mid.Children.Add(b);
        if (small.Length > 0) { var s = Text(small, 11, FontWeights.Medium, Dim); s.HorizontalAlignment = HorizontalAlignment.Center; mid.Children.Add(s); }
        g.Children.Add(mid);
        var col = new StackPanel { Margin = new Thickness(6, 0, 6, 0) };
        col.Children.Add(g);
        var t = Text(title, 12, FontWeights.SemiBold, Dim); t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(0, 8, 0, 0);
        col.Children.Add(t);
        return col;
    }

    UIElement Rings(SysMon m)
    {
        var p = new StackPanel();
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(Ring("Процессор", m.Cpu, $"{m.Cpu:0}%", T(m.CpuTemp), CpuHeat(m)));
        if (m.Gpu >= 0) row.Children.Add(Ring("Видеокарта", m.Gpu, $"{m.Gpu:0}%", T(m.GpuTemp), GpuHeat(m)));
        row.Children.Add(Ring("Память", m.Ram, $"{m.Ram:0}%", $"{m.RamUsedGb:0.0} ГБ", Heat(m.Ram, 80, 92)));
        p.Children.Add(row);
        p.Children.Add(Footer(m));
        return p;
    }

    UIElement Footer(SysMon m)
    {
        var f = new DockPanel { Margin = new Thickness(6, 12, 6, 0) };
        var up = Text($"↑ {SysMon.Speed(m.NetUp)}", 11.5, FontWeights.Medium, Dim); DockPanel.SetDock(up, Dock.Right); f.Children.Add(up);
        f.Children.Add(Text($"↓ {SysMon.Speed(m.NetDown)}", 11.5, FontWeights.Medium, Dim));
        return f;
    }

    UIElement Bar(string title, string value, double pct, Color c)
    {
        var s = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        var head = new DockPanel();
        var v = Text(value, 13, FontWeights.SemiBold); DockPanel.SetDock(v, Dock.Right); head.Children.Add(v);
        head.Children.Add(Text(title, 12.5, FontWeights.Medium, Dim));
        s.Children.Add(head);
        var track = new Grid { Height = 6, Margin = new Thickness(0, 6, 0, 0) };
        track.Children.Add(new Border { CornerRadius = new CornerRadius(3), Background = Track });
        var fill = new Border { CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(c), HorizontalAlignment = HorizontalAlignment.Left };
        track.SizeChanged += (_, _) => fill.Width = Math.Max(6, track.ActualWidth * Math.Clamp(pct, 0, 100) / 100);
        track.Children.Add(fill);
        s.Children.Add(track);
        return s;
    }

    UIElement Bars(SysMon m)
    {
        var p = new StackPanel { Width = 280 };
        p.Children.Add(Bar(m.CpuName, $"{m.Cpu:0}%  {T(m.CpuTemp)}".Trim(), m.Cpu, CpuHeat(m)));
        if (m.Gpu >= 0) p.Children.Add(Bar(m.GpuName, $"{m.Gpu:0}%  {T(m.GpuTemp)}".Trim(), m.Gpu, GpuHeat(m)));
        p.Children.Add(Bar("Память", $"{m.RamUsedGb:0.0} / {m.RamTotalGb:0} ГБ", m.Ram, Heat(m.Ram, 80, 92)));
        p.Children.Add(Footer(m));
        return p;
    }

    UIElement Graph(SysMon m)
    {
        var p = new StackPanel { Width = 300 };
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var gpu = Text(m.Gpu >= 0 ? $"Видеокарта {m.Gpu:0}% {T(m.GpuTemp)}" : "", 12, FontWeights.SemiBold, Dim); DockPanel.SetDock(gpu, Dock.Right); head.Children.Add(gpu);
        // подписи цветом своих линий: процессор — акцент, видеокарта — приглушённая
        head.Children.Add(Text($"Процессор {m.Cpu:0}% {T(m.CpuTemp)}", 12, FontWeights.SemiBold, new SolidColorBrush(Accent)));
        p.Children.Add(head);
        const double W = 300, H = 90;
        var canvas = new Canvas { Width = W, Height = H };
        canvas.Children.Add(new Rectangle { Width = W, Height = H, RadiusX = 10, RadiusY = 10, Fill = Track });
        Polyline Line(Queue<double> q, Color c, double thick)
        {
            double[] data; lock (q) data = q.ToArray();
            var pl = new Polyline { Stroke = new SolidColorBrush(c), StrokeThickness = thick, StrokeLineJoin = PenLineJoin.Round };
            for (int i = 0; i < data.Length; i++) pl.Points.Add(new Point(W - (data.Length - 1 - i) * (W / 59.0), H - 4 - data[i] / 100 * (H - 8)));
            return pl;
        }
        if (m.Gpu >= 0) canvas.Children.Add(Line(m.GpuHistory, ((SolidColorBrush)Dim).Color, 1.5));
        canvas.Children.Add(Line(m.CpuHistory, Accent, 2.5));
        p.Children.Add(canvas);
        var foot = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        var net = Text($"↓ {SysMon.Speed(m.NetDown)}  ↑ {SysMon.Speed(m.NetUp)}", 11.5, null, Dim); DockPanel.SetDock(net, Dock.Right); foot.Children.Add(net);
        foot.Children.Add(Text($"Память {m.Ram:0}%", 11.5, null, Dim));
        p.Children.Add(foot);
        return p;
    }

    UIElement Line(SysMon m)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        void Item(string glyph, string text, Color c)
        {
            var i = Ui.Icon(glyph, 14, new SolidColorBrush(c)); i.Margin = new Thickness(0, 0, 6, 0);
            row.Children.Add(i);
            var t = Text(text, 15, FontWeights.SemiBold); t.Margin = new Thickness(0, 0, row.Children.Count > 0 ? 18 : 0, 0);
            row.Children.Add(t);
        }
        Item("\uE950", $"{m.Cpu:0}% {T(m.CpuTemp)}".Trim(), CpuHeat(m));
        if (m.Gpu >= 0) Item("\uE7F4", $"{m.Gpu:0}% {T(m.GpuTemp)}".Trim(), GpuHeat(m));
        Item("\uE964", $"{m.Ram:0}%", Heat(m.Ram, 80, 92));
        Item("\uE896", SysMon.Speed(m.NetDown), Accent);
        return row;
    }
}

/// Вентиляторы: обороты и скорость одним нажатием (через LibreHardwareMonitor)
public sealed class FansWidget : DesktopWidget
{
    public FansWidget(WidgetConfig cfg) : base(cfg)
    {
        SysMon.Shared.Changed += QueueRender;
        SysMon.Shared.Subscribe();
    }

    protected override void OnClosedWidget() { SysMon.Shared.Changed -= QueueRender; SysMon.Shared.Unsubscribe(); }

    protected override UIElement Build()
    {
        var m = SysMon.Shared;
        var p = new StackPanel { Width = Config.Style == 1 ? 220 : 300 };
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        head.Children.Add(Text("Вентиляторы", 13, FontWeights.SemiBold));
        p.Children.Add(head);
        if (!m.SensorsChecked) { p.Children.Add(Text("Проверяю датчики…", 13, null, Dim)); return p; }
        if (!m.Sensors)
        {
            p.Children.Add(Text("Датчики выключены", 13, FontWeights.SemiBold));
            p.Children.Add(new TextBlock { Text = "Включите их в Deskly → «Рабочее место» → «Включить датчики».", TextWrapping = TextWrapping.Wrap, Foreground = Dim, FontFamily = WFont, FontSize = 11, Margin = new Thickness(0, 6, 0, 0) });
            return p;
        }
        if (m.Fans.Count == 0) p.Children.Add(Text("Датчики оборотов не найдены", 12, null, Dim));
        var shown = Config.Style == 1 ? 3 : 8;
        foreach (var f in m.Fans.Take(shown))
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var rpm = Text($"{f.Rpm} об/мин", 13, FontWeights.SemiBold); DockPanel.SetDock(rpm, Dock.Right); row.Children.Add(rpm);
            var spin = Ui.Icon("\uE9F3", 14, new SolidColorBrush(Accent)); spin.Margin = new Thickness(0, 0, 8, 0); DockPanel.SetDock(spin, Dock.Left); row.Children.Add(spin);
            row.Children.Add(Text(f.Name, 12.5, null, Dim));
            p.Children.Add(row);
        }
        if (m.Fans.Count > shown) p.Children.Add(Text($"и ещё {m.Fans.Count - shown}", 11.5, null, Dim));
        if (Config.Style == 0 && m.Controls.Count > 0)
        {
            var modes = new UniformGrid { Columns = 4, Margin = new Thickness(0, 8, -6, 0) };
            foreach (var (id, title, pct) in SysMon.FanModes)
            {
                var sel = (m.FanMode ?? "auto") == id;   // выбранный режим — цветом акцента
                var b = new Border
                {
                    Height = 30, CornerRadius = new CornerRadius(15), Margin = new Thickness(0, 0, 6, 0), Background = sel ? new SolidColorBrush(Accent) : Track,
                    Child = new TextBlock { Text = title, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = sel ? Brushes.White : Fore, FontFamily = WFont, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                };
                modes.Children.Add(Ui.Plain(b, () => _ = m.SetMode(id), pct is { } v ? $"Все вентиляторы — {v}%" : "Вернуть управление материнской плате"));
            }
            p.Children.Add(modes);
        }
        return p;
    }
}
