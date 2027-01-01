using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows.Threading;

namespace Deskly;

/// Обновления из выпусков GitHub (теги windows-vX.Y). Проверяем при запуске и раз в 6 часов;
/// «Установить» скачивает новый Deskly.exe, подменяет файл после выхода и запускает заново.
public sealed class Updater
{
    public static Updater Shared { get; } = new();
    public enum Status { Idle, Checking, UpToDate, Available, Downloading, Failed }

    public Status State { get; private set; }
    public string? Latest { get; private set; }
    public string? Message { get; private set; }
    public event Action? Changed;

    string? downloadUrl;
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromHours(6) };
    static readonly HttpClient Http = CreateHttp();

    static HttpClient CreateHttp()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("Deskly-Windows");
        return h;
    }

    public static Version Current => System.Reflection.Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 1);

    public static string Format(Version v) => v.Build > 0 ? $"{v.Major}.{v.Minor}.{v.Build}" : $"{v.Major}.{v.Minor}";

    public void StartChecking()
    {
        timer.Tick += async (_, _) => await Check();
        timer.Start();
        _ = Check();
    }

    void Set(Status s, string? message = null) { State = s; Message = message; Changed?.Invoke(); }

    public async Task Check()
    {
        if (State is Status.Checking or Status.Downloading) return;
        Set(Status.Checking);
        try
        {
            var json = await Http.GetStringAsync("https://api.github.com/repos/gotik29/deskly/releases?per_page=30");
            using var doc = JsonDocument.Parse(json);
            Version? best = null; string? url = null;
            foreach (var r in doc.RootElement.EnumerateArray())
            {
                // черновики и пробные сборки не предлагаем
                if (r.TryGetProperty("draft", out var dr) && dr.GetBoolean()) continue;
                if (r.TryGetProperty("prerelease", out var pr) && pr.GetBoolean()) continue;
                var tag = r.GetProperty("tag_name").GetString() ?? "";
                if (!tag.StartsWith("windows-v") || !Version.TryParse(tag[9..], out var v)) continue;
                var asset = r.GetProperty("assets").EnumerateArray()
                    .FirstOrDefault(a => a.GetProperty("name").GetString() == "Deskly.exe");
                if (asset.ValueKind != JsonValueKind.Object) continue;
                if (best == null || v > best) { best = v; url = asset.GetProperty("browser_download_url").GetString(); }
            }
            var cur = new Version(Current.Major, Current.Minor, Math.Max(0, Current.Build));
            if (best != null && new Version(best.Major, best.Minor, Math.Max(0, best.Build)) > cur)
            {
                Latest = Format(best); downloadUrl = url;
                Set(Status.Available);
            }
            else Set(Status.UpToDate);
        }
        catch { Set(Status.Failed, "Не получилось проверить — нет интернета?"); }
    }

    public async Task Install()
    {
        if (State == Status.Downloading || downloadUrl == null || Environment.ProcessPath is not { } exe) return;
        Set(Status.Downloading);
        try
        {
            var dir = Path.Combine(Path.GetTempPath(), "Deskly-update");
            Directory.CreateDirectory(dir);
            var fresh = Path.Combine(dir, "Deskly.exe");
            // связь оборвалась посреди загрузки — не ждём вечно
            using (var limit = new CancellationTokenSource(TimeSpan.FromMinutes(5)))
            await using (var s = await Http.GetStreamAsync(downloadUrl, limit.Token))
            await using (var f = File.Create(fresh)) await s.CopyToAsync(f, limit.Token);
            if (new FileInfo(fresh).Length < 1_000_000) throw new IOException("файл скачался не полностью");

            // работающий exe Windows разрешает переименовать: старый → .old, новый на его место,
            // запускаем новый и выходим (без cmd-скрипта — он ломался на русских путях).
            // .old удаляется при следующем запуске.
            var old = exe + ".old";
            File.Move(exe, old, true);
            try { File.Move(fresh, exe, true); }
            catch { File.Move(old, exe, true); throw; }
            App.ReleaseSingleInstance();
            Process.Start(new ProcessStartInfo(exe, "--updated") { UseShellExecute = true });
            App.Current.Quit();
        }
        catch (Exception e) { Set(Status.Failed, "Не получилось обновить: " + e.Message); }
    }
}
