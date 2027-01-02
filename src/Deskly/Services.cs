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

    /// Цвета сцены — для значка в списке сцен (как на Mac)
    public static Color[] SceneColors(string id)
    {
        static Color c(int v) => FromRgb(v);
        return id switch
        {
            "northern" => new[] { c(0x2EF2A0), c(0x1FC8F0), c(0x8B5CF6) },
            "romance" => new[] { c(0xFF4F8B), c(0xE0245E), c(0xB14CF0) },
            "fire" or "candle" => new[] { c(0xFF3B1F), c(0xFF8A1F), c(0xFFC93C) },
            "lava_lamp" => new[] { c(0x9B30FF), c(0xFF2E9A), c(0xFF7A1A) },
            "night" => new[] { c(0x3B2FD9), c(0x1E3A8A), c(0x6D4AFF) },
            "reading" => new[] { c(0xFFE7B8), c(0xFFF4DE) },
            "rainbow" or "party" or "equalizer" or "gaming" => new[] { c(0xFF3B30), c(0xFFD60A), c(0x30D158), c(0x0A84FF), c(0xBF5AF2) },
            "breath" => new[] { c(0x5AC8FA), c(0x7AA7FF) },
            "pulse" => new[] { c(0xFF2D55), c(0xFF6B8A) },
            "pendulum" => new[] { c(0x3F7BFF), c(0xA55CFF) },
            "summer" => new[] { c(0xFFD60A), c(0xFF9F0A), c(0x30D158) },
            "christmas_tree" => new[] { c(0x30D158), c(0xFF3B30), c(0xFFD60A) },
            "miracle" => new[] { c(0xB45CFF), c(0x4F7BFF), c(0xFF5CC8) },
            "christmas" => new[] { c(0xFF3B30), c(0xFFFFFF), c(0x30D158) },
            "jungle" => new[] { c(0x30D158), c(0x9BE15D) },
            "ocean" or "sea" => new[] { c(0x0A84FF), c(0x40E0D0) },
            _ => new[] { Scene(id) },
        };
    }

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
        "rainbow" or "party" or "equalizer" or "gaming" => Color.FromRgb(0xFF, 0x3B, 0x30),
        "breath" => Color.FromRgb(0x5A, 0xC8, 0xFA),
        "pulse" => Color.FromRgb(0xFF, 0x2D, 0x55),
        "pendulum" => Color.FromRgb(0x3F, 0x7B, 0xFF),
        "summer" => Color.FromRgb(0xFF, 0xD6, 0x0A),
        "christmas_tree" or "jungle" => Color.FromRgb(0x30, 0xD1, 0x58),
        "christmas" => Color.FromRgb(0xFF, 0x3B, 0x30),
        _ => Color.FromRgb(0xB4, 0x5C, 0xFF),
    };
}

/// Настройки: %APPDATA%\Deskly\settings.json
public sealed class Settings
{
    public string? Token { get; set; }
    public bool ShowWidget { get; set; } = true;          // до 1.2: один виджет «Умный дом»
    /// Пропустили подключение Яндекса — у человека нет Умного дома, приложение работает без него
    public bool SkipYandex { get; set; }
    /// Виджеты на рабочем столе (с 1.2 — несколько, разных видов)
    public List<WidgetConfig> Widgets { get; set; } = new();
    public bool WidgetsMigrated { get; set; }
    public bool WidgetsHidden { get; set; }
    public bool SnapToGrid { get; set; } = true;
    public int GridSize { get; set; } = 20;
    /// Подсветка компьютера через OpenRGB
    /// none — Deskly не трогает подсветку (эффекты OpenRGB остаются); off | color | lamp | screen
    public string RgbMode { get; set; } = "none";
    public int RgbColor { get; set; } = 0x8B5CF6;
    public int RgbBrightness { get; set; } = 100;
    /// Эффект подсветки: rainbow | wave | breath | flow | fire | neon
    public string RgbEffect { get; set; } = "fill";
    public int RgbSpeed { get; set; } = 50;
    /// Редактор подсветки: группы вентиляторов в корпусе (сверху, спереди, сбоку…) и их цвета
    public List<RgbGroup> RgbGroups { get; set; } = new();
    /// Куда идут эффекты по корпусу: air (как поток воздуха — спереди назад), up (снизу вверх), round (по кругу), chain (по цепочке OpenRGB)
    public string RgbFlow { get; set; } = "air";
    /// В режиме «Свой» — цвет остальной подсветки (плата, память): -1 — как основной цвет, 0 — выключить
    public int RgbRest { get; set; } = -1;
    /// Красивое включение: волна света при запуске компьютера (вместе с Deskly)
    public bool RgbStartup { get; set; } = true;
    public string RgbHost { get; set; } = "127.0.0.1";
    /// Устройства, которые не показывать в «Заряде» (телефоны, чужие наушники…)
    public List<string> HiddenBatteries { get; set; } = new();
    public int RgbPort { get; set; } = 6742;
    public double WidgetLeft { get; set; } = double.NaN;
    public double WidgetTop { get; set; } = double.NaN;
    public List<string> WidgetDeviceIds { get; set; } = new();
    public List<int> FavoriteColors { get; set; } = new() { 0x8B5CF6, 0x2F7BFF, 0xFF6B4A, 0xFF4FA3 };
    public string? YeelightHost { get; set; }
    /// Адрес лампы вписан вручную — не стирать его, если лампа временно не отвечает
    public bool YeelightManual { get; set; }
    public string? BarDeviceId { get; set; }
    /// Порядок комнат: Яндекс отдаёт их каждый раз по-разному — запоминаем свой
    public List<string> RoomOrder { get; set; } = new();
    public List<string> FavoriteIds { get; set; } = new();
    /// «Один цвет»: пусто — все лампы
    public List<string> OneColorIds { get; set; } = new();
    public bool OneColorBacklight { get; set; } = true;
    /// Экран для «Цвета экрана сзади» (имя устройства Windows, \\.\DISPLAY1)
    public string? ScreenSyncDisplay { get; set; }
    /// Версия, на плашку обновления которой ответили «Нет»
    public string? DismissedUpdate { get; set; }

    static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Deskly");
    static string FilePath => Path.Combine(Dir, "settings.json");

    public static Settings Load()
    {
        if (!File.Exists(FilePath)) return new();
        try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath), Json) ?? new(); }
        catch
        {
            // файл испорчен — сохраняем копию, чтобы не затереть его совсем
            try { File.Copy(FilePath, FilePath + ".bad", true); } catch { }
            return new();
        }
    }

    readonly object saveLock = new();

    /// NaN (место виджета ещё не выбрано) обычный JSON не умеет — без этого настройки вообще не сохранялись
    static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    /// Запись целиком во временный файл и подмена — при сбое старые настройки не теряются.
    /// Зовут и из потока интерфейса, и из фонового потока лампы — поэтому под замком.
    public void Save()
    {
        lock (saveLock)
        {
            try
            {
                Directory.CreateDirectory(Dir);
                var tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
                File.Move(tmp, FilePath, true);
            }
            catch { /* диск недоступен — настройки просто не сохранятся */ }
        }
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

    /// Текст последнего ответа — чтобы не перерисовывать окна, если в доме ничего не поменялось
    public static string? LastRaw { get; private set; }

    /// Ошибки сети — по-русски, без английских текстов .NET
    public static string Friendly(Exception e) => e switch
    {
        UnauthorizedAccessException u when u.Message.StartsWith("Ключ") => u.Message,
        TaskCanceledException or TimeoutException => "Облако Яндекса не ответило вовремя — проверьте интернет",
        HttpRequestException h when h.StatusCode == null => "Нет связи с облаком Яндекса — проверьте интернет",
        HttpRequestException h => $"Облако Яндекса ответило ошибкой ({(int?)h.StatusCode})",
        _ => e.Message,
    };

    public async Task<UserInfo> UserInfo()
    {
        using var resp = await Http.SendAsync(Req(HttpMethod.Get, "user/info"));
        if ((int)resp.StatusCode is 401 or 403) throw new UnauthorizedAccessException("Ключ не подходит или истёк. Получите новый.");
        resp.EnsureSuccessStatusCode();
        var text = await resp.Content.ReadAsStringAsync();
        LastRaw = text;
        var info = JsonSerializer.Deserialize<UserInfo>(text) ?? new UserInfo();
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

    /// Одно устройство (для синхронизации с «Лампой» — дешевле, чем весь дом)
    public async Task<Deskly.Device?> GetDevice(string id)
    {
        using var resp = await Http.SendAsync(Req(HttpMethod.Get, $"devices/{id}"));
        if (!resp.IsSuccessStatusCode) return null;
        return JsonSerializer.Deserialize<Deskly.Device>(await resp.Content.ReadAsStringAsync());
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
    public static object Scene(string id) => new { type = Cap.Color, state = new { instance = "scene", value = id } };
    public static object Mode(string instance, string value) => new { type = Cap.Mode, state = new { instance, value } };
    public static object TargetTemp(int t) => new { type = Cap.Range, state = new { instance = "temperature", value = t } };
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


/// Группа вентиляторов в корпусе: где стоит, сколько их, к каким светодиодам OpenRGB подключены
public sealed class RgbGroup
{
    /// top | front | side | rear | bottom
    public string Place { get; set; } = "top";
    public int Fans { get; set; } = 3;
    /// Устройство и зона OpenRGB (по именам — номера меняются); null — не подключено
    public string? Device { get; set; }
    public string? Zone { get; set; }
    /// С какого светодиода зоны начинается первый вентилятор
    public int Start { get; set; }
    /// Светодиодов на вентилятор; 0 — поровну на всю зону
    public int PerFan { get; set; }
    /// Вентиляторы в цепочке идут в обратном порядке
    public bool Reverse { get; set; }
    /// Цвет каждого вентилятора в режиме «Свой»
    public List<int> Colors { get; set; } = new();

    public int ColorOf(int i, int fallback) => i < Colors.Count && Colors[i] >= 0 ? Colors[i] : fallback;
    public void SetColor(int i, int rgb) { while (Colors.Count <= i) Colors.Add(-1); Colors[i] = rgb; }
}

/// Один виджет на рабочем столе
public sealed class WidgetConfig
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    /// home | clock | battery | music | rgb | system | fans
    public string Kind { get; set; } = "clock";
    public double Left { get; set; } = double.NaN;
    public double Top { get; set; } = double.NaN;
    /// Непрозрачность фона, 0…1
    public double Opacity { get; set; } = 0.8;
    /// dark | light | glass | neon | tint | clear
    public string Theme { get; set; } = "dark";
    /// light | regular | bold | mono
    public string Font { get; set; } = "regular";
    /// round | soft | square
    public string Corners { get; set; } = "round";
    /// Свой цвет фона (−1 — цвет выбранного фона)
    public int BgColor { get; set; } = -1;
    /// Цвет акцента и свечения: −1 — взять из обоев
    public int Accent { get; set; } = -1;
    public bool Glow { get; set; } = true;
    public double Scale { get; set; } = 1.0;
    /// Вид внутри виджета (у часов — цифры, строгие, стрелки; у музыки — полный, только диаграмма)
    public int Style { get; set; }
    public bool Seconds { get; set; }
}
