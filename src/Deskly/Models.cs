using System.Text.Json;
using System.Text.Json.Serialization;

namespace Deskly;

// Ответ Яндекса: GET https://api.iot.yandex.net/v1.0/user/info
// Поля — как у Mac-версии (Shared/Models.swift), подробности — docs/HISTORY.md ветки macos.

public sealed class UserInfo
{
    [JsonPropertyName("rooms")] public List<Room> Rooms { get; set; } = new();
    [JsonPropertyName("groups")] public List<DeviceGroup>? Groups { get; set; }
    [JsonPropertyName("devices")] public List<Device> Devices { get; set; } = new();
    [JsonPropertyName("scenarios")] public List<Scenario>? Scenarios { get; set; }

    /// Группы Яндекса («Люстра» из нескольких ламп) — одной плиткой вместо ламп по отдельности.
    /// Параметры цвета берём у лампы группы: группа сообщает hsv, а лампы rgb, и Яндекс
    /// отклоняет hsv-команду группе целиком.
    public UserInfo MergingGroups()
    {
        var members = new HashSet<string>();
        var result = new List<Device>();
        var virtualAt = new Dictionary<int, List<Device>>();
        foreach (var g in Groups ?? new())
        {
            if (g.Devices is not { Count: > 0 } ids || g.Capabilities is not { Count: > 0 } caps) continue;
            var firstIndex = Devices.FindIndex(d => ids.Contains(d.Id));
            if (firstIndex < 0) continue;
            foreach (var id in ids) members.Add(id);
            var first = Devices[firstIndex];
            var groupCaps = caps.Select(c => c.Clone()).ToList();
            var colorCap = groupCaps.FirstOrDefault(c => c.Type == Cap.Color);
            var memberColor = Devices.FirstOrDefault(d => ids.Contains(d.Id))?.ColorCapability?.Parameters;
            if (colorCap != null && memberColor != null) colorCap.Parameters = memberColor;
            var device = new Device
            {
                Id = Device.GroupPrefix + g.Id, Name = g.Name, Type = g.Type ?? first.Type,
                Room = first.Room, State = g.State ?? "online", Capabilities = groupCaps,
            };
            if (!virtualAt.TryGetValue(firstIndex, out var list)) virtualAt[firstIndex] = list = new();
            list.Add(device);
        }
        for (int i = 0; i < Devices.Count; i++)
        {
            if (virtualAt.TryGetValue(i, out var v)) result.AddRange(v);
            if (!members.Contains(Devices[i].Id)) result.Add(Devices[i]);
        }
        return new UserInfo { Rooms = Rooms, Groups = Groups, Devices = result, Scenarios = Scenarios };
    }
}

public sealed class Room
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
}

public sealed class DeviceGroup
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("type")] public string? Type { get; set; }
    [JsonPropertyName("state")] public string? State { get; set; }
    [JsonPropertyName("devices")] public List<string>? Devices { get; set; }
    [JsonPropertyName("capabilities")] public List<Capability>? Capabilities { get; set; }
}

public sealed class Scenario
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("is_active")] public bool? IsActive { get; set; }
}

public static class Cap
{
    public const string OnOff = "devices.capabilities.on_off";
    public const string Range = "devices.capabilities.range";
    public const string Color = "devices.capabilities.color_setting";
    public const string Mode = "devices.capabilities.mode";
}

public sealed class Capability
{
    [JsonPropertyName("type")] public string Type { get; set; } = "";
    [JsonPropertyName("state")] public CapState? State { get; set; }
    [JsonPropertyName("parameters")] public JsonElement? Parameters { get; set; }

    public Capability Clone() => new() { Type = Type, State = State, Parameters = Parameters };

    public string? ParamString(string key) =>
        Parameters is { ValueKind: JsonValueKind.Object } p && p.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() : null;
}

public sealed class CapState
{
    [JsonPropertyName("instance")] public string? Instance { get; set; }
    [JsonPropertyName("value")] public JsonElement? Value { get; set; }
}

public sealed class Device
{
    public const string GroupPrefix = "group:";

    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("type")] public string Type { get; set; } = "";
    [JsonPropertyName("room")] public string? Room { get; set; }
    [JsonPropertyName("state")] public string? State { get; set; }
    [JsonPropertyName("capabilities")] public List<Capability> Capabilities { get; set; } = new();
    [JsonPropertyName("properties")] public List<Property>? Properties { get; set; }

    public bool IsGroup => Id.StartsWith(GroupPrefix);
    public bool IsOnline => State != "offline";
    public bool IsLight => Type.StartsWith("devices.types.light");
    public bool IsAC => Type.StartsWith("devices.types.thermostat");

    public Capability? OnOffCap => Capabilities.FirstOrDefault(c => c.Type == Cap.OnOff);
    public bool CanToggle => OnOffCap != null;
    public bool IsOn => OnOffCap?.State?.Value is { ValueKind: JsonValueKind.True };

    public Capability? BrightnessCap => Capabilities.FirstOrDefault(c =>
        c.Type == Cap.Range && c.ParamString("instance") == "brightness");
    public int? Brightness => BrightnessCap?.State?.Value is { ValueKind: JsonValueKind.Number } v ? (int)Math.Round(v.GetDouble()) : null;

    public Capability? ColorCapability => Capabilities.FirstOrDefault(c => c.Type == Cap.Color);
    /// "hsv" или "rgb" — если лампа умеет цвет
    public string? ColorModel => ColorCapability?.ParamString("color_model");
    public bool HasWhite => ColorCapability?.Parameters is { ValueKind: JsonValueKind.Object } p && p.TryGetProperty("temperature_k", out _);
    public (int Min, int Max) TemperatureRange
    {
        get
        {
            if (ColorCapability?.Parameters is { ValueKind: JsonValueKind.Object } p && p.TryGetProperty("temperature_k", out var t)
                && t.TryGetProperty("min", out var mn) && t.TryGetProperty("max", out var mx))
                return (mn.GetInt32(), mx.GetInt32());
            return (2700, 6500);
        }
    }

    /// Текущий цвет света (для полоски яркости и рамки плитки)
    public System.Windows.Media.Color LightColor
    {
        get
        {
            var warm = System.Windows.Media.Color.FromRgb(255, 199, 51);
            var st = ColorCapability?.State;
            if (st?.Value is not { } v) return warm;
            switch (st.Instance)
            {
                case "rgb" when v.ValueKind == JsonValueKind.Number:
                    var i = (int)v.GetDouble();
                    return System.Windows.Media.Color.FromRgb((byte)(i >> 16), (byte)(i >> 8), (byte)i);
                case "hsv" when v.ValueKind == JsonValueKind.Object:
                    var h = v.TryGetProperty("h", out var hh) ? hh.GetDouble() : 45;
                    var s = v.TryGetProperty("s", out var ss) ? ss.GetDouble() : 100;
                    return Palette.FromHsv(h, Math.Max(35, s) / 100, 1);
                case "temperature_k" when v.ValueKind == JsonValueKind.Number:
                    return Palette.FromKelvin(v.GetDouble());
                case "scene" when v.ValueKind == JsonValueKind.String:
                    return Palette.Scene(v.GetString() ?? "");
                default:
                    return warm;
            }
        }
    }

    /// Готовые сцены лампы («Огонь», «Ночь», «Чтение»…), если она их умеет
    public List<(string Id, string Name)> Scenes
    {
        get
        {
            var r = new List<(string, string)>();
            if (ColorCapability?.Parameters is not { ValueKind: JsonValueKind.Object } p
                || !p.TryGetProperty("color_scene", out var cs) || cs.ValueKind != JsonValueKind.Object
                || !cs.TryGetProperty("scenes", out var arr) || arr.ValueKind != JsonValueKind.Array) return r;
            foreach (var v in arr.EnumerateArray())
            {
                if (v.ValueKind != JsonValueKind.Object || !v.TryGetProperty("id", out var id) || id.GetString() is not { } sid) continue;
                var name = v.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString()! : sid;
                r.Add((sid, name));
            }
            return r;
        }
    }

    // кондиционер
    public Capability? TargetTempCap => Capabilities.FirstOrDefault(c => c.Type == Cap.Range && c.ParamString("instance") == "temperature");
    public int? TargetTemp => TargetTempCap?.State?.Value is { ValueKind: JsonValueKind.Number } v ? (int)Math.Round(v.GetDouble()) : null;
    public (int Min, int Max) TargetTempRange
    {
        get
        {
            if (TargetTempCap?.Parameters is { ValueKind: JsonValueKind.Object } p && p.TryGetProperty("range", out var r)
                && r.TryGetProperty("min", out var mn) && r.TryGetProperty("max", out var mx))
                return ((int)mn.GetDouble(), (int)mx.GetDouble());
            return (16, 30);
        }
    }
    public Capability? ModeCap(string instance) => Capabilities.FirstOrDefault(c => c.Type == Cap.Mode && c.ParamString("instance") == instance);
    public List<string> Modes(string instance)
    {
        var r = new List<string>();
        if (ModeCap(instance)?.Parameters is { ValueKind: JsonValueKind.Object } p && p.TryGetProperty("modes", out var arr) && arr.ValueKind == JsonValueKind.Array)
            foreach (var v in arr.EnumerateArray())
                if (v.ValueKind == JsonValueKind.Object && v.TryGetProperty("value", out var val) && val.GetString() is { } s) r.Add(s);
        return r;
    }
    public string? Mode(string instance) => ModeCap(instance)?.State?.Value is { ValueKind: JsonValueKind.String } v ? v.GetString() : null;

    public string? CurrentScene => ColorCapability?.State?.Instance == "scene" ? ColorCapability.State.Value?.GetString() : null;

    public string StatusText
    {
        get
        {
            if (!IsOnline) return "Не в сети";
            if (!CanToggle) return "";
            if (!IsOn) return "Выключено";
            if (IsAC) return string.Join(" · ", new[] { Mode("thermostat") is { } m ? AC.ModeTitle(m) : "Включён", TargetTemp is { } t ? $"{t}°" : null }.Where(x => x != null));
            var head = CurrentScene is { } sc ? Scenes.FirstOrDefault(x => x.Id == sc).Name ?? "Включено" : "Включено";
            return Brightness is { } b ? $"{head} · {b}%" : head;
        }
    }

    /// Значок по типу устройства (Segoe Fluent Icons)
    public string Glyph
    {
        get
        {
            var n = Name.ToLowerInvariant();
            if (IsLight)
            {
                if (n.Contains("монитор")) return "\uE7F4";   // монитор
                if (n.Contains("люстр") || IsGroup) return "\uE781";
                return "\uEA80";                               // лампочка
            }
            if (IsAC) return "\uE9CA";                          // снежинка/климат
            if (Type.StartsWith("devices.types.socket")) return "\uE83E";
            if (Type.StartsWith("devices.types.media_device")) return "\uE7F4";
            return "\uE950";
        }
    }
}

public sealed class Property
{
    [JsonPropertyName("type")] public string Type { get; set; } = "";
    [JsonPropertyName("parameters")] public JsonElement? Parameters { get; set; }
    [JsonPropertyName("state")] public JsonElement? State { get; set; }

    public string? Instance => Parameters is { ValueKind: JsonValueKind.Object } p && p.TryGetProperty("instance", out var i) && i.ValueKind == JsonValueKind.String ? i.GetString() : null;
    public double? Value => State is { ValueKind: JsonValueKind.Object } s && s.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
}

/// Подписи режимов кондиционера — как на Mac
public static class AC
{
    public static readonly string[] ModeOrder = { "cool", "heat", "auto", "dry", "fan_only", "eco" };
    public static readonly string[] FanOrder = { "auto", "quiet", "min", "low", "normal", "medium", "high", "max", "turbo" };

    public static string ModeTitle(string m) => m switch
    {
        "cool" => "Охлаждение", "heat" => "Обогрев", "auto" => "Авто", "dry" => "Осушение", "fan_only" => "Вентилятор", "eco" => "Эко", _ => m,
    };
    public static string ModeShort(string m) => m switch
    {
        "cool" => "Холод", "heat" => "Тепло", "auto" => "Авто", "dry" => "Сушка", "fan_only" => "Обдув", "eco" => "Эко", _ => m,
    };
    /// Segoe Fluent Icons
    public static string ModeGlyph(string m) => m switch
    {
        "cool" => "\uE9CA", "heat" => "\uE706", "auto" => "\uE895", "dry" => "\uEB42", "fan_only" => "\uE9F3", "eco" => "\uEC0A", _ => "\uE91F",
    };
    public static System.Windows.Media.Color ModeColor(string m) => m switch
    {
        "cool" => System.Windows.Media.Color.FromRgb(0x5A, 0xC8, 0xFA),
        "heat" => System.Windows.Media.Color.FromRgb(0xFF, 0x94, 0x00),
        "auto" => System.Windows.Media.Color.FromRgb(0x33, 0xC7, 0x59),
        "dry" => System.Windows.Media.Color.FromRgb(0x30, 0xC7, 0xBF),
        _ => System.Windows.Media.Color.FromRgb(0xD9, 0xD9, 0xD9),
    };
    public static string FanTitle(string f) => f switch
    {
        "auto" => "Авто", "quiet" => "Тихо", "min" => "Мин", "low" => "Низк", "normal" => "Норм", "medium" => "Сред",
        "high" => "Выс", "max" => "Макс", "turbo" => "Турбо", _ => f,
    };
}
