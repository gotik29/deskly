using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Windows.Media;

namespace Deskly;

/// Подсветка компьютера (вентиляторы, материнская плата, память, видеокарта) через OpenRGB.
/// OpenRGB — бесплатная программа, которая умеет почти все RGB-комплектующие; Deskly говорит с ней
/// по её сетевому протоколу (SDK Server, порт 6742). Режимы: выкл, один цвет, как задняя подсветка
/// лампы на мониторе, цвета экрана.
public sealed class Rgb
{
    public static Rgb Shared { get; } = new();

    public sealed record Device(int Index, string Name, int Leds);

    public bool Connected { get; private set; }
    public List<Device> Devices { get; private set; } = new();
    public string? Problem { get; private set; }
    public event Action? Changed;

    Settings S => Home.Shared.Settings;
    readonly SemaphoreSlim gate = new(1, 1);
    TcpClient? tcp;
    NetworkStream? stream;
    bool started;
    int lastSent = -1;
    int sending;
    int pending = -1;
    bool customMode;   // в этом соединении уже перевели устройства в «пользовательский» режим
    DateTime lastSendTime;

    public void Start()
    {
        if (started) return;
        started = true;
        Home.Shared.Lamp.Changed += () => { if (S.RgbMode == "lamp") Push(); };
        ScreenSync.Shared.Sampled += c => { if (S.RgbMode == "screen") Send(c, throttleMs: 150); };
        _ = Task.Run(Loop);
        _ = Mchose.FindDock().ContinueWith(_ => { if (Mchose.DockPresent) { lastSent = -1; Push(); Notify(); } });
    }

    CancellationTokenSource wake = new();

    /// «Подключить» — попробовать сразу, не дожидаясь паузы
    public void Reconnect() { Start(); wake.Cancel(); }

    async Task Loop()
    {
        var delay = 5;
        while (true)
        {
            if (!Connected)
            {
                if (await Connect())
                {
                    delay = 5;
                    lastSent = -1;   // OpenRGB после перезапуска ставит свой профиль — наш цвет отправляем заново
                    ScreenSync.Shared.WantSamples(S.RgbMode == "screen");
                    Push();
                }
                else delay = Math.Min(60, delay * 2);
            }
            var hadDock = Mchose.DockPresent;
            await Mchose.FindDock();
            if (Mchose.DockPresent && !hadDock) { lastSent = -1; Push(); Notify(); }
            try { await Task.Delay(TimeSpan.FromSeconds(Connected ? 15 : delay), wake.Token); }
            catch { wake = new CancellationTokenSource(); delay = 5; }
            if (Connected && !await Ping()) Disconnect();
        }
    }

    public void SetMode(string mode)
    {
        S.RgbMode = mode; S.Save();
        // снимаем экран, только если есть куда слать цвет
        ScreenSync.Shared.WantSamples(mode == "screen" && Connected);
        lastSent = -1;
        Push();
        Notify();
    }

    public void SetColor(int rgb)
    {
        S.RgbColor = rgb;
        if (S.RgbMode is "none" or "off" or "lamp" or "screen") { S.RgbMode = "color"; ScreenSync.Shared.WantSamples(false); }
        S.Save();
        lastSent = -1;
        Push();
        Notify();
    }

    public void SetBrightness(int v) { S.RgbBrightness = Math.Clamp(v, 0, 100); S.Save(); lastSent = -1; Push(); }

    void Notify()
    {
        System.Windows.Application.Current?.Dispatcher.InvokeAsync(() => Changed?.Invoke());
        // Mac в той же сети может управлять подсветкой — сообщаем ему новое состояние
        if (Connected || Mchose.DockPresent) { LanPresence.Shared.AnnounceRgb(); LanPresence.Shared.SendRgbState(); }
    }

    /// Применить текущий режим
    void Push()
    {
        switch (S.RgbMode)
        {
            case "off": Send(Colors.Black); break;
            case "color": Send(Palette.FromRgb(S.RgbColor)); break;
            case "lamp":
                var l = Home.Shared.Lamp;
                Send(l.Reachable && l.BgOn ? l.BgColor : Colors.Black);
                break;
            case "screen": break;   // цвета приходят от ScreenSync.Sampled
            default: break;         // «не управлять» — эффекты OpenRGB не трогаем
        }
    }

    void Send(Color c, int throttleMs = 0)
    {
        // док-станция MCHOSE работает и без OpenRGB
        if (!Connected && !Mchose.DockPresent) return;
        var k = S.RgbBrightness / 100.0;
        var rgb = ((int)(c.R * k) << 16) | ((int)(c.G * k) << 8) | (int)(c.B * k);
        if (rgb == lastSent && pending < 0) return;
        if (throttleMs > 0 && (DateTime.Now - lastSendTime).TotalMilliseconds < throttleMs) return;
        // предыдущая отправка ещё идёт — запоминаем последний цвет и отправим его следом (очередь не копим)
        pending = rgb;
        if (Interlocked.CompareExchange(ref sending, 1, 0) == 1) return;
        _ = Task.Run(async () =>
        {
            try
            {
                while (true)
                {
                    var next = Interlocked.Exchange(ref pending, -1);
                    if (next < 0 || next == lastSent) break;
                    lastSent = next; lastSendTime = DateTime.Now;
                    await SetAll(next);
                }
            }
            finally { Interlocked.Exchange(ref sending, 0); }
        });
    }

    // MARK: протокол OpenRGB SDK (версия 0 — её понимают все версии OpenRGB)

    const int SetClientName = 50, RequestCount = 0, RequestData = 1, UpdateLeds = 1050, SetCustomMode = 1100;

    async Task<bool> Connect()
    {
        await gate.WaitAsync();
        try
        {
            var c = new TcpClient { NoDelay = true };
            using (var cts = new CancellationTokenSource(2000)) await c.ConnectAsync(S.RgbHost, S.RgbPort, cts.Token);
            tcp = c; stream = c.GetStream();
            await Write(0, SetClientName, Encoding.ASCII.GetBytes("Deskly\0"));
            await Write(0, RequestCount, Array.Empty<byte>());
            var (_, _, data) = await Read(RequestCount);
            var count = BitConverter.ToInt32(data, 0);
            var list = new List<Device>();
            for (int i = 0; i < count; i++)
            {
                await Write(i, RequestData, Array.Empty<byte>());
                var (_, _, d) = await Read(RequestData);
                var (name, leds) = ParseController(d);
                list.Add(new Device(i, name, leds));
            }
            customMode = false;
            Devices = list; Connected = true; Problem = null;
            App.Trace($"OpenRGB: подключено, устройств {list.Count}");
            Notify();
            return true;
        }
        catch (Exception e)
        {
            var was = Connected;
            CloseSocket();
            Connected = false;
            Problem = "OpenRGB не отвечает — запустите его и включите SDK Server";
            if (was) { ScreenSync.Shared.WantSamples(false); Notify(); }
            else if (Devices.Count > 0) { Devices = new(); Notify(); }
            _ = e;
            return false;
        }
        finally { gate.Release(); }
    }

    async Task<bool> Ping()
    {
        await gate.WaitAsync();
        try
        {
            await Write(0, RequestCount, Array.Empty<byte>());
            var (_, _, data) = await Read(RequestCount);
            var count = BitConverter.ToInt32(data, 0);
            if (count != Devices.Count) { CloseSocket(); return false; }   // подключили новое — перечитаем
            return true;
        }
        catch { return false; }
        finally { gate.Release(); }
    }

    void Disconnect()
    {
        ScreenSync.Shared.WantSamples(false);
        CloseSocket();
        Connected = false;
        Notify();
    }

    void CloseSocket() { try { tcp?.Dispose(); } catch { } tcp = null; stream = null; }

    async Task SetAll(int rgb)
    {
        if (Mchose.DockPresent) await Mchose.SetDockColor(rgb);
        await gate.WaitAsync();
        try
        {
            if (stream == null) return;
            // свой цвет можно ставить только в «пользовательском» режиме — переводим при первой отправке
            // (не при подключении: пока режим не выбран, эффекты OpenRGB не трогаем)
            if (!customMode) { foreach (var d in Devices) await Write(d.Index, SetCustomMode, Array.Empty<byte>()); customMode = true; }
            byte r = (byte)(rgb >> 16), g = (byte)(rgb >> 8), b = (byte)rgb;
            foreach (var d in Devices)
            {
                if (d.Leds <= 0) continue;
                var payload = new byte[4 + 2 + 4 * d.Leds];
                BitConverter.GetBytes(payload.Length).CopyTo(payload, 0);
                BitConverter.GetBytes((ushort)d.Leds).CopyTo(payload, 4);
                for (int i = 0; i < d.Leds; i++) { payload[6 + i * 4] = r; payload[7 + i * 4] = g; payload[8 + i * 4] = b; }
                await Write(d.Index, UpdateLeds, payload);
            }
        }
        catch { CloseSocket(); Connected = false; Notify(); }
        finally { gate.Release(); }
    }

    async Task Write(int dev, int id, byte[] data)
    {
        var s = stream ?? throw new IOException();
        var head = new byte[16];
        Encoding.ASCII.GetBytes("ORGB").CopyTo(head, 0);
        BitConverter.GetBytes(dev).CopyTo(head, 4);
        BitConverter.GetBytes(id).CopyTo(head, 8);
        BitConverter.GetBytes(data.Length).CopyTo(head, 12);
        // OpenRGB завис и не читает — не висим вечно
        using var cts = new CancellationTokenSource(3000);
        await s.WriteAsync(head, cts.Token);
        if (data.Length > 0) await s.WriteAsync(data, cts.Token);
    }

    /// Ответ на запрос id; незапрошенные пакеты (например, «список устройств изменился») пропускаем
    async Task<(int Dev, int Id, byte[] Data)> Read(int? expect = null)
    {
        var s = stream ?? throw new IOException();
        for (int guard = 0; guard < 20; guard++)
        {
            var head = await ReadExact(s, 16);
            if (Encoding.ASCII.GetString(head, 0, 4) != "ORGB") throw new IOException("не OpenRGB");
            var size = BitConverter.ToInt32(head, 12);
            if (size is < 0 or > 10_000_000) throw new IOException("размер");
            var id = BitConverter.ToInt32(head, 8);
            var data = await ReadExact(s, size);
            if (expect == null || id == expect) return (BitConverter.ToInt32(head, 4), id, data);
        }
        throw new IOException("нет ответа");
    }

    static async Task<byte[]> ReadExact(NetworkStream s, int n)
    {
        var buf = new byte[n];
        int got = 0;
        using var cts = new CancellationTokenSource(3000);
        while (got < n)
        {
            var r = await s.ReadAsync(buf.AsMemory(got, n - got), cts.Token);
            if (r <= 0) throw new IOException("обрыв");
            got += r;
        }
        return buf;
    }

    /// Разбор описания устройства (протокол 0): имя и число светодиодов
    static (string Name, int Leds) ParseController(byte[] d)
    {
        int p = 0;
        int I32() { var v = BitConverter.ToInt32(d, p); p += 4; return v; }
        int U16() { var v = BitConverter.ToUInt16(d, p); p += 2; return v; }
        string Str() { var len = U16(); var s = len > 0 ? Encoding.UTF8.GetString(d, p, Math.Max(0, len - 1)) : ""; p += len; return s; }
        I32();                  // размер
        I32();                  // тип
        var name = Str();
        Str(); Str(); Str(); Str();   // описание, версия, серийный, расположение
        var modes = U16();
        I32();                  // активный режим
        for (int m = 0; m < modes; m++)
        {
            Str();                                  // имя режима
            p += 4 * 9;                             // value, flags, speed min/max, colors min/max, speed, direction, color mode
            var colors = U16(); p += 4 * colors;
        }
        var zones = U16();
        for (int z = 0; z < zones; z++)
        {
            Str(); p += 4 * 4;                      // имя, тип, leds min/max/count
            var matrix = U16();
            if (matrix > 0) p += matrix;            // высота, ширина и карта — целиком
        }
        var leds = U16();
        return (string.IsNullOrWhiteSpace(name) ? "Устройство" : name, leds);
    }
}
