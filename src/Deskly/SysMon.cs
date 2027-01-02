using System.Diagnostics;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Deskly;

/// Компьютер: нагрузка процессора, видеокарты и памяти, сеть — своими силами (без прав
/// администратора). Температуры, обороты вентиляторов и управление ими — через бесплатную
/// LibreHardwareMonitor (её «Remote Web Server», порт 8085): датчикам нужен драйвер и права
/// администратора, их у Deskly нет и не должно быть.
/// Опрос раз в секунду — только пока открыт виджет или страница.
public sealed class SysMon
{
    public static SysMon Shared { get; } = new();

    public sealed record Fan(string Name, int Rpm);
    public sealed record Control(string Name, string Id, int Percent);

    public double Cpu { get; private set; }
    public double Gpu { get; private set; } = -1;          // −1 — не удалось узнать
    public double Ram { get; private set; }
    public double RamUsedGb { get; private set; }
    public double RamTotalGb { get; private set; }
    public double NetDown { get; private set; }            // байт/с
    public double NetUp { get; private set; }
    public double? CpuTemp { get; private set; }
    public double? GpuTemp { get; private set; }
    public List<Fan> Fans { get; private set; } = new();
    public List<Control> Controls { get; private set; } = new();
    /// LibreHardwareMonitor отвечает
    public bool Sensors { get; private set; }
    public string CpuName { get; private set; } = "Процессор";
    public string GpuName { get; private set; } = "Видеокарта";

    /// Последние 60 секунд — для графиков
    public readonly Queue<double> CpuHistory = new(), GpuHistory = new();

    public event Action? Changed;

    int subscribers;
    bool lhmGpu;
    bool nvmlGpu;   // загрузку знает NVML — дорогой счётчик Windows не нужен
    int reading;
    /// Первый ответ LibreHardwareMonitor уже был (до него — «проверяю датчики», а не «нужна программа»)
    public bool SensorsChecked { get; private set; }
    /// Последний выбранный режим вентиляторов: quiet | balance | max | auto
    public string? FanMode { get; set; }
    System.Threading.Timer? timer;
    static readonly HttpClient Http = MakeHttp();
    static HttpClient MakeHttp()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
        h.DefaultRequestHeaders.Add(Deskly.Sensors.Header, "1");   // помощник датчиков отвечает только Deskly
        return h;
    }
    int tick;

    public void Subscribe()
    {
        if (Interlocked.Increment(ref subscribers) == 1)
        {
            // прошлые замеры устарели — начинаем с чистого листа
            lastTotal = lastIdle = 0; lastNet = DateTime.MinValue;
            lock (CpuHistory) CpuHistory.Clear();
            lock (GpuHistory) GpuHistory.Clear();
            CpuLoad(); Network();   // «нулевой» замер: дальше считаем разницу от него
            timer = new System.Threading.Timer(_ => Sample(), null, 1000, 1000);
        }
    }

    public void Unsubscribe()
    {
        if (Interlocked.Decrement(ref subscribers) <= 0) { subscribers = 0; timer?.Dispose(); timer = null; }
    }

    int busy;

    void Sample()
    {
        if (Interlocked.Exchange(ref busy, 1) == 1) return;
        try
        {
            Cpu = CpuLoad();
            Memory();
            Network();
            // загрузку видеокарты точнее знает LibreHardwareMonitor — тогда счётчики Windows не трогаем
            if (tick % 4 == 0 && !lhmGpu && !nvmlGpu) Gpu = GpuLoad();   // дорогое чтение — раз в 4 с
            // датчики — раз в 2 с: LibreHardwareMonitor сама обновляет их не чаще
            // без LibreHardwareMonitor: температура и вентилятор видеокарты NVIDIA — через их системную библиотеку
            if (tick % 2 == 0 && !Sensors) Nvidia();
            if (tick % 2 == 0 && Interlocked.CompareExchange(ref reading, 1, 0) == 0)
                _ = ReadSensors().ContinueWith(_ => Interlocked.Exchange(ref reading, 0));
            tick++;
            Push(CpuHistory, Cpu);
            Push(GpuHistory, Math.Max(0, Gpu));
        }
        catch (Exception e) { App.Trace("компьютер: " + e.Message); }
        finally { Interlocked.Exchange(ref busy, 0); }
        Ui.Post(() => Changed?.Invoke());
    }

    static void Push(Queue<double> q, double v) { lock (q) { q.Enqueue(v); while (q.Count > 60) q.Dequeue(); } }

    // MARK: процессор и память (kernel32)

    [StructLayout(LayoutKind.Sequential)] struct FILETIME { public uint Low, High; public ulong V => ((ulong)High << 32) | Low; }
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out FILETIME idle, out FILETIME kernel, out FILETIME user);
    ulong lastIdle, lastTotal;

    double CpuLoad()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user)) return Cpu;
        var total = kernel.V + user.V;   // kernel включает idle
        var dTotal = total - lastTotal; var dIdle = idle.V - lastIdle;
        lastTotal = total; lastIdle = idle.V;
        return dTotal == 0 ? Cpu : Math.Clamp(100.0 * (dTotal - dIdle) / dTotal, 0, 100);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MEMORYSTATUSEX { public uint Length, Load; public ulong TotalPhys, AvailPhys, TotalPage, AvailPage, TotalVirtual, AvailVirtual, AvailExtended; }
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);

    void Memory()
    {
        var m = new MEMORYSTATUSEX { Length = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (!GlobalMemoryStatusEx(ref m)) return;
        RamTotalGb = m.TotalPhys / 1073741824.0;
        RamUsedGb = (m.TotalPhys - m.AvailPhys) / 1073741824.0;
        Ram = m.TotalPhys == 0 ? 0 : 100.0 * (m.TotalPhys - m.AvailPhys) / m.TotalPhys;
    }

    // MARK: видеокарта — счётчики «GPU Engine» (Windows 10 1709+), без прав администратора

    Dictionary<string, CounterSample> gpuPrev = new();
    DateTime gpuRetryAt = DateTime.MinValue;

    /// Одно чтение всей категории за раз (а не сотни отдельных счётчиков) и разница с прошлым замером
    double GpuLoad()
    {
        if (DateTime.Now < gpuRetryAt) return -1;
        try
        {
            var data = new PerformanceCounterCategory("GPU Engine").ReadCategory()["Utilization Percentage"];
            var next = new Dictionary<string, CounterSample>();
            double sum = 0;
            if (data != null)
                foreach (InstanceData d in data.Values)
                {
                    if (!d.InstanceName.EndsWith("engtype_3D", StringComparison.OrdinalIgnoreCase)) continue;
                    next[d.InstanceName] = d.Sample;
                    if (gpuPrev.TryGetValue(d.InstanceName, out var prev)) sum += CounterSample.Calculate(prev, d.Sample);
                }
            var first = gpuPrev.Count == 0;
            gpuPrev = next;
            return first ? Math.Max(0, Gpu) : Math.Clamp(sum, 0, 100);
        }
        catch
        {
            // нет счётчиков (старая Windows, выключены) — не долбим каждые 2 с, попробуем через минуту
            gpuRetryAt = DateTime.Now.AddSeconds(60);
            return -1;
        }
    }

    // MARK: сеть

    long lastRx, lastTx; DateTime lastNet;
    NetworkInterface[] nics = Array.Empty<NetworkInterface>();
    DateTime nicsAt = DateTime.MinValue;

    void Network()
    {
        long rx = 0, tx = 0;
        // список адаптеров перечитываем раз в 30 с — он меняется редко
        if ((DateTime.Now - nicsAt).TotalSeconds > 30)
        {
            nics = NetworkInterface.GetAllNetworkInterfaces().Where(ni =>
            {
                if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) return false;
                var n = (ni.Name + ni.Description).ToLowerInvariant();
                return !(n.Contains("vethernet") || n.Contains("virtual") || n.Contains("hyper-v"));
            }).ToArray();
            nicsAt = DateTime.Now;
        }
        foreach (var ni in nics)
            try { var s = ni.GetIPv4Statistics(); rx += s.BytesReceived; tx += s.BytesSent; } catch { }
        var now = DateTime.Now;
        var dt = (now - lastNet).TotalSeconds;
        if (lastNet != DateTime.MinValue && dt > 0) { NetDown = Math.Max(0, (rx - lastRx) / dt); NetUp = Math.Max(0, (tx - lastTx) / dt); }
        lastRx = rx; lastTx = tx; lastNet = now;
    }

    // MARK: NVIDIA (NVML — nvml.dll ставится вместе с драйвером видеокарты, прав администратора не нужно)

    [DllImport("nvml.dll")] static extern int nvmlInit_v2();
    [DllImport("nvml.dll")] static extern int nvmlDeviceGetHandleByIndex_v2(uint i, out IntPtr dev);
    [DllImport("nvml.dll")] static extern int nvmlDeviceGetTemperature(IntPtr dev, int sensor, out uint temp);
    [DllImport("nvml.dll")] static extern int nvmlDeviceGetFanSpeed(IntPtr dev, out uint pct);
    [DllImport("nvml.dll")] static extern int nvmlDeviceGetUtilizationRates(IntPtr dev, out NvUtil u);
    [DllImport("nvml.dll", CharSet = CharSet.Ansi)] static extern int nvmlDeviceGetName(IntPtr dev, System.Text.StringBuilder name, uint len);
    [StructLayout(LayoutKind.Sequential)] struct NvUtil { public uint Gpu, Memory; }

    IntPtr nvDev;
    bool nvTried, nvOk;
    /// Вентилятор видеокарты, % (−1 — неизвестно)
    public int GpuFan { get; private set; } = -1;

    void Nvidia()
    {
        try
        {
            if (!nvTried)
            {
                nvTried = true;
                nvOk = nvmlInit_v2() == 0 && nvmlDeviceGetHandleByIndex_v2(0, out nvDev) == 0;
                if (nvOk)
                {
                    var sb = new System.Text.StringBuilder(96);
                    if (nvmlDeviceGetName(nvDev, sb, 96) == 0) GpuName = sb.ToString();
                }
            }
            if (!nvOk) return;
            if (nvmlDeviceGetTemperature(nvDev, 0, out var t) == 0) GpuTemp = t;
            GpuFan = nvmlDeviceGetFanSpeed(nvDev, out var f) == 0 ? (int)f : -1;
            if (nvmlDeviceGetUtilizationRates(nvDev, out var u) == 0) { Gpu = u.Gpu; nvmlGpu = true; }
        }
        catch (DllNotFoundException) { nvOk = false; }      // не NVIDIA
        catch (EntryPointNotFoundException) { nvOk = false; }
        catch { }
    }

    public static string Speed(double bps) => bps switch
    {
        >= 1_000_000 => $"{bps / 1_000_000:0.0} МБ/с",
        >= 1_000 => $"{bps / 1_000:0} КБ/с",
        _ => $"{bps:0} Б/с",
    };

    // MARK: LibreHardwareMonitor

    /// Сначала свой помощник датчиков (встроенные датчики Deskly), потом LibreHardwareMonitor
    string Lhm = $"http://127.0.0.1:{Deskly.Sensors.Port}";
    /// Датчики идут от встроенного помощника Deskly (а не от LibreHardwareMonitor)
    public bool BuiltIn => Lhm.EndsWith($":{Deskly.Sensors.Port}");

    async Task ReadSensors()
    {
        try
        {
            string json;
            try { json = await Http.GetStringAsync(Lhm + "/data.json"); }
            catch
            {
                // не ответил — пробуем другой источник (встроенный ⇄ LibreHardwareMonitor)
                Lhm = BuiltIn ? "http://127.0.0.1:8085" : $"http://127.0.0.1:{Deskly.Sensors.Port}";
                json = await Http.GetStringAsync(Lhm + "/data.json");
            }
            using var doc = JsonDocument.Parse(json);
            double? cpuT = null, gpuT = null; double? gpuLoad = null;
            var fans = new List<Fan>(); var controls = new List<Control>();
            string cpuName = CpuName, gpuName = GpuName;

            // hwKind: cpu | gpu | other — по HardwareId устройства («/amdcpu/0», «/gpu-nvidia/0»…)
            void Walk(JsonElement node, string hardware, string hwImage, string group)
            {
                var text = node.TryGetProperty("Text", out var t) ? t.GetString() ?? "" : "";
                var hasChildren = node.TryGetProperty("Children", out var ch) && ch.GetArrayLength() > 0;
                if (node.TryGetProperty("HardwareId", out var hid) && hid.GetString() is { Length: > 0 } hwId)
                {
                    hardware = text;
                    hwImage = hwId.Contains("cpu") && !hwId.Contains("gpu") ? "cpu" : hwId.Contains("/gpu") ? "gpu" : "other";
                    if (hwImage == "cpu") cpuName = text;
                    if (hwImage == "gpu") gpuName = text;
                }
                else if (hasChildren && !string.IsNullOrEmpty(hardware)) group = text;
                if (!hasChildren && node.TryGetProperty("Value", out var v) && Number(v.GetString()) is { } val)
                {
                    var id = node.TryGetProperty("SensorId", out var sid) ? sid.GetString() ?? "" : "";
                    var type = node.TryGetProperty("Type", out var ty) ? ty.GetString() ?? "" : "";
                    var isTemp = type == "Temperature" || group.StartsWith("Temperature");
                    var isFan = type == "Fan" || group.StartsWith("Fan");
                    var isControl = type == "Control" || group.StartsWith("Control");
                    var isLoad = type == "Load" || group.StartsWith("Load");
                    if (isTemp && hwImage == "cpu")
                    {
                        // «Core (Tctl/Tdie)» у AMD, «CPU Package» у Intel — главная температура процессора
                        var main = text.Contains("Tctl") || text.Contains("Package") || text.Contains("Tdie");
                        if (main || cpuT == null) cpuT = main ? val : Math.Max(cpuT ?? 0, val);
                    }
                    else if (isTemp && hwImage == "gpu")
                    {
                        if (text.Contains("Core") || gpuT == null) gpuT = val;
                    }
                    else if (isLoad && hwImage == "gpu" && text.Contains("Core")) gpuLoad = val;
                    else if (isFan && val >= 0) fans.Add(new Fan(Short(text, hardware), (int)Math.Round(val)));
                    else if (isControl && id.Length > 0) controls.Add(new Control(Short(text, hardware), id, (int)Math.Round(val)));
                }
                if (hasChildren) foreach (var c in ch.EnumerateArray()) Walk(c, hardware, hwImage, group);
            }
            Walk(doc.RootElement, "", "", "");
            CpuTemp = cpuT; GpuTemp = gpuT;
            if (gpuLoad is { } gl) Gpu = gl;          // у LibreHardwareMonitor загрузка видеокарты точнее
            lhmGpu = gpuLoad != null;
            // устройства, которым только что задали скорость: LHM обновляет значение не сразу — показываем заданное
            controls = controls.Select(c => setAt.TryGetValue(c.Id, out var st) && DateTime.Now - st.At < TimeSpan.FromSeconds(3) ? c with { Percent = st.Value } : c).ToList();
            Fans = fans.Where(f => f.Rpm > 0).ToList();
            Controls = controls;
            CpuName = cpuName; GpuName = gpuName;
            Sensors = true; SensorsChecked = true;
        }
        catch { Sensors = false; SensorsChecked = true; CpuTemp = null; GpuTemp = null; Fans = new(); Controls = new(); lhmGpu = false; }
        Guard();
    }

    readonly System.Collections.Concurrent.ConcurrentDictionary<string, (int Value, DateTime At)> setAt = new();
    /// Скорость задавали вручную — при перегреве и при выходе вернём «авто»
    public bool ManualFans { get; private set; }

    /// Сторож: процессор горячее 90° или видеокарта горячее 85° при ручной скорости — отдаём управление плате
    void Guard()
    {
        if (!ManualFans) return;
        if (CpuTemp > 90 || GpuTemp > 85)
        {
            App.Trace($"вентиляторы: перегрев (процессор {CpuTemp}°, видеокарта {GpuTemp}°) — возвращаю «авто»");
            _ = SetAllFans(null);
        }
    }

    static string Short(string sensor, string hardware) => sensor.Replace("#", "№").Trim();

    /// «45,3 °C», «1 234 RPM», «57.0 %» → число
    static double? Number(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var m = Regex.Match(s.Replace('\u00A0', ' ').Replace(" ", ""), @"-?\d+([.,]\d+)?");
        return m.Success && double.TryParse(m.Value.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    /// Скорость вентилятора: процент (не ниже 20 — не даём остановить охлаждение) или null — «авто»
    public async Task<bool> SetFan(string controlId, int? percent)
    {
        try
        {
            // «авто» у LibreHardwareMonitor — это value=null (вернуть управление плате)
            var value = percent is { } p ? Math.Clamp(p, 20, 100).ToString() : "null";
            var url = $"{Lhm}/Sensor?action=Set&id={Uri.EscapeDataString(controlId)}&value={value}";
            using var resp = await Http.GetAsync(url);
            var text = await resp.Content.ReadAsStringAsync();
            var ok = resp.IsSuccessStatusCode && !text.Contains("\"fail\"", StringComparison.OrdinalIgnoreCase);
            if (ok && percent is { } pv) setAt[controlId] = (Math.Clamp(pv, 20, 100), DateTime.Now);
            if (ok && percent == null) setAt.TryRemove(controlId, out _);
            if (ok && percent != null) { ManualFans = true; }
            App.Trace($"вентилятор {controlId} → {(percent?.ToString() ?? "авто")}: {(ok ? "ок" : text)}");
            return ok;
        }
        catch (Exception e) { App.Trace("вентилятор: " + e.Message); return false; }
    }

    public const string LhmHint = "Запустите LibreHardwareMonitor от имени администратора и включите Options → Remote Web Server → Run (порт 8085). Deskly подключится сам.";

    public static readonly (string Id, string Title, int? Percent)[] FanModes =
        { ("quiet", "Тихо", 35), ("balance", "Баланс", 60), ("max", "Макс", 100), ("auto", "Авто", null) };

    /// Режим для всех вентиляторов (и запоминаем, какой выбран — чтобы подсветить кнопку)
    public async Task SetMode(string id)
    {
        var mode = FanModes.FirstOrDefault(x => x.Id == id);
        FanMode = id;
        Ui.Post(() => Changed?.Invoke());
        await SetAllFans(mode.Percent);
    }

    /// Все вентиляторы разом
    public async Task<bool> SetAllFans(int? percent)
    {
        var ok = true;
        foreach (var c in Controls.ToList()) ok &= await SetFan(c.Id, percent);
        // не удалось вернуть «авто» — считаем, что скорость всё ещё ручная: сторож попробует снова
        ManualFans = percent != null || !ok;
        return ok;
    }
}
