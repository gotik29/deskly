using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Storage.Streams;

namespace Deskly;

/// Заряд беспроводных устройств. Источники:
/// — то же, что показывают «Параметры → Bluetooth» (свойство устройства «уровень заряда»), — наушники, гарнитуры;
/// — Bluetooth LE «служба батареи» (мыши, клавиатуры, геймпады) — читаем из кэша Windows, без лишнего радиообмена;
/// — батарея ноутбука.
/// Раз в минуту, в фоне.
public sealed class Batteries
{
    public static Batteries Shared { get; } = new();

    public sealed record Item(string Name, int Percent, string Glyph, bool Charging);

    public List<Item> Items { get; private set; } = new();
    /// Без скрытых пользователем
    public List<Item> Visible => Items.Where(i => !Home.Shared.Settings.HiddenBatteries.Contains(i.Name)).ToList();

    public void Hide(string name)
    {
        var h = Home.Shared.Settings.HiddenBatteries;
        if (!h.Contains(name)) h.Add(name);
        Home.Shared.Settings.Save();
        Changed?.Invoke();
    }

    public void ShowAll()
    {
        Home.Shared.Settings.HiddenBatteries.Clear();
        Home.Shared.Settings.Save();
        Changed?.Invoke();
    }
    public bool Loaded { get; private set; }
    public event Action? Changed;

    const string BatteryKey = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";
    System.Threading.Timer? timer;

    int subscribers;

    /// Опрашиваем, пока открыт виджет или страница «Рабочее место»
    public void Start()
    {
        if (Interlocked.Increment(ref subscribers) == 1)
        {
            Ajazz.Listen();   // AJ139 сам присылает заряд раз в минуту — слушаем приёмник
            timer = new System.Threading.Timer(_ => _ = Refresh(), null, 0, 60_000);
        }
    }

    public void Stop()
    {
        if (Interlocked.Decrement(ref subscribers) <= 0) { subscribers = 0; timer?.Dispose(); timer = null; Ajazz.StopListening(); }
    }

    int busy;

    async Task Refresh()
    {
        if (Interlocked.Exchange(ref busy, 1) == 1) return;
        var found = new Dictionary<string, Item>(StringComparer.OrdinalIgnoreCase);
        try
        {
            // 1) свойство «уровень заряда» у устройств Bluetooth (его показывают «Параметры» Windows)
            foreach (var prefix in new[] { "BTHENUM", "BTHLE", "BTHHFENUM" })
            {
                try
                {
                    var aqs = $"System.Devices.DeviceInstanceId:~<\"{prefix}\"";
                    var list = await DeviceInformation.FindAllAsync(aqs, new[] { BatteryKey }, DeviceInformationKind.Device);
                    foreach (var d in list)
                    {
                        if (!d.Properties.TryGetValue(BatteryKey, out var v) || v == null) continue;
                        var pct = Convert.ToInt32(v);
                        if (pct is < 0 or > 100 || string.IsNullOrWhiteSpace(d.Name)) continue;
                        Put(found, new Item(Clean(d.Name), pct, Glyph(d.Name), false));
                    }
                }
                catch { }
            }

            // 2) Bluetooth LE: служба батареи (0x180F), значение из кэша Windows
            try
            {
                var le = await DeviceInformation.FindAllAsync(BluetoothLEDevice.GetDeviceSelectorFromPairingState(true));
                foreach (var info in le)
                {
                    try
                    {
                        using var dev = await BluetoothLEDevice.FromIdAsync(info.Id);
                        if (dev == null || dev.ConnectionStatus != BluetoothConnectionStatus.Connected) continue;
                        var svc = await dev.GetGattServicesForUuidAsync(GattServiceUuids.Battery, BluetoothCacheMode.Cached);
                        if (svc.Status != GattCommunicationStatus.Success || svc.Services.Count == 0) continue;
                        using var s = svc.Services[0];
                        var chars = await s.GetCharacteristicsForUuidAsync(GattCharacteristicUuids.BatteryLevel, BluetoothCacheMode.Cached);
                        if (chars.Status != GattCommunicationStatus.Success || chars.Characteristics.Count == 0) continue;
                        var val = await chars.Characteristics[0].ReadValueAsync(BluetoothCacheMode.Cached);
                        if (val.Status != GattCommunicationStatus.Success) continue;
                        using var reader = DataReader.FromBuffer(val.Value);
                        var pct = reader.ReadByte();
                        if (pct <= 100) Put(found, new Item(Clean(dev.Name), pct, Glyph(dev.Name, dev.Appearance?.Category ?? 0), false));
                    }
                    catch { }
                }
            }
            catch { }

            // 3) мыши Ajazz и наушники MCHOSE — свои протоколы через приёмник 2,4 ГГц
            if (subscribers > 0) Ajazz.Listen();   // приёмник AJ139 вставили позже или он замолчал после сна — переоткроем
            foreach (var i in await Ajazz.Read()) Put(found, i);
            foreach (var i in await Mchose.Read()) Put(found, i);

            // 4) батарея ноутбука
            var ps = System.Windows.Forms.SystemInformation.PowerStatus;
            if (ps.BatteryChargeStatus != System.Windows.Forms.BatteryChargeStatus.NoSystemBattery && ps.BatteryLifePercent is >= 0 and <= 1)
                Put(found, new Item("Этот компьютер", (int)Math.Round(ps.BatteryLifePercent * 100), "\uE83F", ps.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online));
        }
        catch (Exception e) { App.Trace("заряд: " + e.Message); }
        finally { Interlocked.Exchange(ref busy, 0); }

        var items = found.Values.OrderBy(i => i.Percent).ToList();
        System.Windows.Application.Current?.Dispatcher.InvokeAsync(() =>
        {
            var changed = !Loaded || items.Count != Items.Count || items.Where((x, i) => x != Items[i]).Any();
            Items = items; Loaded = true;
            if (changed) Changed?.Invoke();
        });
    }

    /// Одно устройство бывает несколькими узлами (гарнитура: звук + микрофон) — берём одно
    static void Put(Dictionary<string, Item> d, Item i)
    {
        if (!d.TryGetValue(i.Name, out var old) || old.Percent < i.Percent) d[i.Name] = i;
    }

    static string Clean(string name) => name.Replace(" Hands-Free AG", "").Replace(" Avrcp Transport", "").Replace(" Stereo", "").Trim();

    /// Значок по названию (и «внешнему виду» BLE)
    static string Glyph(string name, ushort appearance = 0)
    {
        var n = name.ToLowerInvariant();
        if (appearance == 0x0F || n.Contains("mouse") || n.Contains("мыш") || n.Contains("mx ")) return "\uE962";
        if (n.Contains("keyboard") || n.Contains("клав") || n.Contains("keys")) return "\uE765";
        if (n.Contains("controller") || n.Contains("gamepad") || n.Contains("xbox") || n.Contains("dualsense") || n.Contains("геймпад")) return "\uE7FC";
        if (n.Contains("buds") || n.Contains("pods") || n.Contains("headphone") || n.Contains("наушник") || n.Contains("wh-") || n.Contains("wf-") || n.Contains("headset")) return "\uE7F6";
        if (n.Contains("watch") || n.Contains("часы")) return "\uE916";
        if (n.Contains("phone") || n.Contains("iphone") || n.Contains("galaxy")) return "\uE8EA";
        return "\uE702";
    }
}
