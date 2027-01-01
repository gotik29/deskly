using System.Windows.Threading;

namespace Deskly;

/// Состояние дома: данные Яндекса, опрос раз в 20 с, команды и лампа Yeelight.
/// Всё меняется на потоке интерфейса; об изменениях сообщает событие Changed.
public sealed class Home
{
    public static Home Shared { get; } = new();

    public Settings Settings { get; } = Settings.Load();
    public Yeelight Lamp { get; }
    public UserInfo? Info { get; private set; }
    public string? Error { get; private set; }
    public bool Loading { get; private set; }

    public event Action? Changed;

    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(20) };

    Home()
    {
        Lamp = new Yeelight(Settings);
        timer.Tick += async (_, _) => await Refresh();
    }

    public bool HasToken => !string.IsNullOrWhiteSpace(Settings.Token);
    YandexApi? Api => HasToken ? new YandexApi(Settings.Token!) : null;

    public void Start()
    {
        timer.Start();
        _ = Refresh();
    }

    bool refreshing;

    public async Task Refresh()
    {
        if (Api is not { } api || refreshing) return;
        refreshing = true; Loading = true; Changed?.Invoke();
        try
        {
            Info = await api.UserInfo();
            Error = null;
        }
        catch (Exception e) { Error = e.Message; }
        // задняя подсветка лампы на монитор — напрямую по сети
        if (BarDevice != null) await Lamp.Refresh();
        refreshing = false; Loading = false;
        Changed?.Invoke();
    }

    /// Проверить и сохранить ключ. Можно вставить и всю ссылку «…#access_token=…&…»
    public async Task<string?> SaveToken(string raw)
    {
        var t = raw.Trim();
        var i = t.IndexOf("access_token=", StringComparison.Ordinal);
        if (i >= 0) { t = t[(i + 13)..]; var amp = t.IndexOf('&'); if (amp >= 0) t = t[..amp]; }
        try
        {
            Info = await new YandexApi(t).UserInfo();
            Settings.Token = t; Settings.Save();
            Error = null; Changed?.Invoke();
            return null;
        }
        catch (Exception e) { return e.Message; }
    }

    public IEnumerable<Device> Controllable => Info?.Devices.Where(d => d.CanToggle) ?? Enumerable.Empty<Device>();
    public IEnumerable<Device> Lights => Controllable.Where(d => d.IsLight);

    /// Лампа на монитор (Yeelight Light Bar Pro): выбрана в настройках или угадываем по названию
    public Device? BarDevice => Info?.Devices.FirstOrDefault(d =>
        Settings.BarDeviceId != null ? d.Id == Settings.BarDeviceId
        : d.IsLight && (d.Name.Contains("монитор", StringComparison.OrdinalIgnoreCase) || d.Name.Contains("light bar", StringComparison.OrdinalIgnoreCase)));

    /// Комнаты и устройства в них (комнаты без управляемых устройств пропускаем)
    public List<(string Title, List<Device> Devices)> ByRoom()
    {
        var result = new List<(string, List<Device>)>();
        if (Info == null) return result;
        foreach (var room in Info.Rooms)
        {
            var list = Controllable.Where(d => d.Room == room.Id).ToList();
            if (list.Count > 0) result.Add((room.Name, list));
        }
        var roomIds = Info.Rooms.Select(r => r.Id).ToHashSet();
        var orphan = Controllable.Where(d => d.Room == null || !roomIds.Contains(d.Room)).ToList();
        if (orphan.Count > 0) result.Add(("Без комнаты", orphan));
        return result;
    }

    // MARK: команды — сразу показываем новое состояние, потом шлём в Яндекс

    public async Task Toggle(Device d, bool on)
    {
        SetLocal(d, Cap.OnOff, "on", on);
        if (d == BarDevice) await Lamp.SetBackPower(on);
        await Run(d, YandexApi.OnOff(on));
    }

    public async Task SetBrightness(Device d, int v)
    {
        if (!d.IsOn) await Run(d, YandexApi.OnOff(true));
        await Run(d, YandexApi.Brightness(v));
    }

    public async Task SetColor(Device d, System.Windows.Media.Color c) => await Run(d, YandexApi.ColorAction(d, c));

    public async Task SetTemperature(Device d, int k)
    {
        var (mn, mx) = d.TemperatureRange;
        await Run(d, YandexApi.Temperature(Math.Clamp(k, mn, mx)));
    }

    /// «Один цвет»: весь включённый свет — одним цветом
    public async Task ApplyToAll(System.Windows.Media.Color c)
    {
        foreach (var d in Lights.Where(l => l.IsOn && l.IsOnline && l != BarDevice && l.ColorModel != null).ToList())
            _ = Run(d, YandexApi.ColorAction(d, c));
        if (BarDevice != null && Lamp.BgOn) await Lamp.SetBackRgb(Palette.ToRgb(c));
        Changed?.Invoke();
    }

    public async Task AllOff()
    {
        foreach (var d in Lights.Where(l => l.IsOn && l.IsOnline).ToList()) _ = Toggle(d, false);
        await Task.CompletedTask;
    }

    public async Task RunScenario(Scenario s)
    {
        if (Api is not { } api) return;
        try { await api.RunScenario(s.Id); await Task.Delay(1500); await Refresh(); }
        catch (Exception e) { Error = e.Message; Changed?.Invoke(); }
    }

    async Task Run(Device d, object action)
    {
        if (Api is not { } api) return;
        try { await api.Send(d.Id, action); Error = null; }
        catch (Exception e) { Error = $"{d.Name}: {e.Message}"; }
        Changed?.Invoke();
        // Яндекс применяет команду не мгновенно — подтягиваем через полторы секунды
        _ = Task.Delay(1500).ContinueWith(_ => System.Windows.Application.Current?.Dispatcher.InvokeAsync(Refresh));
    }

    void SetLocal(Device d, string type, string instance, bool value)
    {
        var cap = d.Capabilities.FirstOrDefault(c => c.Type == type);
        if (cap == null) return;
        cap.State = new CapState
        {
            Instance = instance,
            Value = System.Text.Json.JsonSerializer.SerializeToElement(value),
        };
        Changed?.Invoke();
    }
}
