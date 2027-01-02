using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Deskly;

/// Главное окно — как на Mac: плавающая боковая панель (весь дом, комнаты, настройки)
/// и плитки устройств во всю ширину. Размер меняется, окно разворачивается на весь экран.
public sealed partial class MainWindow : Window
{
    readonly Home home = Home.Shared;
    string section = Home.Shared.SmartHome ? "home" : "desk";   // home | room:<id> | desk | widgets | settings
    readonly Grid root = new();
    ScrollViewer? body;
    bool pendingRender;

    public MainWindow()
    {
        Title = "Deskly";
        Width = 1180; Height = 780; MinWidth = 1000; MinHeight = 580;
        Background = Ui.Background;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        try { Icon = BitmapFrame.Create(new Uri("pack://application:,,,/app.ico")); } catch { }
        Ui.DarkTitleBar(this);
        Content = root;
        home.Changed += OnChanged;
        Updater.Shared.Changed += OnChanged;
        Closed += (_, _) => { home.Changed -= OnChanged; Updater.Shared.Changed -= OnChanged; SysMonFor(""); };
        // пока тянут полоску яркости, не перерисовываем — иначе она «вырвется» из-под мыши
        PreviewMouseUp += (_, _) => { if (pendingRender) Dispatcher.InvokeAsync(RenderAuto); };
        // щелчок мимо поля ввода снимает с него фокус (кнопки фокус не берут)
        PreviewMouseDown += (_, e) =>
        {
            if (Keyboard.FocusedElement is TextBox tb && e.OriginalSource is DependencyObject o && !IsInside(o, tb)) Keyboard.ClearFocus();
        };
        // отложенная перерисовка — когда поле отпустили и списки закрыли
        var flush = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        flush.Tick += (_, _) => { if (pendingRender) RenderAuto(); };
        flush.Start();
        Closed += (_, _) => flush.Stop();
        Render();
    }

    bool queued;
    /// Много изменений подряд (лампа шлёт их пачкой, Яндекс — весь дом) — перерисовываем один раз
    void OnChanged()
    {
        if (queued) return;
        queued = true;
        Dispatcher.InvokeAsync(() => { queued = false; RenderAuto(); }, System.Windows.Threading.DispatcherPriority.Background);
    }

    /// Перерисовка по изменениям дома: если печатают в поле или открыт список — позже, иначе собьём
    void RenderAuto()
    {
        if (Keyboard.FocusedElement is TextBox || AnyPopupOpen()) { pendingRender = true; return; }
        Render();
    }

    void Render()
    {
        // тянут ползунок, печатают в поле или открыт список — перерисуем потом, иначе собьём
        if (Mouse.Captured != null) { pendingRender = true; return; }
        pendingRender = false;
        var offset = body?.VerticalOffset ?? 0;
        root.Children.Clear();
        root.ColumnDefinitions.Clear();
        if (home.NeedsToken) { body = null; root.Children.Add(TokenView()); return; }
        // Умный дом выключили — его страниц больше нет
        if (!home.SmartHome && (section == "home" || section.StartsWith("room:"))) section = "desk";
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(248) });
        root.ColumnDefinitions.Add(new ColumnDefinition());
        var side = Sidebar(); Grid.SetColumn(side, 0); root.Children.Add(side);
        SysMonFor(section);
        body = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = section switch { "settings" => SettingsView(), "desk" => DeskView(), "widgets" => WidgetsView(), _ => HomeView() } };
        Grid.SetColumn(body, 1); root.Children.Add(body);
        body.ScrollToVerticalOffset(offset);
    }

    static bool IsInside(DependencyObject o, DependencyObject parent)
    {
        for (var p = o; p != null; p = p is Visual ? VisualTreeHelper.GetParent(p) : LogicalTreeHelper.GetParent(p))
            if (p == parent) return true;
        return false;
    }

    bool AnyPopupOpen()
    {
        bool Walk(DependencyObject o)
        {
            if (o is Popup { IsOpen: true }) return true;
            foreach (var c in LogicalTreeHelper.GetChildren(o)) if (c is DependencyObject d && Walk(d)) return true;
            return false;
        }
        return Walk(root);
    }

    public void Go(string id)
    {
        if (section == id) return;
        section = id;
        body = null;
        Render();
        // новая страница плавно появляется
        if (body?.Content is UIElement page) Ui.FadeIn(page);
    }

    // MARK: боковая панель

    UIElement Sidebar()
    {
        var panel = new DockPanel { LastChildFill = false };
        var top = new StackPanel { Margin = new Thickness(10, 20, 10, 0) };
        var brand = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 0, 22) };
        FrameworkElement logo;
        try { logo = new Image { Source = BitmapFrame.Create(new Uri("pack://application:,,,/app.ico")), Width = 38, Height = 38 }; }
        catch { logo = new Border { Width = 38, Height = 38, CornerRadius = new CornerRadius(10), Background = Ui.Coral }; }
        brand.Children.Add(logo);
        var names = new StackPanel { Margin = new Thickness(11, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        names.Children.Add(Ui.Label("Deskly", 18, FontWeights.Bold));
        names.Children.Add(Ui.Label("свет и рабочее место", 11.5, null, Ui.Secondary));
        brand.Children.Add(names);
        top.Children.Add(brand);
        if (home.SmartHome) top.Children.Add(Item("home", "Весь дом", "\uE80F"));
        top.Children.Add(Item("desk", "Рабочее место", "\uE7F4"));
        top.Children.Add(Item("widgets", "Виджеты", "\uE8A9"));
        var rooms = home.SmartHome ? home.ByRoom() : new();
        if (rooms.Count > 0)
        {
            var cap = Ui.Caps("Комнаты", 10.5); cap.Margin = new Thickness(12, 20, 0, 8);
            top.Children.Add(cap);
            foreach (var (room, title, devices) in rooms)
                top.Children.Add(Item("room:" + (room?.Id ?? "none"), title, RoomGlyph(title), devices.Count(d => home.IsOn(d))));
        }
        DockPanel.SetDock(top, Dock.Top);
        panel.Children.Add(top);

        var bottom = new StackPanel { Margin = new Thickness(10, 0, 10, 14) };
        var chips = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 0, 0, 10) };
        if (home.SmartHome) chips.Children.Add(Status("Облако", home.Info != null && home.Error == null, home.Error ?? "Умный дом Яндекса на связи"));
        if (home.BarDevice != null)
            chips.Children.Add(Status("Сеть", home.Lamp.Reachable, home.Lamp.Reachable ? $"Лампа на монитор на связи · {home.Lamp.Host}" : "Лампа на монитор не отвечает по сети"));
        bottom.Children.Add(chips);
        bottom.Children.Add(Item("settings", "Настройки", "\uE713"));
        DockPanel.SetDock(bottom, Dock.Bottom);
        panel.Children.Add(bottom);

        return new Border
        {
            Child = panel, Background = Ui.Sidebar, CornerRadius = new CornerRadius(18), Margin = new Thickness(10),
            BorderBrush = Ui.Border, BorderThickness = new Thickness(1),
        };
    }

    static string RoomGlyph(string name)
    {
        var n = name.ToLowerInvariant();
        if (n.Contains("кухн")) return "\uE8C7";
        if (n.Contains("кабинет") || n.Contains("офис")) return "\uE7F4";
        return "\uE80F";
    }

    static UIElement Status(string title, bool ok, string tip)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new System.Windows.Shapes.Ellipse { Width = 7, Height = 7, Fill = ok ? Ui.Green : Ui.Secondary, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(Ui.Caps(title, 9.5));
        return new Border
        {
            Child = row, Padding = new Thickness(9, 4, 10, 4), CornerRadius = new CornerRadius(11), BorderBrush = Ui.Border,
            BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 6, 0), ToolTip = tip,
        };
    }

    /// Пункт меню: выбранный — тонкая коралловая обводка (как на Mac), без заливки цветом
    UIElement Item(string id, string title, string glyph, int badge = 0)
    {
        var selected = section == id;
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(Ui.Icon(glyph, 15, Ui.Coral));
        var label = Ui.Label(title, 14, selected ? FontWeights.SemiBold : FontWeights.Medium); Grid.SetColumn(label, 1); g.Children.Add(label);
        if (badge > 0) { var b = Ui.Label(badge.ToString(), 12, FontWeights.SemiBold, Ui.Secondary); Grid.SetColumn(b, 2); g.Children.Add(b); }
        var bg = new Border
        {
            Child = g, Height = 38, Padding = new Thickness(8, 0, 12, 0), CornerRadius = new CornerRadius(11),
            Background = selected ? Ui.Fill : Brushes.Transparent, Margin = new Thickness(0, 1, 0, 1),
            BorderBrush = selected ? Ui.Coral : Brushes.Transparent, BorderThickness = new Thickness(1.5),
        };
        if (!selected)
        {
            Ui.HoverFill(bg, Brushes.Transparent, Ui.Fill);
        }
        return Ui.Plain(bg, () => Go(id));
    }

    // MARK: дом

    UIElement HomeView()
    {
        var page = new StackPanel { Margin = new Thickness(34, 26, 34, 36) };
        var rooms = home.ByRoom();
        var inRoom = section.StartsWith("room:");
        var current = inRoom ? rooms.FirstOrDefault(r => "room:" + (r.Room?.Id ?? "none") == section) : default;
        if (inRoom && current.Devices == null) { section = "home"; inRoom = false; }

        if (UpdateBanner() is { } banner) page.Children.Add(banner);

        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 26), LastChildFill = true };
        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var lit = home.Lights.Count(d => home.IsOn(d));
        right.Children.Add(Ui.Chip("\uEA80", Ui.Coral, "Освещение", lit > 0 ? $"Горит {lit}" : "Выключено", null));
        if (home.Temperature is { } t)
        {
            right.Children.Add(new Border { Width = 10 });
            right.Children.Add(Ui.Chip("\uE9CA", Ui.Violet, "Климат", $"{t:0.0}°", null));
        }
        right.Children.Add(new Border { Width = 10 });
        right.Children.Add(Ui.Pill("Один цвет", OneColorPopup, false, "\uE790", 44));
        right.Children.Add(new Border { Width = 10 });
        right.Children.Add(Ui.Circle(home.Loading ? "\uE895" : "\uE72C", () => _ = home.RefreshNow(), "Обновить", 44));
        DockPanel.SetDock(right, Dock.Right);
        header.Children.Add(right);
        header.Children.Add(Ui.Label(inRoom ? current.Title : "Весь дом", 34, FontWeights.Bold));
        page.Children.Add(header);

        if (home.Error is { } err)
        {
            page.Children.Add(new Border
            {
                Child = Ui.Wrap(err, 13, Ui.Warning), Padding = new Thickness(14, 10, 14, 10), CornerRadius = new CornerRadius(12),
                Background = new SolidColorBrush(Color.FromArgb(0x1A, 0xFF, 0x9F, 0x0A)), Margin = new Thickness(0, 0, 0, 18),
            });
        }
        if (home.Info == null)
        {
            page.Children.Add(Ui.Label(home.Loading ? "Загружаю…" : "Нет данных", 14, null, Ui.Secondary));
            return page;
        }

        if (!inRoom)
        {
            var fav = home.Favorites;
            if (fav.Count > 0) Group("\uE735", "Избранное", fav, page, false);
            foreach (var (_, title, devices) in rooms) Group(RoomGlyph(title), title, devices, page, true);
        }
        else Group(RoomGlyph(current.Title), current.Title, current.Devices!, page, true);
        return page;
    }

    /// Плашка сверху: «Вышло обновление Deskly 0.5. Обновить?» — Да / Нет.
    /// «Нет» прячет её до следующей версии; обновиться можно и потом, в настройках.
    UIElement? UpdateBanner()
    {
        var up = Updater.Shared;
        var busy = up.State == Updater.Status.Downloading;
        if (up.Latest == null || up.State is not (Updater.Status.Available or Updater.Status.Downloading or Updater.Status.Failed)) return null;
        if (up.State == Updater.Status.Failed && up.Message?.StartsWith("Не получилось обновить") != true) return null;
        if (home.Settings.DismissedUpdate == up.Latest && !busy) return null;

        var row = new DockPanel();
        var icon = Ui.Icon("\uE896", 22, Ui.Coral); icon.Margin = new Thickness(0, 0, 14, 0);
        DockPanel.SetDock(icon, Dock.Left); row.Children.Add(icon);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (busy) buttons.Children.Add(Ui.Value("Скачиваю…"));
        else
        {
            buttons.Children.Add(Ui.Pill("Нет", () => { home.Settings.DismissedUpdate = up.Latest; home.SettingsChanged(); }, false, null, 34));
            buttons.Children.Add(new Border { Width = 8 });
            buttons.Children.Add(Ui.Pill("Да, обновить", () => _ = up.Install(), true, null, 34));
        }
        DockPanel.SetDock(buttons, Dock.Right); row.Children.Add(buttons);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        text.Children.Add(Ui.Label($"Вышло обновление Deskly {up.Latest}", 14, FontWeights.SemiBold));
        text.Children.Add(up.State == Updater.Status.Failed ? Ui.Wrap(up.Message ?? "", 12, Ui.Warning)
            : Ui.Label(busy ? "Скачиваю новую версию — программа перезапустится сама" : "Обновить сейчас?", 12, null, Ui.Secondary));
        row.Children.Add(text);
        return new Border
        {
            Child = row, Padding = new Thickness(18, 14, 16, 14), CornerRadius = new CornerRadius(16), Margin = new Thickness(0, 0, 0, 22),
            Background = Ui.Fill, BorderBrush = new SolidColorBrush(Color.FromArgb(0x99, 0xFF, 0x6B, 0x4A)), BorderThickness = new Thickness(1.5),
        };
    }

    /// Раздел: значок, название прописными, справа «Включено 2 из 3 ⏻» — вкл/выкл всё разом
    void Group(string glyph, string title, List<Device> devices, StackPanel page, bool roomToggle)
    {
        var head = new DockPanel { Margin = new Thickness(2, 0, 0, 14) };
        var toggleable = devices.Where(d => d.IsOnline || home.BarLive(d)).ToList();
        if (roomToggle && toggleable.Count > 0)
        {
            var on = toggleable.Count(d => home.IsOn(d));
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(Ui.Label($"Включено {on} из {toggleable.Count}", 13, FontWeights.SemiBold, Ui.Secondary));
            row.Children.Add(new Border { Margin = new Thickness(8, 0, 0, 0), Child = Ui.Icon("\uE7E8", 12, Ui.Secondary) });
            var bg = new Border { Child = row, Height = 32, Padding = new Thickness(14, 0, 12, 0), CornerRadius = new CornerRadius(16), Background = Ui.Fill };
            var btn = Ui.Plain(bg, () => _ = home.ToggleRoom(toggleable, on == 0), on > 0 ? "Выключить всё в комнате" : "Включить всё в комнате");
            DockPanel.SetDock(btn, Dock.Right); head.Children.Add(btn);
        }
        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(Ui.Icon(glyph, 17, Ui.Secondary));
        var cap = Ui.Caps(title, 13); cap.Margin = new Thickness(12, 0, 0, 0);
        left.Children.Add(cap);
        head.Children.Add(left);
        page.Children.Add(head);
        var grid = new TileGrid { Margin = new Thickness(0, 0, 0, 34) };
        foreach (var d in devices) grid.Children.Add(Tile(d));
        page.Children.Add(grid);
    }

    UIElement Tile(Device d)
    {
        var live = home.BarLive(d);
        var lamp = home.Lamp;
        var on = home.IsOn(d) || live && lamp.BgOn;
        Color? glow = null;
        if (on)
        {
            if (d.IsAC) glow = d.Mode("thermostat") is { } m ? AC.ModeColor(m) : Palette.Violet;
            else if (live && lamp.BgOn) glow = lamp.BgColor;
            else if (d.IsLight) glow = d.LightColor;
            else glow = Palette.Coral;
        }

        var g = new Grid();
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.RowDefinitions.Add(new RowDefinition());
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // верх: значок устройства, справа настройки и питание
        var top = new DockPanel();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        if (d.IsLight || d.IsAC)
        {
            var more = Ui.Circle("\uE9E9", () => OpenPanel(d), "Настройки", 34, Ui.Secondary);
            more.Margin = new Thickness(0, 0, 8, 0);
            buttons.Children.Add(more);
        }
        buttons.Children.Add(Ui.Power(on, () => _ = home.Toggle(d, !on)));
        DockPanel.SetDock(buttons, Dock.Right); top.Children.Add(buttons);
        // картинка устройства без фона, как на Mac; выключенное — приглушённое
        if (DeviceImages.For(d, home.IsBar(d)) is { } pic)
        {
            var img = new Image
            {
                Source = pic, Width = 60, Height = 60, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(-4, -8, 0, 0), Opacity = on || !d.CanToggle ? 1 : 0.55,
            };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            top.Children.Add(img);
        }
        else
            top.Children.Add(new Border
            {
                Width = 46, Height = 46, CornerRadius = new CornerRadius(23), HorizontalAlignment = HorizontalAlignment.Left,
                Background = on ? Brushes.White : Ui.Fill, Child = Ui.Icon(d.Glyph, 21, on ? Brushes.Black : Ui.Secondary),
            });
        g.Children.Add(top);

        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 12) };
        names.Children.Add(Ui.Label(d.Name, 16, FontWeights.SemiBold));
        string status;
        if (!d.IsOnline && !live) status = "Не в сети";
        else if (live) status = !lamp.MainOn && !lamp.BgOn ? "Выключено" : $"Спереди {(lamp.MainOn ? lamp.MainBright + "%" : "выкл")} · Сзади {(lamp.BgOn ? lamp.BgBright + "%" : "выкл")}";
        else status = d.StatusText;
        names.Children.Add(Ui.Label(status, 12.5, null, d.IsOnline || live ? Ui.Secondary : Ui.Warning));
        Grid.SetRow(names, 1); g.Children.Add(names);

        if (live)
        {
            // две полоски: спереди белый, сзади — цвет подсветки
            var strips = new Grid();
            strips.ColumnDefinitions.Add(new ColumnDefinition());
            strips.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            strips.ColumnDefinitions.Add(new ColumnDefinition());
            // только показывают яркость; менять — в панели лампы
            var front = Ui.LevelBar(lamp.MainOn ? lamp.MainBright : 0, Palette.FromKelvin(4500), 6, d.Id + ":front");
            var back = Ui.LevelBar(lamp.BgOn ? lamp.BgBright : 0, lamp.BgColor, 6, d.Id + ":back");
            Grid.SetColumn(back, 2);
            strips.Children.Add(front); strips.Children.Add(back);
            Grid.SetRow(strips, 2); g.Children.Add(strips);
        }
        else if (d.BrightnessCap != null)
        {
            var bar = Ui.LevelBar(on ? d.Brightness ?? 100 : 0, d.LightColor, 6, d.Id);
            Grid.SetRow(bar, 2); g.Children.Add(bar);
        }

        var card = new Border
        {
            Child = g, Background = on ? Ui.CardOn : Ui.Card, CornerRadius = new CornerRadius(20), Padding = new Thickness(18, 16, 16, 16),
            BorderBrush = glow.HasValue ? new SolidColorBrush(glow.Value) : Ui.Border, BorderThickness = new Thickness(glow.HasValue ? 2 : 1),
            Opacity = d.IsOnline || live ? 1 : 0.55, Cursor = Cursors.Hand,
        };
        card.MouseLeftButtonUp += (_, e) =>
        {
            if (e.Handled || e.OriginalSource is DependencyObject o && InsideControl(o)) return;
            OpenPanel(d);
        };
        card.MouseRightButtonUp += (_, e) => { TileMenu(card, d); e.Handled = true; };
        Ui.Lift(card);
        return card;
    }

    static bool InsideControl(DependencyObject o)
    {
        for (var p = o; p != null; p = p is Visual ? VisualTreeHelper.GetParent(p) : null)
            if (p is Button || p is FrameworkElement { Tag: "slider" }) return true;
        return false;
    }

    void OpenPanel(Device d)
    {
        if (d.IsLight) new LightPanel(d) { Owner = this }.Show();
        else if (d.IsAC) new ACPanel(d) { Owner = this }.Show();
    }

    /// Правый клик по плитке: в избранное
    void TileMenu(FrameworkElement target, Device d)
    {
        var fav = home.Settings.FavoriteIds.Contains(d.Id);
        var list = new StackPanel { Margin = new Thickness(6) };
        var popup = new Popup
        {
            PlacementTarget = target, Placement = PlacementMode.MousePoint, StaysOpen = false, AllowsTransparency = true, PopupAnimation = PopupAnimation.Fade,
            Child = new Border { Child = list, Background = new SolidColorBrush(Color.FromRgb(0x22, 0x22, 0x23)), CornerRadius = new CornerRadius(12), BorderBrush = Ui.Border, BorderThickness = new Thickness(1) },
        };
        void Add(string glyph, string text, Action act)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(Ui.Icon(glyph, 13, Ui.Coral));
            var l = Ui.Label(text, 13); l.Margin = new Thickness(10, 0, 0, 0); row.Children.Add(l);
            var b = new Border { Child = row, Height = 32, Padding = new Thickness(10, 0, 14, 0), CornerRadius = new CornerRadius(8), Background = Brushes.Transparent };
            Ui.HoverFill(b, Brushes.Transparent, Ui.FillHover);
            list.Children.Add(Ui.Plain(b, () => { popup.IsOpen = false; act(); }));
        }
        Add(fav ? "\uE8D9" : "\uE734", fav ? "Убрать из избранного" : "В избранное", () => home.ToggleFavorite(d));
        if (d.IsLight || d.IsAC) Add("\uE9E9", "Настройки", () => OpenPanel(d));
        popup.IsOpen = true;
    }

    void OneColorPopup()
    {
        var w = new Window
        {
            Owner = this, Title = "Один цвет", Width = 400, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            Background = Ui.Background, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
        };
        Ui.DarkTitleBar(w);
        w.KeyDown += (_, e) => { if (e.Key == Key.Escape) w.Close(); };
        var p = new StackPanel { Margin = new Thickness(24, 20, 24, 24) };
        p.Children.Add(Ui.Label("Один цвет", 22, FontWeights.Bold));
        p.Children.Add(Ui.Wrap("Включённые лампы и задняя подсветка станут одного цвета. Какие лампы участвуют — в настройках."));
        p.Children.Add(Ui.Spacer(18));
        var cap = Ui.Caps("Любимые"); cap.Margin = new Thickness(0, 0, 0, 10); p.Children.Add(cap);
        p.Children.Add(Ui.Favorites(home.Settings.FavoriteColors, c => { _ = home.ApplyToAll(c); w.Close(); }));
        p.Children.Add(Ui.Spacer(20));
        p.Children.Add(Ui.Spectrum(true, c => { _ = home.ApplyToAll(c); w.Close(); }));
        w.Content = p;
        w.ShowDialog();
    }

    // MARK: подключение к Яндексу

    UIElement TokenView()
    {
        var p = new StackPanel { Width = 520, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        p.Children.Add(new TextBlock { Text = "Подключите Умный дом Яндекса", FontSize = 26, FontWeight = FontWeights.Bold, Foreground = Ui.Text, FontFamily = Ui.Font, TextWrapping = TextWrapping.Wrap });
        p.Children.Add(new TextBlock { Text = "Это займёт минуту", FontSize = 14, Foreground = Ui.Secondary, FontFamily = Ui.Font, Margin = new Thickness(0, 4, 0, 8) });
        void Step(string n, string t)
        {
            var row = new Grid { Margin = new Thickness(0, 14, 0, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            var num = Ui.Label(n, 12, FontWeights.Bold);
            num.HorizontalAlignment = HorizontalAlignment.Center;
            var circle = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Background = Ui.Fill, BorderBrush = Ui.Border, BorderThickness = new Thickness(1), Child = num, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left };
            var text = new TextBlock { Text = t, Foreground = Ui.Text, TextWrapping = TextWrapping.Wrap, FontFamily = Ui.Font, FontSize = 14, LineHeight = 20, Margin = new Thickness(0, 2, 0, 0) };
            Grid.SetColumn(text, 1);
            row.Children.Add(circle); row.Children.Add(text);
            p.Children.Add(row);
        }
        Step("1", "Нажмите кнопку — откроется страница Яндекса. Войдите и разрешите доступ к Умному дому.");
        var getKey = Ui.Pill("Получить ключ на Яндексе", () => Open(YandexApi.AuthUrl), true, "\uE8A7", 40);
        getKey.Margin = new Thickness(36, 12, 0, 0);
        p.Children.Add(getKey);
        Step("2", "Яндекс покажет ключ (начинается на «y0_»). Скопируйте его.");
        Step("3", "Вставьте ключ сюда и нажмите «Подключить».");
        var (field, box) = Ui.Input("y0_…");
        field.Margin = new Thickness(36, 12, 0, 0);
        p.Children.Add(field);
        var error = new TextBlock { Foreground = Ui.Warning, FontFamily = Ui.Font, Margin = new Thickness(36, 8, 0, 0), TextWrapping = TextWrapping.Wrap };
        p.Children.Add(error);
        async Task Connect()
        {
            error.Foreground = Ui.Secondary; error.Text = "Проверяю ключ…";
            var e = await home.SaveToken(box.Text);
            error.Foreground = Ui.Warning; error.Text = e ?? "";
            if (e == null) { home.Start(); Render(); }
        }
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) _ = Connect(); };
        var connect = Ui.Pill("Подключить", () => _ = Connect(), true, null, 40);
        connect.Margin = new Thickness(36, 4, 0, 0);
        p.Children.Add(connect);
        p.Children.Add(new TextBlock { Text = "Ключ хранится только на этом компьютере и даёт доступ только к Умному дому.", Foreground = Ui.Secondary, FontFamily = Ui.Font, Margin = new Thickness(36, 16, 0, 0), TextWrapping = TextWrapping.Wrap, FontSize = 11.5 });
        // нет Умного дома Яндекса — приложение работает и без него (лампа по сети, виджеты, подсветка ПК)
        var skip = Ui.Plain(new TextBlock { Text = "Пропустить — у меня нет Умного дома Яндекса", Foreground = Ui.Coral, FontFamily = Ui.Font, FontSize = 13, FontWeight = FontWeights.SemiBold, TextDecorations = TextDecorations.Underline },
            () => { section = "desk"; home.SetSmartHome(false); Render(); });
        skip.Margin = new Thickness(36, 18, 0, 0); skip.HorizontalAlignment = HorizontalAlignment.Left;
        p.Children.Add(skip);
        return p;
    }

    static string Devices(int n) =>
        $"{n} " + (n % 10 == 1 && n % 100 != 11 ? "устройство" : n % 10 is >= 2 and <= 4 && (n % 100 < 12 || n % 100 > 14) ? "устройства" : "устройств");

    public static void Open(string url) { try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { } }

    // MARK: настройки — как на Mac

    readonly HashSet<string> expanded = new();

    UIElement SettingsView()
    {
        var s = home.Settings;
        var page = new StackPanel { Margin = new Thickness(40, 26, 40, 40), MaxWidth = 720, HorizontalAlignment = HorizontalAlignment.Left };
        page.Children.Add(Ui.Label("Настройки", 34, FontWeights.Bold));
        page.Children.Add(Ui.Spacer(24));
        void Save() { s.Save(); Render(); }

        // обновления
        var up = Updater.Shared;
        var version = Updater.Current;
        FrameworkElement upRight = up.State switch
        {
            Updater.Status.Checking => Ui.Value("Проверяю…"),
            Updater.Status.Downloading => Ui.Value("Скачиваю…"),
            Updater.Status.Available => Ui.Pill("Установить", () => _ = up.Install(), true, null, 30),
            _ => Ui.Pill("Проверить", () => _ = up.Check(), false, null, 30),
        };
        var upText = up.State switch
        {
            Updater.Status.Checking => "Ищем новую версию",
            Updater.Status.Available => $"Найдено обновление {up.Latest}",
            Updater.Status.Downloading => $"Версия {up.Latest}",
            Updater.Status.Failed => up.Message ?? "Не получилось проверить",
            Updater.Status.UpToDate => "Обновлений нет",
            _ => "Ещё не проверяли",
        };
        page.Children.Add(Ui.SectionHeader("\uE895", "Обновления"));
        page.Children.Add(Ui.Group(
            Ui.Row("Версия", Ui.Value(Updater.Format(version))),
            Ui.Row(upText, upRight)));

        // интерфейс: что показывать
        page.Children.Add(Ui.SectionHeader("\uE771", "Интерфейс"));
        page.Children.Add(Ui.Group(
            Ui.Row("Умный дом Яндекса", Ui.Switch(home.SmartHome, v => { home.SetSmartHome(v); WidgetManager.Apply(); Render(); }), "\uE80F", null,
                "Выключите, если Умного дома нет: останутся рабочее место, виджеты и подсветка.")));

        // Яндекс
        if (home.SmartHome)
        {
        page.Children.Add(Ui.SectionHeader("\uE77B", "Яндекс"));
        page.Children.Add(Ui.Group(
            Ui.Row("Умный дом", Ui.Value(Devices(home.Info?.Devices.Count ?? 0))),
            Ui.Row("Сменить ключ Яндекса", null, "\uE8D7", () =>
            {
                if (MessageBox.Show(this, "Забыть ключ Яндекса и подключить заново?", "Deskly", MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK)
                { home.Logout(); Render(); }
            }),
            Ui.Row("Открыть Умный дом в браузере", null, "\uE774", () => Open("https://yandex.ru/quasar/iot"))));
        }

        // виджет
        var widgetIds = s.WidgetDeviceIds;
        var all = home.Controllable.ToList();
        var widgetRows = new List<UIElement>
        {
            Ui.Row("Виджеты на рабочем столе", Ui.Switch(!s.WidgetsHidden, v => { s.WidgetsHidden = !v; s.Save(); WidgetManager.Apply(); Render(); })),
            Ui.Row("Настроить виджеты", null, "\uE8A9", () => Go("widgets")),
        };
        if (home.SmartHome)
            widgetRows.Add(Expander("widget", "Устройства в виджете «Умный дом»", "\uE71D", widgetIds.Count == 0 ? "все" : $"{widgetIds.Count} из {all.Count}"));
        if (expanded.Contains("widget"))
            foreach (var d in all)
                widgetRows.Add(DeviceToggle(d, widgetIds.Count == 0 || widgetIds.Contains(d.Id), on =>
                {
                    if (widgetIds.Count == 0) widgetIds.AddRange(all.Select(x => x.Id));
                    if (on) { if (!widgetIds.Contains(d.Id)) widgetIds.Add(d.Id); } else widgetIds.Remove(d.Id);
                    if (widgetIds.Count == all.Count) widgetIds.Clear();
                    s.Save(); Render();
                }));
        page.Children.Add(Ui.SectionHeader("\uE8A9", "Виджеты"));
        page.Children.Add(Ui.Group(widgetRows.ToArray()));

        // цвета
        var colorRows = new List<UIElement>
        {
            Ui.Row("Набор цветов", Ui.Favorites(s.FavoriteColors, _ => FavoriteEditor.Open(this), 24, () => FavoriteEditor.Open(this), 8)),
        };
        if (home.SmartHome)
            colorRows.Add(Expander("onecolor", "Лампы для «Один цвет»", "\uE790", s.OneColorIds.Count == 0 ? "все лампы" : $"{s.OneColorIds.Count}"));
        if (home.SmartHome && expanded.Contains("onecolor"))
        {
            var colorLights = home.Lights.Where(l => l.ColorModel != null && !home.IsBar(l)).ToList();
            foreach (var d in colorLights)
                colorRows.Add(DeviceToggle(d, home.InOneColor(d), on =>
                {
                    var ids = s.OneColorIds;
                    if (ids.Count == 0) ids.AddRange(colorLights.Select(x => x.Id));
                    if (on) { if (!ids.Contains(d.Id)) ids.Add(d.Id); } else ids.Remove(d.Id);
                    if (ids.Count == colorLights.Count) ids.Clear();
                    Save();
                }));
            if (home.BarDevice != null)
                colorRows.Add(ToggleRow("\uE781", "Задняя подсветка лампы на мониторе", s.OneColorBacklight, v => { s.OneColorBacklight = v; Save(); }));
        }
        page.Children.Add(Ui.SectionHeader("\uE790", "Цвета"));
        page.Children.Add(Ui.Group(colorRows.ToArray()));

        // цвета экрана и лампа на монитор
        var lights = home.Lights.ToList();
        var lamp = home.Lamp;
        var lampState = lamp.Reachable ? $"На связи · {lamp.Host}" : lamp.Searching ? "Ищем в сети…" : "Не найдена";
        var (ipBox, ipInput) = Ui.Input("авто", s.YeelightHost ?? "");
        ipBox.Width = 180; ipBox.Padding = new Thickness(10, 5, 10, 5);
        ipInput.KeyDown += (_, e) => { if (e.Key == Key.Enter) { lamp.Rediscover(ipInput.Text); Render(); } };
        page.Children.Add(Ui.SectionHeader("\uE7F4", "Цвета экрана"));
        page.Children.Add(Ui.Group(
            Ui.Row("Цвета экрана сзади", Ui.Switch(ScreenSync.Shared.Enabled, _ => ScreenSync.Shared.Toggle()), null, null,
                ScreenSync.Shared.Problem ?? (lamp.Reachable ? "Задняя подсветка лампы на мониторе повторяет цвета экрана." : "Недоступно: лампа на мониторе не на связи по сети (раздел ниже).")),
            Ui.Row("Экран", Ui.Dropdown(ScreenSync.Screens(), ScreenSync.Shared.ScreenId, id => ScreenSync.Shared.SelectScreen(id), 260))));

        var lampRows = new List<UIElement>();
        if (home.SmartHome)
            lampRows.Add(Ui.Row("Лампа в Умном доме", Ui.Dropdown(lights.Select(l => (l.Id, l.Name)).ToList(), home.BarDevice?.Id, id => { s.BarDeviceId = id; Save(); })));
        lampRows.Add(Ui.Row("Связь по сети", Ui.Value(lampState), null, null, lamp.Reachable ? null : "Yeelight Light Bar Pro. В приложении Yeelight включите у лампы «Управление по локальной сети»."));
        lampRows.Add(Ui.Row("Адрес лампы", ipBox, null, null, "Пусто — найти автоматически. Enter — применить."));
        lampRows.Add(Ui.Row("Найти лампу", Ui.Pill("Искать", () => { lamp.Rediscover(); Render(); }, false, "\uE721", 30)));
        page.Children.Add(Ui.SectionHeader("\uE781", "Лампа на мониторе"));
        page.Children.Add(Ui.Group(lampRows.ToArray()));

        // подсветка компьютера
        var rgb = Rgb.Shared;
        page.Children.Add(Ui.SectionHeader("\uE790", "Подсветка компьютера"));
        page.Children.Add(Ui.Group(
            Ui.Row("OpenRGB", Ui.Value(rgb.Connected ? $"На связи · {Devices(rgb.Devices.Count)}" : "Не подключено"), null, null,
                "Вентиляторы и комплектующие с подсветкой — через бесплатную программу OpenRGB. Запустите её и включите «SDK Server» (порт 6742)."),
            Ui.Row("Редактор подсветки", null, "\uE790", () => LightEditor.Open(this), "Схема корпуса: вентиляторы сверху, спереди, сбоку — каждый своим цветом"),
            Ui.Row("Скачать OpenRGB", null, "\uE896", () => Open("https://openrgb.org")),
            Ui.Row("Подключиться", Ui.Pill("Подключить", () => { rgb.Reconnect(); Render(); }, false, "\uE72C", 30))));

        // компьютер
        page.Children.Add(Ui.SectionHeader("\uE7F4", "Компьютер"));
        page.Children.Add(Ui.Group(
            Ui.Row("Запускать вместе с Windows", Ui.Switch(Settings.AutoStart, v => { Settings.AutoStart = v; Render(); }))));

        var quit = Ui.Plain(new TextBlock { Text = "Выйти из Deskly", Foreground = Ui.Danger, FontFamily = Ui.Font, FontSize = 14, FontWeight = FontWeights.SemiBold }, () => App.Current.Quit());
        quit.HorizontalAlignment = HorizontalAlignment.Center;
        page.Children.Add(quit);
        return page;
    }

    /// Строка-раскрывашка со стрелкой
    UIElement Expander(string id, string title, string glyph, string summary)
    {
        var open = expanded.Contains(id);
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        right.Children.Add(Ui.Value(summary));
        right.Children.Add(new Border { Margin = new Thickness(10, 0, 0, 0), Child = Ui.Icon(open ? "\uE70E" : "\uE70D", 11, Ui.Secondary) });
        return Ui.Row(title, right, glyph, () => { if (!expanded.Remove(id)) expanded.Add(id); Render(); });
    }

    static UIElement DeviceToggle(Device d, bool on, Action<bool> changed) => ToggleRow(d.Glyph, d.Name, on, changed);

    static UIElement ToggleRow(string glyph, string title, bool on, Action<bool> changed)
    {
        var d = new DockPanel { Height = 46, Margin = new Thickness(50, 0, 14, 0) };
        var sw = Ui.Switch(on, changed); DockPanel.SetDock(sw, Dock.Right); d.Children.Add(sw);
        var ic = Ui.Icon(glyph, 14, on ? Ui.Coral : Ui.Secondary); ic.Width = 22; ic.Margin = new Thickness(0, 0, 10, 0);
        DockPanel.SetDock(ic, Dock.Left); d.Children.Add(ic);
        d.Children.Add(Ui.Label(title, 13.5, FontWeights.Medium));
        return d;
    }
}
