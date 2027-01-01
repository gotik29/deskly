using System.IO;
using System.Windows.Media.Imaging;

namespace Deskly;

/// Картинки устройств, как на Mac. Своя (лампа на монитор) — внутри программы.
/// Остальные — картинки Яндекса, только для личного пользования: в открытый выпуск не входят,
/// программа берёт их из папки %APPDATA%\Deskly\DeviceImages (device-bulb.png, device-lamp.png…), если они там есть.
public static class DeviceImages
{
    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Deskly", "DeviceImages");
    static readonly Dictionary<string, BitmapImage?> cache = new();

    /// Сколько картинок лежит в папке
    public static int Count => Directory.Exists(Folder) ? Directory.GetFiles(Folder, "device-*.png").Length : 0;

    public static void Reload() => cache.Clear();

    /// Имя картинки — как на Mac (Shared/HomeStyle.swift, imageName)
    public static string? Name(Device d, bool isBar)
    {
        var n = d.Name.ToLowerInvariant();
        if (d.IsLight)
        {
            if (isBar) return "device-lightbar";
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

    public static BitmapImage? Get(Device d, bool isBar)
    {
        if (Name(d, isBar) is not { } name) return null;
        if (cache.TryGetValue(name, out var img)) return img;
        img = null;
        try
        {
            var file = Path.Combine(Folder, name + ".png");
            if (File.Exists(file))
            {
                img = new BitmapImage();
                img.BeginInit();
                img.CacheOption = BitmapCacheOption.OnLoad;   // не держать файл открытым
                img.UriSource = new Uri(file);
                img.EndInit();
                img.Freeze();
            }
            else if (name == "device-lightbar")
            {
                img = new BitmapImage(new Uri("pack://application:,,,/device-lightbar.png"));
                img.Freeze();
            }
        }
        catch { img = null; }
        cache[name] = img;
        return img;
    }
}
