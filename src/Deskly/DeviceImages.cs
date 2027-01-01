using System.IO;
using System.Windows.Media.Imaging;

namespace Deskly;

/// Картинки устройств. Свои (Images/own-*.png, рисует scripts/make-device-images.swift в ветке macos) —
/// для любых устройств, внутри программы. В личной сборке главнее картинки из приложения Яндекса
/// (встраиваются -p:PersonalImages=…, сохраняются в %LOCALAPPDATA%\Deskly\personal и переживают обновления).
public static class DeviceImages
{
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

    static readonly Dictionary<string, BitmapImage?> own = new();

    /// Своя картинка по типу устройства — есть для любого устройства
    public static BitmapImage? Own(Device d, bool isBar)
    {
        var name = isBar ? "device-lightbar" : OwnName(d);
        if (own.TryGetValue(name, out var img)) return img;
        try
        {
            var uri = isBar ? "pack://application:,,,/device-lightbar.png" : $"pack://application:,,,/Images/{name}.png";
            img = new BitmapImage(new Uri(uri));
            img.Freeze();
        }
        catch { img = null; }
        own[name] = img;
        return img;
    }

    /// Как на Mac (Shared/HomeStyle.swift, ownImageName)
    static string OwnName(Device d)
    {
        var n = d.Name.ToLowerInvariant();
        var t = d.Type;
        if (d.IsLight)
        {
            if (n.Contains("люстр") || t.EndsWith(".ceiling") || d.IsGroup) return "own-ceiling";
            if (n.Contains("лент") || t.EndsWith(".strip")) return "own-strip";
            if (n.Contains("лампа") || n.Contains("ночник") || n.Contains("торшер") || t.EndsWith(".lamp")) return "own-lamp";
            return "own-bulb";
        }
        if (t.StartsWith("devices.types.socket")) return "own-socket";
        if (t.StartsWith("devices.types.switch")) return "own-switch";
        if (t.StartsWith("devices.types.thermostat")) return "own-ac";
        if (t.StartsWith("devices.types.media_device.tv")) return "own-tv";
        if (t.StartsWith("devices.types.smart_speaker")) return "own-station";
        if (t.StartsWith("devices.types.remote") || t.StartsWith("devices.types.media_device")) return "own-remote";
        if (t.StartsWith("devices.types.hub")) return "own-hub";
        if (t.StartsWith("devices.types.sensor")) return "own-sensor";
        if (t.StartsWith("devices.types.vacuum_cleaner")) return "own-vacuum";
        if (t.StartsWith("devices.types.humidifier")) return "own-humidifier";
        if (t.StartsWith("devices.types.purifier")) return "own-purifier";
        if (t.StartsWith("devices.types.openable")) return "own-curtain";
        if (t.StartsWith("devices.types.cooking")) return "own-kettle";
        return "own-other";
    }

    /// Картинка для плитки: личная (если есть), иначе своя
    public static BitmapImage? For(Device d, bool isBar) => Personal(d, isBar) ?? Own(d, isBar);
}
