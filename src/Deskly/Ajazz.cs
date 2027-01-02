using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Devices.Enumeration;
using Windows.Devices.HumanInterfaceDevice;
using Windows.Storage;

namespace Deskly;

/// Заряд беспроводных мышей Ajazz через их 2,4-ГГц приёмник или док-станцию.
/// Windows этот заряд не знает — у каждой модели свой закрытый протокол. Протоколы разобраны
/// в открытых проектах (лицензия MIT), отсюда и взяты:
/// — AJ159 APEX (док-станция): github.com/I-Crazy-Demon/aj159-apex-battery-monitor —
///   Feature-отчёт 64 байта, команда 0xF7 «статус», заряд — байт 2 ответа;
/// — AJ159: github.com/Ahmed-Samir69/aj159-battery — запрос «сведения об устройстве» 0x10,
///   заряд и зарядка в ответе с контрольной суммой;
/// — AJ139 V2 MC: github.com/DiogoSaraiva14/aj139-battery-tray — приёмник сам раз в минуту
///   присылает статус AA FA … 38, заряд — байт 10, кабель — байт 11.
/// Мы только читаем: ничего на мыши не меняем.
public static class Ajazz
{
    const string HidClass = "{4D1E55B2-F16F-11CF-88CB-001111000030}";

    static string Aqs(ushort vid, ushort pid, ushort? usagePage = null) =>
        $"System.Devices.InterfaceClassGuid:=\"{HidClass}\" AND System.Devices.InterfaceEnabled:=System.StructuredQueryType.Boolean#True" +
        $" AND System.DeviceInterface.Hid.VendorId:={vid} AND System.DeviceInterface.Hid.ProductId:={pid}" +
        (usagePage is { } u ? $" AND System.DeviceInterface.Hid.UsagePage:={u}" : "");

    /// Все найденные мыши Ajazz с зарядом
    public static async Task<List<Batteries.Item>> Read()
    {
        var list = new List<Batteries.Item>();
        try { if (await Apex() is { } a) list.Add(a); } catch { }
        try { if (await Aj159() is { } b) list.Add(b); } catch { }
        try { if (Aj139() is { } c) list.Add(c); } catch { }
        return list;
    }

    // MARK: AJ159 APEX — док-станция, Feature-отчёт

    static async Task<Batteries.Item?> Apex()
    {
        var found = await DeviceInformation.FindAllAsync(Aqs(0x3151, 0x5007, 0xFFFF));
        foreach (var info in found)
        {
            using var dev = await HidDevice.FromIdAsync(info.Id, FileAccessMode.ReadWrite);
            if (dev == null) continue;
            var q = dev.CreateFeatureReport(0);
            var data = new byte[q.Data.Length];
            if (data.Length < 5) continue;
            data[1] = 0xF7;                      // [0] — номер отчёта (0), дальше команда «статус»
            q.Data = data.AsBuffer();
            await dev.SendFeatureReportAsync(q);
            var r = await dev.GetFeatureReportAsync(0);
            var resp = r.Data.ToArray();
            if (resp.Length > 3 && resp[3] <= 100)
                return new Batteries.Item("Мышь Ajazz AJ159 APEX", resp[3], "\uE962", false);
        }
        return null;
    }

    // MARK: AJ159 — запрос 0x10 «сведения об устройстве»

    static readonly (ushort Vid, ushort Pid)[] Aj159Ids = { (0x249A, 0x5C2F), (0x248A, 0x5C2F), (0x248A, 0x5C2E), (0x248A, 0x5D2E), (0x248A, 0x5E2E) };

    static async Task<Batteries.Item?> Aj159()
    {
        foreach (var (vid, pid) in Aj159Ids)
        {
            var found = await DeviceInformation.FindAllAsync(Aqs(vid, pid));
            foreach (var info in found.Where(i => i.Id.Contains("mi_02", StringComparison.OrdinalIgnoreCase)))
            {
                using var dev = await HidDevice.FromIdAsync(info.Id, FileAccessMode.ReadWrite);
                if (dev == null) continue;
                var got = new TaskCompletionSource<(int, bool)?>(TaskCreationOptions.RunContinuationsAsynchronously);
                void OnInput(HidDevice d, HidInputReportReceivedEventArgs e)
                {
                    if (Parse159(e.Report.Data.ToArray()) is { } v) got.TrySetResult(v);
                }
                dev.InputReportReceived += OnInput;
                try
                {
                    var rep = dev.CreateOutputReport();
                    var buf = new byte[rep.Data.Length];
                    if (buf.Length < 4) continue;
                    buf[1] = 0x10; buf[3] = 1;        // 00 10 00 01 00… — то же, что шлёт AJAZZ Driver при запуске
                    rep.Data = buf.AsBuffer();
                    await dev.SendOutputReportAsync(rep);
                    var done = await Task.WhenAny(got.Task, Task.Delay(1500));
                    if (done == got.Task && got.Task.Result is { } res)
                        return new Batteries.Item("Мышь Ajazz AJ159", res.Item1, "\uE962", res.Item2);
                }
                finally { dev.InputReportReceived -= OnInput; }
            }
        }
        return null;
    }

    /// Ответ «сведения об устройстве»: 33 байта, [1]=0x10, длина в [4], данные с [5], сумма в [32]
    static (int, bool)? Parse159(byte[] r)
    {
        if (r.Length < 33 || r[1] != 0x10 || r[2] != 0) return null;
        int len = r[4];
        if (len < 10 || len > 27) return null;
        int sum = 0;
        for (int i = 5; i < 5 + len; i++) sum += r[i];
        if ((sum & 0xFF) != r[32]) return null;
        int pct = r[5 + 9];
        if (pct < 1 || pct > 100) return null;
        return (pct, r[5 + 8] == 1);
    }

    // MARK: AJ139 V2 MC — приёмник сам присылает статус раз в минуту: слушаем постоянно

    static HidDevice? listener;
    static int aj139Level = -1;
    static bool aj139Charging;
    static DateTime aj139At;
    static bool listening;
    static int generation;
    static DateTime listenAt;

    /// Начать слушать приёмник AJ139 (пока открыт виджет или страница заряда).
    /// Повторный вызов переоткрывает приёмник, если его нет или он давно молчит (вставили позже, сон)
    public static async void Listen()
    {
        if (listening)
        {
            var quiet = listener == null || (DateTime.Now - (aj139At > listenAt ? aj139At : listenAt)).TotalMinutes > 3;
            if (!quiet) return;
            StopListening();
        }
        listening = true; listenAt = DateTime.Now;
        var gen = ++generation;
        try
        {
            var found = await DeviceInformation.FindAllAsync(Aqs(0xA8A5, 0x2255));
            var info = found.FirstOrDefault(i => i.Id.Contains("mi_02", StringComparison.OrdinalIgnoreCase));
            if (gen != generation) return;   // пока искали, слушать перестали
            if (info == null) { listening = false; return; }
            var dev = await HidDevice.FromIdAsync(info.Id, FileAccessMode.Read);
            if (gen != generation) { dev?.Dispose(); return; }
            listener = dev;
            if (listener == null) { listening = false; return; }
            listener.InputReportReceived += (_, e) =>
            {
                var b = e.Report.Data.ToArray();
                if (b.Length >= 12 && b[1] == 0xAA && b[2] == 0xFA && b[5] == 0x38 && b[10] <= 100)
                {
                    aj139Level = b[10]; aj139Charging = b[11] == 1; aj139At = DateTime.Now;
                }
            };
        }
        catch { listening = false; }
    }

    public static void StopListening()
    {
        generation++;
        try { listener?.Dispose(); } catch { }
        listener = null; listening = false;
    }

    static Batteries.Item? Aj139()
    {
        // отчёт старше 20 минут — мышь спит или выключена
        if (aj139Level < 0 || (DateTime.Now - aj139At).TotalMinutes > 20) return null;
        return new Batteries.Item("Мышь Ajazz AJ139", aj139Level, "\uE962", aj139Charging);
    }
}
