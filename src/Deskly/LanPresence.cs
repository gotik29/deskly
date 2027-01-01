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
            catch { }
        }
    }

    void Handle(JsonObject m)
    {
        if (m["deskly"] == null || m["id"]?.ToString() is not { } id || id == me) return;
        // другая лампа — не наше дело
        var lamp = m["lamp"]?.ToString() ?? "";
        var mine = Home.Shared.Settings.YeelightHost ?? "";
        if (lamp.Length > 0 && mine.Length > 0 && lamp != mine) return;
        var host = m["host"]?.ToString() ?? "компьютер";
        var os = m["os"]?.ToString() ?? "";
        // другой компьютер включил цвета экрана — уступаем ему лампу (прежний цвет не возвращаем)
        if (m["cmd"]?.ToString() == "stop-screen" && ScreenSync.Shared.Enabled) ScreenSync.Shared.Stop(byRemote: true);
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
            Send(new JsonObject { ["cmd"] = "stop-screen" });
            Send(new JsonObject { ["screen"] = true });
            heartbeat = new System.Threading.Timer(_ => Send(new JsonObject { ["screen"] = true }), null, 10000, 10000);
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
