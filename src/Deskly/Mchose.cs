using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Devices.Enumeration;
using Windows.Devices.HumanInterfaceDevice;
using Windows.Storage;

namespace Deskly;

/// Наушники MCHOSE: заряд через 2,4-ГГц приёмник и подсветка док-станции V9 Turbo+.
/// Протокол разобран в открытых проектах (лицензия MIT):
/// — github.com/BlastOff313/MCHOSE_Battery_Tray — семейство V9 Pro / X9 / V9 Turbo: коллекция FF90:0001,
///   запрос 55 65 01, ответ 55 65 <процент> <состояние>;
/// — github.com/spa-skyson/mchose-hub (PROTOCOL.md) — V9 Turbo+: канал команд открывается Feature-отчётом
///   AA 01 01 (закрывается AA 01 00); док 3837:6008 — кадры AA <команда> 00 <seq> <total> <длина> <параметры…>.
/// Читаем заряд и меняем только цвет подсветки дока; настройки наушников не трогаем.
public static class Mchose
{
    const string HidClass = "{4D1E55B2-F16F-11CF-88CB-001111000030}";

    /// Приёмники наушников: (VID, PID, нужно ли открывать канал команд, название)
    static readonly (ushort Vid, ushort Pid, bool Unlock, string Name)[] Headsets =
    {
        (0x3837, 0x600A, true, "Наушники MCHOSE V9 Turbo+"),
        (0x3837, 0x600D, true, "Наушники MCHOSE V9 Turbo"),
        (0x3837, 0x6009, true, "Наушники MCHOSE V9 Turbo"),
        (0x291D, 0x385D, false, "Наушники MCHOSE V9 Pro"),
        (0x3837, 0x6045, false, "Наушники MCHOSE X9"),
        (0x41E4, 0x3201, false, "Наушники MCHOSE"), (0x41E4, 0x3202, false, "Наушники MCHOSE"),
        (0x41E4, 0x3502, false, "Наушники MCHOSE"), (0x41E4, 0x3402, false, "Наушники MCHOSE"),
    };

    static string Aqs(ushort vid, ushort pid, ushort? page = null, ushort? usage = null) =>
        $"System.Devices.InterfaceClassGuid:=\"{HidClass}\" AND System.Devices.InterfaceEnabled:=System.StructuredQueryType.Boolean#True" +
        $" AND System.DeviceInterface.Hid.VendorId:={vid} AND System.DeviceInterface.Hid.ProductId:={pid}" +
        (page is { } p ? $" AND System.DeviceInterface.Hid.UsagePage:={p}" : "") +
        (usage is { } u ? $" AND System.DeviceInterface.Hid.UsageId:={u}" : "");

    // MARK: заряд наушников

    public static async Task<List<Batteries.Item>> Read()
    {
        var list = new List<Batteries.Item>();
        foreach (var h in Headsets)
        {
            try
            {
                var found = await DeviceInformation.FindAllAsync(Aqs(h.Vid, h.Pid, 0xFF90, 0x0001));
                foreach (var info in found)
                {
                    using var dev = await HidDevice.FromIdAsync(info.Id, FileAccessMode.ReadWrite);
                    if (dev == null) continue;
                    if (await Battery(dev, h.Unlock) is { } b) { list.Add(new Batteries.Item(h.Name, b.Percent, "\uE7F6", b.Charging)); break; }
                }
            }
            catch { }
        }
        return list;
    }

    static async Task<(int Percent, bool Charging)?> Battery(HidDevice dev, bool unlock)
    {
        // продолжение — не внутри обработчика отчёта устройства
        var got = new TaskCompletionSource<(int, int)?>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnInput(HidDevice d, HidInputReportReceivedEventArgs e)
        {
            var r = e.Report.Data.ToArray();
            // ответ: 55 65 <процент> <состояние>; «00 1A» / состояние 0x1A — наушники выключены
            if (r.Length >= 4 && r[0] == 0x55 && r[1] == 0x65) got.TrySetResult((r[2], r[3]));
        }
        dev.InputReportReceived += OnInput;
        try
        {
            if (unlock) await Feature(dev, 0xAA, 0x01, 0x01);
            for (int attempt = 0; attempt < 2; attempt++)   // один повтор после тайм-аута, как в исходном проекте
            {
                var rep = dev.CreateOutputReport(0x55);
                var buf = new byte[rep.Data.Length];
                if (buf.Length < 3) return null;
                buf[0] = 0x55; buf[1] = 0x65; buf[2] = 0x01;
                rep.Data = buf.AsBuffer();
                await dev.SendOutputReportAsync(rep);
                if (await Task.WhenAny(got.Task, Task.Delay(1500)) == got.Task) break;
            }
            if (!got.Task.IsCompleted || got.Task.Result is not { } res) return null;
            var (pct, state) = res;
            if (state == 0x1A || pct > 100) return null;   // выключены или спят
            return (pct, state is 0x00 or 0x03 or 0x04);
        }
        finally
        {
            dev.InputReportReceived -= OnInput;
            if (unlock) { try { await Feature(dev, 0xAA, 0x01, 0x00); } catch { } }
        }
    }

    static async Task Feature(HidDevice dev, byte id, params byte[] payload)
    {
        var f = dev.CreateFeatureReport(id);
        var buf = new byte[f.Data.Length];
        buf[0] = id;
        Array.Copy(payload, 0, buf, 1, Math.Min(payload.Length, buf.Length - 1));
        f.Data = buf.AsBuffer();
        await dev.SendFeatureReportAsync(f);
    }

    // MARK: подсветка док-станции V9 Turbo+ (3837:6008)

    static string? dockId;
    static DateTime dockCheckedAt = DateTime.MinValue;
    public static bool DockPresent => dockId != null;

    /// Найти док (раз в минуту, дёшево)
    public static async Task FindDock()
    {
        if ((DateTime.Now - dockCheckedAt).TotalSeconds < 60) return;
        dockCheckedAt = DateTime.Now;
        try
        {
            var found = await DeviceInformation.FindAllAsync(Aqs(0x3837, 0x6008));
            string? id = null;
            foreach (var info in found)
            {
                // у части интерфейсов нет отчёта 0 — это не ошибка поиска, просто не тот интерфейс
                try
                {
                    using var dev = await HidDevice.FromIdAsync(info.Id, FileAccessMode.ReadWrite);
                    if (dev != null && dev.CreateOutputReport(0).Data.Length >= 16) { id = info.Id; break; }
                }
                catch { }
            }
            if (id != dockId) { App.Trace(id != null ? "MCHOSE: док-станция найдена" : "MCHOSE: док-станции нет"); ForgetDock(); }
            dockId = id;
        }
        catch { dockId = null; }
    }

    static async Task DockFrame(HidDevice dev, byte cmd, params byte[] p)
    {
        var rep = dev.CreateOutputReport(0);
        var buf = new byte[rep.Data.Length];
        // [0] — номер отчёта 0, дальше кадр: AA <команда> 00 (запрос) 00 (seq) 01 (кадров) <длина> <параметры>
        const int o = 1;   // Data[0] в WinRT — всегда номер отчёта
        buf[o] = 0xAA; buf[o + 1] = cmd; buf[o + 2] = 0; buf[o + 3] = 0; buf[o + 4] = 1; buf[o + 5] = (byte)p.Length;
        Array.Copy(p, 0, buf, o + 6, Math.Min(p.Length, buf.Length - o - 6));
        rep.Data = buf.AsBuffer();
        await dev.SendOutputReportAsync(rep);
    }

    // док держим открытым; «вкл» и «постоянный свет» шлём только при смене — дальше один кадр цвета
    static HidDevice? dock;
    static bool dockOn, dockConstant;
    static int dockPending = -1, dockSending;

    static void ForgetDock() { try { dock?.Dispose(); } catch { } dock = null; dockOn = false; dockConstant = false; }

    /// Цвет дока: постоянный свет нужного цвета; чёрный — выключить подсветку.
    /// Не ждёт устройство: шлёт последний цвет в фоне, промежуточные пропускает
    public static Task SetDockColor(int rgb)
    {
        if (dockId == null) return Task.CompletedTask;
        dockPending = rgb;
        if (Interlocked.CompareExchange(ref dockSending, 1, 0) == 1) return Task.CompletedTask;
        _ = Task.Run(async () =>
        {
            while (true)
            {
                try
                {
                    int next;
                    while ((next = Interlocked.Exchange(ref dockPending, -1)) >= 0) await SendDock(next);
                }
                finally { Interlocked.Exchange(ref dockSending, 0); }
                // цвет мог прийти между последней проверкой и сбросом флага — подхватываем
                if (dockPending < 0 || Interlocked.CompareExchange(ref dockSending, 1, 0) == 1) break;
            }
        });
        return Task.CompletedTask;
    }

    static async Task SendDock(int rgb)
    {
        var id = dockId;
        if (id == null) return;
        try
        {
            dock ??= await HidDevice.FromIdAsync(id, FileAccessMode.ReadWrite);
            if (dock == null) { dockId = null; return; }
            if (rgb == 0) { await DockFrame(dock, 33, 0); dockOn = false; return; }   // setLightSwitch: выкл
            if (!dockOn) { await DockFrame(dock, 33, 1); dockOn = true; }            // вкл
            if (!dockConstant) { await DockFrame(dock, 35, 0); dockConstant = true; } // setLightMode: Constant On
            await DockFrame(dock, 38, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);   // setBaseColor
        }
        catch (Exception e) { App.Trace("MCHOSE док: " + e.Message); ForgetDock(); }   // переоткроем в следующий раз
    }
}
