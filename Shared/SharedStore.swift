import SwiftUI
import AppKit
import Foundation
#if canImport(WidgetKit)
import WidgetKit
#endif

/// Общие данные приложения и виджета (App Group).
enum SharedStore {
    static let groupID: String =
        (Bundle.main.object(forInfoDictionaryKey: "AppGroupID") as? String) ?? "yandexhome"

    /// Имя приложения
    static var appTitle: String { "Deskly" }

    /// Общие настройки приложения и виджета. Во время отрисовки превью (--render-widget) они
    /// только читаются: переключатели и поля при отрисовке «записывали» значения и стирали
    /// настоящие настройки (любимые цвета, «Вместе с ПК»).
    /// Один экземпляр на всё приложение (раньше создавался на каждое чтение — сотни за перерисовку)
    static let defaults: UserDefaults = GuardedDefaults(suiteName: groupID) ?? .standard

    private enum Key {
        static let token = "oauthToken"
        static let snapshot = "snapshot"
        static let snapshotDate = "snapshotDate"
        static let pending = "pending"
    }

    // MARK: Токен

    /// Пользователь пропустил подключение Яндекса (у него нет Умного дома) — не показывать экран ключа
    static var skipYandex: Bool {
        get { defaults.bool(forKey: "skipYandex") }
        set { defaults.set(newValue, forKey: "skipYandex") }
    }

    static var token: String? {
        get {
            let t = defaults.string(forKey: Key.token)?.trimmingCharacters(in: .whitespacesAndNewlines)
            return (t?.isEmpty ?? true) ? nil : t
        }
        set { defaults.set(newValue, forKey: Key.token) }
    }

    static var api: YandexAPI? { token.map(YandexAPI.init(token:)) }

    // MARK: Устройства, выбранные для виджета в приложении

    /// Пусто — виджет берёт устройства из своих настроек (комната, «только свет»)
    static var widgetDeviceIDs: [String] {
        get { defaults.stringArray(forKey: "widgetDeviceIDs") ?? [] }
        set { defaults.set(newValue, forKey: "widgetDeviceIDs"); reloadWidgets() }
    }

    /// Домашний ПК для включения по сети (пусто — раздел «Компьютер» скрыт)
    static var pcConfig: PCConfig {
        get { defaults.data(forKey: "pcConfig").flatMap { try? JSONDecoder().decode(PCConfig.self, from: $0) } ?? PCConfig() }
        set {
            guard newValue != pcConfig else { return }
            defaults.set(try? JSONEncoder().encode(newValue), forKey: "pcConfig"); reloadWidgets()
        }
    }

    /// Шесть любимых цветов для быстрого выбора (меняются в настройках или правым кликом)
    static var favoriteColors: [FavoriteColor] {
        get {
            let list = defaults.data(forKey: "favoriteColors").flatMap { try? JSONDecoder().decode([FavoriteColor].self, from: $0) } ?? []
            return list.isEmpty ? FavoriteColor.defaults : Array(list.prefix(6))
        }
        set { defaults.set(try? JSONEncoder().encode(Array(newValue.prefix(6))), forKey: "favoriteColors"); reloadWidgets() }
    }

    /// Постоянный порядок комнат (id)
    static var roomOrder: [String] {
        get { defaults.stringArray(forKey: "roomOrder") ?? [] }
        set { defaults.set(newValue, forKey: "roomOrder") }
    }

    /// Какие лампы красит «Один цвет» (пусто — все лампы)
    static var oneColorDeviceIDs: [String] {
        get { defaults.stringArray(forKey: "oneColorDeviceIDs") ?? [] }
        set { defaults.set(newValue, forKey: "oneColorDeviceIDs") }
    }
    /// Красит ли «Один цвет» заднюю подсветку лампы на мониторе
    static var oneColorBacklight: Bool {
        get { defaults.object(forKey: "oneColorBacklight") as? Bool ?? true }
        set { defaults.set(newValue, forKey: "oneColorBacklight") }
    }
    /// Входит ли лампа в «Один цвет»
    static func inOneColor(_ id: String) -> Bool {
        let ids = oneColorDeviceIDs
        return ids.isEmpty || ids.contains(id)
    }

    /// Цвет, который виджет попросил применить ко всему свету
    static var pendingColor: FavoriteColor? {
        get { defaults.data(forKey: "pendingColor").flatMap { try? JSONDecoder().decode(FavoriteColor.self, from: $0) } }
        set { defaults.set(newValue.flatMap { try? JSONEncoder().encode($0) }, forKey: "pendingColor") }
    }

    /// С какого экрана брать цвета для задней подсветки (0 — сам выберет внешний)
    static var screenSyncDisplay: UInt32 {
        get { UInt32(defaults.integer(forKey: "screenSyncDisplay")) }
        set { defaults.set(Int(newValue), forKey: "screenSyncDisplay") }
    }


    /// Какое устройство Яндекса — это лампа Yeelight с задней подсветкой (nil — угадать по названию)
    static var barDeviceID: String? {
        get { defaults.string(forKey: "barDeviceID").flatMap { $0.isEmpty ? nil : $0 } }
        set { defaults.set(newValue ?? "", forKey: "barDeviceID"); reloadWidgets() }
    }

    // MARK: Имена, избранное и порядок устройств

    /// Короткие имена для виджета: «Лампа на монитор» → «Монитор»
    static var aliases: [String: String] {
        get { defaults.dictionary(forKey: "aliases") as? [String: String] ?? [:] }
        set { defaults.set(newValue, forKey: "aliases"); reloadWidgets() }
    }
    static func shortName(_ d: Device) -> String {
        let a = aliases[d.id]?.trimmingCharacters(in: .whitespaces) ?? ""
        return a.isEmpty ? d.name : a
    }

    /// Избранные устройства — сверху в приложении и первыми в виджете
    static var favorites: [String] {
        get { defaults.stringArray(forKey: "favorites") ?? [] }
        set { defaults.set(newValue, forKey: "favorites"); reloadWidgets() }
    }

    /// Свой порядок устройств (внутри комнаты); кого нет в списке — в порядке Яндекса
    static var deviceOrder: [String] {
        get { defaults.stringArray(forKey: "deviceOrder") ?? [] }
        set { defaults.set(newValue, forKey: "deviceOrder"); reloadWidgets() }
    }

    static func sorted(_ list: [Device]) -> [Device] {
        let fav = Set(favorites)
        let order = Dictionary(deviceOrder.enumerated().map { ($1, $0) }, uniquingKeysWith: { a, _ in a })
        return list.enumerated().sorted { a, b in
            let fa = fav.contains(a.element.id), fb = fav.contains(b.element.id)
            if fa != fb { return fa }
            let oa = order[a.element.id] ?? 10_000 + a.offset, ob = order[b.element.id] ?? 10_000 + b.offset
            return oa < ob
        }.map(\.element)
    }

    /// Сдвинуть устройство на место выше/ниже среди соседей по комнате
    static func move(_ id: String, by step: Int, among ids: [String]) {
        var list = ids
        guard let i = list.firstIndex(of: id) else { return }
        let j = min(max(0, i + step), list.count - 1)
        guard i != j else { return }
        list.swapAt(i, j)
        var order = deviceOrder.filter { !list.contains($0) }
        order.append(contentsOf: list)
        deviceOrder = order
    }

    // MARK: Лампа на монитор (передняя и задняя части — по домашней сети)

    struct BarState: Codable, Equatable {
        var mainOn: Bool
        var bright: Int
        var bgOn: Bool
        var bgBright: Int
        var bgRGB: Int
        var bgCT: Int
        var bgColorMode: Bool
        var date: Date
    }

    static var barState: BarState? {
        get { defaults.data(forKey: "barState").flatMap { try? JSONDecoder().decode(BarState.self, from: $0) } }
        set {
            let old = barState
            defaults.set(newValue.flatMap { try? JSONEncoder().encode($0) }, forKey: "barState")
            // виджет перерисовываем, только если свет поменялся (а не одна дата)
            var a = old; a?.date = .distantPast
            var b = newValue; b?.date = .distantPast
            if a != b { reloadWidgets() }
        }
    }

    // MARK: Группа «Вместе с ПК»

    /// Устройства, которые включаются, когда включается ПК
    static var pcLinkedDeviceIDs: [String] {
        get { defaults.stringArray(forKey: "pcLinkedDeviceIDs") ?? [] }
        set { defaults.set(newValue, forKey: "pcLinkedDeviceIDs") }
    }
    /// Выключать их, когда ПК выключится
    static var pcLinkedTurnOff: Bool {
        get { defaults.bool(forKey: "pcLinkedTurnOff") }
        set { defaults.set(newValue, forKey: "pcLinkedTurnOff") }
    }

    // MARK: Кэш последнего состояния дома

    static func loadSnapshot() -> UserInfo? {
        guard let data = defaults.data(forKey: Key.snapshot),
              var info = try? JSONDecoder().decode(UserInfo.self, from: data) else { return nil }
        applyPending(to: &info)
        return info
    }

    static var snapshotDate: Date? { defaults.object(forKey: Key.snapshotDate) as? Date }

    static func saveSnapshot(_ info: UserInfo) {
        guard let data = try? JSONEncoder().encode(info) else { return }
        defaults.set(data, forKey: Key.snapshot)
        defaults.set(Date(), forKey: Key.snapshotDate)
    }

    /// Свежие данные из облака или кэш, если запрос не удался
    static func fetch(maxAge: TimeInterval = 0) async -> (info: UserInfo?, error: String?) {
        if maxAge > 0, let date = snapshotDate, Date().timeIntervalSince(date) < maxAge, let cached = loadSnapshot() {
            return (cached, nil)
        }
        // Умный дом выключен в настройках — виджет в облако не ходит
        if skipYandex { return (nil, nil) }
        guard let api else { return (loadSnapshot(), "Нет ключа Яндекса — откройте приложение \(appTitle)") }
        do {
            var info = try await api.userInfo()
            saveSnapshot(info)
            applyPending(to: &info)
            return (info, nil)
        } catch {
            return (loadSnapshot(), error.localizedDescription)
        }
    }

    // MARK: Недавние команды
    // Облако Яндекса может пару секунд отдавать старое состояние после команды —
    // держим отправленное значение 20 секунд, чтобы кнопка не «прыгала» обратно.

    private struct Pending: Codable {
        var deviceID: String
        var type: String
        var instance: String
        var value: JSONValue
        var at: Date
    }

    private static func loadPending() -> [Pending] {
        guard let data = defaults.data(forKey: Key.pending),
              let list = try? JSONDecoder().decode([Pending].self, from: data) else { return [] }
        return list.filter { Date().timeIntervalSince($0.at) < 20 }
    }

    private static func applyPending(to info: inout UserInfo) {
        for p in loadPending() {
            info.apply(deviceID: p.deviceID, type: p.type, instance: p.instance, value: p.value)
        }
    }

    static func remember(deviceID: String, action: YandexAPI.Action) {
        var list = loadPending().filter {
            !($0.deviceID == deviceID && $0.type == action.type && ($0.instance == action.state.instance || action.type == Cap.color))
        }
        list.append(Pending(deviceID: deviceID, type: action.type, instance: action.state.instance,
                            value: action.state.value, at: Date()))
        defaults.set(try? JSONEncoder().encode(list), forKey: Key.pending)

        // и сразу в кэш, чтобы виджет перерисовался с новым состоянием
        if let data = defaults.data(forKey: Key.snapshot),
           var info = try? JSONDecoder().decode(UserInfo.self, from: data) {
            info.apply(deviceID: deviceID, type: action.type, instance: action.state.instance, value: action.state.value)
            if let encoded = try? JSONEncoder().encode(info) { defaults.set(encoded, forKey: Key.snapshot) }
        }
    }

    // MARK: Домашний ПК (состояние пишет приложение, читает виджет)

    static var pcStatus: PCStatus? {
        get {
            guard let raw = defaults.string(forKey: "pcStatus"),
                  let at = defaults.object(forKey: "pcStatusDate") as? Date,
                  Date().timeIntervalSince(at) < 180 else { return nil }
            return PCStatus(rawValue: raw)
        }
        set {
            defaults.set(newValue?.rawValue, forKey: "pcStatus")
            defaults.set(Date(), forKey: "pcStatusDate")
        }
    }

    static func reloadWidgets() {
        #if canImport(WidgetKit)
        WidgetCenter.shared.reloadAllTimelines()
        #endif
    }
}

enum PCStatus: String, Sendable {
    case on, off, away, waking, unknown
    var title: String {
        switch self {
        case .on: return "Включён"
        case .off: return "Выключен"
        case .away: return "Не дома"
        case .waking: return "Включается…"
        case .unknown: return "Нет данных"
        }
    }
}

/// Команды, общие для приложения, виджета и «Быстрых команд».
enum HomeActions {
    static func send(_ commands: [(deviceID: String, actions: [YandexAPI.Action])]) async throws {
        guard let api = SharedStore.api else { throw YandexAPI.APIError.unauthorized }
        for c in commands { for a in c.actions { SharedStore.remember(deviceID: c.deviceID, action: a) } }
        try await api.perform(commands)
    }

    static func setOn(_ deviceID: String, _ on: Bool) async throws {
        try await setOn([deviceID], on)
    }

    static func setOn(_ deviceIDs: [String], _ on: Bool) async throws {
        guard !deviceIDs.isEmpty else { return }
        // у лампы на монитор Яндекс включает и выключает только переднюю часть — заднюю сами, по сети
        let devices = SharedStore.loadSnapshot()?.devices ?? []
        var yandexIDs = deviceIDs
        if let bar = devices.first(where: { deviceIDs.contains($0.id) && $0.isMonitorBar }) {
            // приложение раз в 10 с сверяется с лампой по сети и обновляет дату: свежая — значит,
            // оно запущено и лампу видит. Тогда обе части выключит оно, без облака Яндекса/Xiaomi,
            // которое то и дело отвечает «устройство не в сети» или не отвечает вовсе
            let appSeesBar = SharedStore.barState.map { Date().timeIntervalSince($0.date) < 30 } ?? false
            // виджет сразу рисует новое состояние, не дожидаясь лампы
            var st = SharedStore.barState ?? .init(mainOn: on, bright: 100, bgOn: on, bgBright: 100,
                                                    bgRGB: 0xFFFFFF, bgCT: 4000, bgColorMode: true, date: .now)
            st.mainOn = on; st.bgOn = on; st.date = .now
            SharedStore.barState = st
            BarSignal.post(on)                    // приложение выключит обе части по сети
            if appSeesBar {
                yandexIDs.removeAll { $0 == bar.id }
            } else {
                await YeelightLAN.setBackPower(on)    // приложение не отвечает — пробуем сами и через Яндекс
            }
        }
        guard !yandexIDs.isEmpty else { return }
        try await send(yandexIDs.map { ($0, [YandexAPI.Action.onOff(on)]) })
    }

    static func runScenario(_ id: String) async throws {
        guard let api = SharedStore.api else { throw YandexAPI.APIError.unauthorized }
        try await api.runScenario(id)
    }
}


/// Настройки домашнего ПК
struct PCConfig: Codable, Equatable {
    var name = "Домашний ПК"
    /// MAC-адрес сетевой карты ПК — для Wake-on-LAN
    var mac = ""
    /// IP-адрес ПК в домашней сети — проверка (порт 3389) и сигнал через VPN
    var ip = ""
    /// Необязательно: адрес дома в интернете (DDNS) — сигнал через проброс порта
    var ddnsHost = ""
    /// Необязательно: название VPN в Tunnelblick — подключается, если Mac не дома
    var vpnName = ""
    /// Необязательно: свой .rdp-файл; иначе создаётся по IP
    var rdpFile = ""
    var wolPort = 9
    /// MAC домашнего роутера — запоминается сам, когда ПК отвечает напрямую
    var homeRouterMAC = ""

    var isSet: Bool { PCConfig.macBytes(mac) != nil && !ip.isEmpty }

    /// «AA:BB:CC:DD:EE:FF», «AA-BB-…», «AABB.CCDD.EEFF», «aabbccddeeff» → 6 байт; иначе nil
    static func macBytes(_ text: String) -> [UInt8]? {
        let hex = text.filter(\.isHexDigit)
        guard hex.count == 12, text.allSatisfy({ $0.isHexDigit || ":-. ".contains($0) }) else { return nil }
        var out: [UInt8] = []
        var i = hex.startIndex
        while i < hex.endIndex {
            let j = hex.index(i, offsetBy: 2)
            guard let b = UInt8(hex[i..<j], radix: 16) else { return nil }
            out.append(b); i = j
        }
        return out
    }
}


/// Любимый цвет: белый с температурой (кельвины) или цвет (RGB)
struct FavoriteColor: Codable, Hashable {
    var kelvin: Int?
    var rgb: Int?

    /// Стандартный набор: фиолетовый, синий, коралловый, розовый
    static let defaults: [FavoriteColor] = [
        .init(rgb: 0x8B5CF6), .init(rgb: 0x2F7BFF), .init(rgb: 0xFF6B4A), .init(rgb: 0xFF4FA3),
    ]

    var color: Color {
        if let k = kelvin {
            let t = min(max(Double(k - 2700) / 3800, 0), 1)
            return Color(red: 1.0 - 0.18 * t, green: 0.78 + 0.14 * t, blue: 0.52 + 0.48 * t)
        }
        let i = rgb ?? 0xFFFFFF
        return Color(red: Double((i >> 16) & 255) / 255, green: Double((i >> 8) & 255) / 255, blue: Double(i & 255) / 255)
    }
    var name: String { kelvin.map { "Белый \($0) K" } ?? String(format: "#%06X", rgb ?? 0) }

    static func fromHue(_ h: Int) -> FavoriteColor {
        let c = NSColor(hue: CGFloat(h) / 360, saturation: 0.9, brightness: 1, alpha: 1).usingColorSpace(.sRGB)!
        return .init(rgb: (Int(c.redComponent * 255) << 16) | (Int(c.greenComponent * 255) << 8) | Int(c.blueComponent * 255))
    }
    static func from(_ color: Color) -> FavoriteColor {
        let c = NSColor(color).usingColorSpace(.sRGB) ?? .white
        return .init(rgb: (Int((c.redComponent * 255).rounded()) << 16) | (Int((c.greenComponent * 255).rounded()) << 8) | Int((c.blueComponent * 255).rounded()))
    }
}


/// UserDefaults, который не пишет, пока рисуется превью
final class GuardedDefaults: UserDefaults {
    override func set(_ value: Any?, forKey defaultName: String) {
        guard !widgetPreviewRender else { return }
        super.set(value, forKey: defaultName)
    }
    override func set(_ value: Bool, forKey defaultName: String) {
        guard !widgetPreviewRender else { return }
        super.set(value, forKey: defaultName)
    }
    override func set(_ value: Int, forKey defaultName: String) {
        guard !widgetPreviewRender else { return }
        super.set(value, forKey: defaultName)
    }
    override func set(_ value: Double, forKey defaultName: String) {
        guard !widgetPreviewRender else { return }
        super.set(value, forKey: defaultName)
    }
    override func removeObject(forKey defaultName: String) {
        guard !widgetPreviewRender else { return }
        super.removeObject(forKey: defaultName)
    }
}
