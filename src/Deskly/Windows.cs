using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Deskly;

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
        // место из настроек — если этот экран ещё подключён
        var vs = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        if (!double.IsNaN(s.WidgetLeft) && vs.Contains(new Point(s.WidgetLeft + 40, s.WidgetTop + 40))) { Left = s.WidgetLeft; Top = s.WidgetTop; }
        else { WindowStartupLocation = WindowStartupLocation.Manual; Left = SystemParameters.WorkArea.Right - 400; Top = 40; }
        // место сохраняем, когда отпустили, а не на каждый пиксель перетаскивания
        MouseLeftButtonDown += (_, e) =>
        {
            if (e.OriginalSource is Button) return;
            try { DragMove(); } catch { }
            if (s.WidgetLeft != Left || s.WidgetTop != Top) { s.WidgetLeft = Left; s.WidgetTop = Top; s.Save(); }
        };
        home.Changed += QueueRender;
        Closed += (_, _) => home.Changed -= QueueRender;
        Loaded += (_, _) => SendToBottom();
        Activated += (_, _) => SendToBottom();
        Render();
    }

    bool queued;
    /// Много изменений подряд (лампа шлёт их пачкой) — перерисовываем один раз
    void QueueRender()
    {
        if (queued) return;
        queued = true;
        Dispatcher.InvokeAsync(() => { queued = false; Render(); }, System.Windows.Threading.DispatcherPriority.Background);
    }

    void Render()
    {
        var p = new StackPanel { Margin = new Thickness(18) };
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
        var on = home.Lights.Count(d => home.IsOn(d));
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
        var live = home.BarLive(d);
        var lamp = home.Lamp;
        var on = home.IsOn(d) || live && lamp.BgOn;
        var size = 56.0;
        var grid = new Grid { Width = size, Height = size };
        grid.Children.Add(new Ellipse { Stroke = Ui.Fill, StrokeThickness = 5 });
        string label;
        if (live)
        {
            // лампа на монитор, как на Mac: справа — задняя часть её цветом, слева — передняя белым
            if (lamp.BgOn) grid.Children.Add(Ui.HalfArc(size, lamp.BgBright / 100.0, lamp.BgColor, false));
            if (lamp.MainOn) grid.Children.Add(Ui.HalfArc(size, lamp.MainBright / 100.0, Color.FromRgb(255, 247, 230), true));
            label = on ? $"{(lamp.MainOn ? lamp.MainBright : 0)} · {(lamp.BgOn ? lamp.BgBright : 0)}" : "Выкл";
        }
        else
        {
            if (on) grid.Children.Add(Ui.Arc(size, (home.BrightnessOf(d) ?? 100) / 100.0, d.LightColor));
            label = on ? (home.BrightnessOf(d) is { } b ? $"{b}%" : "Вкл") : "Выкл";
        }
        // внутри кольца — картинка устройства, как на Mac
        if (DeviceImages.For(d, home.IsBar(d)) is { } pic)
        {
            var img = new Image { Source = pic, Width = 32, Height = 32, Opacity = on || !d.CanToggle ? 1 : 0.5 };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            grid.Children.Add(img);
        }
        else grid.Children.Add(Ui.Icon(d.Glyph, 20, on ? Ui.Text : Ui.Secondary));
        var button = Ui.Plain(grid, () => _ = home.Toggle(d, !on));
        button.ToolTip = live ? "Спереди · сзади. Нажмите, чтобы " + (on ? "выключить" : "включить") : on ? "Выключить" : "Включить";
        var col = new StackPanel { Width = 82, Margin = new Thickness(0, 0, 0, 10) };
        col.Children.Add(button);
        col.Children.Add(new TextBlock { Text = label, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Ui.Text, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0), FontFamily = Ui.Font });
        col.Children.Add(new TextBlock { Text = d.Name, FontSize = 11, Foreground = Ui.Secondary, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 78, FontFamily = Ui.Font });
        return col;
    }

    // держим окно под остальными, как виджет рабочего стола
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    void SendToBottom()
    {
        var h = new WindowInteropHelper(this).Handle;
        SetWindowPos(h, new IntPtr(1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010); // HWND_BOTTOM, NOSIZE|NOMOVE|NOACTIVATE
    }
}
