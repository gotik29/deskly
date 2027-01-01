using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Media;

namespace Deskly;

/// Цвета: палитра приложения и перевод оттенков / кельвинов в цвет
public static class Palette
{
    public static readonly Color Coral = Color.FromRgb(0xFF, 0x6B, 0x4A);
    public static readonly Color Violet = Color.FromRgb(0x8B, 0x5C, 0xF6);

    public static Color FromHsv(double h, double s, double v)
    {
        h = ((h % 360) + 360) % 360;
        double c = v * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = v - c;
        (double r, double g, double b) = h switch
        {
            < 60 => (c, x, 0.0), < 120 => (x, c, 0.0), < 180 => (0.0, c, x),
            < 240 => (0.0, x, c), < 300 => (x, 0.0, c), _ => (c, 0.0, x),
        };
        return Color.FromRgb((byte)((r + m) * 255), (byte)((g + m) * 255), (byte)((b + m) * 255));
    }

    /// Тёплый → холодный: от янтарного к голубовато-белому
    public static Color FromKelvin(double k)
    {
        var t = Math.Clamp((k - 2700) / 3800, 0, 1);
        return Color.FromRgb((byte)(255 - 50 * t), (byte)(199 + 36 * t), (byte)(120 + 135 * t));
    }

    public static int ToRgb(Color c) => (c.R << 16) | (c.G << 8) | c.B;
    public static Color FromRgb(int rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    /// Главный цвет сцены лампы (Яндекс цвета сцен не отдаёт — подобраны по названиям)
    public static Color Scene(string id) => id switch
    {
        "northern" => Color.FromRgb(0x2E, 0xF2, 0xA0),
        "romance" => Color.FromRgb(0xFF, 0x4F, 0x8B),
        "fire" or "candle" => Color.FromRgb(0xFF, 0x3B, 0x1F),
        "lava_lamp" => Color.FromRgb(0x9B, 0x30, 0xFF),
        "night" => Color.FromRgb(0x3B, 0x2F, 0xD9),
        "reading" => Color.FromRgb(0xFF, 0xE7, 0xB8),
        "miracle" => Color.FromRgb(0xB4, 0x5C, 0xFF),
        "ocean" or "sea" => Color.FromRgb(0x0A, 0x84, 0xFF),
        _ => Color.FromRgb(0xB4, 0x5C, 0xFF),
    };
}

/// Настройки: %APPDATA%\Deskly\settings.json
public sealed class Settings
{
    public string? Token { get; set; }
    public bool ShowWidget { get; set; } = true;
    public double WidgetLeft { get; set; } = double.NaN;
    public double WidgetTop { get; set; } = double.NaN;
    public List<string> WidgetDeviceIds { get; set; } = new();
    public List<int> FavoriteColors { get; set; } = new() { 0x8B5CF6, 0x2F7BFF, 0xFF6B4A, 0xFF4FA3 };
    public string? YeelightHost { get; set; }
    public string? BarDeviceId { get; set; }

    static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Deskly");
    static string FilePath => Path.Combine(Dir, "settings.json");

    public static Settings Load()
    {
        try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new(); }
        catch { return new(); }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { /* диск недоступен — настройки просто не сохранятся */ }
    }

    /// Запуск вместе с Windows: HKCU\...\Run
    public static bool AutoStart
    {
        get
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
            return key?.GetValue("Deskly") != null;
        }
        set
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
            if (value) key.SetValue("Deskly", $"\"{Environment.ProcessPath}\" --background");
            else key.DeleteValue("Deskly", false);
        }
    }
}

/// Умный дом Яндекса: официальный API api.iot.yandex.net, ключ с правами iot:view и iot:control
public sealed class YandexApi
{
    public const string ClientId = "e2facc28d9514149a45c020f4022726c";
    public static string AuthUrl => $"https://oauth.yandex.ru/authorize?response_type=token&client_id={ClientId}";

    static readonly HttpClient Http = new() { BaseAddress = new Uri("https://api.iot.yandex.net/v1.0/"), Timeout = TimeSpan.FromSeconds(15) };
    readonly string token;
    public YandexApi(string token) => this.token = token;

    HttpRequestMessage Req(HttpMethod m, string path, object? body = null)
    {
        var r = new HttpRequestMessage(m, path);
        r.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body != null) r.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        return r;
    }

    public async Task<UserInfo> UserInfo()
    {
        using var resp = await Http.SendAsync(Req(HttpMethod.Get, "user/info"));
        if ((int)resp.StatusCode is 401 or 403) throw new UnauthorizedAccessException("Ключ не подходит или истёк. Получите новый.");
        resp.EnsureSuccessStatusCode();
        var info = JsonSerializer.Deserialize<UserInfo>(await resp.Content.ReadAsStringAsync()) ?? new UserInfo();
        return info.MergingGroups();
    }

    /// Команда устройству или группе. Яндекс отвечает 200, даже если устройство не выполнило —
    /// смотрим action_result.
    public async Task Send(string deviceId, params object[] actions)
    {
        HttpRequestMessage req;
        if (deviceId.StartsWith(Device.GroupPrefix))
            req = Req(HttpMethod.Post, $"groups/{deviceId[Device.GroupPrefix.Length..]}/actions", new { actions });
        else
            req = Req(HttpMethod.Post, "devices/actions", new { devices = new[] { new { id = deviceId, actions } } });
        using var resp = await Http.SendAsync(req);
        var text = await resp.Content.ReadAsStringAsync();
        if (!resp.IsSuccessStatusCode) throw new Exception(Human(text));
        if (text.Contains("\"ERROR\"")) throw new Exception(Human(text));
    }

    public async Task RunScenario(string id)
    {
        using var resp = await Http.SendAsync(Req(HttpMethod.Post, $"scenarios/{id}/actions", new { }));
        resp.EnsureSuccessStatusCode();
    }

    public static object OnOff(bool on) => new { type = Cap.OnOff, state = new { instance = "on", value = on } };
    public static object Brightness(int v) => new { type = Cap.Range, state = new { instance = "brightness", value = Math.Clamp(v, 1, 100) } };
    public static object Temperature(int k) => new { type = Cap.Color, state = new { instance = "temperature_k", value = k } };
    public static object Rgb(int rgb) => new { type = Cap.Color, state = new { instance = "rgb", value = rgb } };
    public static object Hsv(int h, int s, int v) => new { type = Cap.Color, state = new { instance = "hsv", value = new { h, s, v } } };

    /// Цвет по модели лампы: rgb или hsv
    public static object ColorAction(Device d, Color c)
    {
        if (d.ColorModel == "rgb") return Rgb(Palette.ToRgb(c));
        var sc = System.Drawing.Color.FromArgb(c.R, c.G, c.B);
        return Hsv((int)sc.GetHue(), Math.Max(1, (int)(sc.GetSaturation() * 100)), 100);
    }

    /// Внутренние тексты Яндекса («DEVICE_NOT_CONNECTED…») — по-человечески
    static string Human(string raw)
    {
        var r = raw.ToUpperInvariant();
        if (r.Contains("DEVICE_UNREACHABLE") || r.Contains("NOT_CONNECTED") || r.Contains("OFFLINE")) return "Устройство не в сети — проверьте Wi-Fi и питание";
        if (r.Contains("DEADLINE") || r.Contains("TIMEOUT")) return "Облако не ответило вовремя — попробуйте ещё раз";
        return "Не получилось выполнить команду";
    }
}

/// Лампы Yeelight напрямую по домашней сети (LAN Control, TCP 55443).
/// Лампа пускает всего 2–3 соединения и 60 команд на соединение — подключаемся бережно,
/// одна команда — одно короткое соединение, не чаще нужного.
public sealed class Yeelight
{
    readonly Settings settings;
    public Yeelight(Settings s) => settings = s;

    public bool BgOn { get; private set; }
    public int BgBright { get; private set; } = 100;
    public int BgRgb { get; private set; } = 0xFF6B4A;
    public bool MainOn { get; private set; }
    public int MainBright { get; private set; } = 100;
    public bool Reachable { get; private set; }

    public Color BgColor => Palette.FromRgb(BgRgb);

    /// Поиск лампы: SSDP 239.255.255.250:1982, «ST: wifi_bulb»
    public async Task<string?> Discover()
    {
        try
        {
            using var udp = new UdpClient(0);
            var msg = Encoding.ASCII.GetBytes("M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1982\r\nMAN: \"ssdp:discover\"\r\nST: wifi_bulb\r\n\r\n");
            var end = DateTime.Now.AddSeconds(4);
            while (DateTime.Now < end)
            {
                await udp.SendAsync(msg, msg.Length, "239.255.255.250", 1982);
                var recv = udp.ReceiveAsync();
                if (await Task.WhenAny(recv, Task.Delay(600)) == recv)
                {
                    var text = Encoding.ASCII.GetString(recv.Result.Buffer);
                    // лампа с задней подсветкой (Light Bar Pro) — модель lamp15 или умеет bg_set_rgb
                    if (text.Contains("lamp15") || text.Contains("bg_set_rgb"))
                        return recv.Result.RemoteEndPoint.Address.ToString();
                }
            }
        }
        catch { }
        return null;
    }

    async Task<JsonNode?> Call(string method, params object[] args)
    {
        var host = settings.YeelightHost;
        if (string.IsNullOrEmpty(host))
        {
            host = await Discover();
            if (host == null) { Reachable = false; return null; }
            settings.YeelightHost = host; settings.Save();
        }
        try
        {
            using var tcp = new TcpClient();
            var connect = tcp.ConnectAsync(host, 55443);
            if (await Task.WhenAny(connect, Task.Delay(3000)) != connect) throw new TimeoutException();
            var stream = tcp.GetStream();
            var line = JsonSerializer.Serialize(new { id = 1, method, @params = args }) + "\r\n";
            var bytes = Encoding.UTF8.GetBytes(line);
            await stream.WriteAsync(bytes);
            var buf = new byte[4096];
            var sb = new StringBuilder();
            var deadline = DateTime.Now.AddSeconds(3);
            while (DateTime.Now < deadline)
            {
                var read = stream.ReadAsync(buf);
                if (await Task.WhenAny(read.AsTask(), Task.Delay(500)) != read.AsTask()) continue;
                if (read.Result == 0) break;
                sb.Append(Encoding.UTF8.GetString(buf, 0, read.Result));
                foreach (var l in sb.ToString().Split('\n'))
                {
                    var node = l.Trim().Length > 0 ? JsonNode.Parse(l) : null;
                    if (node?["id"]?.GetValue<int>() == 1) { Reachable = true; return node["result"]; }
                }
            }
        }
        catch
        {
            // адрес мог смениться — в следующий раз поищем заново
            settings.YeelightHost = null;
        }
        Reachable = false;
        return null;
    }

    public async Task Refresh()
    {
        var r = await Call("get_prop", "main_power", "bright", "bg_power", "bg_bright", "bg_rgb");
        if (r is not JsonArray a || a.Count < 5) return;
        MainOn = a[0]?.ToString() == "on";
        MainBright = int.TryParse(a[1]?.ToString(), out var b) ? b : MainBright;
        BgOn = a[2]?.ToString() == "on";
        BgBright = int.TryParse(a[3]?.ToString(), out var bb) ? bb : BgBright;
        BgRgb = int.TryParse(a[4]?.ToString(), out var rgb) ? rgb : BgRgb;
    }

    public async Task SetBackPower(bool on) { if (await Call("bg_set_power", on ? "on" : "off", "smooth", 300) != null) BgOn = on; }
    public async Task SetMainPower(bool on) { if (await Call("set_power", on ? "on" : "off", "smooth", 300) != null) MainOn = on; }
    public async Task SetBackBright(int v) { if (await Call("bg_set_bright", Math.Clamp(v, 1, 100), "smooth", 300) != null) BgBright = v; }
    public async Task SetBackRgb(int rgb)
    {
        if (!BgOn) await SetBackPower(true);
        if (await Call("bg_set_rgb", Math.Max(1, rgb), "smooth", 300) != null) BgRgb = rgb;
    }
    public async Task SetBackKelvin(int k) { if (!BgOn) await SetBackPower(true); await Call("bg_set_ct_abx", Math.Clamp(k, 1700, 6500), "smooth", 300); }
}
