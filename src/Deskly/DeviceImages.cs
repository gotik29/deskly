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
    /// Вырезанные картинки без фона (как на Mac) из личной сборки — переживают обычные обновления
    static string PersonalFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Deskly", "personal");
    static readonly Dictionary<string, BitmapImage?> personal = new();

    /// Личная сборка: сохранить встроенные картинки у пользователя (один раз при запуске)
    public static void ExtractPersonal()
    {
        try
        {
            var asm = typeof(DeviceImages).Assembly;
            var names = asm.GetManifestResourceNames().Where(n => n.StartsWith("personal/")).ToList();
            if (names.Count == 0) return;
            Directory.CreateDirectory(PersonalFolder);
            foreach (var n in names)
            {
                using var s = asm.GetManifestResourceStream(n);
                if (s == null) continue;
                using var f = File.Create(Path.Combine(PersonalFolder, n["personal/".Length..]));
                s.CopyTo(f);
            }
            App.Trace($"картинки: сохранено {names.Count} личных");
        }
        catch (Exception e) { App.Trace("картинки: " + e.Message); }
    }

    /// Личная картинка без фона (device-bulb, device-lamp…), если есть
    public static BitmapImage? Personal(Device d, bool isBar)
    {
        if (isBar || Name(d) is not { } name) return null;
        if (personal.TryGetValue(name, out var img)) return img;
        img = null;
        try
        {
            var file = Path.Combine(PersonalFolder, name + ".png");
            if (File.Exists(file))
            {
                img = new BitmapImage();
                img.BeginInit(); img.CacheOption = BitmapCacheOption.OnLoad; img.UriSource = new Uri(file); img.EndInit();
                img.Freeze();
            }
        }
        catch { img = null; }
        personal[name] = img;
        return img;
    }

    /// Имя картинки — как на Mac (Shared/HomeStyle.swift, imageName)
    static string? Name(Device d)
    {
        var n = d.Name.ToLowerInvariant();
        if (d.IsLight)
        {
            if (n.Contains("лампа") || n.Contains("ночник") || d.Type.EndsWith(".lamp")) return "device-lamp";
            return "device-bulb";
        }
        var t = d.Type;
        if (t.StartsWith("devices.types.thermostat.ac")) return "device-ac";
        if (t.StartsWith("devices.types.socket")) return "device-socket";
        if (t.StartsWith("devices.types.media_device.tv")) return "device-tv";
        if (t.StartsWith("devices.types.hub")) return "device-hub";
        if (t.StartsWith("devices.types.smart_speaker")) return "device-station";
        if (t.StartsWith("devices.types.remote") || t.StartsWith("devices.types.media_device")) return "device-remote";
        return null;
    }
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
