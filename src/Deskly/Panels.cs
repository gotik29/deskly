using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Deskly;

/// Окно-панель как на Mac: без рамки и кнопок, скруглённое, закрывается по Esc и клику мимо
public abstract class PanelWindow : Window
{
    protected readonly Home home = Home.Shared;
    protected bool keepOpen;
    bool pendingRender;

    protected PanelWindow(string title)
    {
        Title = title;
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize; SizeToContent = SizeToContent.WidthAndHeight; ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); else OnKey(e); };
        Deactivated += (_, _) => { if (!keepOpen) { try { Close(); } catch { } } };
        MouseLeftButtonDown += (_, e) => { if (e.OriginalSource is Border { Tag: "frame" } or Grid { Tag: "frame" }) { try { DragMove(); } catch { } } };
        home.Changed += OnChanged;
        Closed += (_, _) => home.Changed -= OnChanged;
        PreviewMouseUp += (_, _) => { if (pendingRender) Dispatcher.InvokeAsync(Render); };
    }

    bool queued;
    void OnChanged()
    {
        if (queued) return;
        queued = true;
        Dispatcher.InvokeAsync(() => { queued = false; Render(); }, System.Windows.Threading.DispatcherPriority.Background);
    }

    protected virtual void OnKey(KeyEventArgs e) { }

    protected abstract UIElement Build();

    protected void Render()
    {
        if (Mouse.Captured != null) { pendingRender = true; return; }
        pendingRender = false;
        var p = new StackPanel { Margin = new Thickness(26, 20, 26, 26) };
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 18) };
        var close = Ui.Circle("\uE711", Close, "Закрыть (Esc)", 30, Ui.Secondary);
        DockPanel.SetDock(close, Dock.Right); head.Children.Add(close);
        head.Children.Add(Ui.Label(Title, 24, FontWeights.Bold));
        p.Children.Add(head);
        p.Children.Add(Build());
        var frame = new Border
        {
            Child = p, Tag = "frame", Background = Ui.Background, CornerRadius = new CornerRadius(22),
            BorderBrush = Ui.Border, BorderThickness = new Thickness(1), Margin = new Thickness(16),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 30, Opacity = 0.55, ShadowDepth = 8 },
        };
        Content = frame;
        if (!opened)
        {
            // открытие: из прозрачного и чуть меньше — как панели в macOS
            opened = true;
            frame.Opacity = 0;
            frame.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
            frame.RenderTransformOrigin = new Point(0.5, 0.5);
            frame.RenderTransform = new ScaleTransform(0.94, 0.94);
            Ui.ScaleTo(frame, 1, 260);
        }
    }

    bool opened, closingDone, closing;

    /// Закрытие: коротко гаснет и уменьшается, потом окно закрывается
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (closingDone || Content is not Border frame) { base.OnClosing(e); return; }
        e.Cancel = true;
        if (closing) return;
        closing = true;
        var a = new System.Windows.Media.Animation.DoubleAnimation(0, TimeSpan.FromMilliseconds(130));
        a.Completed += (_, _) => { closingDone = true; Close(); };
        frame.BeginAnimation(OpacityProperty, a);
        Ui.ScaleTo(frame, 0.96, 130);
    }

    /// Карточка части: «СВЕТ / 39%» и переключатель
    protected static Border PartCard(string caption, string value, bool? on, Action<bool>? toggle, out StackPanel body, out TextBlock valueLabel, double width = 330)
    {
        var s = new StackPanel();
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 18) };
        if (on.HasValue && toggle != null) { var sw = Ui.Switch(on.Value, toggle); DockPanel.SetDock(sw, Dock.Right); head.Children.Add(sw); }
        var t = new StackPanel();
        t.Children.Add(Ui.Caps(caption, 11));
        valueLabel = Ui.Label(value, 30, FontWeights.SemiBold);
        t.Children.Add(valueLabel);
        head.Children.Add(t);
        s.Children.Add(head);
        body = s;
        var card = Ui.CardBox(s, 22, 20);
        card.Width = width;
        card.VerticalAlignment = VerticalAlignment.Stretch;
        return card;
    }

    protected static UIElement Section(StackPanel body, string caption, UIElement content)
    {
        var cap = Ui.Caps(caption); cap.Margin = new Thickness(0, 20, 0, 10);
        body.Children.Add(cap);
        body.Children.Add(content);
        return body;
    }
}

/// Панель лампы: яркость, любимые цвета, белый, цвет и сцены справа.
/// У лампы на монитор — две части: спереди (белый, через Яндекс или сеть) и сзади (по сети).
public sealed class LightPanel : PanelWindow
{
    readonly string deviceId;

    public LightPanel(Device d) : base(d.Name) { deviceId = d.Id; Render(); }

    Device? Current => home.Find(deviceId);

    protected override void OnKey(KeyEventArgs e)
    {
        // удержание стрелки даёт ~30 повторов в секунду — это лавина команд лампе и облаку
        if (e.IsRepeat || Current is not { } d || d.BrightnessCap == null) return;
        var now = home.IsOn(d) ? home.BrightnessOf(d) ?? 100 : 0;
        if (e.Key == Key.Up && now >= 100 || e.Key == Key.Down && now == 0) return;
        if (e.Key == Key.Up) _ = home.SetBrightness(d, Math.Min(100, now + 10));
        else if (e.Key == Key.Down) { if (now <= 10) _ = home.Toggle(d, false); else _ = home.SetBrightness(d, now - 10); }
    }

    void EditColors()
    {
        keepOpen = true;
        FavoriteEditor.Open(this);
        keepOpen = false;
        Activate();
    }

    protected override UIElement Build()
    {
        if (Current is not { } d) return Ui.Label("Устройство не найдено", 14, null, Ui.Secondary);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var isBar = home.IsBar(d);
        var lamp = home.Lamp;

        // основная часть (у лампы на монитор — передняя, только белый)
        var on = home.IsOn(d);
        var bright = home.BrightnessOf(d) ?? 100;
        var main = PartCard(isBar ? "Спереди" : "Свет", !d.IsOnline && !home.BarLive(d) ? "Не в сети" : on ? $"{bright}%" : "Выключено", on, v => _ = home.Toggle(d, v), out var body, out var value);
        if (d.BrightnessCap != null)
            body.Children.Add(Ui.BrightnessBar(on ? bright : 0, isBar ? Palette.FromKelvin(4500) : d.LightColor,
                v => _ = v < 1 ? home.Toggle(d, false) : home.SetBrightness(d, v), 52, v => value.Text = v < 1 ? "Выключено" : $"{v}%"));
        if (d.ColorModel != null && !isBar)
            Section(body, "Любимые", Ui.Favorites(home.Settings.FavoriteColors, c => _ = home.SetColor(d, c), 38, EditColors, 9));
        var st = on ? d.ColorCapability?.State : null;
        var (kMin, kMax) = d.TemperatureRange;
        double? whitePos = st?.Instance == "temperature_k" && st.Value is { ValueKind: System.Text.Json.JsonValueKind.Number } kv ? Ui.KelvinPosition((int)kv.GetDouble(), kMin, kMax) : null;
        double? huePos = st?.Instance is "rgb" or "hsv" ? Ui.HuePosition(d.LightColor) : null;
        if (d.HasWhite) Section(body, "Белый", Ui.Spectrum(false, _ => { }, k => _ = home.SetTemperature(d, k), 36, false, whitePos, kMin, kMax));
        if (d.ColorModel != null && !isBar) Section(body, "Цвет", Ui.Spectrum(true, c => _ = home.SetColor(d, c), null, 36, false, huePos));
        row.Children.Add(main);

        if (isBar) row.Children.Add(BackCard(lamp));
        else if (d.Scenes.Count > 0) row.Children.Add(ScenesCard(d));
        return row;
    }

    /// Задняя подсветка лампы на монитор — по сети
    Border BackCard(Yeelight lamp)
    {
        var card = PartCard("Сзади", !lamp.Reachable ? (lamp.Searching ? "Ищем…" : "Нет связи") : lamp.BgOn ? $"{lamp.BgBright}%" : "Выключено",
            lamp.Reachable ? lamp.BgOn : null, v => lamp.SetBackPower(v), out var body, out var value);
        card.Margin = new Thickness(16, 0, 0, 0);
        if (lamp.Reachable)
        {
            body.Children.Add(Ui.BrightnessBar(lamp.BgOn ? lamp.BgBright : 0, lamp.BgColor,
                v => { if (v < 1) lamp.SetBackPower(false); else lamp.SetBackBright(v); }, 52, v => value.Text = v < 1 ? "Выключено" : $"{v}%"));
            var screen = new DockPanel { Margin = new Thickness(0, 18, 0, 0) };
            var sw = Ui.Switch(ScreenSync.Shared.Enabled, _ => ScreenSync.Shared.Toggle()); DockPanel.SetDock(sw, Dock.Right); screen.Children.Add(sw);
            var st = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            st.Children.Add(Ui.Label("Цвета экрана", 14, FontWeights.SemiBold));
            st.Children.Add(ScreenSync.Shared.Problem is { } prob ? Ui.Wrap(prob, 11.5, Ui.Warning)
                : LanPresence.Shared.RemoteText is { } rt ? Ui.Wrap(rt, 11.5, Ui.Violet)
                : Ui.Label(ScreenSync.Screens().FirstOrDefault(x => x.Id == ScreenSync.Shared.ScreenId).Title ?? "", 11.5, null, Ui.Secondary));
            screen.Children.Add(st);
            body.Children.Add(screen);
            Section(body, "Любимые", Ui.Favorites(home.Settings.FavoriteColors, c => { ScreenSync.Shared.Stop(); lamp.SetBackRgb(Palette.ToRgb(c)); }, 38, EditColors, 9));
            var shown = lamp.BgOn && !ScreenSync.Shared.Enabled;
            Section(body, "Белый", Ui.Spectrum(false, _ => { }, k => { ScreenSync.Shared.Stop(); lamp.SetBackKelvin(k); }, 36, false,
                shown && !lamp.BgColorMode ? Ui.KelvinPosition(lamp.BgCt) : null));
            Section(body, "Цвет", Ui.Spectrum(true, c => { ScreenSync.Shared.Stop(); lamp.SetBackRgb(Palette.ToRgb(c)); }, null, 36, false,
                shown && lamp.BgColorMode ? Ui.HuePosition(lamp.BgColor) : null));
        }
        else
        {
            body.Children.Add(Ui.Wrap("Задняя часть управляется напрямую по домашней сети. Проверьте, что компьютер и лампа в одной сети, а в приложении Yeelight у лампы включено «Управление по локальной сети».", 13));
            body.Children.Add(Ui.Spacer(16));
            var b = Ui.Pill(lamp.Searching ? "Ищем…" : "Найти лампу", () => { lamp.Rediscover(); Render(); }, true, "\uE721", 38);
            b.HorizontalAlignment = HorizontalAlignment.Left;
            body.Children.Add(b);
            body.Children.Add(Ui.Spacer(10));
            body.Children.Add(Ui.Wrap("Адрес можно указать вручную: Настройки → «Лампа на мониторе».", 12));
        }
        return card;
    }

    /// Сцены лампы — две колонки капсул, включённая — коралловая
    Border ScenesCard(Device d)
    {
        var s = new StackPanel();
        var cap = Ui.Caps("Сцены", 11); cap.Margin = new Thickness(0, 0, 0, 16);
        s.Children.Add(cap);
        var grid = new UniformGrid { Columns = 2 };
        var current = home.IsOn(d) ? d.CurrentScene : null;
        foreach (var (id, name) in d.Scenes)
        {
            var sel = id == current;
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(new Ellipse { Width = 12, Height = 12, Fill = SceneBrush(id), Stroke = sel ? Brushes.White : null, StrokeThickness = 1.5, VerticalAlignment = VerticalAlignment.Center });
            var l = Ui.Label(name, 14, FontWeights.SemiBold, sel ? Brushes.White : Ui.Text); l.Margin = new Thickness(11, 0, 0, 0);
            row.Children.Add(l);
            var bg = new Border
            {
                Child = row, Height = 46, Padding = new Thickness(16, 0, 12, 0), CornerRadius = new CornerRadius(23), Margin = new Thickness(0, 0, 10, 10),
                Background = sel ? Ui.Coral : Brushes.Transparent, BorderBrush = sel ? Brushes.Transparent : Ui.Border, BorderThickness = new Thickness(1.2),
            };
            if (!sel)
            {
                Ui.HoverFill(bg, Brushes.Transparent, Ui.Fill);
            }
            grid.Children.Add(Ui.Plain(bg, () => _ = home.SetScene(d, id)));
        }
        s.Children.Add(grid);
        var card = Ui.CardBox(s, 22, 20);
        card.Width = 380; card.Margin = new Thickness(16, 0, 0, 0);
        return card;
    }

    static Brush SceneBrush(string id)
    {
        var colors = Palette.SceneColors(id);
        if (colors.Length == 1) return new SolidColorBrush(colors[0]);
        var stops = new GradientStopCollection();
        for (int i = 0; i < colors.Length; i++) stops.Add(new GradientStop(colors[i], i / (double)(colors.Length - 1)));
        return new LinearGradientBrush(stops, new Point(0, 0), new Point(1, 1));
    }
}

/// Кондиционер — как на Mac: режим и переключатель, кольцо температуры с − / +, режимы, вентилятор
public sealed class ACPanel : PanelWindow
{
    readonly string deviceId;
    public ACPanel(Device d) : base(d.Name) { deviceId = d.Id; Render(); }

    protected override UIElement Build()
    {
        if (home.Find(deviceId) is not { } d) return Ui.Label("Устройство не найдено", 14, null, Ui.Secondary);
        var on = d.IsOn;
        var mode = d.Mode("thermostat");
        var tint = on && mode != null ? new SolidColorBrush(AC.ModeColor(mode)) : Ui.Secondary;
        var p = new StackPanel { Width = 400 };

        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 22) };
        var sw = Ui.Switch(on, v => _ = home.Toggle(d, v)); DockPanel.SetDock(sw, Dock.Right); head.Children.Add(sw);
        var t = new StackPanel();
        t.Children.Add(Ui.Caps("Климат"));
        t.Children.Add(Ui.Label(on ? (mode != null ? AC.ModeTitle(mode) : "Включён") : "Выключен", 21, FontWeights.SemiBold, on && mode != null ? tint : Ui.Text));
        head.Children.Add(t);
        p.Children.Add(head);

        // температура
        if (d.TargetTempCap != null)
        {
            var temp = d.TargetTemp ?? 24;
            var (mn, mx) = d.TargetTempRange;
            var ring = new Grid { Width = 140, Height = 140 };
            ring.Children.Add(new Ellipse { Stroke = Ui.Fill, StrokeThickness = 10 });
            ring.Children.Add(Ui.Arc(140, Math.Max(0.04, (temp - mn) / (double)Math.Max(1, mx - mn)), ((SolidColorBrush)tint).Color, 10));
            var label = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            var big = Ui.Label($"{temp}°", 44, FontWeights.SemiBold); big.HorizontalAlignment = HorizontalAlignment.Center;
            var small = Ui.Label("цель", 11, null, Ui.Secondary); small.HorizontalAlignment = HorizontalAlignment.Center;
            label.Children.Add(big); label.Children.Add(small);
            ring.Children.Add(label);
            var tr = new DockPanel { Margin = new Thickness(4, 0, 4, 24) };
            var minus = Ui.Circle("\uE738", () => _ = home.SetTargetTemp(d, temp - 1), "Холоднее", 48);
            var plus = Ui.Circle("\uE710", () => _ = home.SetTargetTemp(d, temp + 1), "Теплее", 48);
            minus.IsEnabled = temp > mn; plus.IsEnabled = temp < mx;
            DockPanel.SetDock(minus, Dock.Left); DockPanel.SetDock(plus, Dock.Right);
            tr.Children.Add(minus); tr.Children.Add(plus); tr.Children.Add(ring);
            p.Children.Add(tr);
        }

        var modes = d.Modes("thermostat").OrderBy(m => { var i = Array.IndexOf(AC.ModeOrder, m); return i < 0 ? 99 : i; }).ToList();
        if (modes.Count > 0)
        {
            var cap = Ui.Caps("Режим", 10); cap.Margin = new Thickness(0, 0, 0, 8); p.Children.Add(cap);
            var grid = new UniformGrid { Rows = 1, Margin = new Thickness(0, 0, -8, 22) };
            foreach (var m in modes)
            {
                var sel = on && mode == m;
                var c = AC.ModeColor(m);
                var col = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                col.Children.Add(Ui.Icon(AC.ModeGlyph(m), 18, sel ? Brushes.White : new SolidColorBrush(c)));
                var l = Ui.Label(AC.ModeShort(m), 12, FontWeights.SemiBold, sel ? Brushes.White : Ui.Text);
                l.HorizontalAlignment = HorizontalAlignment.Center; l.Margin = new Thickness(0, 7, 0, 0);
                col.Children.Add(l);
                var bg = new Border
                {
                    Child = col, Height = 66, Padding = new Thickness(6, 0, 6, 0), CornerRadius = new CornerRadius(12), Margin = new Thickness(0, 0, 8, 0),
                    Background = sel ? new SolidColorBrush(c) : Ui.Fill, BorderBrush = sel ? Brushes.Transparent : Ui.Border, BorderThickness = new Thickness(1),
                };
                grid.Children.Add(Ui.Plain(bg, () => _ = home.SetMode(d, "thermostat", m), AC.ModeTitle(m)));
            }
            p.Children.Add(grid);
        }

        var fans = d.Modes("fan_speed").OrderBy(f => { var i = Array.IndexOf(AC.FanOrder, f); return i < 0 ? 99 : i; }).ToList();
        if (fans.Count > 0)
        {
            var cap = Ui.Caps("Вентилятор", 10); cap.Margin = new Thickness(0, 0, 0, 8); p.Children.Add(cap);
            var grid = new UniformGrid { Rows = 1, Margin = new Thickness(0, 0, -6, 0) };
            var fan = d.Mode("fan_speed");
            foreach (var f in fans)
            {
                var sel = fan == f;
                var l = Ui.Label(AC.FanTitle(f), 11.5, FontWeights.SemiBold, sel ? Brushes.White : Ui.Text); l.HorizontalAlignment = HorizontalAlignment.Center;
                var bg = new Border
                {
                    Child = l, Height = 32, CornerRadius = new CornerRadius(16), Margin = new Thickness(0, 0, 6, 0),
                    Background = sel ? Ui.Coral : Ui.Fill, BorderBrush = sel ? Brushes.Transparent : Ui.Border, BorderThickness = new Thickness(1),
                };
                grid.Children.Add(Ui.Plain(bg, () => _ = home.SetMode(d, "fan_speed", f)));
            }
            p.Children.Add(grid);
        }
        return p;
    }
}

/// Набор любимых цветов: от 1 до 6. Выбрать кружок → поправить цвет (HEX, R/G/B, спектр), «+» — добавить.
public sealed class FavoriteEditor : Window
{
    readonly Home home = Home.Shared;
    int selected;

    public static void Open(Window owner)
    {
        var w = new FavoriteEditor { Owner = owner };
        w.ShowDialog();
    }

    FavoriteEditor()
    {
        Title = "Набор цветов";
        Width = 420; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
        Background = Ui.Background; WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false;
        Ui.DarkTitleBar(this);
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Render();
    }

    List<int> Colors => home.Settings.FavoriteColors;

    void Set(int rgb)
    {
        if (selected >= Colors.Count || Colors[selected] == rgb) return;
        Colors[selected] = rgb;
        home.SettingsChanged();
        Render();
    }

    void Render()
    {
        if (Colors.Count == 0) Colors.Add(0x8B5CF6);
        selected = Math.Clamp(selected, 0, Colors.Count - 1);
        var p = new StackPanel { Margin = new Thickness(24, 20, 24, 24) };
        p.Children.Add(Ui.Label("Набор цветов", 22, FontWeights.Bold));
        p.Children.Add(Ui.Wrap("Эти цвета — в панелях ламп, в «Один цвет» и в виджете. От 1 до 6."));
        p.Children.Add(Ui.Spacer(18));

        var dots = new StackPanel { Orientation = Orientation.Horizontal };
        for (int i = 0; i < Colors.Count; i++)
        {
            var idx = i;
            var g = new Grid { Width = 44, Height = 44, Margin = new Thickness(0, 0, 8, 0) };
            if (i == selected) g.Children.Add(new Ellipse { Stroke = Ui.Coral, StrokeThickness = 2 });
            g.Children.Add(new Ellipse { Width = 34, Height = 34, Fill = new SolidColorBrush(Palette.FromRgb(Colors[i])), Stroke = Ui.Border, StrokeThickness = 1 });
            dots.Children.Add(Ui.Plain(g, () => { selected = idx; Render(); }));
        }
        if (Colors.Count < 6)
        {
            var plus = new Grid { Width = 44, Height = 44 };
            plus.Children.Add(new Ellipse { Width = 34, Height = 34, Stroke = Ui.Secondary, StrokeThickness = 1.2, StrokeDashArray = new DoubleCollection { 3, 3 } });
            plus.Children.Add(Ui.Icon("\uE710", 13, Ui.Secondary));
            dots.Children.Add(Ui.Plain(plus, () => { Colors.Add(0xFFFFFF); selected = Colors.Count - 1; home.SettingsChanged(); Render(); }, "Добавить цвет"));
        }
        p.Children.Add(dots);
        p.Children.Add(Ui.Spacer(20));

        var c = Palette.FromRgb(Colors[selected]);
        var edit = new DockPanel();
        edit.Children.Add(new Border { Width = 64, Height = 64, CornerRadius = new CornerRadius(16), Background = new SolidColorBrush(c), BorderBrush = Ui.Border, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 16, 0) });
        DockPanel.SetDock(edit.Children[0], Dock.Left);
        var fields = new StackPanel();
        var (hexBox, hex) = Ui.Input("#RRGGBB", "#" + Colors[selected].ToString("X6"));
        hex.LostFocus += (_, _) => ApplyHex(hex.Text);
        hex.KeyDown += (_, e) => { if (e.Key == Key.Enter) ApplyHex(hex.Text); };
        fields.Children.Add(hexBox);
        var rgbRow = new UniformGrid { Columns = 3, Margin = new Thickness(0, 8, -8, 0) };
        foreach (var (name, shift) in new[] { ("R", 16), ("G", 8), ("B", 0) })
        {
            var (box, input) = Ui.Input(name, ((Colors[selected] >> shift) & 0xFF).ToString());
            box.Margin = new Thickness(0, 0, 8, 0); box.Padding = new Thickness(10, 6, 10, 6);
            box.ToolTip = name;
            void Apply()
            {
                if (!int.TryParse(input.Text, out var v)) return;
                v = Math.Clamp(v, 0, 255);
                Set((Colors[selected] & ~(0xFF << shift)) | (v << shift));
            }
            input.LostFocus += (_, _) => Apply();
            input.KeyDown += (_, e) => { if (e.Key == Key.Enter) Apply(); };
            rgbRow.Children.Add(box);
        }
        fields.Children.Add(rgbRow);
        edit.Children.Add(fields);
        p.Children.Add(edit);

        var cap = Ui.Caps("Цвет"); cap.Margin = new Thickness(0, 20, 0, 10); p.Children.Add(cap);
        p.Children.Add(Ui.Spectrum(true, col => Set(Palette.ToRgb(col)), null, 32, false, Ui.HuePosition(c)));
        var cap2 = Ui.Caps("Белый"); cap2.Margin = new Thickness(0, 16, 0, 10); p.Children.Add(cap2);
        p.Children.Add(Ui.Spectrum(false, _ => { }, k => Set(Palette.ToRgb(Palette.FromKelvin(k))), 32, false));
        p.Children.Add(Ui.Spacer(22));

        var bottom = new DockPanel();
        // «Готово» сначала применяет введённый HEX (кнопки не забирают фокус — поле само не «отпускается»)
        var done = Ui.Pill("Готово", () => { ApplyHex(hex.Text); Close(); }, true, null, 36);
        DockPanel.SetDock(done, Dock.Right); bottom.Children.Add(done);
        if (Colors.Count > 1)
        {
            var del = Ui.Pill("Удалить цвет", () => { Colors.RemoveAt(selected); selected = Math.Max(0, selected - 1); home.SettingsChanged(); Render(); }, false, "\uE74D", 36);
            del.HorizontalAlignment = HorizontalAlignment.Left;
            bottom.Children.Add(del);
        }
        p.Children.Add(bottom);
        Content = p;
    }

    void ApplyHex(string text)
    {
        var t = text.Trim().TrimStart('#');
        if (t.Length == 3) t = string.Concat(t.Select(ch => $"{ch}{ch}"));
        if (t.Length == 6 && int.TryParse(t, System.Globalization.NumberStyles.HexNumber, null, out var v)) Set(v);
    }
}
