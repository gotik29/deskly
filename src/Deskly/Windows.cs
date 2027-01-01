using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Deskly;

/// Окошко лампы: яркость, любимые цвета, белый, цвет; у лампы на монитор — ещё задняя часть
public sealed class LightPanel : Window
{
    readonly Home home = Home.Shared;
    readonly string deviceId;

    public LightPanel(Device d)
    {
        deviceId = d.Id;
        Title = d.Name;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        Background = Ui.Background;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Render();
        home.Changed += OnChanged;
        Closed += (_, _) => home.Changed -= OnChanged;
        Deactivated += (_, _) => { try { Close(); } catch { } };
    }

    void OnChanged() => Dispatcher.Invoke(Render);

    void Render()
    {
        var d = home.Info?.Devices.FirstOrDefault(x => x.Id == deviceId);
        if (d == null) { Content = Ui.Label("Устройство не найдено"); return; }
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(16) };
        var isBar = d == home.BarDevice;

        // основная часть (у лампы на монитор — передняя, только белый)
        var main = new StackPanel { Width = 284 };
        main.Children.Add(Header(isBar ? "Спереди" : "Свет", d.IsOn ? (d.Brightness is { } b ? $"{b}%" : "Вкл") : "Выкл", d.IsOn, () => _ = home.Toggle(d, !d.IsOn)));
        if (d.BrightnessCap != null)
        {
            main.Children.Add(Ui.BrightnessBar(d.IsOn ? d.Brightness ?? 100 : 0, isBar ? Palette.FromKelvin(4500) : d.LightColor,
                v => _ = v < 1 ? home.Toggle(d, false) : home.SetBrightness(d, v), 40));
            main.Children.Add(new Border { Height = 18 });
        }
        if (d.ColorModel != null && !isBar)
        {
            main.Children.Add(Ui.Caps("Любимые"));
            main.Children.Add(Ui.Favorites(home.Settings.FavoriteColors, c => _ = home.SetColor(d, c)));
            main.Children.Add(new Border { Height = 18 });
        }
        if (d.HasWhite)
        {
            main.Children.Add(Ui.Spectrum(false, _ => { }, k => _ = home.SetTemperature(d, k)));
            main.Children.Add(new Border { Height = 18 });
        }
        if (d.ColorModel != null && !isBar) main.Children.Add(Ui.Spectrum(true, c => _ = home.SetColor(d, c)));
        row.Children.Add(Card(main));

        // задняя подсветка лампы на монитор — по сети
        if (isBar)
        {
            var lamp = home.Lamp;
            var back = new StackPanel { Width = 284 };
            back.Children.Add(Header("Сзади", !lamp.Reachable ? "Нет связи" : lamp.BgOn ? $"{lamp.BgBright}%" : "Выкл", lamp.BgOn,
                () => _ = Then(lamp.SetBackPower(!lamp.BgOn))));
            if (lamp.Reachable)
            {
                back.Children.Add(Ui.BrightnessBar(lamp.BgOn ? lamp.BgBright : 0, lamp.BgColor, v => _ = Then(v < 1 ? lamp.SetBackPower(false) : lamp.SetBackBright(v)), 40));
                back.Children.Add(new Border { Height = 18 });
                back.Children.Add(Ui.Caps("Любимые"));
                back.Children.Add(Ui.Favorites(home.Settings.FavoriteColors, c => _ = Then(lamp.SetBackRgb(Palette.ToRgb(c)))));
                back.Children.Add(new Border { Height = 18 });
                back.Children.Add(Ui.Spectrum(false, _ => { }, k => _ = Then(lamp.SetBackKelvin(k))));
                back.Children.Add(new Border { Height = 18 });
                back.Children.Add(Ui.Spectrum(true, c => _ = Then(lamp.SetBackRgb(Palette.ToRgb(c)))));
            }
            else
            {
                back.Children.Add(new TextBlock { Text = "В приложении Yeelight включите у лампы «Управление по локальной сети» (LAN Control).", Foreground = Ui.Secondary, TextWrapping = TextWrapping.Wrap, FontFamily = Ui.Font });
            }
            var c2 = Card(back); c2.Margin = new Thickness(14, 0, 0, 0);
            row.Children.Add(c2);
        }
        Content = row;
    }

    async Task Then(Task t) { await t; Render(); }

    static Border Card(UIElement child) => Ui.CardBox(child, null, 18);

    static UIElement Header(string title, string status, bool on, Action toggle)
    {
        var d = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
        var sw = Ui.Switch(on, _ => toggle()); DockPanel.SetDock(sw, Dock.Right); d.Children.Add(sw);
        var s = new StackPanel();
        s.Children.Add(Ui.Caps(title));
        s.Children.Add(Ui.Label(status, 24, FontWeights.SemiBold));
        d.Children.Add(s);
        return d;
    }
}

/// Виджет на рабочем столе: полупрозрачная карточка с кольцами устройств.
/// Живёт под всеми окнами (как виджет), перетаскивается, положение запоминается.
public sealed class WidgetWindow : Window
{
    readonly Home home = Home.Shared;

    public WidgetWindow()
    {
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
        ShowInTaskbar = false; ResizeMode = ResizeMode.NoResize; SizeToContent = SizeToContent.WidthAndHeight;
        Topmost = false;
        var s = home.Settings;
        if (!double.IsNaN(s.WidgetLeft)) { Left = s.WidgetLeft; Top = s.WidgetTop; }
        else { WindowStartupLocation = WindowStartupLocation.Manual; Left = SystemParameters.WorkArea.Right - 400; Top = 40; }
        MouseLeftButtonDown += (_, e) => { if (e.OriginalSource is not Button) { try { DragMove(); } catch { } } };
        LocationChanged += (_, _) => { s.WidgetLeft = Left; s.WidgetTop = Top; s.Save(); };
        home.Changed += () => Dispatcher.Invoke(Render);
        Loaded += (_, _) => SendToBottom();
        Activated += (_, _) => SendToBottom();
        Render();
    }

    void Render()
    {
        var p = new StackPanel { Margin = new Thickness(18) };
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
        var on = home.Lights.Count(d => d.IsOn);
        var lit = Ui.Label(on > 0 ? $"Горит {on}" : "Свет выключен", 13, FontWeights.SemiBold);
        DockPanel.SetDock(lit, Dock.Right); head.Children.Add(lit);
        head.Children.Add(Ui.Label("Deskly", 13, FontWeights.SemiBold));
        p.Children.Add(head);

        var ids = home.Settings.WidgetDeviceIds;
        var devices = home.Controllable.Where(d => ids.Count == 0 || ids.Contains(d.Id)).Take(8).ToList();
        var wrap = new WrapPanel { Width = 4 * 82 };
        foreach (var d in devices) wrap.Children.Add(Ring(d));
        if (devices.Count == 0) wrap.Children.Add(Ui.Label(home.HasToken ? "Загружаю…" : "Откройте Deskly и подключите Яндекс", 12, null, Ui.Secondary));
        p.Children.Add(wrap);

        p.Children.Add(new Border { Height = 12 });
        var colors = new DockPanel();
        colors.Children.Add(new TextBlock { Text = "ОДИН ЦВЕТ", FontSize = 9, FontWeight = FontWeights.Bold, Foreground = Ui.Secondary, VerticalAlignment = VerticalAlignment.Center, FontFamily = Ui.Font });
        var fav = Ui.Favorites(home.Settings.FavoriteColors, c => _ = home.ApplyToAll(c), 22);
        ((FrameworkElement)fav).HorizontalAlignment = HorizontalAlignment.Right;
        colors.Children.Add(fav);
        p.Children.Add(new Border { Child = colors, Padding = new Thickness(12, 6, 2, 6), CornerRadius = new CornerRadius(17), Background = Ui.Fill });

        Content = new Border
        {
            Child = p, CornerRadius = new CornerRadius(22),
            Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x12, 0x12, 0x12)),
            BorderBrush = Ui.Border, BorderThickness = new Thickness(1),
        };
    }

    UIElement Ring(Device d)
    {
        var on = d.IsOn;
        var size = 56.0;
        var grid = new Grid { Width = size, Height = size };
        grid.Children.Add(new Ellipse { Stroke = Ui.Fill, StrokeThickness = 5 });
        if (on)
        {
            var level = (d.Brightness ?? 100) / 100.0;
            grid.Children.Add(Arc(size, level, d.LightColor));
        }
        grid.Children.Add(Ui.Icon(d.Glyph, 20, on ? Ui.Text : Ui.Secondary));
        var button = Ui.Plain(grid, () => _ = home.Toggle(d, !on));
        button.ToolTip = on ? "Выключить" : "Включить";
        var col = new StackPanel { Width = 82, Margin = new Thickness(0, 0, 0, 10) };
        col.Children.Add(button);
        col.Children.Add(new TextBlock { Text = on ? (d.Brightness is { } b ? $"{b}%" : "Вкл") : "Выкл", FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Ui.Text, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0), FontFamily = Ui.Font });
        col.Children.Add(new TextBlock { Text = d.Name, FontSize = 11, Foreground = Ui.Secondary, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 78, FontFamily = Ui.Font });
        return col;
    }

    /// Дуга-кольцо: доля от верха по часовой
    static Shape Arc(double size, double fraction, Color color)
    {
        fraction = Math.Clamp(fraction, 0.02, 0.999);
        double r = size / 2 - 2.5, c = size / 2, a = fraction * 2 * Math.PI;
        var start = new Point(c, c - r);
        var end = new Point(c + r * Math.Sin(a), c - r * Math.Cos(a));
        var fig = new PathFigure { StartPoint = start };
        fig.Segments.Add(new ArcSegment(end, new Size(r, r), 0, fraction > 0.5, SweepDirection.Clockwise, true));
        var geo = new PathGeometry(); geo.Figures.Add(fig);
        return new Path { Data = geo, Stroke = new SolidColorBrush(color), StrokeThickness = 5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
    }

    // держим окно под остальными, как виджет рабочего стола
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    void SendToBottom()
    {
        var h = new WindowInteropHelper(this).Handle;
        SetWindowPos(h, new IntPtr(1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010); // HWND_BOTTOM, NOSIZE|NOMOVE|NOACTIVATE
    }
}
