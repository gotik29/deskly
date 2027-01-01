using System.IO;
using System.Net.Http;
using System.Windows.Media.Imaging;

namespace Deskly;

/// Картинки устройств — как в приложении Яндекса, для любых устройств Умного дома.
/// Яндекс отдаёт их по типу устройства со своего сервера картинок (40×40, на белом фоне —
/// поэтому на плитке они в белом кружке). Программа скачивает их сама и хранит в
/// %LOCALAPPDATA%\Deskly\icons; в выпуск программы они не входят.
/// Нет картинки для точного типа — берём общий (light.lamp → light), нет и его — «другое».
/// Лампа на монитор — своя картинка, встроенная в программу.
public static class DeviceImages
{
    static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Deskly", "icons");
    static readonly Dictionary<string, BitmapImage?> cache = new();
    static readonly HashSet<string> loading = new();
    static readonly HttpClient Http = CreateHttp();
    static BitmapImage? lightbar;

    static HttpClient CreateHttp()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("Deskly-Windows");
        return h;
    }

    /// Картинка или null (пока качается — null, после загрузки окна перерисуются сами)
    public static BitmapImage? Get(Device d, bool isBar)
    {
        if (isBar)
        {
            try { lightbar ??= Frozen(new BitmapImage(new Uri("pack://application:,,,/device-lightbar.png"))); } catch { }
            return lightbar;
        }
        var type = d.Type;
        if (string.IsNullOrEmpty(type)) return null;
        if (cache.TryGetValue(type, out var img)) return img;
        if (loading.Add(type)) _ = Load(type);
        return null;
    }

    static BitmapImage Frozen(BitmapImage b) { b.Freeze(); return b; }

    static IEnumerable<string> Candidates(string type)
    {
        // devices.types.light.lamp → devices.types.light.lamp, devices.types.light
        var t = type;
        while (t.Count(ch => ch == '.') >= 2)
        {
            yield return t;
            t = t[..t.LastIndexOf('.')];
        }
        yield return "devices.types.other";
    }

    static async Task Load(string type)
    {
        BitmapImage? img = null;
        try
        {
            Directory.CreateDirectory(Folder);
            var file = Path.Combine(Folder, type + ".jpg");
            if (!File.Exists(file) || new FileInfo(file).Length == 0)
            {
                foreach (var t in Candidates(type))
                {
                    using var resp = await Http.GetAsync($"https://avatars.mds.yandex.net/get-iot/icons-devices-{t}.svg/orig");
                    if (!resp.IsSuccessStatusCode || resp.Content.Headers.ContentType?.MediaType?.StartsWith("image/") != true) continue;
                    var bytes = await resp.Content.ReadAsByteArrayAsync();
                    if (bytes.Length < 100) continue;
                    await File.WriteAllBytesAsync(file, bytes);
                    break;
                }
            }
            if (File.Exists(file))
            {
                img = new BitmapImage();
                img.BeginInit();
                img.CacheOption = BitmapCacheOption.OnLoad;   // не держать файл открытым
                img.UriSource = new Uri(file);
                img.EndInit();
                img.Freeze();
            }
        }
        catch (Exception e) { App.Trace($"картинка {type}: {e.Message}"); }
        await System.Windows.Application.Current.Dispatcher.InvokeAsync(() =>
        {
            cache[type] = img;
            loading.Remove(type);
            if (img != null) Home.Shared.NotifyUi();
        });
    }
}
