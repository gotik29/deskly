using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Deskly;

// Страницы «Рабочее место» и «Виджеты» главного окна
public sealed partial class MainWindow
{
    bool deskSubscribed;

    /// Заряд, музыка и подсветка обновляют страницу — подписываемся один раз, когда её открыли
    void DeskServices()
    {
        if (deskSubscribed) return;
        deskSubscribed = true;
        Batteries.Shared.Changed += OnChanged; Batteries.Shared.Start();
        Media.Shared.Changed += OnChanged; Media.Shared.Start();
        Rgb.Shared.Changed += OnChanged; Rgb.Shared.Start();
        Closed += (_, _) => { Batteries.Shared.Changed -= OnChanged; Batteries.Shared.Stop(); Media.Shared.Changed -= OnChanged; Rgb.Shared.Changed -= OnChanged; };
    }

    static StackPanel Page(string title, string? subtitle = null)
    {
        var page = new StackPanel { Margin = new Thickness(34, 26, 34, 36) };
        page.Children.Add(Ui.Label(title, 34, FontWeights.Bold));
        if (subtitle != null) { var s = Ui.Wrap(subtitle, 13); s.Margin = new Thickness(0, 4, 0, 0); page.Children.Add(s); }
        page.Children.Add(Ui.Spacer(24));
        return page;
    }

    static FrameworkElement Head(string glyph, string title, UIElement? right = null)
    {
        var d = new DockPanel { Margin = new Thickness(2, 0, 0, 14) };
        if (right != null) { DockPanel.SetDock(right, Dock.Right); d.Children.Add(right); }
        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(Ui.Icon(glyph, 16, Ui.Coral));
        var c = Ui.Caps(title, 12); c.Margin = new Thickness(10, 0, 0, 0); left.Children.Add(c);
        d.Children.Add(left);
        return d;
    }

    static Border Card(UIElement child, double width = double.NaN)
    {
        var b = Ui.CardBox(child, 22, 20);
        b.Width = width;
        b.Margin = new Thickness(0, 0, 16, 16);
        b.VerticalAlignment = VerticalAlignment.Top;
        return b;
    }

    /// «СЗАДИ / 80%» и переключатель
    static DockPanel PartHead(string caption, string value, bool? on, Action<bool>? toggle)
    {
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
        if (on.HasValue && toggle != null) { var sw = Ui.Switch(on.Value, toggle); DockPanel.SetDock(sw, Dock.Right); head.Children.Add(sw); }
        var t = new StackPanel();
        t.Children.Add(Ui.Caps(caption, 11));
        t.Children.Add(Ui.Label(value, 28, FontWeights.SemiBold));
        head.Children.Add(t);
        return head;
    }

    static UIElement Section(string caption, UIElement content)
    {
        var s = new StackPanel();
        var c = Ui.Caps(caption); c.Margin = new Thickness(0, 18, 0, 10);
        s.Children.Add(c); s.Children.Add(content);
        return s;
    }

    // MARK: рабочее место

    UIElement DeskView()
    {
        DeskServices();
        var page = Page("Рабочее место", "Компьютер, подсветка, заряд беспроводных устройств и музыка.");
        var wrap = new WrapPanel();
        pcHost = new ContentControl { Content = PcCard() };
        wrap.Children.Add(pcHost);
        wrap.Children.Add(RgbCard());
        wrap.Children.Add(BatteryCard());
        wrap.Children.Add(MusicCard());
        page.Children.Add(wrap);
        return page;
    }

    bool sysSubscribed;
    ContentControl? pcHost;

    /// Раз в секунду обновляем только карточку «Компьютер», а не всю страницу
    void OnSysMon()
    {
        // под мышью не перестраиваем — иначе пропадают подсказки и подсветка кнопок
        if (pcHost == null || section != "desk" || Mouse.Captured != null || pcHost.IsMouseOver) return;
        pcHost.Content = PcCard();
    }

    /// Нагрузку и температуры опрашиваем, только пока открыта страница «Рабочее место»
    void SysMonFor(string page)
    {
        var want = page == "desk";
        if (want == sysSubscribed) return;
        sysSubscribed = want;
        if (want) { SysMon.Shared.Changed += OnSysMon; SysMon.Shared.Subscribe(); }
        else { SysMon.Shared.Changed -= OnSysMon; SysMon.Shared.Unsubscribe(); pcHost = null; }
    }

    /// Компьютер: нагрузка, температуры, сеть, вентиляторы
    UIElement PcCard()
    {
        var m = SysMon.Shared;
        var s = new StackPanel { Width = 340 };
        s.Children.Add(Head("\uE9D9", "Компьютер"));
        UIElement Row(string title, string value, double pct, Color c)
        {
            var st = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            var d = new DockPanel();
            var v = Ui.Label(value, 13, FontWeights.SemiBold); DockPanel.SetDock(v, Dock.Right); d.Children.Add(v);
            d.Children.Add(Ui.Label(title, 13, FontWeights.Medium, Ui.Secondary));
            st.Children.Add(d);
            var bar = Ui.LevelBar(pct, c, 6, "pc:" + title); bar.Margin = new Thickness(0, 6, 0, 0);
            st.Children.Add(bar);
            return st;
        }
        Color Heat(double v, double warn, double hot) => v >= hot ? Color.FromRgb(0xFF, 0x45, 0x3A) : v >= warn ? Color.FromRgb(0xFF, 0x9F, 0x0A) : Palette.Coral;
        Color CpuHeat() => m.CpuTemp is { } t ? Heat(t, 75, 90) : Heat(m.Cpu, 80, 95);
        Color GpuHeat() => m.GpuTemp is { } t ? Heat(t, 75, 85) : Heat(m.Gpu, 85, 97);
        string T(double? t) => t is { } x ? $" · {x:0}°" : "";
        s.Children.Add(Row(m.CpuName, $"{m.Cpu:0}%{T(m.CpuTemp)}", m.Cpu, CpuHeat()));
        if (m.Gpu >= 0) s.Children.Add(Row(m.GpuName, $"{m.Gpu:0}%{T(m.GpuTemp)}", m.Gpu, GpuHeat()));
        s.Children.Add(Row("Память", $"{m.RamUsedGb:0.0} из {m.RamTotalGb:0} ГБ", m.Ram, Heat(m.Ram, 80, 92)));
        var net = Ui.Label($"Сеть  ↓ {SysMon.Speed(m.NetDown)}   ↑ {SysMon.Speed(m.NetUp)}", 12.5, null, Ui.Secondary);
        s.Children.Add(net);

        var fc = Ui.Caps("Вентиляторы"); fc.Margin = new Thickness(0, 20, 0, 10); s.Children.Add(fc);
        if (!m.SensorsChecked) { s.Children.Add(Ui.Label("Проверяю датчики…", 13, null, Ui.Secondary)); return Card(s); }
        if (!m.Sensors)
        {
            if (m.GpuFan >= 0)
            {
                var gf = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
                var v = Ui.Label($"{m.GpuFan}%", 13, FontWeights.SemiBold); DockPanel.SetDock(v, Dock.Right); gf.Children.Add(v);
                gf.Children.Add(Ui.Label("Вентилятор видеокарты", 13, null, Ui.Secondary));
                s.Children.Add(gf);
            }
            if (Sensors.InstallingSince is { } since && (DateTime.Now - since).TotalSeconds < 120)
            {
                // после «Включить датчики»: ставим драйвер и помощника — ждём первого ответа
                s.Children.Add(Ui.Label("Включаю датчики…", 15, FontWeights.SemiBold));
                s.Children.Add(Ui.Wrap("Ставлю драйвер датчиков и запускаю помощника — обычно до минуты.", 12));
                return Card(s);
            }
            var intro = Ui.Wrap("Температура процессора, обороты и скорость вентиляторов — встроенными датчиками. Windows один раз спросит разрешение.", 12.5);
            intro.ToolTip = "Deskly поставит подписанный драйвер датчиков PawnIO (его же используют Fan Control и LibreHardwareMonitor) и дальше будет включать датчики сам при входе в Windows.";
            s.Children.Add(intro);
            if (Sensors.Declined) s.Children.Add(Ui.Wrap("Разрешение не дано — нажмите ещё раз и выберите «Да».", 12, Ui.Warning));
            var en = Ui.Pill("Включить датчики", () => { Sensors.Enable(); pcHost!.Content = PcCard(); }, true, "\uE9D9", 38);
            en.HorizontalAlignment = HorizontalAlignment.Left; en.Margin = new Thickness(0, 12, 0, 0);
            s.Children.Add(en);
            var alt = Ui.Wrap("Или через LibreHardwareMonitor, если она у вас уже есть: " + SysMon.LhmHint, 11.5);
            alt.Margin = new Thickness(0, 10, 0, 0);
            s.Children.Add(alt);
            return Card(s);
        }
        if (m.Fans.Count == 0) s.Children.Add(Ui.Label("Датчики оборотов не найдены", 13, null, Ui.Secondary));
        foreach (var f in m.Fans)
        {
            var d = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var v = Ui.Label($"{f.Rpm} об/мин", 13, FontWeights.SemiBold); DockPanel.SetDock(v, Dock.Right); d.Children.Add(v);
            d.Children.Add(Ui.Label(f.Name, 13, null, Ui.Secondary));
            s.Children.Add(d);
        }
        if (m.Controls.Count > 0)
        {
            var sc = Ui.Caps("Скорость"); sc.Margin = new Thickness(0, 14, 0, 10); s.Children.Add(sc);
            var modes = new UniformGrid { Columns = 4, Margin = new Thickness(0, 0, -8, 12) };
            foreach (var (id, title, pct) in SysMon.FanModes)
            {
                var sel = (m.FanMode ?? "auto") == id;
                var b = new Border { Height = 34, CornerRadius = new CornerRadius(17), Margin = new Thickness(0, 0, 8, 0),
                    Background = sel ? Ui.Coral : Ui.Fill, BorderBrush = sel ? Brushes.Transparent : Ui.Border, BorderThickness = new Thickness(1),
                    Child = Ui.Label(title, 12.5, FontWeights.SemiBold, sel ? Brushes.White : Ui.Text) };
                ((TextBlock)b.Child).HorizontalAlignment = HorizontalAlignment.Center;
                modes.Children.Add(Ui.Plain(b, () => { _ = m.SetMode(id); pcHost!.Content = PcCard(); }, pct is { } p ? $"Все вентиляторы — {p}%" : "Вернуть управление материнской плате"));
            }
            s.Children.Add(modes);
            foreach (var c in m.Controls)
            {
                var d = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
                var v = Ui.Label($"{c.Percent}%", 12.5, FontWeights.SemiBold); v.Width = 44; v.TextAlignment = TextAlignment.Right; DockPanel.SetDock(v, Dock.Right); d.Children.Add(v);
                var name = Ui.Label(c.Name, 12.5, null, Ui.Secondary); name.Width = 120; DockPanel.SetDock(name, Dock.Left); d.Children.Add(name);
                var id = c.Id;
                d.Children.Add(Ui.BrightnessBar(c.Percent, Palette.Coral, x => { m.FanMode = "custom"; _ = m.SetFan(id, Math.Max(20, x)); }, 8, x => v.Text = $"{Math.Max(20, x)}%"));
                s.Children.Add(d);
            }
            s.Children.Add(Ui.Wrap("Ниже 20% не опускаем — чтобы охлаждение не остановилось. «Авто» возвращает управление материнской плате.", 11.5));
        }
        return Card(s);
    }

    /// Лампа на мониторе по домашней сети: спереди и сзади, цвета экрана
    UIElement LampCard()
    {
        var lamp = home.Lamp;
        var s = new StackPanel();
        s.Children.Add(Head("\uE781", "Лампа на мониторе"));
        if (!lamp.Reachable)
        {
            s.Children.Add(Ui.Label(lamp.Searching ? "Ищу лампу в сети…" : "Лампа не найдена", 18, FontWeights.SemiBold));
            var t = Ui.Wrap("Yeelight Light Bar Pro. В приложении Yeelight включите у лампы «Управление по локальной сети». Компьютер и лампа должны быть в одной сети.", 13);
            t.Margin = new Thickness(0, 8, 0, 14); t.MaxWidth = 380;
            s.Children.Add(t);
            var b = Ui.Pill(lamp.Searching ? "Ищу…" : "Найти лампу", () => { lamp.Rediscover(); Render(); }, true, "\uE721", 38);
            b.HorizontalAlignment = HorizontalAlignment.Left;
            s.Children.Add(b);
            return Card(s, 420);
        }
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });

        var front = new StackPanel();
        TextBlock? fv = null;
        var fh = PartHead("Спереди", lamp.MainOn ? $"{lamp.MainBright}%" : "Выключено", lamp.MainOn, v => lamp.SetMainPower(v));
        fv = (TextBlock)((StackPanel)fh.Children[^1]).Children[1];
        front.Children.Add(fh);
        front.Children.Add(Ui.BrightnessBar(lamp.MainOn ? lamp.MainBright : 0, Palette.FromKelvin(4500),
            v => { if (v < 1) lamp.SetMainPower(false); else lamp.SetMainBright(v); }, 48, v => fv.Text = v < 1 ? "Выключено" : $"{v}%"));
        grid.Children.Add(front);

        var back = new StackPanel();
        var bh = PartHead("Сзади", ScreenSync.Shared.Enabled ? "Цвета экрана" : lamp.BgOn ? $"{lamp.BgBright}%" : "Выключено", lamp.BgOn, v => lamp.SetBackPower(v));
        var bv = (TextBlock)((StackPanel)bh.Children[^1]).Children[1];
        back.Children.Add(bh);
        back.Children.Add(Ui.BrightnessBar(lamp.BgOn ? lamp.BgBright : 0, lamp.BgColor,
            v => { if (v < 1) lamp.SetBackPower(false); else lamp.SetBackBright(v); }, 48, v => bv.Text = v < 1 ? "Выключено" : $"{v}%"));
        var screen = new DockPanel { Margin = new Thickness(0, 16, 0, 0) };
        var sw = Ui.Switch(ScreenSync.Shared.Enabled, _ => ScreenSync.Shared.Toggle()); DockPanel.SetDock(sw, Dock.Right); screen.Children.Add(sw);
        var st = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        st.Children.Add(Ui.Label("Цвета экрана", 14, FontWeights.SemiBold));
        st.Children.Add(ScreenSync.Shared.Problem is { } prob ? Ui.Wrap(prob, 11.5, Ui.Warning)
            : LanPresence.Shared.RemoteText is { } rt ? Ui.Wrap(rt + ". Включите здесь — там остановится.", 11.5, Ui.Violet)
            : Ui.Label("Подсветка повторяет экран", 11.5, null, Ui.Secondary));
        screen.Children.Add(st);
        back.Children.Add(screen);
        var shown = lamp.BgOn && !ScreenSync.Shared.Enabled;
        back.Children.Add(Section("Любимые", Ui.Favorites(home.Settings.FavoriteColors, c => { ScreenSync.Shared.Stop(); lamp.SetBackRgb(Palette.ToRgb(c)); }, 32, () => FavoriteEditor.Open(this), 8)));
        back.Children.Add(Section("Цвет", Ui.Spectrum(true, c => { ScreenSync.Shared.Stop(); lamp.SetBackRgb(Palette.ToRgb(c)); }, null, 32, false,
            shown && lamp.BgColorMode ? Ui.HuePosition(lamp.BgColor) : null)));
        Grid.SetColumn(back, 2);
        grid.Children.Add(back);
        s.Children.Add(grid);
        return Card(s);
    }

    /// Подсветка компьютера через OpenRGB
    UIElement RgbCard()
    {
        var r = Rgb.Shared;
        var set = home.Settings;
        var s = new StackPanel { Width = 340 };
        var dockNote = Mchose.DockPresent ? (r.Connected ? " + док MCHOSE" : "док MCHOSE") : "";
        s.Children.Add(Head("\uE790", "Подсветка ПК"));
        var sub = Ui.Label(r.Connected ? Devices(r.Devices.Count) + dockNote : Mchose.DockPresent ? dockNote : "не подключено", 12, null, Ui.Secondary);
        sub.Margin = new Thickness(2, -8, 0, 12); s.Children.Add(sub);
        if (!r.Connected && !Mchose.DockPresent)
        {
            s.Children.Add(Ui.Label("OpenRGB не запущен", 18, FontWeights.SemiBold));
            var t = Ui.Wrap("Вентиляторы, память, материнская плата и видеокарта с подсветкой управляются через бесплатную программу OpenRGB. Установите её, включите «SDK Server» (вкладка SDK Server → Start Server) и оставьте запущенной — Deskly подключится сам.", 13);
            t.Margin = new Thickness(0, 8, 0, 14);
            s.Children.Add(t);
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(Ui.Pill("Скачать OpenRGB", () => Open("https://openrgb.org"), true, "\uE896", 36));
            row.Children.Add(new Border { Width = 8 });
            row.Children.Add(Ui.Pill("Подключить", () => { r.Reconnect(); Render(); }, false, "\uE72C", 36));
            s.Children.Add(row);
            return Card(s);
        }
        // «Свой» — раскраска из редактора подсветки (появляется, когда в нём есть вентиляторы)
        var modeList = new List<(string, string)> { ("off", "Выкл"), ("color", "Цвет"), ("effect", "Эффект"), ("lamp", "Лампа"), ("screen", "Экран") };
        if (set.RgbGroups.Any(g => g.Fans > 0)) modeList.Insert(3, ("custom", "Свой"));
        var modes = new UniformGrid { Columns = modeList.Count, Margin = new Thickness(0, 0, -8, 0) };
        foreach (var (id, title) in modeList)
        {
            var sel = set.RgbMode == id;
            var b = new Border
            {
                Height = 34, CornerRadius = new CornerRadius(17), Margin = new Thickness(0, 0, 8, 0),
                Background = sel ? Ui.Coral : Ui.Fill, BorderBrush = sel ? Brushes.Transparent : Ui.Border, BorderThickness = new Thickness(1),
                Child = Ui.Label(title, modeList.Count > 5 ? 11.5 : 12.5, FontWeights.SemiBold, sel ? Brushes.White : Ui.Text),
            };
            ((TextBlock)b.Child).HorizontalAlignment = HorizontalAlignment.Center;
            modes.Children.Add(Ui.Plain(b, () => { r.SetMode(id); Render(); }));
        }
        s.Children.Add(modes);
        var editor = Ui.Pill("Редактор подсветки", () => LightEditor.Open(this), set.RgbGroups.Count == 0, "", 34);
        editor.HorizontalAlignment = HorizontalAlignment.Left; editor.Margin = new Thickness(0, 12, 0, 0);
        editor.ToolTip = "Схема корпуса: каждый вентилятор своим цветом, эффекты по корпусу";
        s.Children.Add(editor);
        var hint = set.RgbMode switch
        {
            "lamp" => home.Lamp.Reachable ? "Подсветка повторяет заднюю часть лампы на мониторе." : "Лампа на мониторе не найдена в сети — подсветка погашена.",
            "screen" => "Подсветка повторяет цвета экрана — как фоновая подсветка за монитором.",
            "off" => "Подсветка выключена.",
            "effect" => set.RgbGroups.Any(g => g.Fans > 0) ? "Эффект идёт по корпусу — как настроено в редакторе подсветки." : "Эффект рисует Deskly — одинаково и синхронно на всех устройствах.",
            "custom" => "Каждый вентилятор — своим цветом, как раскрашено в редакторе подсветки.",
            "none" => "Deskly пока не трогает подсветку — эффекты OpenRGB работают как есть. Выберите режим.",
            _ => "Один цвет на всех устройствах.",
        };
        var h = Ui.Wrap(hint, 12); h.Margin = new Thickness(0, 10, 0, 0); s.Children.Add(h);
        if (set.RgbMode == "effect")
        {
            // эффекты: волна, радуга, дыхание, переливы, огонь, неон — и скорость
            var fx = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
            foreach (var (id, title) in Rgb.Effects)
            {
                var sel = set.RgbEffect == id;
                var b = new Border { Height = 32, Padding = new Thickness(14, 0, 14, 0), CornerRadius = new CornerRadius(16), Margin = new Thickness(0, 0, 8, 8),
                    Background = sel ? Ui.Violet : Ui.Fill, BorderBrush = sel ? Brushes.Transparent : Ui.Border, BorderThickness = new Thickness(1),
                    Child = Ui.Label(title, 12.5, FontWeights.SemiBold, sel ? Brushes.White : Ui.Text) };
                fx.Children.Add(Ui.Plain(b, () => { r.SetEffect(id); Render(); }));
            }
            s.Children.Add(fx);
            s.Children.Add(Section("Скорость", Ui.BrightnessBar(set.RgbSpeed, Palette.Violet, v => r.SetSpeed(v), 8)));
        }
        // цвет нужен в режиме «Цвет» и в эффектах одного цвета (дыхание, заполнение)
        var usesColor = set.RgbMode == "color" || set.RgbMode == "effect" && set.RgbEffect is "breath" or "fill" or "spin";
        if (usesColor || set.RgbMode is "none" or "off")
        {
            var cap = set.RgbMode is "none" or "off" ? "Цвет (включит режим «Цвет»)" : "Любимые";
            s.Children.Add(Section(cap, Ui.Favorites(set.FavoriteColors, c => { r.SetColor(Palette.ToRgb(c)); Render(); }, 32, () => FavoriteEditor.Open(this), 8)));
            s.Children.Add(Section("Цвет", Ui.Spectrum(true, c => { r.SetColor(Palette.ToRgb(c)); Render(); }, null, 32, false,
                usesColor ? Ui.HuePosition(Palette.FromRgb(set.RgbColor)) : null)));
        }
        if (set.RgbMode != "off")
            s.Children.Add(Section("Яркость", Ui.BrightnessBar(set.RgbBrightness, Palette.FromRgb(set.RgbColor), v => r.SetBrightness(v), 8)));
        var boot = new DockPanel { Margin = new Thickness(0, 18, 0, 0) };
        var bsw = Ui.Switch(set.RgbStartup, v => { set.RgbStartup = v; set.Save(); Render(); }); DockPanel.SetDock(bsw, Dock.Right); boot.Children.Add(bsw);
        var show = Ui.Circle("\uE768", () => r.ShowWelcome(), "Показать сейчас", 30); show.Margin = new Thickness(0, 0, 10, 0);
        DockPanel.SetDock(show, Dock.Right); boot.Children.Add(show);
        var bt = new StackPanel();
        bt.Children.Add(Ui.Label("Красиво при включении", 13.5, FontWeights.SemiBold));
        bt.Children.Add(Ui.Label(set.RgbMode == "none" ? "Заработает, когда выберете режим" : "Волна света при запуске Deskly (вместе с Windows)", 11.5, null, Ui.Secondary));
        boot.Children.Add(bt);
        s.Children.Add(boot);
        if (r.Devices.Count > 0)
        {
            var names = Ui.Wrap(string.Join(" · ", r.Devices.Select(d => d.Name)), 11.5);
            names.Margin = new Thickness(0, 14, 0, 0);
            s.Children.Add(names);
        }
        return Card(s);
    }

    UIElement BatteryCard()
    {
        var s = new StackPanel { Width = 300 };
        s.Children.Add(Head("\uE83F", "Заряд устройств"));
        var list = Batteries.Shared.Visible;
        var hidden = Batteries.Shared.Items.Count - list.Count;
        if (list.Count == 0 && hidden == 0)
        {
            s.Children.Add(Ui.Label(Batteries.Shared.Loaded ? "Нет устройств с данными о заряде" : "Ищу устройства…", 14, FontWeights.SemiBold));
            var t = Ui.Wrap("Windows знает заряд подключённых по Bluetooth наушников, мышей, клавиатур и геймпадов. Устройства с собственным приёмником (USB-донглом) заряд Windows обычно не сообщают.", 12);
            t.Margin = new Thickness(0, 8, 0, 0);
            s.Children.Add(t);
        }
        foreach (var b in list)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 14) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var low = b.Percent <= 20;
            row.Children.Add(Ui.Icon(b.Glyph, 18, Ui.Text));
            // лишнее (телефон, чужие наушники) — скрыть и со страницы, и из виджета
            var name = b.Name;
            var hide = Ui.Circle("\uE711", () => { Batteries.Shared.Hide(name); Render(); }, "Не показывать", 26, Ui.Secondary);
            hide.Margin = new Thickness(10, 0, 0, 0); hide.VerticalAlignment = VerticalAlignment.Center;
            // крестик — только при наведении на строку, чтобы не промахнуться
            hide.Opacity = 0; row.Background = Brushes.Transparent;
            row.MouseEnter += (_, _) => hide.Opacity = 1; row.MouseLeave += (_, _) => hide.Opacity = 0;
            Grid.SetColumn(hide, 3); row.Children.Add(hide);
            var mid = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
            mid.Children.Add(Ui.Label(b.Name, 13.5, FontWeights.Medium));
            var bar = Ui.LevelBar(b.Percent, low ? Color.FromRgb(0xFF, 0x45, 0x3A) : Palette.Coral, 6, "bat:" + b.Name);
            bar.Margin = new Thickness(0, 6, 0, 0);
            mid.Children.Add(bar);
            Grid.SetColumn(mid, 1); row.Children.Add(mid);
            var pct = Ui.Label((b.Charging ? "⚡ " : "") + $"{b.Percent}%", 15, FontWeights.SemiBold, low ? Ui.Danger : Ui.Text);
            Grid.SetColumn(pct, 2); row.Children.Add(pct);
            s.Children.Add(row);
        }
        if (hidden > 0)
        {
            var more = Ui.Plain(Ui.Label($"Скрыто: {hidden} · показать", 12, FontWeights.SemiBold, Ui.Coral), () => { Batteries.Shared.ShowAll(); Render(); });
            more.HorizontalAlignment = HorizontalAlignment.Left;
            s.Children.Add(more);
        }
        return Card(s);
    }

    UIElement MusicCard()
    {
        var m = Media.Shared;
        var s = new StackPanel { Width = 300 };
        s.Children.Add(Head("\uE8D6", "Сейчас играет"));
        if (!m.HasSession)
        {
            s.Children.Add(Ui.Label("Ничего не играет", 14, FontWeights.SemiBold));
            var t = Ui.Wrap("Включите музыку в любом плеере — здесь появятся название, обложка и кнопки. Живая диаграмма — в виджете «Сейчас играет».", 12);
            t.Margin = new Thickness(0, 8, 0, 0);
            s.Children.Add(t);
            return Card(s);
        }
        var row = new DockPanel();
        FrameworkElement cover = m.Cover != null
            ? new Border { Width = 64, Height = 64, CornerRadius = new CornerRadius(12), Background = new ImageBrush(m.Cover) { Stretch = Stretch.UniformToFill } }
            : new Border { Width = 64, Height = 64, CornerRadius = new CornerRadius(12), Background = Ui.Fill, Child = Ui.Icon("\uE8D6", 24, Ui.Secondary) };
        DockPanel.SetDock(cover, Dock.Left); row.Children.Add(cover);
        var text = new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(Ui.Label(m.Title, 15, FontWeights.SemiBold));
        if (!string.IsNullOrEmpty(m.Artist)) text.Children.Add(Ui.Label(m.Artist, 13, null, Ui.Secondary));
        if (!string.IsNullOrEmpty(m.Source)) text.Children.Add(Ui.Label(m.Source, 11, null, Ui.Secondary));
        row.Children.Add(text);
        s.Children.Add(row);
        var controls = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 0) };
        var prev = Ui.Circle("\uE892", () => _ = m.Previous(), "Назад", 38); prev.Margin = new Thickness(6, 0, 6, 0);
        var play = Ui.Plain(new Border { Width = 46, Height = 46, CornerRadius = new CornerRadius(23), Background = Ui.Coral, Child = Ui.Icon(m.Playing ? "\uE769" : "\uE768", 17, Brushes.White) }, () => _ = m.PlayPause(), m.Playing ? "Пауза" : "Играть");
        play.Margin = new Thickness(6, 0, 6, 0);
        var next = Ui.Circle("\uE893", () => _ = m.Next(), "Дальше", 38); next.Margin = new Thickness(6, 0, 6, 0);
        controls.Children.Add(prev); controls.Children.Add(play); controls.Children.Add(next);
        s.Children.Add(controls);
        return Card(s);
    }

    // MARK: виджеты

    static readonly int[] WidgetColors = { 0xFF6B4A, 0x8B5CF6, 0x2F7BFF, 0x2EF2A0, 0xFFD60A, 0xFF4FA3, 0xFFFFFF };

    UIElement WidgetsView()
    {
        var s = home.Settings;
        var page = Page("Виджеты", "На рабочем столе, под окнами. Шестерёнка на карточке — настройки виджета: вид, шрифт, фон, цвета, размер.");

        // действия: расставить на столе, показать/спрятать, сетка
        var actions = new WrapPanel { Margin = new Thickness(0, 0, 0, 22) };
        var arrange = Ui.Pill("Расставить на столе", () => WidgetManager.Arrange(this), true, "\uE8A9", 40);
        arrange.Margin = new Thickness(0, 0, 10, 10); actions.Children.Add(arrange);
        var show = Ui.Pill(s.WidgetsHidden ? "Показать виджеты" : "Спрятать виджеты", () => { s.WidgetsHidden = !s.WidgetsHidden; s.Save(); WidgetManager.Apply(); Render(); }, false, s.WidgetsHidden ? "\uE7B3" : "\uED1A", 40);
        show.Margin = new Thickness(0, 0, 10, 10); actions.Children.Add(show);
        var snapRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 16, 10) };
        snapRow.Children.Add(Ui.Switch(s.SnapToGrid, v => { s.SnapToGrid = v; s.Save(); Render(); }));
        var sl = Ui.Label("Прилипать к сетке", 13, FontWeights.Medium); sl.Margin = new Thickness(10, 0, 0, 0); snapRow.Children.Add(sl);
        actions.Children.Add(snapRow);
        var gridSize = Ui.Dropdown(new List<(string, string)> { ("10", "Шаг 10"), ("20", "Шаг 20"), ("40", "Шаг 40") }, s.GridSize.ToString(),
            v => { s.GridSize = int.Parse(v); s.Save(); Render(); }, 130);
        gridSize.Margin = new Thickness(0, 0, 0, 10); actions.Children.Add(gridSize);
        page.Children.Add(actions);

        // карточки видов: добавить и шестерёнка — настройки
        var gallery = new TileGrid { MinTile = 250, TileHeight = 232, Margin = new Thickness(0, 0, 0, 30) };
        foreach (var kind in WidgetManager.Kinds)
        {
            if (kind == "home" && !home.SmartHome) continue;
            var count = s.Widgets.Count(w => w.Kind == kind);
            var c = new Grid();
            var body = new DockPanel();
            var add = Ui.Pill(count > 0 ? "Добавить ещё" : "Добавить", () => { WidgetManager.Add(kind); Render(); }, count == 0, "\uE710", 34);
            add.HorizontalAlignment = HorizontalAlignment.Left;
            DockPanel.SetDock(add, Dock.Bottom); body.Children.Add(add);
            var top = new StackPanel();
            top.Children.Add(new Border { Width = 46, Height = 46, CornerRadius = new CornerRadius(23), Background = Ui.Fill, HorizontalAlignment = HorizontalAlignment.Left, Child = Ui.Icon(WidgetManager.Glyph(kind), 21, Ui.Coral) });
            var t = Ui.Label(WidgetManager.Title(kind), 16, FontWeights.SemiBold); t.Margin = new Thickness(0, 12, 0, 4);
            top.Children.Add(t);
            top.Children.Add(Ui.Wrap(WidgetManager.Describe(kind), 12));
            if (count > 0)
            {
                var on = Ui.Label(count == 1 ? "На рабочем столе" : $"На рабочем столе: {count}", 11.5, FontWeights.SemiBold, Ui.Green);
                on.Margin = new Thickness(0, 6, 0, 0); top.Children.Add(on);
            }
            body.Children.Add(top);
            c.Children.Add(body);
            // шестерёнка в правом верхнем углу — настройки этого виджета
            var gear = Ui.Circle("\uE713", () => WidgetEditor.Open(this, kind), count > 0 ? "Настройки виджета" : "Добавьте виджет, чтобы настроить", 34, count > 0 ? Ui.Text : Ui.Secondary);
            gear.HorizontalAlignment = HorizontalAlignment.Right; gear.VerticalAlignment = VerticalAlignment.Top;
            c.Children.Add(gear);
            var card = Ui.CardBox(c, 18, 20);
            if (count > 0) card.BorderBrush = new SolidColorBrush(Color.FromArgb(0x66, Palette.Coral.R, Palette.Coral.G, Palette.Coral.B));
            Ui.Lift(card);
            // клик по карточке: есть на столе — настройки, нет — добавить
            card.Cursor = Cursors.Hand;
            card.MouseLeftButtonUp += (_, e) =>
            {
                if (e.Handled || e.OriginalSource is DependencyObject o && InsideControl(o)) return;
                if (s.Widgets.Any(w => w.Kind == kind)) WidgetEditor.Open(this, kind); else { WidgetManager.Add(kind); Render(); }
            };
            gallery.Children.Add(card);
        }
        page.Children.Add(gallery);
        return page;
    }
}
