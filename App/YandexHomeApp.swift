import SwiftUI

/// Как запустили приложение: главное окно открываем только при ручном запуске
enum LaunchState {
    static var manual = false
}

final class AppDelegate: NSObject, NSApplicationDelegate {
    func applicationWillFinishLaunching(_ notification: Notification) {
        // при входе в систему приложение запускает только наш фоновый автозапуск
        NSApp.disableRelaunchOnLogin()
        // без значка в Dock: он появляется только пока открыто главное окно
        NSApp.setActivationPolicy(.accessory)
    }

    func applicationDidFinishLaunching(_ notification: Notification) {
        let args = CommandLine.arguments
        if let i = args.firstIndex(of: "--render-widget"), i + 1 < args.count {
            Task { @MainActor in WidgetPreviewRenderer.run(to: args[i + 1]); exit(0) }
            return
        }
        _ = PCController.shared
        // нажатие на «Лампу на монитор» в виджете — гасим/включаем обе части
        BarSignal.observe { on in Task { @MainActor in Yeelight.shared.setAll(on) } }
        Task { @MainActor in Yeelight.shared.startListening() }
        Task { @MainActor in LampSync.shared.resume() }
        Task { @MainActor in Updater.shared.startChecking() }
        if !CommandLine.arguments.contains("--background") {
            // ссылка из виджета приходит сразу после запуска — ждём её, прежде чем решать
            DispatchQueue.main.asyncAfter(deadline: .now() + 1.2) {
                if !LightPanel.openedByLink { MainWindow.show() }
            }
        }

    }

    // клик по плитке ПК в виджете открывает wakepc://action
    func application(_ application: NSApplication, open urls: [URL]) {
        LightPanel.openedByLink = true
        for url in urls {
            if url.scheme == "wakepc" {
                Task { @MainActor in PCController.shared.wakeAndConnect() }
                continue
            }
            if url.scheme == "yandexhome", url.host == "light" || url.host == "device",
                      let id = URLComponents(url: url, resolvingAgainstBaseURL: false)?.queryItems?.first(where: { $0.name == "id" })?.value {
                Task { @MainActor in LightPanel.show(deviceID: id) }
            }
        }
    }

    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { false }

    // повторный запуск из Launchpad / Spotlight / Finder, когда приложение уже работает в фоне
    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool {
        MainWindow.show()
        return false
    }
}

@main
struct YandexHomeApp: App {
    @NSApplicationDelegateAdaptor(AppDelegate.self) private var delegate
    @StateObject private var model = HomeModel.shared

    var body: some Scene {
        MenuBarExtra {
            MenuContent()
                .environmentObject(model)
        } label: {
            MenuBarLabel(lit: model.info?.lights.contains(where: \.isOn) == true)
        }
        .menuBarExtraStyle(.window)
    }
}

/// Значок в строке меню
struct MenuBarLabel: View {
    let lit: Bool
    var body: some View { Image(systemName: lit ? "house.fill" : "house") }
}

/// Главное окно «Мой дом»: обычное окно macOS. Пока оно открыто — значок в Dock, закрыли — значок пропадает.
@MainActor
final class MainWindow: NSObject, NSWindowDelegate {
    private static let shared = MainWindow()
    private var window: NSWindow?

    static func show() { shared.present() }

    private func present() {
        if window == nil {
            let host = NSHostingView(rootView: MenuContent().environmentObject(HomeModel.shared))
            let w = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 440, height: 600),
                             styleMask: [.titled, .closable, .miniaturizable, .fullSizeContentView],
                             backing: .buffered, defer: false)
            w.titlebarAppearsTransparent = true
            w.titleVisibility = .hidden
            w.isMovableByWindowBackground = true
            w.isReleasedWhenClosed = false
            w.contentView = host
            w.setContentSize(host.fittingSize)
            w.center()
            w.delegate = self
            window = w
        }
        NSApp.setActivationPolicy(.regular)
        NSApp.activate(ignoringOtherApps: true)
        window?.makeKeyAndOrderFront(nil)
    }

    func windowWillClose(_ notification: Notification) {
        // окно закрыли — убираем значок из Dock, приложение работает дальше в фоне
        DispatchQueue.main.async { NSApp.setActivationPolicy(.accessory) }
    }
}

// MARK: - Главный экран в стиле «Дома»

struct MenuContent: View {
    @EnvironmentObject private var model: HomeModel
    @State private var editingToken = false
    @State private var editingWidget = false
    @State private var editingPCGroup = false
    @State private var editingSettings = false

    var body: some View {
        ZStack {
            NeonBackground(colors: litColors).ignoresSafeArea()
            if !model.hasToken || editingToken {
                TokenSetupView(done: { editingToken = false }, canCancel: model.hasToken)
            } else if editingWidget {
                WidgetDevicesView { editingWidget = false }
            } else if editingPCGroup {
                WidgetDevicesView(mode: .pc) { editingPCGroup = false }
            } else if editingSettings {
                SettingsView(openToken: { editingToken = true }, openWidget: { editingWidget = true },
                             openPCGroup: { editingPCGroup = true }) { editingSettings = false }
            } else {
                if widgetPreviewRender { content } else { ScrollView { content } }
            }
        }
        .frame(width: 460)
        .frame(minHeight: 300, maxHeight: widgetPreviewRender ? .infinity : 680)
        .focusEffectDisabled()
    }

    private var content: some View {
                    VStack(alignment: .leading, spacing: 22) {
                        header
                        if let info = model.info {
                            summary(info)
                            if SharedStore.pcConfig.isSet {
                            VStack(alignment: .leading, spacing: 10) {
                                Text("КОМПЬЮТЕР").font(HomeStyle.caps(12)).tracking(1.6).foregroundStyle(HomeStyle.text.opacity(0.7))
                                HStack(spacing: 10) {
                                    PCTile()
                                    PCGroupTile(info: info) { editingPCGroup = true }
                                }
                            }
                            }
                            scenarios(info)
                            let fav = Set(SharedStore.favorites)
                            let favs = SharedStore.sorted(info.devices.filter { fav.contains($0.id) && $0.canToggle })
                            if !favs.isEmpty {
                                VStack(alignment: .leading, spacing: 10) {
                                    HStack(spacing: 8) {
                                        Image(systemName: "star.fill").font(.system(size: 15, weight: .semibold)).foregroundStyle(.yellow)
                                        Text("ИЗБРАННОЕ").font(HomeStyle.caps(12)).tracking(1.6).foregroundStyle(HomeStyle.text.opacity(0.7))
                                    }
                                    TwoColumns(items: favs) { DeviceTileButton(device: $0) }
                                }
                            }
                            ForEach(info.devicesByRoom(\.canToggle), id: \.title) { section in
                                VStack(alignment: .leading, spacing: 10) {
                                    RoomHeader(title: section.title, devices: section.devices) { on in
                                        model.switchDevices(section.devices.filter(\.isOnline).map(\.id), on: on)
                                    }
                                    let ids = section.devices.map(\.id)
                                    TwoColumns(items: section.devices) { DeviceTileButton(device: $0, neighbors: ids) }
                                }
                            }
                        } else if model.loading {
                            ProgressView().frame(maxWidth: .infinity).padding(.top, 40)
                        }
                        if let error = model.error {
                            Label(error, systemImage: "exclamationmark.triangle.fill")
                                .font(.caption).foregroundStyle(.orange)
                        }
                    }
                    .padding(20)
    }

    /// Цвета включённого света — ими светится фон окна
    private var litColors: [Color] {
        var list = (model.info?.lights ?? []).filter { $0.isOn && !$0.isMonitorBar }.map(\.lightColor)
        let lamp = Yeelight.shared
        if lamp.reachable == true, lamp.bgOn { list.insert(lamp.bgColor, at: 0) }
        return list
    }

    private static var appTitle: String { SharedStore.appTitle }

    private var header: some View {
        HStack(alignment: .center) {
            VStack(alignment: .leading, spacing: 6) {
                Text(Self.appTitle)
                    .font(.system(size: 30, weight: .heavy, design: .rounded))
                    .foregroundStyle(LinearGradient(colors: [HomeStyle.text, HomeStyle.text.opacity(0.7)], startPoint: .top, endPoint: .bottom))
                HStack(spacing: 6) {
                    StatusDot(title: "ОБЛАКО", ok: model.info == nil ? nil : model.error == nil)
                    StatusDot(title: "СЕТЬ", ok: Yeelight.shared.reachable)
                }
            }
            Spacer()
            if model.loading { ProgressView().controlSize(.small).padding(.trailing, 4) }
            CircleButton(symbol: "lightbulb.slash", help: "Выключить весь свет") { model.allLights(false) }
            CircleButton(symbol: "arrow.clockwise", help: "Обновить") { Task { await model.refresh() } }
            CircleButton(symbol: "gearshape.fill", help: "Настройки") { editingSettings = true }
        }
    }

    /// Капсулы-сводка под заголовком, как «Климат» и «Освещение» в «Доме»
    @ViewBuilder private func summary(_ info: UserInfo) -> some View {
        let lightsOn = info.lights.filter(\.isOn).count
        let temp = info.sensors.first { $0.instance == "temperature" }
        let hum = info.sensors.first { $0.instance == "humidity" }
        HStack(spacing: 8) {
            SummaryChip(symbol: lightsOn > 0 ? "lightbulb.fill" : "lightbulb", tint: .yellow,
                        title: "Освещение", value: lightsOn > 0 ? "Горит \(lightsOn)" : "Выключено",
                        help: lightsOn > 0 ? "Выключить весь свет" : nil,
                        action: lightsOn > 0 ? { model.allLights(false) } : nil)
            if let temp {
                let ac = info.devices.first(where: \.isAC)
                SummaryChip(symbol: "thermometer.medium", tint: .cyan, title: "Климат",
                            value: [temp.formatted, hum?.formatted].compactMap { $0 }.joined(separator: " · "),
                            help: ac.map { "Открыть «\($0.name)»" },
                            action: ac.map { d in { LightPanel.show(deviceID: d.id) } })
            }
        }
    }

    @ViewBuilder private func scenarios(_ info: UserInfo) -> some View {
        let list = (info.scenarios ?? []).filter { $0.isActive != false }
        if !list.isEmpty {
            VStack(alignment: .leading, spacing: 10) {
                Text("СЦЕНАРИИ").font(HomeStyle.caps(12)).tracking(1.6).foregroundStyle(HomeStyle.text.opacity(0.7))
                LazyVGrid(columns: [GridItem(.flexible(), spacing: 10), GridItem(.flexible(), spacing: 10)], spacing: 10) {
                    ForEach(list) { s in
                        Button { model.runScenario(s) } label: {
                            HStack(spacing: 10) {
                                DeviceIcon(symbol: "play.fill", isOn: false, tint: .orange, size: 30)
                                Text(s.name).font(.system(size: 13, weight: .semibold)).foregroundStyle(HomeStyle.offTitle)
                                    .lineLimit(2)
                                Spacer(minLength: 0)
                            }
                            .padding(10).frame(height: 58)
                            .background(TileBackground(isOn: false))
                        }
                        .buttonStyle(.plain)
                    }
                }
            }
        }
    }
}

struct CircleButton: View {
    let symbol: String
    let help: String
    let action: () -> Void
    var body: some View {
        Button(action: action) {
            Image(systemName: symbol).font(.system(size: 13, weight: .semibold)).foregroundStyle(HomeStyle.text)
                .frame(width: 32, height: 32)
                .background(Circle().fill(HomeStyle.text.opacity(0.07)))
                .overlay(Circle().strokeBorder(LinearGradient(colors: [HomeStyle.text.opacity(0.25), HomeStyle.text.opacity(0.04)],
                                                              startPoint: .top, endPoint: .bottom), lineWidth: 0.6))
        }
        .buttonStyle(.plain).help(help)
        .focusEffectDisabled()
    }
}

struct SummaryChip: View {
    let symbol: String
    let tint: Color
    let title: String
    let value: String
    var help: String? = nil
    var action: (() -> Void)? = nil
    @State private var hover = false

    var body: some View {
        Button { action?() } label: { chip }
            .buttonStyle(.plain)
            .disabled(action == nil)
            .onHover { hover = $0 && action != nil }
            .scaleEffect(hover ? 1.03 : 1)
            .animation(.spring(duration: 0.2), value: hover)
            .help(help ?? "")
    }

    private var chip: some View {
        HStack(spacing: 8) {
            Image(systemName: symbol).font(.system(size: 15, weight: .semibold)).foregroundStyle(tint)
                .shadow(color: tint.opacity(0.8), radius: 6)
            VStack(alignment: .leading, spacing: 1) {
                Text(title.uppercased()).font(HomeStyle.caps(9)).tracking(1.2).foregroundStyle(HomeStyle.text.opacity(0.5))
                Text(value).font(HomeStyle.mono(13)).foregroundStyle(HomeStyle.text)
            }
        }
        .padding(.horizontal, 12).padding(.vertical, 7)
        .background(Capsule().fill(HomeStyle.text.opacity(0.06)))
        .overlay(Capsule().strokeBorder(LinearGradient(colors: [tint.opacity(0.5), HomeStyle.text.opacity(0.05)],
                                                       startPoint: .leading, endPoint: .trailing), lineWidth: 0.7))
    }
}

// MARK: - Плитка ПК


// MARK: - Плитка устройства

struct DeviceTileButton: View {
    @EnvironmentObject private var model: HomeModel
    let device: Device
    /// соседи по комнате — для «Переместить выше/ниже»
    var neighbors: [String] = []
    @State private var showControls = false
    @State private var hover = false
    @State private var dragLevel: Double?
    @ObservedObject private var lamp = Yeelight.shared

    /// лампа на монитор: обе части знаем по сети точнее, чем Яндекс
    private var barLive: Bool { device.isMonitorBar && lamp.reachable == true }
    private var on: Bool { barLive ? (lamp.mainOn || lamp.bgOn) : device.isOn }
    private var status: String {
        if !device.isOnline { return "Не в сети" }
        if let d = dragLevel { return "\(Int(d))%" }
        guard barLive else { return device.tileStatus }
        guard on else { return "Выключено" }
        let front = lamp.mainOn ? "\(lamp.mainBright)%" : "выкл"
        let back = lamp.bgOn ? "\(lamp.bgBright)%" : "выкл"
        return "Спереди \(front) · Сзади \(back)"
    }
    private var isFavorite: Bool { SharedStore.favorites.contains(device.id) }
    private var hasControls: Bool {
        device.isAC || device.brightnessCapability != nil || device.colorModel != nil || device.temperatureRange != nil
    }
    private var glowColors: [Color] {
        if let sc = device.currentScene { return ScenePalette.colors(sc) }
        let inst = device.colorCapability?.state?.instance
        if inst == "hsv" || inst == "rgb" { return [device.lightColor] }
        // белый свет на светлой плитке не виден — от жёлтого к оттенку белого
        return [Color(red: 1.0, green: 0.78, blue: 0.0), device.lightColor]
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack(alignment: .top) {
                // картинка устройства, как в Яндексе
                DeviceImage(device: device, size: 58)
                Spacer(minLength: 0)
                HStack(spacing: 6) {
                    if hasControls {
                        Button { showControls = true } label: {
                            Image(systemName: "slider.horizontal.3")
                                .font(.system(size: 12, weight: .semibold))
                                .foregroundStyle(HomeStyle.text.opacity(0.7))
                                .frame(width: 30, height: 30)
                                .background(Circle().fill(HomeStyle.text.opacity(0.10)))
                        }
                        .buttonStyle(.plain)
                        .help("Яркость, цвет и сцены")
                    }
                    if !device.isOnline {
                        // не в сети — вместо кнопки питания значок, нажимать бесполезно
                        Image(systemName: "wifi.slash")
                            .font(.system(size: 12, weight: .bold)).foregroundStyle(.orange)
                            .frame(width: 30, height: 30)
                            .background(Circle().fill(Color.orange.opacity(0.18)))
                            .help("Устройство не в сети: проверьте питание и Wi-Fi")
                    } else {
                        // кнопка питания: включено — зелёная, выключено — белая
                        Button {
                            if barLive { lamp.setAll(!on) } else { model.toggle(device, !on) }
                        } label: {
                            PowerCircle(on: on)
                        }
                        .buttonStyle(.plain)
                        .help(on ? "Выключить" : "Включить")
                    }
                }
            }
            Spacer(minLength: 6)
            HStack(spacing: 4) {
                Text(device.name)
                    .font(.system(size: 14, weight: .semibold))
                    .foregroundStyle(on ? HomeStyle.onTitle : HomeStyle.offTitle)
                    .lineLimit(1)
                if isFavorite {
                    Image(systemName: "star.fill").font(.system(size: 9)).foregroundStyle(.yellow)
                }
            }
            Text(status)
                .font(HomeStyle.mono(11, .medium))
                .foregroundStyle(!device.isOnline ? Color.orange : (on ? HomeStyle.onSubtitle : HomeStyle.offSubtitle))
                .lineLimit(1).monospacedDigit()
                .contentTransition(.numericText())
                .animation(.snappy, value: status)
            if device.brightnessCapability != nil {
                brightnessBar.padding(.top, 8)
            } else if device.isAC, on {
                acButtons.padding(.top, 6)
            }
        }
        .padding(12)
        .frame(height: 148)
        .background(TileBackground(isOn: on, radius: 18, glow: glowColors.last))
        .scaleEffect(hover ? 1.015 : 1)
        .animation(.spring(duration: 0.25), value: on)
        .animation(.spring(duration: 0.2), value: hover)
        .saturation(device.isOnline ? 1 : 0)
        .opacity(device.isOnline ? 1 : 0.6)
        .contentShape(RoundedRectangle(cornerRadius: 18, style: .continuous))
        .onHover { hover = $0 }
        .contextMenu {
            Button(isFavorite ? "Убрать из избранного" : "В избранное", systemImage: isFavorite ? "star.slash" : "star") {
                var f = SharedStore.favorites
                if isFavorite { f.removeAll { $0 == device.id } } else { f.append(device.id) }
                SharedStore.favorites = f
                model.layoutChanged()
            }
            if neighbors.count > 1 {
                Button("Переместить выше", systemImage: "arrow.up") {
                    SharedStore.move(device.id, by: -1, among: neighbors); model.layoutChanged()
                }.disabled(neighbors.first == device.id)
                Button("Переместить ниже", systemImage: "arrow.down") {
                    SharedStore.move(device.id, by: 1, among: neighbors); model.layoutChanged()
                }.disabled(neighbors.last == device.id)
            }
        }
        // клик по плитке: лампа и кондиционер — подробные настройки, остальное — вкл/выкл
        .onTapGesture { if hasControls { showControls = true } else { model.toggle(device, !on) } }
        .popover(isPresented: $showControls, arrowEdge: .trailing) {
            Group {
                if device.isAC { ACControls(device: device) } else { LightControls(device: device) }
            }
            .environmentObject(model)
        }
        .disabled(!device.isOnline)
    }

    /// Яркость прямо на плитке: тянуть полоску
    private var brightnessBar: some View {
        let level = dragLevel ?? Double(on ? (device.brightness ?? 100) : 0)
        return GeometryReader { g in
            ZStack(alignment: .leading) {
                Capsule().fill(HomeStyle.text.opacity(0.12))
                Capsule()
                    .fill(LinearGradient(colors: glowColors, startPoint: .leading, endPoint: .trailing))
                    .frame(width: level > 0 ? max(8, g.size.width * level / 100) : 0)
                    .shadow(color: (glowColors.last ?? .clear).opacity(0.8), radius: 6)
            }
            .frame(height: 8)
            .frame(maxHeight: .infinity)
            .contentShape(Rectangle())
            .highPriorityGesture(DragGesture(minimumDistance: 0)
                .onChanged { v in dragLevel = snapLevel(v.location.x / g.size.width * 100) }
                .onEnded { _ in
                    if let l = dragLevel {
                        if l < 1 { model.toggle(device, false) } else { model.setBrightness(device, Int(l)) }
                    }
                    dragLevel = nil
                })
        }
        .frame(height: 16)
        .help("Потяните, чтобы изменить яркость")
    }

    /// Кондиционер: температура −/+ прямо на плитке
    private var acButtons: some View {
        HStack(spacing: 6) {
            Spacer(minLength: 0)
            ForEach([(-1, "minus"), (1, "plus")], id: \.0) { step, symbol in
                Button {
                    if let t = device.targetTemp { model.setACTemperature(device, t + step) }
                } label: {
                    Image(systemName: symbol)
                        .font(.system(size: 11, weight: .bold))
                        .foregroundStyle(HomeStyle.onTitle)
                        .frame(width: 34, height: 22)
                        .background(Capsule().fill(HomeStyle.text.opacity(0.12)))
                }
                .buttonStyle(.plain)
            }
        }
    }
}

// MARK: - Яркость и цвет (как карточка лампы в «Доме»)

struct LightControls: View {
    @EnvironmentObject private var model: HomeModel
    let device: Device
    @State private var level: Double

    init(device: Device) {
        self.device = device
        _level = State(initialValue: Double(device.isOn ? (device.brightness ?? 100) : 0))
    }
    @State private var dragging = false

    private var current: Device { model.info?.devices.first { $0.id == device.id } ?? device }
    @ObservedObject private var lamp = Yeelight.shared
    /// Передняя часть лампы на монитор: по сети знаем точнее, чем Яндекс
    private var frontOn: Bool { lamp.reachable == true ? lamp.mainOn : current.isOn }

    var body: some View {
        HStack(alignment: .top, spacing: 0) {
            main
            if current.isMonitorBar {
                Divider().padding(.vertical, 20)
                BackLightControls()
            }
            if !current.scenes.isEmpty {
                Divider().padding(.vertical, 20)
                SceneGrid(device: current).padding(20).frame(width: 280)
            }
        }
    }

    private var main: some View {
        VStack(spacing: 16) {
            if current.isMonitorBar {
                PartHeader(title: "Спереди", status: frontOn ? "\(Int(max(level, 1)))%" : "Выкл", isOn: frontOn) {
                    let on = !frontOn
                    if lamp.reachable == false { model.toggle(current, on) } else { lamp.setMainPower(on) }
                }
            } else {
                VStack(spacing: 2) {
                    Text(current.name.uppercased()).font(HomeStyle.caps(12)).tracking(1.5)
                    Text(current.isOn ? "\(Int(level))%" : "Выкл").font(HomeStyle.mono(13)).foregroundStyle(.secondary)
                }
            }
            if current.brightnessCapability != nil { slider } else { toggleButton }
            if current.temperatureRange != nil || current.colorModel != nil { colors }
        }
        .padding(20)
        .frame(width: 230)
        .onAppear { level = Double(current.isOn ? (current.brightness ?? 100) : 0) }
        .onReceive(NotificationCenter.default.publisher(for: .panelArrow)) { n in
            guard current.brightnessCapability != nil, let step = n.object as? Int else { return }
            level = Double(min(100, max(1, Int(level) + step)))
            model.setBrightness(current, Int(level))
        }
        .onChange(of: current.brightness) { _, new in if !dragging, let new, current.isOn { level = Double(new) } }
        .onChange(of: current.isOn) { _, on in if !dragging { level = on ? Double(current.brightness ?? 100) : 0 } }
    }

    /// Большой вертикальный ползунок
    private var slider: some View {
        GeometryReader { g in
            ZStack(alignment: .bottom) {
                RoundedRectangle(cornerRadius: 28, style: .continuous).fill(HomeStyle.text.opacity(0.06))
                Rectangle().fill(LinearGradient(colors: sliderColors, startPoint: .bottom, endPoint: .top))
                    .frame(height: g.size.height * level / 100)
                Image(systemName: level > 0 ? "lightbulb.fill" : "lightbulb")
                    .font(.system(size: 26, weight: .semibold))
                    .foregroundStyle(level > 12 ? Color.white : Color.secondary)
                    .padding(.bottom, 18)
                if dragging { SliderPercent(level: level, darkText: current.isMonitorBar) }
            }
            .clipShape(RoundedRectangle(cornerRadius: 28, style: .continuous))
            .overlay(RoundedRectangle(cornerRadius: 28, style: .continuous)
                .strokeBorder(LinearGradient(colors: [HomeStyle.text.opacity(0.28), HomeStyle.text.opacity(0.04)],
                                             startPoint: .top, endPoint: .bottom), lineWidth: 0.8))
            .contentShape(Rectangle())
            .gesture(DragGesture(minimumDistance: 0)
                .onChanged { v in
                    dragging = true
                    level = snapLevel((1 - v.location.y / g.size.height) * 100)
                }
                .onEnded { _ in
                    dragging = false
                    if level < 1 { model.toggle(current, false) } else { model.setBrightness(current, Int(level)) }
                })
        }
        .frame(width: 100, height: 230)
        .shadow(color: (sliderColors.last ?? .clear).opacity(level > 0 ? 0.45 : 0), radius: 22)
    }

    private var sliderColors: [Color] {
        if current.isMonitorBar {
            // спереди только белый: оттенок по температуре, если Яндекс её сообщил
            let st = current.colorCapability?.state
            let k = st?.instance == "temperature_k" ? (st?.value?.number.map { Int($0) } ?? 4500) : 4500
            return [WhitePreset.color(forKelvin: k)]
        }
        if let sc = current.currentScene { return ScenePalette.colors(sc) }
        return [current.lightColor]
    }

    private var toggleButton: some View {
        Button { model.toggle(current, !current.isOn) } label: {
            DeviceIcon(symbol: current.symbol, isOn: current.isOn, tint: current.tint, size: 80)
        }.buttonStyle(.plain)
    }

    private var colors: some View {
        // у лампы на монитор спереди только белый свет — цвета не показываем
        let hues = current.colorModel != nil && !current.isMonitorBar ? [0, 30, 55, 120, 190, 230, 280, 320] : []
        let whites = current.temperatureRange != nil ? WhitePreset.all : []
        return LazyVGrid(columns: Array(repeating: GridItem(.fixed(30), spacing: 12), count: 4), spacing: 12) {
            let on = current.isOn && current.currentScene == nil
            let pickedWhite = on ? current.currentKelvin.map { WhitePreset.nearest($0) } : nil
            let pickedHue = on && current.currentKelvin == nil ? current.currentHue.map { ColorDot.nearestHue($0, in: hues) } : nil
            ForEach(whites, id: \.kelvin) { p in
                Button { model.setTemperature(current, p.kelvin) } label: {
                    ColorDot(color: p.color, selected: pickedWhite == p.kelvin, outlined: true)
                }.buttonStyle(.plain).help(p.name)
            }
            ForEach(hues, id: \.self) { h in
                Button { model.setColor(current, hue: h) } label: {
                    ColorDot(color: Color(hue: Double(h) / 360, saturation: 0.85, brightness: 1), selected: pickedHue == h)
                }.buttonStyle(.plain)
            }
        }
        .frame(width: 156)
    }
}

// MARK: - Кондиционер (как термостат в «Доме»)

struct ACControls: View {
    @EnvironmentObject private var model: HomeModel
    let device: Device
    private var current: Device { model.info?.devices.first { $0.id == device.id } ?? device }

    var body: some View {
        let d = current
        let t = d.targetTemp ?? 24
        let r = d.targetTempRange
        VStack(spacing: 16) {
            VStack(spacing: 2) {
                Text(d.name.uppercased()).font(HomeStyle.caps(12)).tracking(1.5)
                Text(d.isOn ? (d.thermostatMode.map(ACText.modeTitle) ?? "Включён") : "Выкл")
                    .font(.subheadline).foregroundStyle(d.isOn ? d.acColor : .secondary)
            }

            // крупная температура с −/+
            HStack(spacing: 18) {
                round("minus") { model.setACTemperature(d, t - 1) }.disabled(t <= r.lowerBound)
                ZStack {
                    Circle().stroke(Color.primary.opacity(0.12), lineWidth: 8)
                    Circle().trim(from: 0, to: d.isOn ? max(0.05, Double(t - r.lowerBound) / Double(max(1, r.upperBound - r.lowerBound))) : 0)
                        .stroke(d.acColor, style: StrokeStyle(lineWidth: 8, lineCap: .round))
                        .rotationEffect(.degrees(-90))
                    VStack(spacing: 0) {
                        Text("\(t)°").font(.system(size: 40, weight: .light)).monospacedDigit()
                        Text("цель").font(.caption2).foregroundStyle(.secondary)
                    }
                }
                .frame(width: 110, height: 110)
                round("plus") { model.setACTemperature(d, t + 1) }.disabled(t >= r.upperBound)
            }

            // режимы
            let order = ["cool", "heat", "auto", "dry", "fan_only", "eco"]
            let modes = d.modes("thermostat").sorted { (order.firstIndex(of: $0) ?? 99) < (order.firstIndex(of: $1) ?? 99) }
            if !modes.isEmpty {
                HStack(spacing: 6) {
                    ForEach(modes, id: \.self) { m in
                        let selected = d.isOn && d.thermostatMode == m
                        Button { model.setACMode(d, m) } label: {
                            VStack(spacing: 3) {
                                Image(systemName: ACText.modeSymbol(m)).font(.system(size: 15, weight: .semibold))
                                Text(ACText.modeTitle(m)).font(.system(size: 9, weight: .medium)).lineLimit(1).minimumScaleFactor(0.7)
                            }
                            .foregroundStyle(selected ? Color.white : Color.primary)
                            .frame(width: 52, height: 46)
                            .background(RoundedRectangle(cornerRadius: 12, style: .continuous)
                                .fill(selected ? d.acColor : HomeStyle.text.opacity(0.06)))
                            .overlay(RoundedRectangle(cornerRadius: 12, style: .continuous)
                                .strokeBorder(HomeStyle.text.opacity(selected ? 0.3 : 0.08), lineWidth: 0.6))
                            .shadow(color: selected ? d.acColor.opacity(0.6) : .clear, radius: 10)
                        }
                        .buttonStyle(.plain)
                    }
                }
            }

            // скорость вентилятора
            let fans = d.modes("fan_speed").sorted { (ACText.fanOrder.firstIndex(of: $0) ?? 99) < (ACText.fanOrder.firstIndex(of: $1) ?? 99) }
            if !fans.isEmpty {
                VStack(alignment: .leading, spacing: 6) {
                    Label("Вентилятор", systemImage: "fan").font(.caption).foregroundStyle(.secondary)
                    HStack(spacing: 4) {
                        ForEach(fans, id: \.self) { f in
                            let selected = d.fanSpeed == f
                            Button { model.setFanSpeed(d, f) } label: {
                                Text(ACText.fanTitle(f)).font(.system(size: 11, weight: .semibold))
                                    .foregroundStyle(selected ? HomeStyle.inverse : Color.primary)
                                    .frame(maxWidth: .infinity).padding(.vertical, 6)
                                    .background(Capsule().fill(selected ? HomeStyle.text : Color.primary.opacity(0.10)))
                            }
                            .buttonStyle(.plain)
                        }
                    }
                }
            }
        }
        .padding(20)
        .frame(width: 320)
    }

    private func round(_ symbol: String, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Image(systemName: symbol).font(.system(size: 16, weight: .bold))
                .frame(width: 40, height: 40)
                .background(Circle().fill(Color.primary.opacity(0.12)))
        }
        .buttonStyle(.plain)
    }
}

struct WhitePreset {
    let name: String
    let kelvin: Int
    let color: Color

    static let all: [WhitePreset] = [
        .init(name: "Тёплый", kelvin: 2700, color: Color(red: 1, green: 0.78, blue: 0.5)),
        .init(name: "Мягкий", kelvin: 3400, color: Color(red: 1, green: 0.87, blue: 0.7)),
        .init(name: "Дневной", kelvin: 4500, color: Color(red: 1, green: 0.96, blue: 0.9)),
        .init(name: "Холодный", kelvin: 6500, color: Color(red: 0.85, green: 0.92, blue: 1)),
    ]

    /// Примерный цвет белого для температуры
    static func color(forKelvin k: Int) -> Color {
        all.min { abs($0.kelvin - k) < abs($1.kelvin - k) }?.color ?? .white
    }
    static func nearest(_ k: Int) -> Int? {
        all.min { abs($0.kelvin - k) < abs($1.kelvin - k) }?.kelvin
    }
}

// MARK: - Задняя подсветка лампы на монитор (напрямую по сети, Яндекс её не видит)

struct BackLightControls: View {
    @ObservedObject private var lamp = Yeelight.shared
    @ObservedObject private var sync = LampSync.shared
    @ObservedObject private var screen = ScreenSync.shared
    @State private var level: Double = 0
    @State private var dragging = false

    var body: some View {
        VStack(spacing: 16) {
            PartHeader(title: "Сзади", status: status, isOn: lamp.bgOn) { lamp.setPower(!lamp.bgOn) }
                .disabled(lamp.reachable != true)
            if lamp.reachable == false {
                VStack(spacing: 10) {
                    Image(systemName: "wifi.exclamationmark").font(.system(size: 30)).foregroundStyle(.orange)
                    Text("Лампа не нашлась в домашней сети. В приложении Yeelight включите «Управление по локальной сети» (LAN Control).")
                        .font(.system(size: 11)).foregroundStyle(.secondary).multilineTextAlignment(.center)
                        .fixedSize(horizontal: false, vertical: true)
                    Button("Повторить") { Task { await lamp.refresh() } }
                }
                .frame(height: 230)
            } else {
                slider
                colors
                Toggle(isOn: Binding(get: { screen.enabled }, set: { $0 ? screen.start() : screen.stop() })) {
                    Text("Цвета экрана").font(.system(size: 12)).lineLimit(1)
                }
                .toggleStyle(.switch).controlSize(.mini)
                .help("Задняя подсветка повторяет цвета внешнего монитора. Пульт продолжает работать")
                if let p = screen.problem {
                    Text(p).font(.system(size: 10)).foregroundStyle(.orange)
                        .multilineTextAlignment(.center).fixedSize(horizontal: false, vertical: true)
                        .onTapGesture {
                            NSWorkspace.shared.open(URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_ScreenCapture")!)
                        }
                }
                Toggle(isOn: $sync.enabled) {
                    Text("Как «Лампа»").font(.system(size: 12)).lineLimit(1)
                }
                .toggleStyle(.switch).controlSize(.mini)
                .help("Задняя подсветка и «Лампа» на столе работают вместе: цвет, яркость, включение. Передняя часть — отдельно")
            }
        }
        .padding(20)
        .frame(width: 230)
        .task {
            await lamp.refresh()
            level = lamp.bgOn ? Double(lamp.bgBright) : 0
        }
        .onChange(of: lamp.bgOn) { _, on in if !dragging { level = on ? Double(lamp.bgBright) : 0 } }
        .onChange(of: lamp.bgBright) { _, v in if !dragging, lamp.bgOn { level = Double(v) } }
    }

    private var status: String {
        switch lamp.reachable {
        case nil: return "Подключаюсь…"
        case false: return "Нет связи"
        case true:
            guard lamp.bgOn else { return "Выкл" }
            return "\(Int(level))%"
        }
    }

    private var slider: some View {
        GeometryReader { g in
            ZStack(alignment: .bottom) {
                RoundedRectangle(cornerRadius: 28, style: .continuous).fill(HomeStyle.text.opacity(0.06))
                Rectangle().fill(lamp.bgColor).frame(height: g.size.height * level / 100)
                Image(systemName: level > 0 ? "sun.max.fill" : "sun.min")
                    .font(.system(size: 26, weight: .semibold))
                    .foregroundStyle(level > 12 ? Color.black.opacity(0.7) : Color.secondary)
                    .padding(.bottom, 18)
                if dragging { SliderPercent(level: level, darkText: true) }
            }
            .clipShape(RoundedRectangle(cornerRadius: 28, style: .continuous))
            .overlay(RoundedRectangle(cornerRadius: 28, style: .continuous)
                .strokeBorder(LinearGradient(colors: [HomeStyle.text.opacity(0.28), HomeStyle.text.opacity(0.04)],
                                             startPoint: .top, endPoint: .bottom), lineWidth: 0.8))
            .contentShape(Rectangle())
            .gesture(DragGesture(minimumDistance: 0)
                .onChanged { v in
                    dragging = true
                    level = snapLevel((1 - v.location.y / g.size.height) * 100)
                }
                .onEnded { _ in
                    dragging = false
                    if level < 1 { lamp.setPower(false) } else { lamp.setBrightness(Int(level)) }
                })
        }
        .frame(width: 100, height: 230)
        .shadow(color: lamp.bgColor.opacity(lamp.bgOn && level > 0 ? 0.5 : 0), radius: 22)
        .opacity(lamp.reachable == nil ? 0.5 : 1)
    }

    private var colors: some View {
        LazyVGrid(columns: Array(repeating: GridItem(.fixed(30), spacing: 12), count: 4), spacing: 12) {
            let hues = [0, 30, 55, 120, 190, 230, 280, 320]
            let pickedWhite = lamp.bgOn && !lamp.bgColorMode && !screen.enabled ? WhitePreset.nearest(lamp.bgCT) : nil
            let pickedHue = lamp.bgOn && lamp.bgColorMode && !screen.enabled ? ColorDot.nearestHue(ColorDot.hue(ofRGB: lamp.bgRGB), in: hues) : nil
            ForEach(WhitePreset.all, id: \.kelvin) { p in
                Button { lamp.setTemperature(p.kelvin) } label: {
                    ColorDot(color: p.color, selected: pickedWhite == p.kelvin, outlined: true)
                }.buttonStyle(.plain).help(p.name)
            }
            ForEach(hues, id: \.self) { h in
                Button { lamp.setColor(hue: h) } label: {
                    ColorDot(color: Color(hue: Double(h) / 360, saturation: 0.85, brightness: 1), selected: pickedHue == h)
                }.buttonStyle(.plain)
            }
        }
        .frame(width: 156)
    }
}

/// Заголовок части лампы: название, состояние и своя кнопка питания
struct PartHeader: View {
    let title: String
    let status: String
    let isOn: Bool
    let toggle: () -> Void

    var body: some View {
        HStack(spacing: 10) {
            VStack(alignment: .leading, spacing: 2) {
                Text(title.uppercased()).font(HomeStyle.caps(12)).tracking(1.5)
                Text(status).font(HomeStyle.mono(13)).foregroundStyle(.secondary).lineLimit(1)
            }
            Spacer(minLength: 0)
            Button(action: toggle) {
                PowerCircle(on: isOn, size: 28)
            }
            .buttonStyle(.plain)
            .help(isOn ? "Выключить \(title.lowercased())" : "Включить \(title.lowercased())")
        }
        .frame(width: 190)
    }
}

// MARK: - Окошко лампы (открывается по нажатию на кольцо в виджете)

@MainActor
enum LightPanel {
    static var openedByLink = false
    private static var panel: NSPanel?
    private static var monitors: [Any] = []

    static func close() {
        panel?.close()
        panel = nil
        for m in monitors { NSEvent.removeMonitor(m) }
        monitors = []
    }

    static func show(deviceID: String) {
        openedByLink = true
        close()
        let content = LightPanelView(deviceID: deviceID) { close() }
            .environmentObject(HomeModel.shared)
        let host = NSHostingView(rootView: content)
        host.layout()
        let size = host.fittingSize
        let p = NSPanel(contentRect: NSRect(origin: .zero, size: size),
                        styleMask: [.titled, .fullSizeContentView, .closable],
                        backing: .buffered, defer: false)
        p.titlebarAppearsTransparent = true
        p.titleVisibility = .hidden
        p.standardWindowButton(.miniaturizeButton)?.isHidden = true
        p.standardWindowButton(.zoomButton)?.isHidden = true
        p.isMovableByWindowBackground = true
        p.level = .floating
        p.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .transient]
        p.isReleasedWhenClosed = false
        p.isOpaque = false
        p.backgroundColor = .clear
        // стекло под содержимым, как у панелей macOS
        let glass = NSVisualEffectView(frame: NSRect(origin: .zero, size: size))
        glass.material = .popover
        glass.blendingMode = .behindWindow
        glass.state = .active
        glass.autoresizingMask = [.width, .height]
        host.frame = glass.bounds
        host.autoresizingMask = [.width, .height]
        glass.addSubview(host)
        p.contentView = glass
        // рядом с курсором (там, где виджет), но в пределах экрана
        let mouse = NSEvent.mouseLocation
        let screen = NSScreen.screens.first { $0.frame.contains(mouse) } ?? NSScreen.main
        var origin = NSPoint(x: mouse.x + 24, y: mouse.y - size.height / 2)
        if let f = screen?.visibleFrame {
            if origin.x + size.width > f.maxX { origin.x = mouse.x - size.width - 24 }
            origin.x = max(f.minX + 8, origin.x)
            origin.y = min(max(f.minY + 8, origin.y), f.maxY - size.height - 8)
        }
        p.setFrameOrigin(origin)
        NSApp.activate(ignoringOtherApps: true)
        p.makeKeyAndOrderFront(nil)
        // закрываем только по клику мимо окошка или по Esc (не по потере фокуса —
        // при открытии из виджета фокус на мгновение уходит обратно)
        for m in monitors { NSEvent.removeMonitor(m) }
        monitors = []
        if let m = NSEvent.addGlobalMonitorForEvents(matching: [.leftMouseDown, .rightMouseDown], handler: { _ in
            Task { @MainActor in
                if let pp = panel, !pp.frame.contains(NSEvent.mouseLocation) { close() }
            }
        }) { monitors.append(m) }
        if let m = NSEvent.addLocalMonitorForEvents(matching: .keyDown, handler: { e in
            if e.keyCode == 53 { Task { @MainActor in close() }; return nil }
            // ↑ / ↓ — яркость ±10 %
            if e.keyCode == 126 || e.keyCode == 125 {
                NotificationCenter.default.post(name: .panelArrow, object: e.keyCode == 126 ? 10 : -10)
                return nil
            }
            return e
        }) { monitors.append(m) }
        panel = p
        Task { await HomeModel.shared.refresh() }
    }
}

struct LightPanelView: View {
    @EnvironmentObject private var model: HomeModel
    let deviceID: String
    let close: () -> Void

    private var device: Device? { model.info?.devices.first { $0.id == deviceID } }

    @ObservedObject private var lamp = Yeelight.shared

    private func anyOn(_ d: Device) -> Bool {
        guard d.isMonitorBar, lamp.reachable == true else { return d.isOn }
        return lamp.mainOn || lamp.bgOn
    }

    private var panelWidth: CGFloat {
        guard let device else { return 250 }
        if device.isAC { return 320 }
        var w: CGFloat = 250
        if device.isMonitorBar { w += 230 }
        if !device.scenes.isEmpty { w += 280 }
        return w
    }

    var body: some View {
        VStack(spacing: 0) {
            if let device {
                HStack(spacing: 8) {
                    if model.sending.contains(device.id) {
                        ProgressView().controlSize(.small)
                        Text("Отправляю…").font(.system(size: 12)).foregroundStyle(.secondary)
                    } else if let err = model.deviceError[device.id] {
                        Label(err, systemImage: "wifi.exclamationmark")
                            .font(.system(size: 11, weight: .medium)).foregroundStyle(.orange)
                            .lineLimit(2).fixedSize(horizontal: false, vertical: true)
                    }
                    Spacer()
                    let allOn = anyOn(device)
                    Button {
                        // у лампы на монитор — обе части сразу, напрямую по сети
                        if device.isMonitorBar, Yeelight.shared.reachable == true { Yeelight.shared.setAll(!allOn) }
                        else { model.toggle(device, !device.isOn) }
                    } label: {
                        PowerCircle(on: allOn)
                    }
                    .buttonStyle(.plain)
                    .help(device.isMonitorBar ? (allOn ? "Выключить всё" : "Включить всё") : (allOn ? "Выключить" : "Включить"))
                }
                .padding([.top, .horizontal], 12)
                if device.isAC {
                    ACControls(device: device).padding(.top, -8)
                } else {
                    LightControls(device: device).padding(.top, -8)
                }
            } else {
                ProgressView().padding(40)
            }
        }
        .frame(width: panelWidth)
        .background(NeonBackground(colors: panelGlow).opacity(0.92))
        .focusEffectDisabled()
    }

    /// Свет за стеклом панели — цветом самой лампы
    private var panelGlow: [Color] {
        guard let device, device.isOn || (device.isMonitorBar && lamp.bgOn) else { return [] }
        var list: [Color] = []
        if device.isMonitorBar, lamp.reachable == true, lamp.bgOn { list.append(lamp.bgColor) }
        if let sc = device.currentScene { list += ScenePalette.colors(sc) } else { list.append(device.lightColor) }
        return list
    }
}

// MARK: - Сцены лампы («Огонь», «Ночь», «Чтение»…)

struct SceneGrid: View {
    @EnvironmentObject private var model: HomeModel
    let device: Device

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            Text("СЦЕНЫ").font(HomeStyle.caps(12)).tracking(1.5)
            LazyVGrid(columns: [GridItem(.flexible(), spacing: 8), GridItem(.flexible(), spacing: 8)], spacing: 8) {
                ForEach(device.scenes) { sc in
                    let active = device.isOn && device.currentScene == sc.id
                    Button { model.setScene(device, sc.id) } label: {
                        HStack(spacing: 6) {
                            Image(systemName: SceneStyle.symbol(sc.id))
                                .font(.system(size: 11, weight: .semibold))
                                .foregroundStyle(active ? Color.white : ScenePalette.colors(sc.id).first ?? .white)
                                .frame(width: 16)
                            Text(sc.id == "northern" ? "Сияние" : sc.name).font(.system(size: 11, weight: .semibold))
                                .lineLimit(1).minimumScaleFactor(0.75)
                                .foregroundStyle(active ? Color.white : HomeStyle.text)
                            Spacer(minLength: 0)
                        }
                        .padding(.horizontal, 9).frame(height: 30)
                        .background(Capsule().fill(active ? AnyShapeStyle(HomeStyle.accentGradient) : AnyShapeStyle(HomeStyle.text.opacity(0.06))))
                        .overlay(Capsule().strokeBorder(HomeStyle.text.opacity(active ? 0.35 : 0.10), lineWidth: 0.6))
                        .shadow(color: active ? HomeStyle.coral.opacity(0.55) : .clear, radius: 10)
                        .contentShape(Capsule())
                    }
                    .buttonStyle(.plain)
                    .help(sc.name)
                }
            }
        }
    }
}

enum SceneStyle {
    static func symbol(_ id: String) -> String {
        switch id {
        case "northern": return "sparkles"
        case "romance": return "heart.fill"
        case "fire", "candle": return "flame.fill"
        case "lava_lamp": return "drop.fill"
        case "night": return "moon.stars.fill"
        case "reading": return "book.fill"
        case "rainbow": return "rainbow"
        case "breath": return "wind"
        case "pulse": return "waveform.path.ecg"
        case "pendulum": return "metronome.fill"
        case "summer": return "sun.max.fill"
        case "christmas_tree": return "tree.fill"
        case "miracle": return "wand.and.stars"
        case "christmas": return "snowflake"
        case "party": return "party.popper.fill"
        case "jungle": return "leaf.fill"
        case "ocean", "sea": return "water.waves"
        default: return "sparkles"
        }
    }
    static func color(_ id: String) -> Color {
        switch id {
        case "northern": return .mint
        case "romance": return .pink
        case "fire", "candle", "lava_lamp": return .orange
        case "night": return .indigo
        case "reading", "summer": return .yellow
        case "rainbow", "party", "miracle": return .purple
        case "christmas_tree", "jungle": return .green
        case "christmas", "ocean", "sea": return .cyan
        default: return .white.opacity(0.8)
        }
    }
}

// MARK: - Выбор устройств для виджета

struct WidgetDevicesView: View {
    /// widget — что показывать в виджете; pc — группа «Вместе с ПК»
    enum Mode { case widget, pc }

    @EnvironmentObject private var model: HomeModel
    var mode: Mode = .widget
    var scrollable = true
    let done: () -> Void
    @State private var picked: Set<String>
    @State private var turnOff = SharedStore.pcLinkedTurnOff

    init(mode: Mode = .widget, scrollable: Bool = true, done: @escaping () -> Void) {
        self.mode = mode
        self.scrollable = scrollable
        self.done = done
        _picked = State(initialValue: Set(mode == .pc ? SharedStore.pcLinkedDeviceIDs : SharedStore.widgetDeviceIDs))
    }

    private var hint: String {
        switch mode {
        case .widget:
            return picked.isEmpty
                ? "Ничего не выбрано — виджет показывает устройства по своим настройкам (комната, «Только свет»)."
                : "Выбрано: \(picked.count). В средний виджет помещается 5, в большой — 8."
        case .pc:
            return "Отмеченные устройства включаются сами, когда включается компьютер — кнопкой из виджета или на самом ПК. Работает, пока Mac включён и приложение запущено."
        }
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack(alignment: .firstTextBaseline) {
                Text(mode == .pc ? "Вместе с ПК" : "Виджет").font(.system(size: 30, weight: .bold)).foregroundStyle(HomeStyle.text)
                Spacer()
                DoneButton(action: done)
            }
            .padding([.horizontal, .top], 20)
            Text(hint)
                .fixedSize(horizontal: false, vertical: true)
                .font(.system(size: 12)).foregroundStyle(.secondary)
                .padding(.horizontal, 20).padding(.top, 6).padding(.bottom, 10)
            if scrollable { ScrollView { list } } else { list }
        }
    }

    private var list: some View {
                VStack(alignment: .leading, spacing: 18) {
                    if mode == .pc {
                        HStack {
                            Text("Выключать, когда ПК выключится").font(.system(size: 13, weight: .medium)).foregroundStyle(HomeStyle.text)
                            Spacer()
                            Toggle("", isOn: $turnOff).toggleStyle(.switch).labelsHidden().controlSize(.small)
                                .onChange(of: turnOff) { _, v in SharedStore.pcLinkedTurnOff = v }
                        }
                        .padding(.horizontal, 11).frame(height: 46)
                        .background(RoundedRectangle(cornerRadius: 14, style: .continuous).fill(HomeStyle.text.opacity(0.07)))
                    }
                    if let info = model.info {
                        ForEach(info.devicesByRoom(\.canToggle), id: \.title) { section in
                            VStack(alignment: .leading, spacing: 6) {
                                Text(section.title).font(.title3.weight(.bold)).foregroundStyle(HomeStyle.text)
                                VStack(spacing: 0) {
                                    ForEach(section.devices) { d in
                                        row(d)
                                        if d.id != section.devices.last?.id {
                                            Divider().padding(.leading, 52)
                                        }
                                    }
                                }
                                .background(RoundedRectangle(cornerRadius: 14, style: .continuous).fill(HomeStyle.text.opacity(0.07)))
                            }
                        }
                    } else {
                        ProgressView().frame(maxWidth: .infinity).padding(.top, 40)
                    }
                    if !picked.isEmpty {
                        Button("Сбросить выбор") { picked = []; save() }
                            .buttonStyle(.plain).font(.system(size: 13, weight: .medium)).foregroundStyle(.orange)
                            .frame(maxWidth: .infinity)
                    }
                }
                .padding([.horizontal, .bottom], 20)
    }

    private func row(_ d: Device) -> some View {
        HStack(spacing: 12) {
            DeviceIcon(symbol: d.symbol, isOn: picked.contains(d.id), tint: d.tint, size: 30)
            Text(d.name).font(.system(size: 13, weight: .medium)).foregroundStyle(HomeStyle.text)
            Spacer()
            Toggle("", isOn: Binding(
                get: { picked.contains(d.id) },
                set: { on in
                    if on { picked.insert(d.id) } else { picked.remove(d.id) }
                    save()
                }))
            .toggleStyle(.switch).labelsHidden().controlSize(.small)
        }
        .padding(.horizontal, 11).frame(height: 46)
        .contentShape(Rectangle())
    }

    private func save() {
        if mode == .pc { SharedStore.pcLinkedDeviceIDs = Array(picked) } else { SharedStore.widgetDeviceIDs = Array(picked) }
    }
}

// MARK: - Плитка группы «Вместе с ПК»


// MARK: - Заголовок комнаты

struct RoomHeader: View {
    let title: String
    let devices: [Device]
    var toggle: ((Bool) -> Void)? = nil

    private var symbol: String {
        let n = title.lowercased()
        if n.contains("спальн") { return "bed.double.fill" }
        if n.contains("гостин") || n.contains("зал") { return "sofa.fill" }
        if n.contains("кухн") { return "fork.knife" }
        if n.contains("ванн") || n.contains("санузел") || n.contains("туалет") { return "shower.fill" }
        if n.contains("прихож") || n.contains("коридор") { return "door.left.hand.closed" }
        if n.contains("кабинет") { return "desktopcomputer" }
        if n.contains("детск") { return "teddybear.fill" }
        return "square.split.bottomrightquarter.fill"
    }

    var body: some View {
        let onCount = devices.filter(\.isOn).count
        HStack(spacing: 8) {
            Image(systemName: symbol).font(.system(size: 15, weight: .semibold)).foregroundStyle(HomeStyle.text.opacity(0.7))
            Text(title.uppercased()).font(HomeStyle.caps(12)).tracking(1.6).foregroundStyle(HomeStyle.text.opacity(0.7))
            Spacer()
            Button { toggle?(onCount == 0) } label: {
                HStack(spacing: 5) {
                    Text(onCount == 0 ? "Всё выключено" : "Включено \(onCount) из \(devices.count)")
                        .contentTransition(.numericText())
                    Image(systemName: "power").font(.system(size: 10, weight: .bold))
                }
                .font(.system(size: 12, weight: .medium)).foregroundStyle(HomeStyle.text.opacity(0.55))
                .padding(.horizontal, 9).frame(height: 24)
                .background(Capsule().fill(HomeStyle.text.opacity(0.08)))
            }
            .buttonStyle(.plain)
            .disabled(toggle == nil)
            .help(onCount == 0 ? "Включить всё в комнате" : "Выключить всё в комнате")
        }
    }
}

/// Сетка в две колонки без ленивой загрузки (её умеет рисовать и превью)
struct TwoColumns<Item: Identifiable, Cell: View>: View {
    let items: [Item]
    @ViewBuilder let cell: (Item) -> Cell

    var body: some View {
        let rows = stride(from: 0, to: items.count, by: 2).map { Array(items[$0..<min($0 + 2, items.count)]) }
        Grid(horizontalSpacing: 10, verticalSpacing: 10) {
            ForEach(rows.indices, id: \.self) { r in
                GridRow {
                    ForEach(rows[r]) { cell($0).frame(maxWidth: .infinity) }
                    if rows[r].count == 1 { Color.clear.frame(maxWidth: .infinity, maxHeight: 1) }
                }
            }
        }
    }
}

/// Ползунок яркости: у края палец/курсор почти никогда не доходит до последнего пикселя,
/// поэтому верхние 5 % — это 100 %
func snapLevel(_ raw: Double) -> Double {
    let v = min(100, max(0, raw)).rounded()
    return v >= 95 ? 100 : v
}


extension Notification.Name {
    /// Стрелки в окошке лампы: object — шаг яркости (+10 / −10)
    static let panelArrow = Notification.Name("panelArrow")
}

/// Кружок цвета; выбранный — с обводкой
struct ColorDot: View {
    let color: Color
    var selected = false
    var outlined = false
    var body: some View {
        Circle().fill(color).frame(width: 30, height: 30)
            .overlay(Circle().stroke(Color.primary.opacity(outlined ? 0.15 : 0)))
            .overlay(Circle().strokeBorder(HomeStyle.text.opacity(0.95), lineWidth: 2).padding(-5).opacity(selected ? 1 : 0))
            .shadow(color: color.opacity(selected ? 0.8 : 0), radius: 10)
            .animation(.easeOut(duration: 0.15), value: selected)
    }

    static func nearestHue(_ h: Int, in list: [Int]) -> Int? {
        func dist(_ a: Int, _ b: Int) -> Int { let d = abs(a - b) % 360; return min(d, 360 - d) }
        guard let best = list.min(by: { dist($0, h) < dist($1, h) }), dist(best, h) <= 20 else { return nil }
        return best
    }
    static func hue(ofRGB rgb: Int) -> Int {
        let c = NSColor(red: CGFloat((rgb >> 16) & 255) / 255, green: CGFloat((rgb >> 8) & 255) / 255,
                        blue: CGFloat(rgb & 255) / 255, alpha: 1)
        return Int((c.hueComponent * 360).rounded())
    }
}

/// Процент крупно внутри ползунка, пока его тянут
struct SliderPercent: View {
    let level: Double
    var darkText = false
    var body: some View {
        Text("\(Int(level))%")
            .font(.system(size: 22, weight: .semibold)).monospacedDigit()
            .foregroundStyle(level > 82 && darkText ? Color.black.opacity(0.75) : Color.primary)
            .frame(maxHeight: .infinity, alignment: .top)
            .padding(.top, 18)
            .transition(.opacity)
    }
}


/// Круглая кнопка питания: включено — зелёная, выключено — белая
struct PowerCircle: View {
    let on: Bool
    var size: CGFloat = 30
    var body: some View {
        Image(systemName: "power")
            .font(.system(size: size * 0.43, weight: .bold))
            .foregroundStyle(on ? Color.white : HomeStyle.text.opacity(0.85))
            .frame(width: size, height: size)
            .background(Circle().fill(on ? HomeStyle.coral : HomeStyle.text.opacity(0.08)))
            .overlay(Circle().strokeBorder(on ? Color.white.opacity(0.5) : HomeStyle.text.opacity(0.2), lineWidth: 0.7))
            .shadow(color: on ? HomeStyle.coral.opacity(0.7) : .clear, radius: 8)
            .animation(.spring(duration: 0.25), value: on)
    }
}
