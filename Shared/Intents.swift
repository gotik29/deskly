import AppIntents
import Foundation

// MARK: - Действия для кнопок виджета (и для приложения «Быстрые команды»)

struct ToggleDeviceIntent: AppIntent {
    static let title: LocalizedStringResource = "Включить или выключить устройство"
    static let isDiscoverable = false

    @Parameter(title: "Устройство") var deviceID: String
    @Parameter(title: "Включить") var turnOn: Bool

    init() {}
    init(deviceID: String, turnOn: Bool) {
        self.deviceID = deviceID
        self.turnOn = turnOn
    }

    func perform() async throws -> some IntentResult {
        try await HomeActions.setOn(deviceID, turnOn)
        return .result()
    }
}

struct SetBrightnessIntent: AppIntent {
    static let title: LocalizedStringResource = "Яркость лампы"
    static let isDiscoverable = false

    @Parameter(title: "Устройство") var deviceID: String
    @Parameter(title: "Яркость, %") var brightness: Int

    init() {}
    init(deviceID: String, brightness: Int) {
        self.deviceID = deviceID
        self.brightness = brightness
    }

    func perform() async throws -> some IntentResult {
        // уже горит — без лишнего «включись» (лампы по Matter от пачек команд теряют связь)
        let isOn = SharedStore.loadSnapshot()?.devices.first { $0.id == deviceID }?.isOn ?? false
        try await HomeActions.send([(deviceID, isOn ? [.brightness(brightness)] : [.onOff(true), .brightness(brightness)])])
        return .result()
    }
}

struct SwitchManyIntent: AppIntent {
    static let title: LocalizedStringResource = "Выключить или включить несколько устройств"
    static let isDiscoverable = false

    @Parameter(title: "Устройства") var deviceIDs: [String]
    @Parameter(title: "Включить") var turnOn: Bool

    init() {}
    init(deviceIDs: [String], turnOn: Bool) {
        self.deviceIDs = deviceIDs
        self.turnOn = turnOn
    }

    func perform() async throws -> some IntentResult {
        try await HomeActions.setOn(deviceIDs, turnOn)
        return .result()
    }
}

/// Цвет для нескольких ламп: белый по температуре (kelvin > 0) или цвет по оттенку (hue 0…359)
struct SetLightColorIntent: AppIntent {
    static let title: LocalizedStringResource = "Цвет ламп"
    static let isDiscoverable = false

    @Parameter(title: "Лампы") var deviceIDs: [String]
    @Parameter(title: "Температура, K") var kelvin: Int
    @Parameter(title: "Оттенок") var hue: Int

    init() {}
    init(deviceIDs: [String], kelvin: Int = 0, hue: Int = -1) {
        self.deviceIDs = deviceIDs
        self.kelvin = kelvin
        self.hue = hue
    }

    func perform() async throws -> some IntentResult {
        let info = SharedStore.loadSnapshot()
        var commands: [(deviceID: String, actions: [YandexAPI.Action])] = []
        for id in deviceIDs {
            let d = info?.devices.first { $0.id == id }
            var actions: [YandexAPI.Action] = d?.isOn == true ? [] : [.onOff(true)]
            if kelvin > 0 {
                let r = d?.temperatureRange ?? 2700...6500
                actions.append(.temperature(min(max(kelvin, r.lowerBound), r.upperBound)))
            } else if hue >= 0 {
                if d?.colorModel == "rgb" { actions.append(.rgb(Self.rgb(hue: hue))) }
                else { actions.append(.hsv(h: hue, s: 100, v: 100)) }
            }
            commands.append((id, actions))
        }
        try await HomeActions.send(commands)
        return .result()
    }

    static func rgb(hue: Int) -> Int {
        let h = Double(hue % 360) / 60, x = 1 - abs(h.truncatingRemainder(dividingBy: 2) - 1)
        let (r, g, b): (Double, Double, Double) = switch Int(h) {
            case 0: (1, x, 0); case 1: (x, 1, 0); case 2: (0, 1, x)
            case 3: (0, x, 1); case 4: (x, 0, 1); default: (1, 0, x)
        }
        return (Int(r * 255) << 16) | (Int(g * 255) << 8) | Int(b * 255)
    }
}

/// «Один цвет» из виджета: весь включённый свет — любимым цветом номер N
struct ApplyColorToAllIntent: AppIntent {
    static let title: LocalizedStringResource = "Один цвет для всего света"
    static let isDiscoverable = false

    @Parameter(title: "Номер цвета") var index: Int

    init() {}
    init(index: Int) { self.index = index }

    func perform() async throws -> some IntentResult {
        let favs = SharedStore.favoriteColors
        guard favs.indices.contains(index) else { return .result() }
        let fav = favs[index]
        // приложение запущено (сверяется с лампой раз в 10 с) — пусть красит оно: и лампы Яндекса, и подсветку
        let appAlive = SharedStore.barState.map { Date().timeIntervalSince($0.date) < 30 } ?? false
        SharedStore.pendingColor = fav
        if appAlive { ColorSignal.post(); return .result() }
        // приложение не запущено — красим лампы Яндекса сами
        let lights = (SharedStore.loadSnapshot()?.lights ?? [])
            .filter { $0.isOn && $0.isOnline && !$0.isMonitorBar && SharedStore.inOneColor($0.id) }
        var commands: [(deviceID: String, actions: [YandexAPI.Action])] = []
        for d in lights {
            if let k = fav.kelvin, let r = d.temperatureRange { commands.append((d.id, [.temperature(min(max(k, r.lowerBound), r.upperBound))])) }
            else if let rgb = fav.rgb, d.colorModel != nil { commands.append((d.id, [.rgb(rgb)])) }
        }
        if !commands.isEmpty { try await HomeActions.send(commands) }
        return .result()
    }
}

struct RunScenarioIntent: AppIntent {
    static let title: LocalizedStringResource = "Запустить сценарий"
    static let isDiscoverable = false

    @Parameter(title: "Сценарий") var scenarioID: String

    init() {}
    init(scenarioID: String) { self.scenarioID = scenarioID }

    func perform() async throws -> some IntentResult {
        try await HomeActions.runScenario(scenarioID)
        return .result()
    }
}

// MARK: - Выбор комнаты и устройств в настройках виджета

struct RoomEntity: AppEntity {
    let id: String
    let name: String

    static let typeDisplayRepresentation: TypeDisplayRepresentation = "Комната"
    var displayRepresentation: DisplayRepresentation { DisplayRepresentation(title: "\(name)") }
    static let defaultQuery = RoomQuery()
}

struct RoomQuery: EntityQuery {
    func entities(for identifiers: [String]) async throws -> [RoomEntity] {
        try await suggestedEntities().filter { identifiers.contains($0.id) }
    }

    func suggestedEntities() async throws -> [RoomEntity] {
        let info = await SharedStore.fetch(maxAge: 300).info
        return (info?.orderedRooms ?? []).map { RoomEntity(id: $0.id, name: $0.name) }
    }
}

struct DeviceEntity: AppEntity {
    let id: String
    let name: String
    let room: String?

    static let typeDisplayRepresentation: TypeDisplayRepresentation = "Устройство"
    var displayRepresentation: DisplayRepresentation {
        DisplayRepresentation(title: "\(name)", subtitle: room.map { "\($0)" })
    }
    static let defaultQuery = DeviceQuery()
}

struct DeviceQuery: EntityQuery {
    func entities(for identifiers: [String]) async throws -> [DeviceEntity] {
        let all = try await suggestedEntities()
        // сохраняем порядок, в котором пользователь выбрал устройства
        return identifiers.compactMap { id in all.first { $0.id == id } }
    }

    func suggestedEntities() async throws -> [DeviceEntity] {
        guard let info = await SharedStore.fetch(maxAge: 300).info else { return [] }
        return info.controllable
            .sorted { ($0.isLight ? 0 : 1, info.roomName($0.room) ?? "", $0.name) < ($1.isLight ? 0 : 1, info.roomName($1.room) ?? "", $1.name) }
            .map { DeviceEntity(id: $0.id, name: $0.name, room: info.roomName($0.room)) }
    }
}

struct HomeWidgetConfig: WidgetConfigurationIntent {
    static let title: LocalizedStringResource = "Свет и устройства"
    static let description = IntentDescription("Какие устройства показывать в виджете.")

    @Parameter(title: "Комната", description: "Пусто — все комнаты")
    var room: RoomEntity?

    @Parameter(title: "Устройства", description: "Если выбрать — покажутся только они, в этом порядке")
    var devices: [DeviceEntity]?

    @Parameter(title: "Только свет", default: true)
    var lightsOnly: Bool

    @Parameter(title: "Показывать датчики", default: true)
    var showSensors: Bool

    @Parameter(title: "Показывать сценарии", default: true)
    var showScenarios: Bool

    @Parameter(title: "Показывать домашний ПК", default: true)
    var showPC: Bool

    init() {}
}
