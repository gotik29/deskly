using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Media;

namespace Deskly;

/// Лампа на монитор (Yeelight Light Bar Pro) напрямую по домашней сети, TCP 55443.
/// Через Яндекс видна только передняя часть, задняя подсветка — только так.
///
/// Как на Mac: одно постоянное соединение. Лампа сама присылает по нему каждое изменение
/// (пульт, приложение Yeelight, Алиса), поэтому состояние всегда свежее, а команды уходят
/// без задержки на подключение. Лампа пускает всего 2–3 соединения и 60 команд на соединение:
/// переподключаемся только при обрыве или «quota exceeded», с паузой 2…30 с — без штормов,
/// от которых у неё зависает сетевая часть.
public sealed class Yeelight
{
    readonly Settings settings;
    public Yeelight(Settings s) => settings = s;

    public bool MainOn { get; private set; }
    public int MainBright { get; private set; } = 100;
    public bool BgOn { get; private set; }
    public int BgBright { get; private set; } = 100;
    public int BgRgb { get; private set; } = 0xFF6B4A;
    public int BgCt { get; private set; } = 4000;
    public bool BgColorMode { get; private set; } = true;
    public bool Reachable { get; private set; }
    public bool Searching { get; private set; }
    /// Идут цвета экрана: ответы лампы на смену цвета не перерисовывают окна каждую секунду
    public bool ScreenSyncActive { get; set; }
    /// Заднюю часть выключили (в приложении) — цвета экрана останавливаются
    public event Action? BackPowerOff;
    public string? Host => settings.YeelightHost;

    public Color BgColor => BgColorMode ? Palette.FromRgb(BgRgb) : Palette.FromKelvin(BgCt);

    /// Состояние изменилось (приходит не с потока интерфейса)
    public event Action? Changed;
    /// Изменение не от нас: пульт, приложение Yeelight, Алиса
    public event Action<JsonObject>? External;

    TcpClient? tcp;
    NetworkStream? stream;
    readonly SemaphoreSlim writeLock = new(1, 1);
    readonly ConcurrentDictionary<int, TaskCompletionSource<JsonNode?>> waiting = new();
    int nextId = 100;
    DateTime ownUntil = DateTime.MinValue;
    DateTime lastData = DateTime.MinValue;
    CancellationTokenSource? life;
    bool started;

    public void Start()
    {
        if (started) return;
        started = true;
        life = new CancellationTokenSource();
        _ = Task.Run(() => Loop(life.Token));
    }

    /// Найти лампу заново (сменился адрес, заменили лампу)
    public void Rediscover(string? manualHost = null)
    {
        var manual = !string.IsNullOrWhiteSpace(manualHost);
        settings.YeelightHost = manual ? manualHost!.Trim() : null;
        settings.YeelightManual = manual;
        settings.Save();
        Drop();
        wake.Cancel();   // прервать паузу или поиск — новый адрес сразу в дело
        if (!started) Start();
    }

    CancellationTokenSource wake = new();

    // MARK: соединение

    async Task Loop(CancellationToken ct)
    {
        var delay = 2.0;
        var failures = 0;
        while (!ct.IsCancellationRequested)
        {
            if (wake.IsCancellationRequested) { wake = new CancellationTokenSource(); delay = 2; failures = 0; }
            var host = settings.YeelightHost;
            if (string.IsNullOrEmpty(host))
            {
                Searching = true; Changed?.Invoke();
                App.Trace("лампа: ищу в сети (SSDP)");
                host = await Discover();
                App.Trace(host != null ? $"лампа: SSDP нашёл {host}" : "лампа: SSDP не ответил, перебираю подсеть");
                host ??= await ScanSubnets();
                App.Trace(host != null ? $"лампа: найдена {host}" : "лампа: не найдена");
                Searching = false;
                // пока искали, адрес могли вписать вручную — его не перезаписываем
                if (wake.IsCancellationRequested) continue;
                if (host != null) { settings.YeelightHost = host; settings.Save(); }
                else { Reachable = false; Changed?.Invoke(); await Wait(60, ct, wake.Token); continue; }
            }
            App.Trace($"лампа: подключаюсь к {host}:55443");
            var ok = await Session(host, ct);
            App.Trace(ok ? "лампа: соединение закрылось" : "лампа: не подключилась");
            if (ok) { delay = 2; failures = 0; }
            else if (++failures >= 3 && !settings.YeelightManual)
            {
                // три раза подряд не пустила по найденному адресу — роутер мог выдать новый
                // (вписанный вручную не стираем: лампа могла просто уснуть вместе с монитором)
                failures = 0;
                settings.YeelightHost = null; settings.Save();
            }
            await Wait(delay, ct, wake.Token);
            delay = Math.Min(30, delay * 2);
        }
    }

    static Task Wait(double seconds, CancellationToken ct) =>
        Task.Delay(TimeSpan.FromSeconds(seconds), ct).ContinueWith(_ => { });

    static Task Wait(double seconds, CancellationToken ct, CancellationToken wakeUp)
    {
        var both = CancellationTokenSource.CreateLinkedTokenSource(ct, wakeUp);
        return Task.Delay(TimeSpan.FromSeconds(seconds), both.Token).ContinueWith(_ => both.Dispose());
    }

    /// Одно соединение: читаем, пока не оборвётся. true — соединение было живым.
    async Task<bool> Session(string host, CancellationToken ct)
    {
        var client = new TcpClient { NoDelay = true };
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(3000);
            await client.ConnectAsync(host, 55443, limit.Token);
            if (!client.Connected) { App.Trace("лампа: таймаут подключения"); client.Dispose(); return false; }
        }
        catch (Exception e) { App.Trace("лампа: ошибка подключения: " + e.Message); client.Dispose(); return false; }

        tcp = client; stream = client.GetStream(); lastData = DateTime.Now;
        using var sessionEnd = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _ = Heartbeat(sessionEnd.Token);
        var alive = false;
        try
        {
            _ = RefreshAll();
            var buf = new byte[4096];
            var pending = new StringBuilder();
            while (!sessionEnd.IsCancellationRequested)
            {
                var n = await stream.ReadAsync(buf, sessionEnd.Token);
                if (n <= 0) break;
                lastData = DateTime.Now;
                if (!alive) { alive = true; Reachable = true; App.Trace("лампа: на связи"); Changed?.Invoke(); }
                pending.Append(Encoding.UTF8.GetString(buf, 0, n));
                var text = pending.ToString();
                var cut = text.LastIndexOf('\n');
                if (cut < 0) continue;
                pending.Clear().Append(text[(cut + 1)..]);
                foreach (var line in text[..cut].Split('\n'))
                    if (line.Trim().Length > 0 && Handle(line.Trim())) { sessionEnd.Cancel(); break; }
            }
        }
        catch { }
        sessionEnd.Cancel();
        Close(client);
        return alive;
    }

    void Close(TcpClient client)
    {
        if (tcp == client) { tcp = null; stream = null; }
        try { client.Dispose(); } catch { }
        foreach (var w in waiting.Values) w.TrySetResult(null);
        waiting.Clear();
        if (Reachable) { Reachable = false; Changed?.Invoke(); }
    }

    void Drop() { try { tcp?.Dispose(); } catch { } }
    /// Закрыть именно это соединение — старый поток не должен закрыть новое
    void Drop(TcpClient? client) { if (client != null && tcp == client) { try { client.Dispose(); } catch { } } }

    /// Тишина больше 20 с — проверяем, жива ли лампа; не ответила — рвём и подключаемся заново
    async Task Heartbeat(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            await Wait(10, ct);
            if (ct.IsCancellationRequested) return;
            if ((DateTime.Now - lastData).TotalSeconds < 20) continue;
            var r = await Call("get_prop", new object[] { "power" }, 5000);
            if (r == null && !ct.IsCancellationRequested) { App.Trace("лампа: не ответила на проверку — переподключаюсь"); Drop(tcp); return; }
        }
    }

    /// Разбор строки от лампы. true — соединение надо переоткрыть (кончилась квота команд).
    bool Handle(string line)
    {
        JsonNode? node;
        try { node = JsonNode.Parse(line); } catch { return false; }
        if (node is not JsonObject o) return false;
        if (o["method"]?.GetValue<string>() == "props" && o["params"] is JsonObject p)
        {
            Apply(p);
            if (ScreenSyncActive && p.All(kv => kv.Key is "bg_rgb" or "bg_lmode" or "bg_bright" or "bg_hue" or "bg_sat")) return false;
            if (DateTime.Now > ownUntil) External?.Invoke(p);
            // прошивка иногда шлёт bg_power "on", когда заднюю выключили, — переспрашиваем
            if (p["bg_power"]?.ToString() == "on" && DateTime.Now > ownUntil) _ = RecheckBack();
            Changed?.Invoke();
            return false;
        }
        var id = o["id"]?.GetValue<int>() ?? 0;
        if (o["error"] is JsonObject err)
        {
            if (waiting.TryRemove(id, out var w1)) w1.TrySetResult(null);
            App.Trace("лампа: ошибка " + err.ToJsonString());
            return (err["message"]?.ToString() ?? "").Contains("quota", StringComparison.OrdinalIgnoreCase);
        }
        if (waiting.TryRemove(id, out var w)) w.TrySetResult(o["result"]);
        return false;
    }

    async Task RecheckBack()
    {
        await Task.Delay(1500);
        var r = await Call("get_prop", new object[] { "bg_power" });
        if (r is JsonArray a && a.Count > 0 && a[0]?.ToString() is "on" or "off")
        {
            var on = a[0]!.ToString() == "on";
            if (on != BgOn) { BgOn = on; Changed?.Invoke(); }
        }
    }

    void Apply(JsonObject p)
    {
        foreach (var (k, v) in p)
        {
            var s = v?.ToString() ?? "";
            int.TryParse(s, out var n);
            switch (k)
            {
                case "power": case "main_power": MainOn = s == "on"; break;
                case "bright": if (n > 0) MainBright = n; break;
                case "bg_power": BgOn = s == "on"; break;
                case "bg_bright": if (n > 0) BgBright = n; break;
                case "bg_rgb": if (n > 0) { BgRgb = n; } break;
                case "bg_ct": if (n > 0) BgCt = n; break;
                case "bg_lmode": BgColorMode = n != 2; break;
            }
        }
    }

    /// Команда лампе. Ждём ответ не дольше timeout; null — лампа не ответила.
    async Task<JsonNode?> Call(string method, object[] args, int timeout = 3000)
    {
        var s = stream;
        var owner = tcp;
        if (s == null) return null;
        var id = Interlocked.Increment(ref nextId);
        var tcs = new TaskCompletionSource<JsonNode?>(TaskCreationOptions.RunContinuationsAsynchronously);
        waiting[id] = tcs;
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { id, method, @params = args }) + "\r\n");
        try
        {
            await writeLock.WaitAsync();
            try { await s.WriteAsync(bytes); } finally { writeLock.Release(); }
        }
        catch { waiting.TryRemove(id, out _); Drop(owner); return null; }
        if (await Task.WhenAny(tcs.Task, Task.Delay(timeout)) != tcs.Task) { waiting.TryRemove(id, out _); return null; }
        return tcs.Task.Result;
    }

    /// Команда, после которой лампа пришлёт изменения — их не считаем «чужими»
    Task Send(string method, params object[] args)
    {
        ownUntil = DateTime.Now.AddSeconds(2);
        return Call(method, args);
    }

    async Task RefreshAll()
    {
        var r = await Call("get_prop", new object[] { "power", "bright", "bg_power", "bg_bright", "bg_rgb", "bg_ct", "bg_lmode" });
        if (r is not JsonArray a || a.Count < 7) return;
        var names = new[] { "power", "bright", "bg_power", "bg_bright", "bg_rgb", "bg_ct", "bg_lmode" };
        var p = new JsonObject();
        for (int i = 0; i < names.Length; i++) p[names[i]] = a[i]?.ToString();
        Apply(p);
        Changed?.Invoke();
    }

    // MARK: команды — сразу меняем состояние у себя, лампа подтвердит сама

    public void SetMainPower(bool on) { MainOn = on; Changed?.Invoke(); _ = Send("set_power", on ? "on" : "off", "smooth", 300); }

    public void SetMainBright(int v)
    {
        v = Bump(v); MainBright = v;
        if (!MainOn) SetMainPower(true);
        Changed?.Invoke();
        _ = Send("set_bright", v, "smooth", 300);
    }

    public void SetBackPower(bool on)
    {
        BgOn = on; Changed?.Invoke();
        _ = Send("bg_set_power", on ? "on" : "off", "smooth", 300);
        if (!on) BackPowerOff?.Invoke();
    }

    /// Цвет экрана: без перерисовки окон, короткий переход — пульт продолжает работать
    public void SendScreenColor(int rgb)
    {
        BgRgb = Math.Max(1, rgb); BgColorMode = true;
        // не через Send: иначе окно «свои команды» не закрывалось бы, и выключение пультом
        // не считалось бы чужим — цвета экрана не останавливались бы
        _ = Call("bg_set_rgb", new object[] { BgRgb, "smooth", 300 });
    }

    public void SetBackBright(int v)
    {
        v = Bump(v); BgBright = v;
        if (!BgOn) SetBackPower(true);
        Changed?.Invoke();
        _ = Send("bg_set_bright", v, "smooth", 300);
    }

    public void SetBackRgb(int rgb)
    {
        BgRgb = Math.Max(1, rgb); BgColorMode = true;
        if (!BgOn) SetBackPower(true);
        Changed?.Invoke();
        _ = Send("bg_set_rgb", BgRgb, "smooth", 300);
    }

    public void SetBackKelvin(int k)
    {
        BgCt = Math.Clamp(k, 1700, 6500); BgColorMode = false;
        if (!BgOn) SetBackPower(true);
        Changed?.Invoke();
        _ = Send("bg_set_ct_abx", BgCt, "smooth", 300);
    }

    /// Задняя часть как «Лампа»: только то, что поменялось (у лампы лимит 60 команд в минуту)
    public void ApplyBack(bool on, int bright, int? rgb, int? kelvin)
    {
        if (!Reachable) return;
        if (!on) { if (BgOn) SetBackPower(false); return; }
        if (!BgOn) SetBackPower(true);
        if (rgb is { } c && (!BgColorMode || BgRgb != c)) SetBackRgb(c);
        else if (kelvin is { } k && (BgColorMode || BgCt != k)) SetBackKelvin(k);
        var b = Math.Clamp(bright, 1, 100);
        if (BgBright != b) SetBackBright(b);
    }

    /// 95–99% на глаз не отличить от 100, а в приложении выглядит как «не до конца»
    static int Bump(int v) => v >= 95 ? 100 : Math.Clamp(v, 1, 100);

    // MARK: поиск лампы

    /// SSDP 239.255.255.250:1982, «ST: wifi_bulb». Запрос шлём с каждого сетевого адаптера:
    /// у Windows часто есть виртуальные (Hyper-V, WSL, VPN), и без этого запрос уходит не туда.
    public async Task<string?> Discover()
    {
        var msg = Encoding.ASCII.GetBytes("M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1982\r\nMAN: \"ssdp:discover\"\r\nST: wifi_bulb\r\n\r\n");
        var sockets = new List<UdpClient>();
        try
        {
            foreach (var ip in LocalAddresses())
            {
                try
                {
                    var u = new UdpClient(new IPEndPoint(ip, 0));
                    u.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, ip.GetAddressBytes());
                    sockets.Add(u);
                }
                catch { }
            }
            if (sockets.Count == 0) sockets.Add(new UdpClient(0));
            var end = DateTime.Now.AddSeconds(4);
            var receives = sockets.ToDictionary(u => u, u => (Task<UdpReceiveResult>?)null);
            while (DateTime.Now < end)
            {
                foreach (var u in sockets) { try { await u.SendAsync(msg, msg.Length, "239.255.255.250", 1982); } catch { } }
                var round = DateTime.Now.AddMilliseconds(700);
                while (DateTime.Now < round)
                {
                    foreach (var u in sockets) receives[u] ??= u.ReceiveAsync();
                    var all = receives.Values.Where(t => t != null).Cast<Task>().ToList();
                    if (await Task.WhenAny(all.Append(Task.Delay(200))) is Task<UdpReceiveResult> done)
                    {
                        var key = receives.First(kv => kv.Value == done).Key;
                        receives[key] = null;
                        if (done.IsFaulted) continue;
                        var text = Encoding.ASCII.GetString(done.Result.Buffer);
                        if (!(text.Contains("lamp15") || text.Contains("bg_set_rgb"))) continue;
                        var loc = text.IndexOf("yeelight://", StringComparison.Ordinal);
                        if (loc >= 0)
                        {
                            var rest = text[(loc + 11)..];
                            var colon = rest.IndexOf(':');
                            if (colon > 0) return rest[..colon];
                        }
                        return done.Result.RemoteEndPoint.Address.ToString();
                    }
                }
            }
        }
        catch { }
        finally { foreach (var u in sockets) u.Dispose(); }
        return null;
    }

    /// Запасной путь, если SSDP не дошёл (его режет брандмауэр): стучимся на 55443 по всей
    /// домашней подсети и спрашиваем найденных, есть ли у них задняя подсветка
    async Task<string?> ScanSubnets()
    {
        foreach (var ip in LocalAddresses())
        {
            var b = ip.GetAddressBytes();
            // только домашние сети
            if (!(b[0] == 192 && b[1] == 168 || b[0] == 10 || b[0] == 172 && b[1] >= 16 && b[1] < 32)) continue;
            var tasks = Enumerable.Range(1, 254).Where(i => i != b[3]).Select(async i =>
            {
                var host = $"{b[0]}.{b[1]}.{b[2]}.{i}";
                using var c = new TcpClient();
                try
                {
                    // отменяемые ожидания: брошенные задачи не сыплют ошибками в журнал
                    using (var cc = new CancellationTokenSource(600)) await c.ConnectAsync(host, 55443, cc.Token);
                    if (!c.Connected) return null;
                    var s = c.GetStream();
                    var q = Encoding.ASCII.GetBytes("{\"id\":1,\"method\":\"get_prop\",\"params\":[\"bg_power\"]}\r\n");
                    await s.WriteAsync(q);
                    var buf = new byte[512];
                    int n;
                    using (var rc = new CancellationTokenSource(1500)) n = await s.ReadAsync(buf, rc.Token);
                    if (n <= 0) return null;
                    var text = Encoding.UTF8.GetString(buf, 0, n);
                    return text.Contains("\"on\"") || text.Contains("\"off\"") ? host : null;
                }
                catch { return null; }
            }).ToList();
            var found = (await Task.WhenAll(tasks)).FirstOrDefault(h => h != null);
            if (found != null) return found;
        }
        return null;
    }

    static IEnumerable<IPAddress> LocalAddresses()
    {
        NetworkInterface[] list;
        try { list = NetworkInterface.GetAllNetworkInterfaces(); } catch { yield break; }
        foreach (var ni in list)
        {
            if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            var name = (ni.Name + " " + ni.Description).ToLowerInvariant();
            // виртуальные адаптеры пропускаем — лампы там нет
            if (name.Contains("vethernet") || name.Contains("hyper-v") || name.Contains("virtual") || name.Contains("vmware")
                || name.Contains("wsl") || name.Contains("tap-") || name.Contains("openvpn") || name.Contains("wireguard")) continue;
            foreach (var a in ni.GetIPProperties().UnicastAddresses)
                if (a.Address.AddressFamily == AddressFamily.InterNetwork && !a.Address.ToString().StartsWith("169.254"))
                    yield return a.Address;
        }
    }
}
