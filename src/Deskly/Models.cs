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

    public bool IsGroup => Id.StartsWith(GroupPrefix);
    public bool IsOnline => State != "offline";
    public bool IsLight => Type.StartsWith("devices.types.light");
    public bool IsAC => Type.StartsWith("devices.types.thermostat.ac");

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

    public string? CurrentScene => ColorCapability?.State?.Instance == "scene" ? ColorCapability.State.Value?.GetString() : null;

    public string StatusText
    {
        get
        {
            if (!IsOnline) return "Не в сети";
            if (!CanToggle) return "";
            if (!IsOn) return "Выключено";
            return Brightness is { } b ? $"Включено · {b}%" : "Включено";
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
