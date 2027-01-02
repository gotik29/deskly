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

    public sealed record Zone(string Name, int Start, int Count);
    public sealed record Device(int Index, string Name, int Leds, List<Zone> Zones);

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
    int pings;
    DateTime startupUntil = DateTime.MinValue;
    DateTime lastSendTime;

    public void Start()
    {
        if (started) return;
        started = true;
        Home.Shared.Lamp.Changed += () => { if (S.RgbMode == "lamp") Push(); };
        ScreenSync.Shared.Sampled += c => { if (S.RgbMode == "screen") Send(c, throttleMs: 150); };
        _ = Task.Run(Loop);
        // красивое включение: при запуске Deskly (вместе с компьютером) — волна света, потом выбранный режим
        if (S.RgbStartup && S.RgbMode != "none") startupUntil = DateTime.Now.AddSeconds(20);
        _ = Mchose.FindDock().ContinueWith(_ => { if (Mchose.DockPresent) { lastSent = -1; Push(); Notify(); } });
    }

    CancellationTokenSource wake = new();

    /// «Подключить» — попробовать сразу, не дожидаясь паузы
    public void Reconnect()
    {
        Start();
        // уже подключены — переподключаемся полностью, чтобы заново прочитать светодиоды (после Resize в OpenRGB)
        if (Connected) Disconnect();
        wake.Cancel();
    }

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
                    if (DateTime.Now < startupUntil) { startupUntil = DateTime.MinValue; PlayWelcome(); }
                    else Push();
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
        EnsureEffects();
        // снимаем экран, только если есть куда слать цвет
        ScreenSync.Shared.WantSamples(mode == "screen" && Connected);
        lastSent = -1;
        Push();
        Notify();
    }

    public void SetColor(int rgb)
    {
        S.RgbColor = rgb;
        // дыхание и заполнение — одного цвета: меняем цвет, эффект оставляем
        var colorEffect = S.RgbMode == "effect" && S.RgbEffect is "breath" or "fill" or "spin";
        if (!colorEffect && S.RgbMode is "none" or "off" or "lamp" or "screen" or "effect" or "custom") { S.RgbMode = "color"; ScreenSync.Shared.WantSamples(false); EnsureEffects(); }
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
            case "effect": EnsureEffects(); break;
            case "custom": frameKey = 0; EnsureEffects(); break;   // «Свой» — кадр по вентиляторам
            default: break;         // «не управлять» — эффекты OpenRGB не трогаем
        }
    }

    void Send(Color c, int throttleMs = 0, bool raw = false)
    {
        // док-станция MCHOSE работает и без OpenRGB
        if (!Connected && !Mchose.DockPresent) return;
        var k = raw ? 1 : S.RgbBrightness / 100.0;   // raw — яркость уже учтена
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
            // цвет мог прийти между последней проверкой и сбросом флага — отправляем его
            var left = pending;
            if (left >= 0 && left != lastSent) Send(Color.FromRgb((byte)(left >> 16), (byte)(left >> 8), (byte)left), 0, raw: true);
        });
    }

    // MARK: эффекты — рисует сам Deskly, ~30 кадров в секунду, одинаково на всех устройствах

    public static readonly (string Id, string Title)[] Effects =
        { ("fill", "Заполнение"), ("wave", "Волна"), ("rainbow", "Радуга"), ("breath", "Дыхание"), ("flow", "Переливы"), ("fire", "Огонь"), ("neon", "Неон"), ("spin", "Вихрь") };

    public void SetEffect(string id)
    {
        S.RgbEffect = id; S.RgbMode = "effect"; S.Save();
        ScreenSync.Shared.WantSamples(false);
        EnsureEffects();
        Notify();
    }

    /// «Показать сейчас» — проиграть приветствие
    public void ShowWelcome() { if (Connected || Mchose.DockPresent) PlayWelcome(); }

    public void SetSpeed(int v) { S.RgbSpeed = Math.Clamp(v, 0, 100); S.Save(); }

    CancellationTokenSource? fx;
    readonly object fxLock = new();
    bool welcome;

    /// Кадры нужны в режиме «Эффект» и во время приветствия (вызывают из разных потоков — под замком,
    /// иначе могли запуститься два цикла кадров, и один навсегда перебивал бы выбранный цвет)
    void EnsureEffects()
    {
        lock (fxLock)
        {
            var need = (S.RgbMode is "effect" or "custom" || welcome || Identifying) && (Connected || Mchose.DockPresent);
            if (need && fx == null)
            {
                fx = new CancellationTokenSource();
                var ct = fx.Token;
                _ = Task.Run(() => Frames(ct));
            }
            else if (!need && fx != null) { fx.Cancel(); fx = null; }
        }
    }

    /// Цикл кадров заканчивает сам — отменяем только свой токен
    void StopFrames(CancellationToken mine)
    {
        lock (fxLock) { if (fx != null && fx.Token == mine) { fx.Cancel(); fx = null; } }
    }

    /// Связь с OpenRGB оборвалась посреди отправки
    void Lost()
    {
        CloseSocket(); Connected = false;
        if (!Mchose.DockPresent) ScreenSync.Shared.WantSamples(false);
        EnsureEffects();
        Notify();
    }

    // порядок цепочки считаем при смене списка устройств, а не каждый кадр
    List<Device>? chain; List<Device>? chainOf;
    List<Device> Chain()
    {
        var d = Devices;
        if (chainOf != d || chain == null)
        {
            chain = d.Where(x => x.Leds > 0)
                .OrderBy(x => System.Text.RegularExpressions.Regex.IsMatch(x.Name, "keyboard|mouse|клавиат|мыш|headset|mousepad", System.Text.RegularExpressions.RegexOptions.IgnoreCase) ? 1 : 0).ToList();
            chainOf = d;
        }
        return chain;
    }

    /// Приветствие при включении: свет волной пробегает по вентиляторам и переходит в выбранный режим
    void PlayWelcome()
    {
        welcome = true; welcomeAt = DateTime.Now;
        EnsureEffects();
    }
    DateTime welcomeAt;

    async Task Frames(CancellationToken ct)
    {
        var start = DateTime.Now;
        DateTime dockAt = DateTime.MinValue;
        while (!ct.IsCancellationRequested)
        {
            var t = (DateTime.Now - start).TotalSeconds;
            try
            {
                if (welcome && (DateTime.Now - welcomeAt).TotalSeconds > 3.4)
                {
                    welcome = false;
                    frameKey = 0;
                    if (S.RgbMode is not ("effect" or "custom")) { StopFrames(ct); lastSent = -1; Push(); return; }
                }
                var frame = BuildFrame(t);
                // «Свой» без анимации: шлём, только когда кадр изменился
                var still = S.RgbMode == "custom" && !welcome && !Identifying;
                var key = FrameKey(frame);
                if (Connected && frame.Count > 0 && (!still || key != frameKey || !customMode)) { frameKey = key; await SendFrame(frame, ct); }
                // док-станция: раз в секунду — средний цвет (её команды медленнее)
                if (Mchose.DockPresent && (DateTime.Now - dockAt).TotalSeconds >= 1)
                {
                    dockAt = DateTime.Now;
                    await Mchose.SetDockColor(Scale(S.RgbMode == "custom" && !welcome ? CustomRest() : Pixel(t, 0, 0)));
                }
            }
            catch { }
            var idle = S.RgbMode == "custom" && !welcome && !Identifying;
            try { await Task.Delay(idle ? 250 : 33, ct); } catch { return; }
        }
    }

    int Scale(int rgb)
    {
        var k = S.RgbBrightness / 100.0;
        return ((int)(((rgb >> 16) & 255) * k) << 16) | ((int)(((rgb >> 8) & 255) * k) << 8) | (int)((rgb & 255) * k);
    }

    static int ToInt(Color c) => (c.R << 16) | (c.G << 8) | c.B;
    static int Mix(int a, int b, double k)
    {
        k = Math.Clamp(k, 0, 1);
        int M(int sh) => (int)(((a >> sh) & 255) * (1 - k) + ((b >> sh) & 255) * k);
        return (M(16) << 16) | (M(8) << 8) | M(0);
    }
    static int Dim(int c, double k) => Mix(0, c, k);

    /// Цвет светодиода в момент t: pos — место на пути эффекта (0…1), i — номер (для мерцания),
    /// ang — угол на кольце вентилятора (0…1) или -1, если светодиод не на вентиляторе
    int Pixel(double t, double pos, int i, double ang = -1)
    {
        var sp = 0.25 + S.RgbSpeed / 50.0;           // скорость 0.25…2.25
        if (welcome)
        {
            // приветствие: светодиоды загораются по очереди — вентилятор за вентилятором, —
            // весь компьютер засветился, и свет плавно переходит в выбранный цвет
            var p = (DateTime.Now - welcomeAt).TotalSeconds;
            var front = p / 2.2;
            if (pos > front) return 0;
            var target = S.RgbMode == "color" ? S.RgbColor : S.RgbMode == "effect" && S.RgbEffect == "breath" ? S.RgbColor : Palette.ToRgb(Palette.Coral);
            var head = Math.Clamp((front - pos) * 6, 0, 1);              // яркая «голова» бегущего огня
            var lit = Mix(0xFFFFFF, target, Math.Clamp((front - pos) * 2.5, 0, 1));
            var fade = Math.Clamp((p - 2.2) / 1.0, 0, 1);
            return Mix(Dim(lit, 0.35 + 0.65 * head), target, fade);
        }
        switch (S.RgbEffect)
        {
            case "fill":
            {
                // заполнение по кругу: загорается по очереди, светится, плавно гаснет и снова
                var cycle = 6.0 / sp;
                var ph = (t % cycle) / cycle;                 // 0…1
                var c = S.RgbColor;
                if (ph < 0.45)
                {
                    var front = ph / 0.45;
                    if (pos > front) return 0;
                    return Mix(0xFFFFFF, c, Math.Clamp((front - pos) * 5, 0, 1));
                }
                if (ph < 0.8) { var b = Math.Sin((ph - 0.45) / 0.35 * Math.PI); return Dim(c, 0.75 + 0.25 * b); }
                return Dim(c, 1 - (ph - 0.8) / 0.2);
            }
            case "rainbow": return ToInt(Palette.FromHsv(t * 36 * sp, 1, 1));
            case "spin":
            {
                // вихрь: по кольцу каждого вентилятора бежит огонёк с хвостом; вне вентиляторов — по цепочке
                var x = ang >= 0 ? ang - t * 0.9 * sp : pos * 4 - t * sp;
                var d = x - Math.Floor(x);                              // 0…1 позади «головы»
                var v = Math.Exp(-d * 5);
                return Mix(Dim(S.RgbColor, 0.08 + 0.92 * v), 0xFFFFFF, Math.Max(0, v - 0.75) * 2);
            }
            case "breath":
            {
                var s = Math.Sin(t * Math.PI / 2 * sp);
                return Dim(S.RgbColor, 0.12 + 0.88 * s * s);
            }
            case "flow":
            {
                var favs = S.FavoriteColors.Count > 0 ? S.FavoriteColors : new List<int> { 0x8B5CF6, 0xFF6B4A };
                var x = t * 0.35 * sp + pos * 0.6;
                var k = (int)Math.Floor(x);
                return Mix(favs[((k % favs.Count) + favs.Count) % favs.Count], favs[(((k + 1) % favs.Count) + favs.Count) % favs.Count], x - k);
            }
            case "fire":
            {
                var flick = 0.55 + 0.25 * Math.Sin(i * 1.7 + t * 9 * sp) + 0.2 * Math.Sin(i * 0.9 + t * 13 * sp);
                return Mix(0xFF2A00, 0xFFA000, Math.Clamp(flick, 0, 1) * 0.8) is var c ? Dim(c, Math.Clamp(flick + 0.2, 0.3, 1)) : 0;
            }
            case "neon":
                return Mix(Palette.ToRgb(Palette.Coral), Palette.ToRgb(Palette.Violet), 0.5 + 0.5 * Math.Sin(pos * Math.PI * 2 + t * 2 * sp));
            default: // wave — радуга бежит по светодиодам
                return ToInt(Palette.FromHsv(t * 60 * sp + pos * 360 * 1.2, 1, 1));
        }
    }

    int framing;

    // MARK: вентиляторы в корпусе (редактор подсветки)

    public static readonly (string Id, string Title)[] Places =
        { ("front", "Спереди"), ("top", "Сверху"), ("rear", "Сзади"), ("side", "Сбоку"), ("bottom", "Снизу") };

    /// Центр вентилятора на схеме корпуса (0…1): x — от задней стенки к передней, y — сверху вниз
    public static (double X, double Y) FanCenter(string place, int i, int n)
    {
        double k(double a, double b) => n <= 1 ? (a + b) / 2 : a + (b - a) * i / (n - 1);
        return place switch
        {
            "top" => (k(0.30, 0.78), 0.09),
            "front" => (0.92, k(0.22, 0.80)),
            "rear" => (0.08, k(0.24, 0.40)),
            "bottom" => (k(0.34, 0.74), 0.92),
            _ => (k(0.40, 0.66), n > 2 ? k(0.40, 0.66) : 0.52),   // сбоку — на стекле
        };
    }

    /// Место на пути эффекта для точки схемы
    double FlowPos(double x, double y) => S.RgbFlow switch
    {
        "up" => 1 - y,
        "round" => (Math.Atan2(y - 0.5, x - 0.5) / (2 * Math.PI) + 1) % 1,
        _ => 1 - x,   // air: спереди (x=1) назад
    };

    /// Светодиоды вентилятора: (устройство, первый светодиод, сколько); null — не подключён
    public (Device Dev, int Start, int Count)? FanLeds(RgbGroup g, int fan)
    {
        var dev = Devices.FirstOrDefault(d => d.Name == g.Device);
        if (dev == null || g.Fans <= 0) return null;
        var zone = dev.Zones.FirstOrDefault(z => z.Name == g.Zone) ?? new Zone("", 0, dev.Leds);
        var per = g.PerFan > 0 ? g.PerFan : Math.Max(1, (zone.Count - g.Start) / g.Fans);
        var slot = g.Reverse ? g.Fans - 1 - fan : fan;
        var start = zone.Start + g.Start + slot * per;
        var count = Math.Min(per, dev.Leds - start);
        return count > 0 ? (dev, start, count) : null;
    }

    /// Цвет k-го светодиода из n на вентиляторе (и для железа, и для предпросмотра в редакторе)
    public int FanLed(double t, RgbGroup g, int gi, int fan, int k, int n)
    {
        if (Identifying)
            return identifyGroup == g && (identifyFan < 0 || identifyFan == fan) ? ((int)(t * 4) % 2 == 0 ? 0xFFFFFF : 0x303030) : 0x101010;
        var (x, y) = FanCenter(g.Place, fan, g.Fans);
        var ang = n <= 0 ? 0 : k / (double)n;
        // светодиоды — по кольцу радиусом ~0.05 схемы: волна плавно проходит через вентилятор
        var px = x + 0.05 * Math.Cos(ang * 2 * Math.PI); var py = y + 0.05 * Math.Sin(ang * 2 * Math.PI);
        if (welcome) return Pixel(t, FlowPos(px, py), gi * 97 + fan * 31 + k, ang);   // приветствие — по корпусу
        switch (S.RgbMode)
        {
            case "custom": return g.ColorOf(fan, S.RgbColor);
            case "effect": return Pixel(t, S.RgbFlow == "chain" ? ChainPos(g, fan, k) : FlowPos(px, py), gi * 97 + fan * 31 + k, ang);
            case "color": return S.RgbColor;
            case "lamp": { var l = Home.Shared.Lamp; return l.Reachable && l.BgOn ? ToInt(l.BgColor) : 0; }
            case "screen": return lastSent >= 0 ? lastSent : 0;
            case "off": return 0;
            default: return 0x3A3A3A;
        }
    }

    double ChainPos(RgbGroup g, int fan, int k)
    {
        if (FanLeds(g, fan) is not { } m) return 0;
        var devs = Chain(); var total = Math.Max(1, devs.Sum(d => d.Leds)); var off = 0;
        foreach (var d in devs) { if (d == m.Dev) break; off += d.Leds; }
        return (off + m.Start + k) / (double)Math.Max(1, total - 1);
    }

    int CustomRest() => S.RgbRest == -1 ? S.RgbColor : S.RgbRest;

    /// Кадр для всех устройств: вентиляторы из редактора — по их месту в корпусе, остальное — цепочкой
    Dictionary<int, int[]> BuildFrame(double t)
    {
        var devs = Chain();
        var total = Math.Max(1, devs.Sum(d => d.Leds));
        var frame = new Dictionary<int, int[]>();
        var offset = 0;
        var rest = S.RgbMode == "custom" && !welcome ? CustomRest() : -1;
        foreach (var d in devs)
        {
            var arr = new int[d.Leds];
            for (int i = 0; i < d.Leds; i++)
                arr[i] = Identifying ? 0x101010 : rest >= 0 ? rest : Pixel(t, total <= 1 ? 0 : (offset + i) / (double)(total - 1), offset + i);
            frame[d.Index] = arr;
            offset += d.Leds;
        }
        var groups = S.RgbGroups;
        for (int gi = 0; gi < groups.Count; gi++)
        {
            var g = groups[gi];
            for (int f = 0; f < g.Fans; f++)
            {
                if (FanLeds(g, f) is not { } m || !frame.TryGetValue(m.Dev.Index, out var arr)) continue;
                for (int k = 0; k < m.Count; k++) arr[m.Start + k] = FanLed(t, g, gi, f, k, m.Count);
            }
        }
        return frame;
    }

    int frameKey;
    static int FrameKey(Dictionary<int, int[]> f)
    {
        var h = new HashCode();
        foreach (var (k, v) in f) { h.Add(k); foreach (var c in v) h.Add(c); }
        return h.ToHashCode();
    }

    // «Мигнуть»: показать, какой это вентилятор в корпусе
    RgbGroup? identifyGroup; int identifyFan; DateTime identifyUntil;
    public bool Identifying => DateTime.Now < identifyUntil;

    public void Identify(RgbGroup g, int fan = -1)
    {
        identifyGroup = g; identifyFan = fan; identifyUntil = DateTime.Now.AddSeconds(2.5);
        EnsureEffects();
        // после мигания — вернуть свой режим
        _ = Task.Delay(2700).ContinueWith(_ => { EnsureEffects(); frameKey = 0; lastSent = -1; Push(); });
    }

    /// Изменили раскладку или цвета в редакторе: применить и сохранить
    public void LayoutChanged(bool save = true)
    {
        if (save) S.Save();
        frameKey = 0;
        EnsureEffects();
        Notify();
    }

    /// Кадр: свои цвета каждому светодиоду (предыдущий кадр ещё идёт — пропускаем, не копим)
    async Task SendFrame(Dictionary<int, int[]> frame, CancellationToken ct)
    {
        if (Interlocked.CompareExchange(ref framing, 1, 0) == 1) return;
        await gate.WaitAsync();
        try
        {
            // режим сменили, пока кадр считался: опоздавший кадр эффекта не должен лечь поверх цвета
            if (stream == null || ct.IsCancellationRequested) return;
            if (!customMode) { foreach (var d in Devices) await Write(d.Index, SetCustomMode, Array.Empty<byte>()); customMode = true; }
            var k = S.RgbBrightness / 100.0;
            foreach (var (dev, colors) in frame)
            {
                var payload = new byte[4 + 2 + 4 * colors.Length];
                BitConverter.GetBytes(payload.Length).CopyTo(payload, 0);
                BitConverter.GetBytes((ushort)colors.Length).CopyTo(payload, 4);
                for (int i = 0; i < colors.Length; i++)
                {
                    var c = colors[i];
                    payload[6 + i * 4] = (byte)(((c >> 16) & 255) * k);
                    payload[7 + i * 4] = (byte)(((c >> 8) & 255) * k);
                    payload[8 + i * 4] = (byte)((c & 255) * k);
                }
                await Write(dev, UpdateLeds, payload);
            }
        }
        catch { Lost(); }
        finally { gate.Release(); Interlocked.Exchange(ref framing, 0); }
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
                var (name, leds, zones) = ParseController(d);
                list.Add(new Device(i, name, leds, zones));
            }
            customMode = false;
            Devices = list; Connected = true; Problem = null;
            _ = Task.Run(EnsureEffects);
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
            // раз в минуту сверяем число светодиодов: его меняют Resize зон в OpenRGB
            if (++pings % 4 == 0)
            {
                var list = new List<Device>();
                for (int i = 0; i < count; i++)
                {
                    await Write(i, RequestData, Array.Empty<byte>());
                    var (_, _, d) = await Read(RequestData);
                    var (name, leds, zones) = ParseController(d);
                    list.Add(new Device(i, name, leds, zones));
                }
                if (list.Select(x => x.Leds).SequenceEqual(Devices.Select(x => x.Leds)) == false)
                {
                    Devices = list; lastSent = -1;
                    App.Trace("OpenRGB: изменилось число светодиодов — применяю заново");
                    _ = Task.Run(() => { Push(); Notify(); });
                }
            }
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
        EnsureEffects();
        Notify();
    }

    void CloseSocket() { try { tcp?.Dispose(); } catch { } tcp = null; stream = null; }

    async Task SetAll(int rgb)
    {
        if (Mchose.DockPresent) _ = Mchose.SetDockColor(rgb);   // док — в фоне, OpenRGB его не ждёт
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
        catch { Lost(); }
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
    static (string Name, int Leds, List<Zone> Zones) ParseController(byte[] d)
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
        var list = new List<Zone>();
        var at = 0;
        for (int z = 0; z < zones; z++)
        {
            var zn = Str(); I32(); I32(); I32();    // имя, тип, leds min/max
            var count = I32();
            var matrix = U16();
            if (matrix > 0) p += matrix;            // высота, ширина и карта — целиком
            list.Add(new Zone(string.IsNullOrWhiteSpace(zn) ? $"Зона {z + 1}" : zn, at, count));
            at += count;
        }
        var leds = U16();
        return (string.IsNullOrWhiteSpace(name) ? "Устройство" : name, leds, list);
    }
}
