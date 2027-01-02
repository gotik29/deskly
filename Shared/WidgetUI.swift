// Вид виджета «Мой дом» в духе системных виджетов Apple («Погода», «Аккумуляторы»):
// стекло без плиток, шапка с крупной температурой, устройства — кольца с иконкой.
// Лежит в Shared, чтобы приложение могло нарисовать превью (--render-widget).
import AppIntents
import SwiftUI
import WidgetKit

/// true — рисуем превью в картинку (ссылки там не отображаются)
nonisolated(unsafe) var widgetPreviewRender = false

// MARK: - Данные

struct DeviceTile: Hashable, Identifiable {
    var id: String
    var name: String
    var symbol: String
    var isOn: Bool
    var isLight: Bool
    var brightness: Int?
    var online: Bool
    var tint: Color = Color(red: 1.0, green: 0.78, blue: 0.0)
    var status: String = ""
    var hasColor = false
    var kelvin: Int? = nil
    var hue: Int? = nil
    var glow: Color = .yellow
    /// Цвета включённой сцены лампы («Чудо», «Огонь»…) — кольцо переливается ими
    var sceneColors: [Color] = []
    /// Картинка устройства, как в приложении Яндекса
    var imageName: String? = nil
    var isAC = false
    var targetTemp: Int? = nil
    /// Лампа на монитор: кольцо из двух половин — слева передняя часть (белая), справа задняя (её цвет)
    var bar: BarRing? = nil
}

struct BarRing: Hashable {
    var front: Double      // 0…1, 0 — выключена
    var back: Double
    var backColor: Color
}

extension DeviceTile {
    /// У лампы на монитор подставляем состояние обеих частей, которое приложение читает по сети
    func withBar(_ d: Device) -> DeviceTile {
        guard d.isMonitorBar else { return self }
        var t = self
        let st = SharedStore.barState.flatMap { Date().timeIntervalSince($0.date) < 20 * 60 ? $0 : nil }
        let frontOn = st?.mainOn ?? d.isOn
        let front = frontOn ? Double(st?.bright ?? d.brightness ?? 100) / 100 : 0
        let backOn = st?.bgOn ?? false
        let back = backOn ? Double(st?.bgBright ?? 100) / 100 : 0
        var color = Color.white
        if let st {
            color = st.bgColorMode
                ? Color(red: Double((st.bgRGB >> 16) & 0xFF) / 255, green: Double((st.bgRGB >> 8) & 0xFF) / 255,
                        blue: Double(st.bgRGB & 0xFF) / 255)
                : Color(red: 1, green: st.bgCT < 3500 ? 0.8 : 0.93, blue: st.bgCT < 3500 ? 0.55 : 0.85)
        }
        t.bar = BarRing(front: front, back: back, backColor: color)
        t.isOn = frontOn || backOn
        func pct(_ on: Bool, _ v: Double) -> String { on ? "\(max(1, Int((v * 100).rounded())))" : "0" }
        t.status = t.isOn ? "\(pct(frontOn, front))% · \(pct(backOn, back))%" : "Выкл"
        return t
    }
}

struct HomeEntry: TimelineEntry {
    var date: Date
    var title: String
    var devices: [DeviceTile]
    var sensors: [SensorReading]
    var scenarios: [Scenario]
    var error: String?
    var needsToken: Bool
    var pc: PCStatus? = nil
    var colors: [FavoriteColor] = SharedStore.favoriteColors

    static let placeholder = HomeEntry(
        date: .now, title: SharedStore.appTitle,
        devices: [
            .init(id: "1", name: "Люстра", symbol: "lightbulb.fill", isOn: true, isLight: true, brightness: 80, online: true, status: "80%", hasColor: true),
            .init(id: "2", name: "Торшер", symbol: "lightbulb", isOn: false, isLight: true, brightness: nil, online: true, status: "Выкл"),
            .init(id: "3", name: "Розетка", symbol: "poweroutlet.type.f", isOn: false, isLight: false, brightness: nil, online: true, status: "Выкл"),
            .init(id: "4", name: "Кондиционер", symbol: "air.conditioner.horizontal", isOn: false, isLight: false, brightness: nil, online: true, status: "Выкл"),
        ],
        sensors: [.init(id: "t", deviceName: "Датчик", roomName: nil, instance: "temperature", value: 22.5)],
        scenarios: [], error: nil, needsToken: false, pc: .off)

    /// Собирает запись виджета из состояния дома и настроек
    static func make(_ info: UserInfo?, error: String?, pickedIDs: [String]?, roomID: String?, roomName: String?,
                     lightsOnly: Bool, showSensors: Bool, showScenarios: Bool, showPC: Bool) -> HomeEntry {
        guard let info, !SharedStore.skipYandex else {
            // без Умного дома (пропустили или выключили) — не просим ключ, показываем компьютер
            return HomeEntry(date: .now, title: SharedStore.appTitle, devices: [], sensors: [], scenarios: [],
                             error: SharedStore.skipYandex ? nil : error, needsToken: SharedStore.token == nil && !SharedStore.skipYandex,
                             pc: showPC && SharedStore.pcConfig.isSet ? (SharedStore.pcStatus ?? .unknown) : nil)
        }
        var devices: [Device]
        var title = SharedStore.appTitle
        let appPicked = Set(SharedStore.widgetDeviceIDs)
        if !appPicked.isEmpty {
            // выбор в приложении главнее настроек виджета; порядок — как в списке дома (по комнатам)
            devices = info.devicesByRoom { appPicked.contains($0.id) }.flatMap(\.devices)
        } else if let picked = pickedIDs, !picked.isEmpty {
            devices = picked.compactMap { id in info.devices.first { $0.id == id } }
        } else {
            devices = lightsOnly ? info.lights : info.controllable
            if let roomID {
                devices = devices.filter { $0.room == roomID }
                title = roomName ?? title
            } else {
                let order = Dictionary(uniqueKeysWithValues: info.orderedRooms.enumerated().map { ($1.id, $0) })
                devices.sort { (order[$0.room ?? ""] ?? .max) < (order[$1.room ?? ""] ?? .max) }
            }
            // избранные — первыми
            let fav = Set(SharedStore.favorites)
            devices = devices.filter { fav.contains($0.id) } + devices.filter { !fav.contains($0.id) }
        }
        var sensors = showSensors ? info.sensors : []
        if let roomID {
            let roomDevices = Set(info.devices.filter { $0.room == roomID }.map(\.id))
            let inRoom = sensors.filter { roomDevices.contains(String($0.id.split(separator: "|").first ?? "")) }
            if !inRoom.isEmpty { sensors = inRoom }
        }
        var seen = Set<String>()
        sensors = sensors.filter { seen.insert($0.instance).inserted }
        return HomeEntry(
            date: .now, title: title,
            devices: devices.map {
                DeviceTile(id: $0.id, name: SharedStore.shortName($0), symbol: $0.symbol, isOn: $0.isOn,
                           isLight: $0.isLight, brightness: $0.brightness, online: $0.isOnline,
                           tint: $0.tint, status: $0.statusText,
                           hasColor: $0.colorModel != nil || $0.temperatureRange != nil,
                           kelvin: $0.currentKelvin, hue: $0.currentHue, glow: $0.lightColor,
                           sceneColors: $0.isOn ? $0.currentScene.map(ScenePalette.colors) ?? [] : [],
                           imageName: $0.imageName,
                           isAC: $0.isAC, targetTemp: $0.targetTemp)
                    .withBar($0)
            },
            sensors: sensors,
            scenarios: showScenarios ? (info.scenarios ?? []).filter { $0.isActive != false } : [],
            error: error, needsToken: false,
            pc: showPC && SharedStore.pcConfig.isSet ? (SharedStore.pcStatus ?? .unknown) : nil)
    }
}

// MARK: - Цвета ламп по кругу

struct ColorPreset {
    let kelvin: Int, hue: Int
    func matches(_ t: DeviceTile) -> Bool {
        if kelvin > 0 { return t.kelvin.map { abs($0 - kelvin) < 700 } ?? false }
        guard let h = t.hue else { return false }
        let d = abs(h - hue); return min(d, 360 - d) < 20
    }
    static let all: [ColorPreset] = [
        .init(kelvin: 2700, hue: -1), .init(kelvin: 4500, hue: -1), .init(kelvin: 6500, hue: -1),
        .init(kelvin: 0, hue: 0), .init(kelvin: 0, hue: 30), .init(kelvin: 0, hue: 120),
        .init(kelvin: 0, hue: 220), .init(kelvin: 0, hue: 280),
    ]
    static func next(for t: DeviceTile) -> SetLightColorIntent {
        let i = all.firstIndex { $0.matches(t) }.map { ($0 + 1) % all.count } ?? 0
        let p = all[i]
        return p.kelvin > 0 ? SetLightColorIntent(deviceIDs: [t.id], kelvin: p.kelvin)
                            : SetLightColorIntent(deviceIDs: [t.id], hue: p.hue)
    }
}

// MARK: - Вид

struct HomeWidgetView: View {
    let entry: HomeEntry
    let family: WidgetFamily
    var fullColor = true

    private var columns: Int {
        switch family {
        case .systemSmall: return 2
        // в очень большом — без пустых колец: устройств меньше шести — кольца просто шире расставлены
        case .systemExtraLarge: return min(6, max(4, entry.devices.count))
        // в среднем виджете одна строка: при пяти устройствах сжимаем до пяти колец
        case .systemMedium: return entry.devices.count >= 5 ? 5 : 4
        default: return 4
        }
    }
    private var rows: Int {
        switch family {
        case .systemLarge, .systemExtraLarge: return 2
        default: return 1
        }
    }
    private var showHeader: Bool { family == .systemLarge || family == .systemExtraLarge }
    private var ringSize: CGFloat {
        switch family {
        case .systemSmall, .systemMedium: return entry.pc != nil ? 48 : 54
        // большой виджет с одним рядом — кольца крупнее, чтобы не было пустоты
        default: return entry.devices.count <= columns ? 66 : 54
        }
    }

    var body: some View {
        if entry.needsToken {
            setupHint
        } else {
            VStack(alignment: .leading, spacing: 0) {
                if showHeader { header.padding(.bottom, 10) }
                if let pc = entry.pc {
                    PCRow(status: pc, compact: family == .systemSmall, fullColor: fullColor)
                    hairline.padding(.vertical, family == .systemSmall ? 6 : 8)
                }
                if entry.devices.isEmpty {
                    Spacer()
                    Text(entry.error ?? "Нет устройств. Выберите комнату или устройства в настройках виджета.")
                        .font(.caption).foregroundStyle(.secondary)
                    Spacer()
                } else if isBig {
                    // большой виджет: кольца сразу под шапкой, внизу — цвета и сценарии, без пустоты посередине
                    Spacer(minLength: 4)
                    rings
                    Spacer(minLength: 8)
                    colorRow
                    if showScenarios {
                        scenarioRow.padding(.top, 10)
                    }
                } else {
                    Spacer(minLength: 0)
                    rings
                    Spacer(minLength: 0)
                }
            }
        }
    }

    private var isBig: Bool { family == .systemLarge || family == .systemExtraLarge }

    /// «Один цвет»: нажатие красит весь включённый свет
    private var colorRow: some View {
        HStack(spacing: 8) {
            Text("ОДИН ЦВЕТ").font(.system(size: 9, weight: .bold, design: .rounded)).tracking(1.2)
                .foregroundStyle(.secondary).fixedSize()
            Spacer(minLength: 4)
            ForEach(entry.colors.indices, id: \.self) { i in
                let dot = Circle().fill(entry.colors[i].color).frame(width: 22, height: 22)
                    .overlay(Circle().strokeBorder(Color.primary.opacity(0.18), lineWidth: 0.5))
                    .widgetAccentable(false)
                if widgetPreviewRender { dot } else {
                    Button(intent: ApplyColorToAllIntent(index: i)) { dot }.buttonStyle(.plain)
                }
            }
        }
        .padding(.horizontal, 10).frame(height: 34)
        .background(Capsule().fill(Color.primary.opacity(0.07)))
    }

    // сценарии Яндекса — кнопками внизу большого виджета
    private var showScenarios: Bool {
        !entry.scenarios.isEmpty && (family == .systemLarge || family == .systemExtraLarge)
    }

    private var scenarioRow: some View {
        HStack(spacing: 6) {
            ForEach(entry.scenarios.prefix(family == .systemExtraLarge ? 6 : 3)) { s in
                scenarioButton(s)
            }
            Spacer(minLength: 0)
        }
    }

    @ViewBuilder private func scenarioButton(_ s: Scenario) -> some View {
        let label = HStack(spacing: 4) {
            Image(systemName: "play.fill").font(.system(size: 8, weight: .bold))
            Text(s.name).font(.system(size: 11, weight: .semibold)).lineLimit(1)
        }
        .padding(.horizontal, 10).frame(height: 24)
        .background(Capsule().fill(Color.primary.opacity(0.12)))
        if widgetPreviewRender { label } else {
            Button(intent: RunScenarioIntent(scenarioID: s.id)) { label }.buttonStyle(.plain)
        }
    }

    private var hairline: some View { Rectangle().fill(Color.primary.opacity(0.12)).frame(height: 0.5) }

    // как у «Погоды»: название сверху, крупная цифра, справа — итог
    private var header: some View {
        let temp = entry.sensors.first { $0.instance == "temperature" }
        let lit = entry.devices.filter { $0.isLight && $0.isOn }.count
        return HStack(alignment: .top) {
            VStack(alignment: .leading, spacing: 0) {
                HStack(spacing: 4) {
                    Text(entry.title).font(.system(size: 13, weight: .semibold))
                    Image(systemName: "house.fill").font(.system(size: 9, weight: .semibold))
                }
                Text(temp.map { "\(Int($0.value.rounded()))°" } ?? "—")
                    .font(.system(size: 38, weight: .regular))
                    .minimumScaleFactor(0.7)
            }
            Spacer()
            VStack(alignment: .trailing, spacing: 2) {
                Image(systemName: lit > 0 ? "lightbulb.fill" : "lightbulb")
                    .font(.system(size: 13, weight: .semibold))
                    .foregroundStyle(lit > 0 && fullColor ? Color.yellow : Color.primary)
                    .padding(.bottom, 2)
                Text(lit > 0 ? "Горит \(lit) " + plural(lit, "лампа", "лампы", "ламп") : "Свет выключен")
                    .font(.system(size: 13, weight: .semibold))
                if let hum = entry.sensors.first(where: { $0.instance == "humidity" }) {
                    Text("Влажность \(hum.formatted)").font(.system(size: 12, weight: .medium)).foregroundStyle(.secondary)
                }
            }
        }
    }

    private var rings: some View {
        let usedRows = min(rows, max(1, (entry.devices.count + columns - 1) / columns))
        let shown = Array(entry.devices.prefix(columns * usedRows))
        let rowsData = stride(from: 0, to: shown.count, by: columns).map { Array(shown[$0..<min($0 + columns, shown.count)]) }
        return VStack(spacing: family == .systemSmall ? 8 : 12) {
            ForEach(rowsData.indices, id: \.self) { r in
                HStack(alignment: .top, spacing: 0) {
                    ForEach(rowsData[r]) { t in
                        RingItem(tile: t, size: ringSize, fullColor: fullColor)
                            .frame(maxWidth: .infinity)
                    }
                    // пустые места — пустые кольца, как у «Аккумуляторов»
                    ForEach(0..<(columns - rowsData[r].count), id: \.self) { _ in
                        EmptyRing(size: ringSize).frame(maxWidth: .infinity)
                    }
                }
            }
        }
    }

    private var setupHint: some View {
        VStack(alignment: .leading, spacing: 6) {
            Image(systemName: "house.fill").font(.title2)
            Text(SharedStore.appTitle).font(.headline)
            Text("Откройте приложение \(SharedStore.appTitle) и вставьте ключ Яндекса.")
                .font(.caption).foregroundStyle(.secondary)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
    }

    private func plural(_ n: Int, _ one: String, _ few: String, _ many: String) -> String {
        let n10 = n % 10, n100 = n % 100
        if n10 == 1 && n100 != 11 { return one }
        if (2...4).contains(n10) && !(12...14).contains(n100) { return few }
        return many
    }
}

/// Устройство — кольцо с иконкой, как в «Аккумуляторах». У ламп кольцо = яркость и цвет свечения.
/// Под кольцом у ламп: «−  20%  +» (яркость) и точка цвета перед названием (следующий цвет).
/// Кнопки не перекрывают друг друга — иначе виджет отдаёт нажатие не той кнопке.
struct RingItem: View {
    let tile: DeviceTile
    let size: CGFloat
    var fullColor = true

    static let steps = [10, 25, 50, 75, 100]

    private var fraction: Double {
        guard tile.isOn else { return 0 }
        if tile.isAC, let t = tile.targetTemp { return max(0.08, Double(t - 16) / 14) }
        if tile.isLight, let b = tile.brightness { return max(0.06, Double(b) / 100) }
        return 1
    }
    private var ringColor: Color {
        guard fullColor else { return .primary }
        return tile.isLight ? tile.glow : tile.tint
    }
    private var dimmable: Bool { tile.isLight && tile.brightness != nil || tile.isLight && tile.hasColor }
    private var level: Int { tile.isOn ? (tile.brightness ?? 100) : 0 }
    private var lower: Int? { Self.steps.last { $0 < level } }
    private var higher: Int? { Self.steps.first { $0 > level } }

    /// Лампа: кольцо — вкл/выкл, «···» под названием — окошко яркости и цвета
    private var hasPanel: Bool { (tile.isLight || tile.isAC) && tile.online }

    var body: some View {
        VStack(spacing: 5) {
            // «···» лежит на кольце справа сверху и разрезает его, как молния у «Аккумуляторов».
            // Без .offset — только раскладкой, чтобы область нажатия совпадала с картинкой.
            ZStack {
                Button(intent: ToggleDeviceIntent(deviceID: tile.id, turnOn: !tile.isOn)) { ring }
                    .buttonStyle(.plain)
                    .disabled(!tile.online)
                if hasPanel {
                    VStack {
                        HStack {
                            Spacer(minLength: 0)
                            if widgetPreviewRender { moreBadge } else {
                                Link(destination: URL(string: "deskly://device?id=\(tile.id)")!) { moreBadge }
                            }
                        }
                        Spacer(minLength: 0)
                    }
                }
            }
            // центр значка — точно на линии кольца под 45°: половина рамки = r·cos45° + половина значка
            .frame(width: 2 * (size / 2 * 0.707 + 13.5), height: 2 * (size / 2 * 0.707 + 9))
            .frame(height: size + 4)
            VStack(spacing: 0) {
                Text(tile.bar != nil ? tile.status : (dimmable && tile.isOn ? "\(level)%" : (tile.status.isEmpty ? (tile.isOn ? "Вкл" : "Выкл") : tile.status)))
                    .font(.system(size: 13, weight: .medium)).monospacedDigit()
                    .lineLimit(1)
                Text(tile.name)
                    .font(.system(size: 10, weight: .medium)).foregroundStyle(.secondary)
                    .lineLimit(1).minimumScaleFactor(0.8)
            }
        }
        .opacity(tile.online ? 1 : 0.45)
    }

    /// «···» на кольце: тёмная «прорезь» под значком режет кольцо
    private var moreBadge: some View {
        Image(systemName: "ellipsis")
            .font(.system(size: 7, weight: .heavy))
            .foregroundStyle(.primary.opacity(0.85))
            .frame(width: 17, height: 10)
            .background(Capsule().fill(Color.primary.opacity(0.16)))
            .padding(2)
            .background(Capsule().fill(Color.black.opacity(0.55)))
            .widgetAccentable(false)
    }

    private var ring: some View {
        ZStack {
            Circle().stroke(Color.primary.opacity(0.16), lineWidth: 5)
            if let bar = tile.bar {
                // справа — задняя часть её цветом, слева (зеркально) — передняя белым; обе от верха вниз
                Circle().trim(from: 0.012, to: 0.012 + 0.476 * bar.back)
                    .stroke(fullColor ? bar.backColor : Color.primary, style: StrokeStyle(lineWidth: 5, lineCap: .round))
                    .rotationEffect(.degrees(-90))
                    .opacity(bar.back > 0 ? 1 : 0)
                Circle().trim(from: 0.012, to: 0.012 + 0.476 * bar.front)
                    .stroke(fullColor ? Color(red: 1, green: 0.97, blue: 0.9) : Color.primary,
                            style: StrokeStyle(lineWidth: 5, lineCap: .round))
                    .rotationEffect(.degrees(-90))
                    .scaleEffect(x: -1, y: 1)
                    .opacity(bar.front > 0 ? 1 : 0)
            } else if fullColor, tile.isLight, tile.sceneColors.count > 1 {
                // сцена: цвета идут по дуге от начала до конца
                Circle().trim(from: 0, to: fraction)
                    .stroke(AngularGradient(colors: tile.sceneColors, center: .center,
                                            startAngle: .degrees(0), endAngle: .degrees(360 * fraction)),
                            style: StrokeStyle(lineWidth: 5, lineCap: .round))
                    .rotationEffect(.degrees(-90))
            } else {
                Circle().trim(from: 0, to: fraction)
                    .stroke(ringColor, style: StrokeStyle(lineWidth: 5, lineCap: .round))
                    .rotationEffect(.degrees(-90))
            }
            if let name = tile.imageName, let img = NSImage(named: name) {
                Image(nsImage: img)
                    .resizable().interpolation(.high).scaledToFit()
                    .frame(width: size * 0.6, height: size * 0.6)
                    .opacity(tile.isOn ? 1 : 0.6)
                    .saturation(tile.isOn ? 1 : 0.6)
            } else {
                Image(systemName: tile.symbol)
                    .font(.system(size: size * 0.36, weight: .medium))
                    .foregroundStyle(tile.isOn ? Color.primary : Color.secondary)
            }
        }
        .frame(width: size, height: size)
        .padding(2)
        .contentShape(Circle())
    }

}

struct EmptyRing: View {
    let size: CGFloat
    var body: some View {
        VStack(spacing: 4) {
            Circle().stroke(Color.primary.opacity(0.10), lineWidth: 5).frame(width: size, height: size).padding(2)
            VStack(spacing: 0) {
                Text(" ").font(.system(size: 13))
                Text(" ").font(.system(size: 10))
            }
        }
    }
}

/// Строка ПК — отдельно над устройствами. Справа круглая кнопка питания:
/// серая — выключен, зелёная — включён, оранжевая — включается.
struct PCRow: View {
    let status: PCStatus
    let compact: Bool
    var fullColor = true

    private var buttonColor: Color {
        guard fullColor else { return Color.primary.opacity(status == .on ? 0.9 : 0.25) }
        switch status {
        case .on: return Color(red: 0.20, green: 0.78, blue: 0.35)
        case .waking: return .orange
        default: return Color.primary.opacity(0.22)
        }
    }

    var body: some View {
        HStack(spacing: 8) {
            Image(systemName: "desktopcomputer")
                .font(.system(size: compact ? 13 : 15, weight: .medium))
                .foregroundStyle(status == .on ? Color.primary : Color.secondary)
            VStack(alignment: .leading, spacing: 0) {
                Text(compact ? "ПК" : SharedStore.pcConfig.name).font(.system(size: 13, weight: .semibold))
                    .lineLimit(1).fixedSize()
                if !compact {
                    Text(status.title).font(.system(size: 11, weight: .medium)).foregroundStyle(.secondary)
                        .lineLimit(1)
                }
            }
            Spacer(minLength: 4)
            if widgetPreviewRender { power } else { Link(destination: URL(string: "wakepc://action")!) { power } }
        }
    }

    private var power: some View {
        Image(systemName: "power")
            .font(.system(size: compact ? 11 : 13, weight: .bold))
            .foregroundStyle(status == .on || status == .waking ? Color.white : Color.secondary)
            .frame(width: compact ? 24 : 30, height: compact ? 24 : 30)
            .background(Circle().fill(buttonColor))
            .widgetAccentable(status == .on)
    }
}
