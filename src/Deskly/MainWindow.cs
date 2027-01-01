using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Deskly;

/// Главное окно: боковая панель (весь дом, комнаты, настройки) и сетка плиток.
/// Размер меняется, окно разворачивается на весь экран.
public sealed class MainWindow : Window
{
    readonly Home home = Home.Shared;
    string section = "home";           // home | room:<name> | settings
    readonly Grid root = new();

    public MainWindow()
    {
        Title = "Deskly";
        Width = 1180; Height = 780; MinWidth = 860; MinHeight = 560;
        Background = Ui.Background;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        try { Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/app.ico")); } catch { }
        Content = root;
        home.Changed += () => Dispatcher.Invoke(Render);
        Render();
    }

    void Render()
    {
        root.Children.Clear();
        root.ColumnDefinitions.Clear();
        if (!home.HasToken) { root.Children.Add(TokenView()); return; }
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(232) });
        root.ColumnDefinitions.Add(new ColumnDefinition());
        var side = Sidebar(); Grid.SetColumn(side, 0); root.Children.Add(side);
        var body = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = section == "settings" ? SettingsView() : HomeView() };
        Grid.SetColumn(body, 1); root.Children.Add(body);
    }

    // MARK: боковая панель

    UIElement Sidebar()
    {
        var panel = new DockPanel { Background = Ui.Sidebar, LastChildFill = false };
        var top = new StackPanel { Margin = new Thickness(12, 18, 12, 0) };
        var brand = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 0, 0, 18) };
        brand.Children.Add(new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(9), Background = Ui.Coral, Child = Ui.Icon("\uE7F4", 17, Brushes.White) });
        var names = new StackPanel { Margin = new Thickness(10, 0, 0, 0) };
        names.Children.Add(Ui.Label("Deskly", 17, FontWeights.Bold));
        names.Children.Add(Ui.Label("свет и рабочее место", 11, null, Ui.Secondary));
        brand.Children.Add(names);
        top.Children.Add(brand);
        top.Children.Add(Item("home", "Весь дом", "\uE80F"));
        var rooms = home.ByRoom();
        if (rooms.Count > 0)
        {
            top.Children.Add(new TextBlock { Text = "КОМНАТЫ", FontSize = 10, FontWeight = FontWeights.Bold, Foreground = Ui.Secondary, Margin = new Thickness(10, 18, 0, 6) });
            foreach (var (title, devices) in rooms) top.Children.Add(Item("room:" + title, title, "\uE80F", devices.Count(d => d.IsOn)));
        }
        DockPanel.SetDock(top, Dock.Top);
        panel.Children.Add(top);
        var bottom = new StackPanel { Margin = new Thickness(12, 0, 12, 14) };
        bottom.Children.Add(Item("settings", "Настройки", "\uE713"));
        DockPanel.SetDock(bottom, Dock.Bottom);
        panel.Children.Add(bottom);
        return panel;
    }

    UIElement Item(string id, string title, string glyph, int badge = 0)
    {
        var selected = section == id;
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var icon = Ui.Icon(glyph, 14, selected ? Brushes.White : Ui.Coral); g.Children.Add(icon);
        var label = Ui.Label(title, 13, FontWeights.Medium, selected ? Brushes.White : Ui.Text); Grid.SetColumn(label, 1); g.Children.Add(label);
        if (badge > 0) { var b = Ui.Label(badge.ToString(), 11, null, selected ? Brushes.White : Ui.Secondary); Grid.SetColumn(b, 2); g.Children.Add(b); }
        return Ui.Plain(new Border
        {
            Child = g, Height = 34, Padding = new Thickness(8, 0, 10, 0), CornerRadius = new CornerRadius(8),
            Background = selected ? Ui.Coral : Brushes.Transparent, Margin = new Thickness(0, 1, 0, 1),
        }, () => { section = id; Render(); });
    }

    // MARK: дом

    UIElement HomeView()
    {
        var page = new StackPanel { Margin = new Thickness(32, 26, 32, 32) };
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 22), LastChildFill = true };
        var title = section.StartsWith("room:") ? section[5..] : "Весь дом";
        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var on = home.Lights.Count(d => d.IsOn);
        right.Children.Add(Ui.Pill(on > 0 ? $"Горит {on}" : "Свет выключен", () => _ = home.AllOff(), false, "\uEA80"));
        right.Children.Add(new Border { Width = 8 });
        right.Children.Add(Ui.Pill("Один цвет", () => OneColorPopup(), false, "\uE790"));
        right.Children.Add(new Border { Width = 8 });
        right.Children.Add(Ui.Pill("Обновить", () => _ = home.Refresh(), false, "\uE72C"));
        DockPanel.SetDock(right, Dock.Right);
        header.Children.Add(right);
        header.Children.Add(Ui.Label(title, 30, FontWeights.Bold));
        page.Children.Add(header);

        if (home.Error is { } err)
            page.Children.Add(new TextBlock { Text = err, Foreground = new SolidColorBrush(Color.FromRgb(255, 159, 10)), Margin = new Thickness(0, 0, 0, 14), FontFamily = Ui.Font });
        if (home.Info == null)
        {
            page.Children.Add(Ui.Label(home.Loading ? "Загружаю…" : "Нет данных", 14, null, Ui.Secondary));
            return page;
        }
        foreach (var (roomTitle, devices) in home.ByRoom())
        {
            if (section.StartsWith("room:") && section[5..] != roomTitle) continue;
            page.Children.Add(Ui.Caps(roomTitle));
            var wrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 22) };
            foreach (var d in devices) wrap.Children.Add(Tile(d));
            page.Children.Add(wrap);
        }
        return page;
    }

    UIElement Tile(Device d)
    {
        var isBar = d == home.BarDevice && home.Lamp.Reachable;
        var on = isBar ? home.Lamp.MainOn || home.Lamp.BgOn : d.IsOn;
        var glow = on ? (isBar && home.Lamp.BgOn ? home.Lamp.BgColor : d.LightColor) : (Color?)null;
        var g = new Grid { Width = 250, Height = 124 };
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.RowDefinitions.Add(new RowDefinition());
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var top = new DockPanel();
        var power = Ui.Power(on, () => _ = isBar ? BarAll(!on) : home.Toggle(d, !on));
        DockPanel.SetDock(power, Dock.Right); top.Children.Add(power);
        top.Children.Add(new Border
        {
            Width = 40, Height = 40, CornerRadius = new CornerRadius(20), HorizontalAlignment = HorizontalAlignment.Left,
            Background = on ? Brushes.White : Ui.Fill, Child = Ui.Icon(d.Glyph, 18, on ? Brushes.Black : Ui.Secondary),
        });
        g.Children.Add(top);

        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 8) };
        names.Children.Add(Ui.Label(d.Name, 14, FontWeights.SemiBold));
        var status = isBar ? $"Спереди {(home.Lamp.MainOn ? home.Lamp.MainBright + "%" : "выкл")} · Сзади {(home.Lamp.BgOn ? home.Lamp.BgBright + "%" : "выкл")}" : d.StatusText;
        names.Children.Add(Ui.Label(status, 12, null, d.IsOnline ? Ui.Secondary : new SolidColorBrush(Color.FromRgb(255, 159, 10))));
        Grid.SetRow(names, 1); g.Children.Add(names);

        if (d.BrightnessCap != null)
        {
            var bar = Ui.BrightnessBar(d.IsOn ? d.Brightness ?? 100 : 0, d.LightColor, v => _ = v < 1 ? home.Toggle(d, false) : home.SetBrightness(d, v));
            Grid.SetRow(bar, 2); g.Children.Add(bar);
        }
        var card = Ui.CardBox(g, glow);
        card.Margin = new Thickness(0, 0, 14, 14);
        card.Opacity = d.IsOnline ? 1 : 0.55;
        card.Cursor = System.Windows.Input.Cursors.Hand;
        card.MouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource is FrameworkElement fe && IsInsideButton(fe)) return;
            if (d.IsLight) new LightPanel(d) { Owner = this }.Show();
        };
        return card;
    }

    static bool IsInsideButton(DependencyObject o)
    {
        for (var p = o; p != null; p = VisualTreeHelper.GetParent(p))
        {
            if (p is Button) return true;
            // полоска яркости — своя область нажатия
            if (p is Grid g && g.Cursor == System.Windows.Input.Cursors.Hand) return true;
        }
        return false;
    }

    async Task BarAll(bool on)
    {
        await home.Lamp.SetMainPower(on);
        await home.Lamp.SetBackPower(on);
        Render();
    }

    void OneColorPopup()
    {
        var w = new Window
        {
            Owner = this, Title = "Один цвет", Width = 360, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            Background = Ui.Card, WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        var p = new StackPanel { Margin = new Thickness(20) };
        p.Children.Add(Ui.Label("Один цвет для всего света", 15, FontWeights.Bold));
        p.Children.Add(new TextBlock { Text = "Включённые лампы и задняя подсветка станут одного цвета.", Foreground = Ui.Secondary, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 14), FontFamily = Ui.Font });
        p.Children.Add(Ui.Caps("Любимые"));
        p.Children.Add(Ui.Favorites(home.Settings.FavoriteColors, c => { _ = home.ApplyToAll(c); w.Close(); }));
        p.Children.Add(new Border { Height = 14 });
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
        var getKey = Ui.Pill("Получить ключ на Яндексе", () => Process.Start(new ProcessStartInfo(YandexApi.AuthUrl) { UseShellExecute = true }), true, "\uE8A7");
        getKey.Margin = new Thickness(36, 12, 0, 0);
        p.Children.Add(getKey);
        Step("2", "Яндекс покажет ключ (начинается на «y0_»). Скопируйте его.");
        Step("3", "Вставьте ключ сюда и нажмите «Подключить».");
        var (field, box) = Ui.Input("y0_…");
        field.Margin = new Thickness(36, 12, 0, 0);
        p.Children.Add(field);
        var error = new TextBlock { Foreground = new SolidColorBrush(Color.FromRgb(255, 159, 10)), FontFamily = Ui.Font, Margin = new Thickness(36, 8, 0, 0), TextWrapping = TextWrapping.Wrap };
        p.Children.Add(error);
        async Task Connect()
        {
            error.Text = "Проверяю…";
            var e = await home.SaveToken(box.Text);
            error.Text = e ?? "";
            if (e == null) { home.Start(); Render(); }
        }
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) _ = Connect(); };
        var connect = Ui.Pill("Подключить", () => _ = Connect(), true);
        connect.Margin = new Thickness(36, 4, 0, 0);
        p.Children.Add(connect);
        p.Children.Add(new TextBlock { Text = "Ключ хранится только на этом компьютере и даёт доступ только к Умному дому.", Foreground = Ui.Secondary, FontFamily = Ui.Font, Margin = new Thickness(36, 16, 0, 0), TextWrapping = TextWrapping.Wrap, FontSize = 11 });
        return p;
    }

    // MARK: настройки

    UIElement SettingsView()
    {
        var page = new StackPanel { Margin = new Thickness(32, 26, 32, 32), MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left };
        page.Children.Add(Ui.Label("Настройки", 30, FontWeights.Bold));
        page.Children.Add(new Border { Height = 18 });

        UIElement Row(string title, UIElement right)
        {
            var d = new DockPanel { Height = 44, Margin = new Thickness(14, 0, 14, 0) };
            DockPanel.SetDock(right, Dock.Right); d.Children.Add(right);
            d.Children.Add(Ui.Label(title, 13, FontWeights.Medium));
            return d;
        }
        void Section(string caption, params UIElement[] rows)
        {
            page.Children.Add(Ui.Caps(caption));
            var s = new StackPanel();
            foreach (var r in rows) s.Children.Add(r);
            var card = Ui.CardBox(s, null, 0); card.Margin = new Thickness(0, 0, 0, 20);
            page.Children.Add(card);
        }

        var version = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
        Section("Обновления",
            Row($"Версия {version?.Major}.{version?.Minor}.{version?.Build}", Ui.Pill("Открыть выпуски", () => Process.Start(new ProcessStartInfo("https://github.com/gotik29/deskly/releases") { UseShellExecute = true }))));
        Section("Яндекс",
            Row("Умный дом", Ui.Label($"{home.Info?.Devices.Count ?? 0} устройств", 12, null, Ui.Secondary)),
            Row("Ключ Яндекса", Ui.Pill("Сменить", () => { home.Settings.Token = null; home.Settings.Save(); Render(); })));
        Section("Рабочий стол",
            Row("Виджет на рабочем столе", Ui.Switch(home.Settings.ShowWidget, v => { home.Settings.ShowWidget = v; home.Settings.Save(); App.Current.ApplyWidget(); Render(); })),
            Row("Запускать вместе с Windows", Ui.Switch(Settings.AutoStart, v => { Settings.AutoStart = v; Render(); })));
        var lamp = home.Lamp.Reachable ? $"На связи · {home.Settings.YeelightHost}" : "Не найдена";
        Section("Лампа Yeelight по сети",
            Row("Состояние", Ui.Label(lamp, 12, null, Ui.Secondary)),
            Row("Найти заново", Ui.Pill("Искать", async () => { home.Settings.YeelightHost = null; await home.Lamp.Refresh(); Render(); })));
        return page;
    }
}
