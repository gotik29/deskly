using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Threading;
using Color = System.Windows.Media.Color;

namespace Deskly;

/// Состояние дома: данные Яндекса, опрос раз в 20 с, команды и лампа на монитор.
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
    readonly DispatcherTimer syncTimer = new() { Interval = TimeSpan.FromSeconds(4) };
    readonly Dispatcher ui = Dispatcher.CurrentDispatcher;

    Home()
    {
        Lamp = new Yeelight(Settings);
        Lamp.Changed += () => ui.InvokeAsync(Notify);
        Lamp.External += p => ui.InvokeAsync(() => MirrorToLamp(p));
        timer.Tick += async (_, _) => await Refresh();
        syncTimer.Tick += async (_, _) => await SyncTick();
    }

    void Notify() => Changed?.Invoke();
    /// Перерисовать окна (можно звать с любого потока)
    public void NotifyUi() => ui.InvokeAsync(Notify);

    /// Поменяли настройки (набор цветов и т. п.) — сохранить и перерисовать окна
    public void SettingsChanged() { Settings.Save(); Notify(); }

    public bool HasToken => !string.IsNullOrWhiteSpace(Settings.Token);
    YandexApi? Api => HasToken ? new YandexApi(Settings.Token!) : null;

    public void Start()
    {
        timer.Start();
        syncTimer.Start();
        _ = Refresh();
    }

    bool refreshing;

    public async Task Refresh()
    {
        if (Api is not { } api || refreshing) return;
        refreshing = true; Loading = true; Notify();
        try
        {
            Info = await api.UserInfo();
            Error = null;
        }
        catch (Exception e) { Error = e.Message; }
        // лампа на монитор есть — держим с ней постоянное соединение
        if (BarDevice != null) Lamp.Start();
        refreshing = false; Loading = false;
        Notify();
    }

    /// Проверить и сохранить ключ. Можно вставить и всю ссылку «…#access_token=…&…»
    public async Task<string?> SaveToken(string raw)
    {
        var t = raw.Trim();
        var i = t.IndexOf("access_token=", StringComparison.Ordinal);
        if (i >= 0) { t = t[(i + 13)..]; var amp = t.IndexOf('&'); if (amp >= 0) t = t[..amp]; }
        if (t.Length == 0) return "Вставьте ключ";
        try
        {
            Info = await new YandexApi(t).UserInfo();
            Settings.Token = t; Settings.Save();
            Error = null; Notify();
            return null;
        }
        catch (Exception e) { return e.Message; }
    }

    public IEnumerable<Device> Controllable => Info?.Devices.Where(d => d.CanToggle) ?? Enumerable.Empty<Device>();
    public IEnumerable<Device> Lights => Controllable.Where(d => d.IsLight);
    public Device? Find(string id) => Info?.Devices.FirstOrDefault(d => d.Id == id);

    /// Лампа на монитор (Yeelight Light Bar Pro): выбрана в настройках или угадываем по названию
    public Device? BarDevice => Info?.Devices.FirstOrDefault(d =>
        Settings.BarDeviceId != null ? d.Id == Settings.BarDeviceId
        : d.IsLight && (d.Name.Contains("монитор", StringComparison.OrdinalIgnoreCase) || d.Name.Contains("light bar", StringComparison.OrdinalIgnoreCase)));

    public bool IsBar(Device d) => d.Id == BarDevice?.Id;
    /// Лампа на монитор на связи по сети — её состояние берём у неё самой, это быстрее облака
    public bool BarLive(Device d) => IsBar(d) && Lamp.Reachable;

    public bool IsOn(Device d) => BarLive(d) ? Lamp.MainOn : d.IsOn;
    public int? BrightnessOf(Device d) => BarLive(d) ? Lamp.MainBright : d.Brightness;

    /// «Лампа» на столе для синхронизации: выбрана или угадываем по названию
    public Device? SyncLamp => Info?.Devices.FirstOrDefault(d =>
        Settings.SyncLampId != null ? d.Id == Settings.SyncLampId
        : d.IsLight && !IsBar(d) && d.Name.Trim().Equals("Лампа", StringComparison.OrdinalIgnoreCase));

    /// Комнаты в своём порядке: новые — в конец (сначала те, где больше устройств)
    public List<Room> OrderedRooms()
    {
        if (Info == null) return new();
        var order = Settings.RoomOrder;
        var known = order.ToHashSet();
        var fresh = Info.Rooms.Where(r => !known.Contains(r.Id))
            .OrderByDescending(r => Info.Devices.Count(d => d.Room == r.Id)).ThenBy(r => r.Name).ToList();
        if (fresh.Count > 0) { order.AddRange(fresh.Select(r => r.Id)); Settings.Save(); }
        return Info.Rooms.OrderBy(r => { var i = order.IndexOf(r.Id); return i < 0 ? int.MaxValue : i; }).ToList();
    }

    /// Комнаты и устройства в них (комнаты без управляемых устройств пропускаем)
    public List<(Room? Room, string Title, List<Device> Devices)> ByRoom()
    {
        var result = new List<(Room?, string, List<Device>)>();
        if (Info == null) return result;
        foreach (var room in OrderedRooms())
        {
            var list = Controllable.Where(d => d.Room == room.Id).ToList();
            if (list.Count > 0) result.Add((room, room.Name, list));
        }
        var roomIds = Info.Rooms.Select(r => r.Id).ToHashSet();
        var orphan = Controllable.Where(d => d.Room == null || !roomIds.Contains(d.Room)).ToList();
        if (orphan.Count > 0) result.Add((null, "Без комнаты", orphan));
        return result;
    }

    public List<Device> Favorites => Settings.FavoriteIds.Select(Find).OfType<Device>().Where(d => d.CanToggle).ToList();

    public void ToggleFavorite(Device d)
    {
        if (!Settings.FavoriteIds.Remove(d.Id)) Settings.FavoriteIds.Add(d.Id);
        Settings.Save(); Notify();
    }

    /// Температура в доме — с датчика или кондиционера
    public double? Temperature => Info?.Devices.SelectMany(d => d.Properties ?? new())
        .FirstOrDefault(p => p.Instance == "temperature" && p.Value != null)?.Value;

    public bool InOneColor(Device d) => Settings.OneColorIds.Count == 0 || Settings.OneColorIds.Contains(d.Id);

    // MARK: команды — сразу показываем новое состояние, потом шлём

    public async Task Toggle(Device d, bool on)
    {
        SetLocal(d, Cap.OnOff, "on", JsonSerializer.SerializeToElement(on));
        if (IsBar(d))
        {
            // у лампы на монитор Яндекс управляет только передней частью — заднюю выключаем вместе с ней.
            // По сети — мгновенно; в Яндекс тоже шлём, чтобы там не осталось старое состояние.
            if (Lamp.Reachable)
            {
                Lamp.SetMainPower(on);
                Lamp.SetBackPower(on);
                _ = Run(d, YandexApi.OnOff(on), quiet: true);
                return;
            }
        }
        await Run(d, YandexApi.OnOff(on));
    }

    public async Task ToggleRoom(List<Device> devices, bool on)
    {
        foreach (var d in devices.Where(x => x.IsOnline && IsOn(x) != on)) _ = Toggle(d, on);
        await Task.CompletedTask;
    }

    public async Task SetBrightness(Device d, int v)
    {
        v = v >= 95 ? 100 : v;
        if (BarLive(d)) { Lamp.SetMainBright(v); _ = Run(d, YandexApi.Brightness(v), quiet: true); return; }
        if (!d.IsOn) { SetLocal(d, Cap.OnOff, "on", JsonSerializer.SerializeToElement(true)); await Run(d, YandexApi.OnOff(true), refresh: false); }
        SetLocalBrightness(d, v);
        await Run(d, YandexApi.Brightness(v));
    }

    public async Task SetColor(Device d, Color c)
    {
        SetLocal(d, Cap.Color, "rgb", JsonSerializer.SerializeToElement(Palette.ToRgb(c)));
        await Run(d, YandexApi.ColorAction(d, c));
    }

    public async Task SetTemperature(Device d, int k)
    {
        var (mn, mx) = d.TemperatureRange;
        k = Math.Clamp(k, mn, mx);
        SetLocal(d, Cap.Color, "temperature_k", JsonSerializer.SerializeToElement(k));
        await Run(d, YandexApi.Temperature(k));
    }

    public async Task SetScene(Device d, string scene)
    {
        SetLocal(d, Cap.Color, "scene", JsonSerializer.SerializeToElement(scene));
        if (!d.IsOn) { SetLocal(d, Cap.OnOff, "on", JsonSerializer.SerializeToElement(true)); await Run(d, YandexApi.OnOff(true), refresh: false); }
        await Run(d, YandexApi.Scene(scene));
    }

    // кондиционер
    public async Task SetMode(Device d, string instance, string value)
    {
        var cap = d.ModeCap(instance);
        if (cap != null) cap.State = new CapState { Instance = instance, Value = JsonSerializer.SerializeToElement(value) };
        if (instance == "thermostat" && !d.IsOn) { SetLocal(d, Cap.OnOff, "on", JsonSerializer.SerializeToElement(true)); await Run(d, YandexApi.OnOff(true), refresh: false); }
        Notify();
        await Run(d, YandexApi.Mode(instance, value));
    }

    public async Task SetTargetTemp(Device d, int t)
    {
        var (mn, mx) = d.TargetTempRange;
        t = Math.Clamp(t, mn, mx);
        var cap = d.TargetTempCap;
        if (cap != null) cap.State = new CapState { Instance = "temperature", Value = JsonSerializer.SerializeToElement(t) };
        Notify();
        await Run(d, YandexApi.TargetTemp(t));
    }

    /// «Один цвет»: включённые отмеченные лампы и задняя подсветка — одним цветом
    public async Task ApplyToAll(Color c)
    {
        foreach (var d in Lights.Where(l => l.IsOn && l.IsOnline && !IsBar(l) && l.ColorModel != null && InOneColor(l)).ToList())
            _ = SetColor(d, c);
        if (BarDevice != null && Lamp.Reachable && Settings.OneColorBacklight) Lamp.SetBackRgb(Palette.ToRgb(c));
        Notify();
        await Task.CompletedTask;
    }

    public async Task RunScenario(Scenario s)
    {
        if (Api is not { } api) return;
        try { await api.RunScenario(s.Id); await Task.Delay(1500); await Refresh(); }
        catch (Exception e) { Error = e.Message; Notify(); }
    }

    async Task Run(Device d, object action, bool refresh = true, bool quiet = false)
    {
        if (Api is not { } api) return;
        try { await api.Send(d.Id, action); if (!quiet) Error = null; }
        catch (Exception e) { if (!quiet) Error = $"{d.Name}: {e.Message}"; }
        Notify();
        if (!refresh) return;
        // Яндекс применяет команду не мгновенно — подтягиваем через полторы секунды
        _ = Task.Delay(1500).ContinueWith(_ => ui.InvokeAsync(Refresh));
    }

    void SetLocal(Device d, string type, string instance, JsonElement value)
    {
        var cap = d.Capabilities.FirstOrDefault(c => c.Type == type);
        if (cap == null) return;
        cap.State = new CapState { Instance = instance, Value = value };
        Notify();
    }

    void SetLocalBrightness(Device d, int v)
    {
        if (d.BrightnessCap is { } cap) cap.State = new CapState { Instance = "brightness", Value = JsonSerializer.SerializeToElement(v) };
        Notify();
    }

    // MARK: задняя подсветка ⇄ «Лампа» на столе (как LampSync на Mac)

    DateTime holdUntil = DateTime.MinValue;
    (bool On, int Bright, int? Rgb, int? Kelvin)? lastLook;

    /// Сменили лампу или включили синхронизацию — перенести состояние заново
    public void Resync() => lastLook = null;

    /// «Лампа» → задняя часть: раз в 4 с спрашиваем у Яндекса только её
    async Task SyncTick()
    {
        if (!Settings.LampSync || !Lamp.Reachable || ScreenSync.Shared.Enabled || Api is not { } api || SyncLamp is not { } lamp || DateTime.Now < holdUntil) return;
        try
        {
            var d = await api.GetDevice(lamp.Id);
            // облако на минуту потеряло «Лампу» — это не «выключили»
            if (d == null || !d.IsOnline || DateTime.Now < holdUntil) return;
            var look = Look(d);
            if (look == lastLook) return;
            lastLook = look;
            Lamp.ApplyBack(look.On, look.Bright, look.Rgb, look.Kelvin);
        }
        catch { }
    }

    static (bool On, int Bright, int? Rgb, int? Kelvin) Look(Device d)
    {
        int? rgb = null, kelvin = null;
        var st = d.ColorCapability?.State;
        if (st?.Value is { } v)
        {
            switch (st.Instance)
            {
                case "temperature_k" when v.ValueKind == JsonValueKind.Number: kelvin = (int)v.GetDouble(); break;
                case "scene": rgb = Palette.ToRgb(Palette.Scene(v.GetString() ?? "")); break;
                default: rgb = Palette.ToRgb(d.LightColor); break;
            }
        }
        return (d.IsOn, d.Brightness ?? 100, rgb, kelvin);
    }

    /// Пульт лампы на мониторе → «Лампа»: вкл/выкл и яркость задней части повторяем через Яндекс
    void MirrorToLamp(JsonObject p)
    {
        // заднюю часть выключили пультом — цвета экрана выключаются
        if (p["bg_power"]?.ToString() == "off" && ScreenSync.Shared.Enabled) ScreenSync.Shared.Stop(byRemote: true);
        if (!Settings.LampSync || SyncLamp is not { } lamp) return;
        var actions = new List<object>();
        if (p["bg_power"] is { } pw) actions.Add(YandexApi.OnOff(pw.ToString() == "on"));
        if (p["bg_bright"] is { } br && int.TryParse(br.ToString(), out var b)) actions.Add(YandexApi.Brightness(b));
        if (actions.Count == 0 || Api is not { } api) return;
        // облако ещё пару секунд будет отдавать старое состояние «Лампы» — не переносим его обратно
        holdUntil = DateTime.Now.AddSeconds(6);
        lastLook = null;
        _ = api.Send(lamp.Id, actions.ToArray()).ContinueWith(_ => { });
    }
}
