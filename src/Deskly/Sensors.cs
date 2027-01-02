using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Principal;
using System.Text;
using System.Text.Json.Nodes;
using LibreHardwareMonitor.Hardware;

namespace Deskly;

/// Встроенные датчики: температуры, обороты и управление вентиляторами — без отдельных программ.
/// Датчикам нужен драйвер (PawnIO, подписанный — его же используют Fan Control и LibreHardwareMonitor)
/// и права администратора. Поэтому:
/// — «Включить датчики» (один запрос прав) ставит PawnIO и создаёт задачу «Deskly Sensors», которая
///   при входе в Windows запускает помощника `Deskly.exe --sensors` с повышенными правами, без вопросов;
/// — помощник читает датчики библиотекой LibreHardwareMonitorLib (MPL-2.0) и отдаёт их обычному Deskly
///   по 127.0.0.1:8086 — в том же формате, что LibreHardwareMonitor (SysMon понимает оба).
public static class Sensors
{
    public const int Port = 8086;
    const string TaskName = "Deskly Sensors";

    static bool IsAdmin => new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

    /// Включить: перезапуск себя с правами администратора в режиме установки
    /// Когда нажали «Включить датчики» (для надписи «Включаю…»); null — не ставим
    public static DateTime? InstallingSince { get; private set; }
    /// В запросе прав нажали «Нет»
    public static bool Declined { get; private set; }

    public static bool Enable()
    {
        if (InstallingSince is { } s && (DateTime.Now - s).TotalSeconds < 120) return true;   // уже ставим — второй запрос не нужен
        try
        {
            var exe = Environment.ProcessPath!;
            Process.Start(new ProcessStartInfo(exe, "--install-sensors") { UseShellExecute = true, Verb = "runas" });
            InstallingSince = DateTime.Now; Declined = false;
            return true;
        }
        catch (Exception e) { App.Trace("датчики: отказ — " + e.Message); Declined = true; return false; }   // нажали «Нет» в запросе прав
    }

    /// Режим установки (уже с правами администратора): драйвер PawnIO, задача при входе, запуск помощника
    public static int Install()
    {
        try
        {
            if (!IsAdmin) return 2;
            InstallPawnIO().Wait();
            var exe = Environment.ProcessPath!;
            Run("schtasks", $"/Create /TN \"{TaskName}\" /TR \"\\\"{exe}\\\" --sensors\" /SC ONLOGON /RL HIGHEST /F");
            Run("schtasks", $"/Run /TN \"{TaskName}\"");
            return 0;
        }
        catch (Exception e) { App.Trace("датчики: установка — " + e); return 1; }
    }

    static async Task InstallPawnIO()
    {
        // уже стоит — служба драйвера есть
        if (Run("sc", "query PawnIO") == 0) return;
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Deskly-Windows");
        var rel = JsonNode.Parse(await http.GetStringAsync("https://api.github.com/repos/namazso/PawnIO.Setup/releases/latest"));
        var url = rel?["assets"]?.AsArray().Select(a => a?["browser_download_url"]?.ToString()).FirstOrDefault(u => u?.EndsWith("PawnIO_setup.exe") == true)
                  ?? throw new IOException("нет установщика PawnIO");
        var file = Path.Combine(Path.GetTempPath(), "PawnIO_setup.exe");
        await File.WriteAllBytesAsync(file, await http.GetByteArrayAsync(url));
        // тихая установка; если ключи не подошли — обычный установщик
        if (Run(file, "-install -silent", 120000) != 0) Run(file, "", 300000);
    }

    static int Run(string file, string args, int timeoutMs = 30000)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(file, args) { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden })!;
            return p.WaitForExit(timeoutMs) ? p.ExitCode : -1;
        }
        catch { return -1; }
    }

    /// Выключить: убрать задачу (драйвер остаётся — он нужен и другим программам)
    public static void Disable()
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
            http.GetAsync($"http://127.0.0.1:{Port}/quit").Wait(2000);
        }
        catch { }
        try { Process.Start(new ProcessStartInfo("schtasks", $"/Delete /TN \"{TaskName}\" /F") { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden }); } catch { }
    }

    // MARK: помощник (Deskly.exe --sensors, с правами администратора)

    public static void Host()
    {
        using var single = new Mutex(true, "Deskly.Sensors", out var first);
        if (!first) return;
        var computer = new Computer
        {
            IsCpuEnabled = true, IsGpuEnabled = true, IsMotherboardEnabled = true, IsControllerEnabled = true, IsMemoryEnabled = true,
        };
        try { computer.Open(); }
        catch (Exception e) { App.Trace("датчики: не открылись — " + e.Message); return; }
        var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
        try { listener.Start(); } catch (Exception e) { App.Trace("датчики: порт — " + e.Message); return; }
        App.Trace("датчики: помощник запущен");
        var gate = new object();
        var running = true;
        while (running)
        {
            HttpListenerContext ctx;
            try { ctx = listener.GetContext(); } catch { break; }
            try
            {
                string body;
                var path = ctx.Request.Url?.AbsolutePath ?? "/";
                lock (gate)
                {
                    if (path == "/quit") { body = "{\"result\":\"ok\"}"; running = false; }
                    else if (path == "/Sensor") body = SetControl(computer, ctx.Request.QueryString["id"], ctx.Request.QueryString["value"]);
                    else { Update(computer); body = Json(computer); }
                }
                var bytes = Encoding.UTF8.GetBytes(body);
                ctx.Response.ContentType = "application/json; charset=utf-8";
                ctx.Response.OutputStream.Write(bytes);
                ctx.Response.Close();
            }
            catch { try { ctx.Response.Abort(); } catch { } }
        }
        listener.Stop();
        computer.Close();
    }

    static DateTime updatedAt;

    static void Update(Computer c)
    {
        // не чаще раза в секунду, сколько бы Deskly ни спрашивал
        if ((DateTime.Now - updatedAt).TotalMilliseconds < 900) return;
        updatedAt = DateTime.Now;
        foreach (var h in c.Hardware) { h.Update(); foreach (var s in h.SubHardware) s.Update(); }
    }

    /// Тот же вид, что data.json у LibreHardwareMonitor: устройства с HardwareId и датчики с SensorId/Type/Value
    static string Json(Computer c)
    {
        var root = new JsonObject { ["Text"] = "Sensor", ["Children"] = new JsonArray() };
        foreach (var h in c.Hardware) ((JsonArray)root["Children"]!).Add(Node(h));
        return root.ToJsonString();
    }

    static JsonObject Node(IHardware h)
    {
        var kids = new JsonArray();
        foreach (var group in h.Sensors.GroupBy(s => s.SensorType))
        {
            var g = new JsonArray();
            foreach (var s in group)
            {
                if (s.Value is not { } v) continue;
                var unit = s.SensorType switch { SensorType.Temperature => " °C", SensorType.Fan => " RPM", SensorType.Control or SensorType.Load => " %", _ => "" };
                g.Add(new JsonObject
                {
                    ["Text"] = s.Name, ["Value"] = v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + unit,
                    ["SensorId"] = s.Identifier.ToString(), ["Type"] = s.SensorType.ToString(),
                });
            }
            if (g.Count > 0) kids.Add(new JsonObject { ["Text"] = group.Key + "s", ["Children"] = g });
        }
        foreach (var sub in h.SubHardware) kids.Add(Node(sub));
        return new JsonObject { ["Text"] = h.Name, ["HardwareId"] = h.Identifier.ToString(), ["Children"] = kids };
    }

    /// Скорость вентилятора: число 20…100 — вручную, «null» — вернуть плате
    static string SetControl(Computer c, string? id, string? value)
    {
        if (id == null) return "{\"result\":\"fail\"}";
        ISensor? found = null;
        foreach (var h in c.Hardware)
            foreach (var hw in h.SubHardware.Prepend(h))
                foreach (var s in hw.Sensors)
                    if (s.Identifier.ToString() == id && s.Control != null) found = s;
        if (found?.Control is not { } ctl) return "{\"result\":\"fail\"}";
        if (value == null || value == "null") ctl.SetDefault();
        else if (float.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v))
            ctl.SetSoftware(Math.Clamp(v, 20, 100));
        else return "{\"result\":\"fail\"}";
        return "{\"result\":\"ok\"}";
    }
}
