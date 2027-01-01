import Foundation

// MARK: - Произвольное JSON-значение (state.value у Яндекса бывает bool, число, строка или объект)

enum JSONValue: Codable, Hashable, Sendable {
    case bool(Bool)
    case number(Double)
    case string(String)
    case object([String: JSONValue])
    case array([JSONValue])
    case null

    init(from decoder: Decoder) throws {
        let c = try decoder.singleValueContainer()
        if c.decodeNil() { self = .null }
        else if let v = try? c.decode(Bool.self) { self = .bool(v) }
        else if let v = try? c.decode(Double.self) { self = .number(v) }
        else if let v = try? c.decode(String.self) { self = .string(v) }
        else if let v = try? c.decode([String: JSONValue].self) { self = .object(v) }
        else if let v = try? c.decode([JSONValue].self) { self = .array(v) }
        else { self = .null }
    }

    func encode(to encoder: Encoder) throws {
        var c = encoder.singleValueContainer()
        switch self {
        case .bool(let v): try c.encode(v)
        case .number(let v):
            if v == v.rounded(), abs(v) < 1e15 { try c.encode(Int64(v)) } else { try c.encode(v) }
        case .string(let v): try c.encode(v)
        case .object(let v): try c.encode(v)
        case .array(let v): try c.encode(v)
        case .null: try c.encodeNil()
        }
    }

    var bool: Bool? { if case .bool(let v) = self { return v }; return nil }
    var number: Double? { if case .number(let v) = self { return v }; return nil }
    var string: String? { if case .string(let v) = self { return v }; return nil }
    subscript(key: String) -> JSONValue? { if case .object(let o) = self { return o[key] }; return nil }
}

// MARK: - Ответ GET /v1.0/user/info

struct UserInfo: Codable, Hashable, Sendable {
    var rooms: [Room]
    var groups: [DeviceGroup]?
    var devices: [Device]
    var scenarios: [Scenario]?
    var households: [Household]?
}

struct Household: Codable, Hashable, Sendable, Identifiable {
    var id: String
    var name: String
}

struct Room: Codable, Hashable, Sendable, Identifiable {
    var id: String
    var name: String
    var householdId: String?
    var devices: [String]

    enum CodingKeys: String, CodingKey {
        case id, name, devices
        case householdId = "household_id"
    }
}

struct DeviceGroup: Codable, Hashable, Sendable, Identifiable {
    var id: String
    var name: String
    var type: String?
    var devices: [String]?
    var state: String?
    var capabilities: [Capability]?
}

struct Scenario: Codable, Hashable, Sendable, Identifiable {
    var id: String
    var name: String
    var isActive: Bool?

    enum CodingKeys: String, CodingKey {
        case id, name
        case isActive = "is_active"
    }
}

struct LightScene: Hashable, Sendable, Identifiable {
    var id: String
    var name: String
}

struct CapabilityState: Codable, Hashable, Sendable {
    var instance: String
    var value: JSONValue?

    init(instance: String, value: JSONValue?) {
        self.instance = instance
        self.value = value
    }

    // Яндекс иногда присылает состояние без instance (например, «Звонки» у Станции:
    // {"accounts": null}) — не роняем из-за этого весь ответ
    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        instance = (try? c.decodeIfPresent(String.self, forKey: .instance)) ?? ""
        value = try? c.decodeIfPresent(JSONValue.self, forKey: .value)
    }
}

struct Capability: Codable, Hashable, Sendable {
    var type: String
    var retrievable: Bool?
    var parameters: JSONValue?
    var state: CapabilityState?
}

struct Property: Codable, Hashable, Sendable {
    var type: String
    var retrievable: Bool?
    var parameters: JSONValue?
    var state: CapabilityState?
}

struct Device: Codable, Hashable, Sendable, Identifiable {
    var id: String
    var name: String
    var type: String
    var room: String?
    var householdId: String?
    var state: String?
    var capabilities: [Capability]
    var properties: [Property]

    enum CodingKeys: String, CodingKey {
        case id, name, type, room, state, capabilities, properties
        case householdId = "household_id"
    }

    init(id: String, name: String, type: String, room: String?, householdId: String?, state: String?,
         capabilities: [Capability], properties: [Property]) {
        self.id = id; self.name = name; self.type = type; self.room = room; self.householdId = householdId
        self.state = state; self.capabilities = capabilities; self.properties = properties
    }

    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        id = try c.decode(String.self, forKey: .id)
        name = try c.decode(String.self, forKey: .name)
        type = try c.decodeIfPresent(String.self, forKey: .type) ?? "devices.types.other"
        room = try c.decodeIfPresent(String.self, forKey: .room)
        householdId = try c.decodeIfPresent(String.self, forKey: .householdId)
        state = try c.decodeIfPresent(String.self, forKey: .state)
        capabilities = try c.decodeIfPresent([Capability].self, forKey: .capabilities) ?? []
        properties = try c.decodeIfPresent([Property].self, forKey: .properties) ?? []
    }
}

// MARK: - Удобные свойства устройства

enum Cap {
    static let onOff = "devices.capabilities.on_off"
    static let range = "devices.capabilities.range"
    static let color = "devices.capabilities.color_setting"
    static let mode = "devices.capabilities.mode"
}

extension Device {
    var isLight: Bool { type == "devices.types.light" || type.hasPrefix("devices.types.light.") }
    var isOnline: Bool { state != "offline" }

    var onOffCapability: Capability? { capabilities.first { $0.type == Cap.onOff } }
    var canToggle: Bool { onOffCapability != nil }
    var isOn: Bool { onOffCapability?.state?.value?.bool ?? false }

    var brightnessCapability: Capability? {
        capabilities.first { $0.type == Cap.range && $0.parameters?["instance"]?.string == "brightness" }
    }
    var brightness: Int? {
        guard let cap = brightnessCapability, let v = cap.state?.value?.number else { return nil }
        return Int(v.rounded())
    }

    var colorCapability: Capability? { capabilities.first { $0.type == Cap.color } }
    /// "hsv" или "rgb", если лампа умеет цвет
    var colorModel: String? { colorCapability?.parameters?["color_model"]?.string }
    /// Диапазон цветовой температуры, если лампа умеет белый тёплый/холодный
    var temperatureRange: ClosedRange<Int>? {
        guard let t = colorCapability?.parameters?["temperature_k"],
              let lo = t["min"]?.number, let hi = t["max"]?.number, lo <= hi else { return nil }
        return Int(lo)...Int(hi)
    }

    /// Готовые сцены лампы («Огонь», «Ночь», «Чтение»…), если она их умеет
    var scenes: [LightScene] {
        guard case .array(let list)? = colorCapability?.parameters?["color_scene"]?["scenes"] else { return [] }
        return list.compactMap { v in
            guard let id = v["id"]?.string else { return nil }
            return LightScene(id: id, name: v["name"]?.string ?? id)
        }
    }
    /// Включённая сейчас сцена
    var currentScene: String? {
        guard let st = colorCapability?.state, st.instance == "scene" else { return nil }
        return st.value?.string
    }

    /// Значок по типу устройства и названию — ближе к тому, как его рисует Яндекс
    var symbol: String {
        let n = name.lowercased()
        if isLight {
            if n.contains("люстр") || GroupID.isGroup(id) { return "chandelier.fill" }
            if n.contains("торшер") { return "lamp.floor.fill" }
            if n.contains("лент") || type.hasSuffix(".strip") { return "light.strip.2.fill" }
            if n.contains("спот") || n.contains("точечн") { return "light.recessed.fill" }
            if n.contains("бра") || n.contains("ночник") || n.contains("лампа") || type.hasSuffix(".lamp") { return "lamp.table.fill" }
            if type.hasSuffix(".ceiling") || n.contains("потол") { return "lamp.ceiling.fill" }
            return "lightbulb.fill"
        }
        switch type {
        case let t where t.hasPrefix("devices.types.socket"): return "poweroutlet.type.f.fill"
        case let t where t.hasPrefix("devices.types.switch"): return "switch.2"
        case let t where t.hasPrefix("devices.types.thermostat.ac"): return "air.conditioner.horizontal.fill"
        case let t where t.hasPrefix("devices.types.thermostat"): return "heater.vertical.fill"
        case let t where t.hasPrefix("devices.types.media_device.tv"): return isOn ? "tv.inset.filled" : "tv.fill"
        case let t where t.hasPrefix("devices.types.media_device"): return "av.remote.fill"
        case let t where t.hasPrefix("devices.types.smart_speaker"): return "homepod.mini.fill"
        case let t where t.hasPrefix("devices.types.hub"): return "av.remote.fill"
        case let t where t.hasPrefix("devices.types.humidifier"): return "humidifier.fill"
        case let t where t.hasPrefix("devices.types.purifier"): return "air.purifier.fill"
        case let t where t.hasPrefix("devices.types.ventilation.fan"): return "fan.fill"
        case let t where t.hasPrefix("devices.types.vacuum_cleaner"): return "robotic.vacuum.fill"
        case let t where t.hasPrefix("devices.types.openable.curtain"): return "blinds.horizontal.closed"
        case let t where t.hasPrefix("devices.types.washing_machine"): return "washer.fill"
        case let t where t.hasPrefix("devices.types.dishwasher"): return "dishwasher.fill"
        case let t where t.hasPrefix("devices.types.cooking"): return "cooktop.fill"
        default: return "power"
        }
    }

    /// Подпись на плитке приложения: «Чудо · 50%», «Охлаждение · 22°»
    var tileStatus: String {
        if !isOnline { return "Не в сети" }
        if !isOn { return "Выключено" }
        if isAC { return [thermostatMode.map(ACText.modeTitle), targetTemp.map { "\($0)°" }].compactMap { $0 }.joined(separator: " · ") }
        if let sc = currentScene, let name = scenes.first(where: { $0.id == sc })?.name {
            return brightness.map { "\(name) · \($0)%" } ?? name
        }
        if let b = brightness { return "Включено · \(b)%" }
        return "Включено"
    }
}

// MARK: - Кондиционер

extension Device {
    var isAC: Bool { type.hasPrefix("devices.types.thermostat") }

    var targetTempCapability: Capability? {
        capabilities.first { $0.type == Cap.range && $0.parameters?["instance"]?.string == "temperature" }
    }
    var targetTemp: Int? { targetTempCapability?.state?.value?.number.map { Int($0.rounded()) } }
    var targetTempRange: ClosedRange<Int> {
        guard let r = targetTempCapability?.parameters?["range"], let lo = r["min"]?.number, let hi = r["max"]?.number, lo <= hi
        else { return 16...30 }
        return Int(lo)...Int(hi)
    }

    private func modeCapability(_ instance: String) -> Capability? {
        capabilities.first { $0.type == Cap.mode && $0.parameters?["instance"]?.string == instance }
    }
    func modes(_ instance: String) -> [String] {
        guard case .array(let list)? = modeCapability(instance)?.parameters?["modes"] else { return [] }
        return list.compactMap { $0["value"]?.string }
    }
    func mode(_ instance: String) -> String? { modeCapability(instance)?.state?.value?.string }
    var thermostatMode: String? { mode("thermostat") }
    var fanSpeed: String? { mode("fan_speed") }
}

/// Подписи и иконки режимов кондиционера
enum ACText {
    static func modeTitle(_ m: String) -> String {
        ["cool": "Охлаждение", "heat": "Обогрев", "auto": "Авто", "dry": "Осушение", "fan_only": "Вентилятор",
         "eco": "Эко"][m] ?? m
    }
    /// Короткая подпись для кнопки режима
    static func modeShort(_ m: String) -> String {
        ["cool": "Холод", "heat": "Тепло", "auto": "Авто", "dry": "Сушка", "fan_only": "Обдув", "eco": "Эко"][m] ?? m
    }
    static func modeSymbol(_ m: String) -> String {
        ["cool": "snowflake", "heat": "sun.max.fill", "auto": "arrow.triangle.2.circlepath", "dry": "drop.fill",
         "fan_only": "fan.fill", "eco": "leaf.fill"][m] ?? "circle"
    }
    static func fanTitle(_ f: String) -> String {
        ["auto": "Авто", "quiet": "Тихо", "min": "Мин", "low": "Низк", "normal": "Норм", "medium": "Сред",
         "high": "Выс", "max": "Макс", "turbo": "Турбо"][f] ?? f
    }
    /// порядок скоростей от тихой к быстрой
    static let fanOrder = ["auto", "quiet", "min", "low", "normal", "medium", "high", "max", "turbo"]
}

// MARK: - Датчики

struct SensorReading: Hashable, Sendable, Identifiable {
    var id: String
    var deviceName: String
    var roomName: String?
    var instance: String
    var value: Double

    var symbol: String {
        switch instance {
        case "temperature": return "thermometer.medium"
        case "humidity": return "humidity"
        case "co2_level": return "carbon.dioxide.cloud"
        case "pressure": return "gauge.with.dots.needle.33percent"
        case "illumination": return "sun.max"
        case "battery_level": return "battery.75percent"
        case "power": return "bolt"
        default: return "sensor"
        }
    }

    var formatted: String {
        switch instance {
        case "temperature": return String(format: "%.1f°", value)
        case "humidity", "battery_level", "water_level": return "\(Int(value.rounded()))%"
        case "co2_level": return "\(Int(value.rounded())) ppm"
        case "pressure": return "\(Int(value.rounded())) мм"
        case "illumination": return "\(Int(value.rounded())) лк"
        case "power": return String(format: "%.0f Вт", value)
        case "voltage": return String(format: "%.0f В", value)
        case "amperage": return String(format: "%.1f А", value)
        default: return String(format: "%.1f", value)
        }
    }

    /// Чем меньше, тем важнее для показа в виджете
    var priority: Int {
        ["temperature": 0, "humidity": 1, "co2_level": 2, "pressure": 3, "illumination": 4][instance] ?? 9
    }
}

/// Группы («Люстра» из нескольких ламп) показываем одной плиткой, как в приложении Яндекса
enum GroupID {
    static let prefix = "group:"
    static func isGroup(_ id: String) -> Bool { id.hasPrefix(prefix) }
    static func raw(_ id: String) -> String { String(id.dropFirst(prefix.count)) }
}

extension UserInfo {
    /// Заменяет лампы, входящие в группу, одной «виртуальной» плиткой группы
    func mergingGroups() -> UserInfo {
        var copy = self
        var members = Set<String>()
        var virtual: [(index: Int, device: Device)] = []
        for g in groups ?? [] {
            guard let ids = g.devices, !ids.isEmpty, let caps = g.capabilities, !caps.isEmpty,
                  let first = devices.firstIndex(where: { ids.contains($0.id) }) else { continue }
            members.formUnion(ids)
            let d = devices[first]
            // группа сообщает свой формат цвета (бывает hsv), но Яндекс проверяет команду по лампам
            // (у них rgb) — берём параметры цвета у ламп, иначе цветные команды отклоняются
            var groupCaps = caps
            if let ci = groupCaps.firstIndex(where: { $0.type == Cap.color }),
               let memberColor = devices.first(where: { ids.contains($0.id) })?.colorCapability?.parameters {
                groupCaps[ci].parameters = memberColor
            }
            virtual.append((first, Device(id: GroupID.prefix + g.id, name: g.name, type: g.type ?? d.type, room: d.room,
                                         householdId: d.householdId, state: g.state ?? "online",
                                         capabilities: groupCaps, properties: [])))
        }
        guard !virtual.isEmpty else { return self }
        var result: [Device] = []
        for (i, d) in devices.enumerated() {
            result.append(contentsOf: virtual.filter { $0.index == i }.map(\.device))
            if !members.contains(d.id) { result.append(d) }
        }
        copy.devices = result
        return copy
    }

    func roomName(_ id: String?) -> String? {
        guard let id else { return nil }
        return rooms.first { $0.id == id }?.name
    }

    var controllable: [Device] { devices.filter(\.canToggle) }
    var lights: [Device] { devices.filter { $0.isLight && $0.canToggle } }

    var sensors: [SensorReading] {
        devices.flatMap { d -> [SensorReading] in
            d.properties.compactMap { p in
                guard p.type == "devices.properties.float",
                      let inst = p.parameters?["instance"]?.string ?? p.state?.instance,
                      let v = p.state?.value?.number else { return nil }
                return SensorReading(id: "\(d.id)|\(inst)", deviceName: d.name,
                                     roomName: roomName(d.room), instance: inst, value: v)
            }
        }
        .sorted { ($0.priority, $0.roomName ?? "") < ($1.priority, $1.roomName ?? "") }
    }

    /// Комнаты в порядке Яндекса + «Без комнаты» для устройств без комнаты
    /// Комнаты в постоянном порядке. Яндекс отдаёт их каждый раз по-разному, и комнаты прыгали.
    /// Порядок запоминается один раз (сначала комнаты с бо́льшим числом устройств), новые — в конец.
    var orderedRooms: [Room] {
        var order = SharedStore.roomOrder
        let known = Set(order)
        let fresh = rooms.filter { !known.contains($0.id) }
            .sorted { a, b in
                let ca = devices.filter { $0.room == a.id }.count, cb = devices.filter { $0.room == b.id }.count
                return ca != cb ? ca > cb : a.name < b.name
            }
        if !fresh.isEmpty {
            order += fresh.map(\.id)
            SharedStore.roomOrder = order
        }
        let pos = Dictionary(order.enumerated().map { ($1, $0) }, uniquingKeysWith: { a, _ in a })
        return rooms.sorted { (pos[$0.id] ?? .max) < (pos[$1.id] ?? .max) }
    }

    func devicesByRoom(_ filter: (Device) -> Bool) -> [(title: String, devices: [Device])] {
        var result: [(String, [Device])] = []
        for room in orderedRooms {
            let ds = SharedStore.sorted(devices.filter { $0.room == room.id && filter($0) })
            if !ds.isEmpty { result.append((room.name, ds)) }
        }
        let roomIDs = Set(rooms.map(\.id))
        let orphan = devices.filter { d in (d.room.map { !roomIDs.contains($0) } ?? true) && filter(d) }
        if !orphan.isEmpty { result.append(("Без комнаты", orphan)) }
        return result
    }

    /// Применить новое состояние к умению устройства локально (оптимистичное обновление)
    mutating func apply(deviceID: String, type: String, instance: String, value: JSONValue) {
        guard let di = devices.firstIndex(where: { $0.id == deviceID }) else { return }
        if type == Cap.color {
            // у color_setting один state: последний выбранный режим
            if let ci = devices[di].capabilities.firstIndex(where: { $0.type == type }) {
                devices[di].capabilities[ci].state = CapabilityState(instance: instance, value: value)
            }
            return
        }
        if let ci = devices[di].capabilities.firstIndex(where: {
            $0.type == type && ($0.state?.instance == instance || $0.parameters?["instance"]?.string == instance || type == Cap.onOff)
        }) {
            devices[di].capabilities[ci].state = CapabilityState(instance: instance, value: value)
        }
    }
}
