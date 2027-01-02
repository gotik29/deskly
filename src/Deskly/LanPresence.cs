using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Deskly;

/// Deskly на других компьютерах в домашней сети (Windows ⇄ Mac): кто сейчас шлёт на лампу
/// цвета экрана. Короткие сообщения по UDP, порт 47291, широковещательно — тот же формат, что на Mac.
/// Включили цвета экрана здесь — остальные останавливаются, чтобы не перебивать друг друга.
public sealed class LanPresence
{
    public static LanPresence Shared { get; } = new();

    /// Цвета экрана идут с другого компьютера
    public (string Host, string Os)? RemoteScreen { get; private set; }

    const int Port = 47291;
    readonly string me = Guid.NewGuid().ToString();
    UdpClient? udp;
    DateTime expiry;
    System.Threading.Timer? heartbeat, sweep;
    /// Когда включили свою трансляцию (спор «кто главный»: главный — кто включил позже)
    double since;

    public void Start()
    {
        if (udp != null) return;
        try
        {
            udp = new UdpClient { EnableBroadcast = true };
            udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            udp.Client.Bind(new IPEndPoint(IPAddress.Any, Port));
            _ = Task.Run(Receive);
            // сообщение «я транслирую» живёт 25 с
            sweep = new System.Threading.Timer(_ =>
            {
                if (RemoteScreen != null && DateTime.Now > expiry) { RemoteScreen = null; Home.Shared.NotifyUi(); }
            }, null, 5000, 5000);
        }
        catch (Exception e) { App.Trace("сеть Deskly: " + e.Message); udp = null; }
    }

    async Task Receive()
    {
        while (udp != null)
        {
            try
            {
                var r = await udp.ReceiveAsync();
                var m = JsonNode.Parse(Encoding.UTF8.GetString(r.Buffer)) as JsonObject;
                if (m != null) Ui.Post(() => Handle(m));
            }
            catch (ObjectDisposedException) { return; }
            catch { await Task.Delay(500); }   // сокет сбоит — не крутимся вхолостую
        }
    }

    void Handle(JsonObject m)
    {
        if (m["deskly"] == null || m["id"]?.ToString() is not { } id || id == me) return;
        // управление подсветкой ПК с Mac (адресуется по имени компьютера, от лампы не зависит): {"cmd":"rgb","mode":"off|color|lamp|screen","color":0xRRGGBB}
        if (m["cmd"]?.ToString() == "rgb" && m["to"]?.ToString() is { } to && to == Environment.MachineName)
        {
            var r = Rgb.Shared;
            if (m["color"] is JsonValue cv && cv.TryGetValue<int>(out var rgbc)) r.SetColor(rgbc);
            else if (m["effect"]?.ToString() is { } fx && Rgb.Effects.Any(e => e.Id == fx)) r.SetEffect(fx);
            else if (m["mode"]?.ToString() is { } mode && mode is "off" or "color" or "lamp" or "screen" or "effect" or "custom") r.SetMode(mode);
            App.Trace($"подсветка: команда с «{m["host"]}»");
            SendRgbState();
        }
        // цвета экрана: другая лампа — не наше дело
        var lamp = m["lamp"]?.ToString() ?? "";
        var mine = Home.Shared.Settings.YeelightHost ?? "";
        if (lamp.Length > 0 && mine.Length > 0 && lamp != mine) return;
        var host = m["host"]?.ToString() ?? "компьютер";
        var os = m["os"]?.ToString() ?? "";
        // старые версии не присылают время — считаем, что включили только что
        double now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;
        var hasSince = m["since"] is JsonValue sj && sj.TryGetValue<double>(out _);
        var theirSince = hasSince ? m["since"]!.GetValue<double>() : now;
        // другой компьютер включил цвета экрана позже нас — уступаем ему лампу (прежний цвет не возвращаем)
        if (m["cmd"]?.ToString() == "stop-screen" && ScreenSync.Shared.Enabled && theirSince >= since) ScreenSync.Shared.Stop(byRemote: true);
        // обе трансляции идут (пакет «остановись» потерялся): уступает тот, кто включил раньше
        if (m["screen"] is JsonValue s0 && s0.TryGetValue<bool>(out var on0) && on0 && ScreenSync.Shared.Enabled && hasSince)
        {
            // включили почти одновременно (часы могут расходиться) — решает id, чтобы уступил ровно один
            var theyWin = Math.Abs(theirSince - since) < 2 ? string.CompareOrdinal(id.ToLowerInvariant(), me.ToLowerInvariant()) > 0 : theirSince > since;
            if (theyWin) ScreenSync.Shared.Stop(byRemote: true);
            else Send(new JsonObject { ["cmd"] = "stop-screen", ["since"] = since });
        }
        if (m["screen"] is JsonValue sv && sv.TryGetValue<bool>(out var screen))
        {
            if (screen) { RemoteScreen = (host, os); expiry = DateTime.Now.AddSeconds(25); }
            else if (RemoteScreen?.Host == host) RemoteScreen = null;
            Home.Shared.NotifyUi();
        }
    }

    /// Свои цвета экрана включили или выключили
    public void ScreenChanged(bool on)
    {
        heartbeat?.Dispose(); heartbeat = null;
        if (on)
        {
            since = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;
            // UDP может потерять пакет — «остановись» шлём трижды
            _ = Task.Run(async () => { for (int i = 0; i < 3; i++) { Send(new JsonObject { ["cmd"] = "stop-screen", ["since"] = since }); await Task.Delay(300); } });
            Send(new JsonObject { ["screen"] = true, ["since"] = since });
            heartbeat = new System.Threading.Timer(_ => Send(new JsonObject { ["screen"] = true, ["since"] = since }), null, 10000, 10000);
        }
        else Send(new JsonObject { ["screen"] = false });
    }

    void Send(JsonObject extra)
    {
        var u = udp;
        if (u == null) return;
        var m = new JsonObject
        {
            ["deskly"] = 1, ["id"] = me, ["host"] = Environment.MachineName, ["os"] = "windows",
            ["lamp"] = Home.Shared.Settings.YeelightHost ?? "",
        };
        foreach (var (k, v) in extra) m[k] = v?.DeepClone();
        var data = Encoding.UTF8.GetBytes(m.ToJsonString());
        try { u.Send(data, data.Length, new IPEndPoint(IPAddress.Broadcast, Port)); } catch { }
    }

    System.Threading.Timer? rgbBeat;

    /// Подсветка ПК доступна — раз в 10 с сообщаем её состояние (чтобы Mac мог ею управлять)
    public void AnnounceRgb()
    {
        Start();
        rgbBeat ??= new System.Threading.Timer(_ => SendRgbState(), null, 1000, 10000);
    }

    public void SendRgbState()
    {
        var r = Rgb.Shared;
        if (!r.Connected && !Mchose.DockPresent) return;
        var s = Home.Shared.Settings;
        Send(new JsonObject
        {
            ["rgbState"] = new JsonObject
            {
                ["mode"] = s.RgbMode, ["color"] = s.RgbColor, ["effect"] = s.RgbEffect,
                ["devices"] = r.Devices.Count + (Mchose.DockPresent ? 1 : 0),
                // что умеет эта версия: Mac рисует кнопки по этому списку
                ["custom"] = s.RgbGroups.Any(g => g.Fans > 0),
                ["effects"] = new JsonArray(Rgb.Effects.Select(e => (JsonNode)new JsonArray(e.Id, e.Title)).ToArray()),
            },
        });
    }

    /// Подпись для интерфейса
    public string? RemoteText
    {
        get
        {
            if (RemoteScreen is not { } r || ScreenSync.Shared.Enabled) return null;
            var os = r.Os == "mac" ? "Mac" : r.Os == "windows" ? "Windows" : "";
            return $"Сейчас цвета экрана идут с «{r.Host}»" + (os.Length > 0 ? $" ({os})" : "");
        }
    }
}
