import SwiftUI

/// Главное окно: боковая панель с разделами и широкая сетка плиток.
/// Окно меняет размер и разворачивается на весь экран. Всплывающее окно в строке меню —
/// отдельное, компактное (`MenuContent`).
struct MainView: View {
    @EnvironmentObject private var model: HomeModel
    @ObservedObject private var lamp = Yeelight.shared

    enum Section: Hashable {
        case home, favorites, room(String), scenarios, computer, settings
        case widgetDevices, pcGroup, token
    }
    @State private var section: Section = .home
    @Namespace private var selection

    var body: some View {
        Group {
            if model.needsToken || section == .token {
                ScrollView {
                    TokenSetupView(done: { section = .home }, canCancel: model.hasToken || section == .token)
                        .frame(maxWidth: 560)
                        .background(TileBackground(isOn: false, radius: 16))
                        .padding(40)
                }
                .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else {
                HStack(spacing: 0) {
                    // парящая стеклянная панель, как в новых macOS
                    sidebar.frame(width: 232)
                        // своя «стеклянная» панель: системное стекло в неактивном окне светлеет и сереет,
                        // а эта одинаковая всегда — тёмная заливка и тонкий блик по краю
                        .background(SidebarGlass())
                        // панель начинается ниже кнопок окна (закрыть/свернуть/развернуть) — они над ней, не на краю
                        .padding(.horizontal, 8).padding(.vertical, 38)
                    content.frame(maxWidth: .infinity, maxHeight: .infinity)
                }
            }
        }
        .background(HomeStyle.background)
        // содержимое — под заголовком окна: кнопки-светофор стоят прямо поверх, без отдельной полосы
        .ignoresSafeArea()
        .focusEffectDisabled()
    }

    // MARK: боковая панель

    private var sidebar: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack(spacing: 10) {
                Image(nsImage: NSApp.applicationIconImage).resizable().frame(width: 34, height: 34)
                VStack(alignment: .leading, spacing: 0) {
                    Text(SharedStore.appTitle).font(.system(size: 17, weight: .bold, design: .rounded))
                    Text("свет и рабочее место").font(.system(size: 11)).foregroundStyle(.secondary)
                }
            }
            .padding(.horizontal, 16).padding(.top, 18).padding(.bottom, 18)

            scroller {
                VStack(alignment: .leading, spacing: 2) {
                    item(.home, model.skipYandex ? "Рабочее место" : "Весь дом", model.skipYandex ? "desktopcomputer" : "house.fill")
                    // компьютер с Windows: включение, рабочий стол, подсветка ПК
                    item(.computer, "Компьютер", "pc")
                    if !model.skipYandex {
                    if !favorites.isEmpty { item(.favorites, "Избранное", "star.fill") }
                    if let info = model.info, !(info.scenarios ?? []).filter({ $0.isActive != false }).isEmpty {
                        item(.scenarios, "Сценарии", "play.circle.fill")
                    }

                    caption("КОМНАТЫ")
                    }
                    ForEach(model.skipYandex ? [] : (model.info?.orderedRooms ?? [])) { room in
                        let devices = (model.info?.devices ?? []).filter { $0.room == room.id && $0.canToggle }
                        if !devices.isEmpty {
                            item(.room(room.id), room.name, RoomHeader.symbol(for: room.name),
                                 badge: devices.filter(\.isOn).count)
                        }
                    }
                }
                .padding(.horizontal, 10)
            }

            Spacer(minLength: 8)
            VStack(alignment: .leading, spacing: 8) {
                HStack(spacing: 6) {
                    if !model.skipYandex { StatusDot(title: "ОБЛАКО", ok: model.info == nil ? nil : model.error == nil) }
                    StatusDot(title: "СЕТЬ", ok: lamp.reachable)
                }
                item(.settings, "Настройки", "gearshape.fill")
            }
            .padding(.horizontal, 10).padding(.bottom, 14)
        }
        .frame(maxHeight: .infinity, alignment: .top)
    }

    private func caption(_ text: String) -> some View {
        Text(text).font(HomeStyle.caps(10)).tracking(1.4).foregroundStyle(.secondary)
            .padding(.horizontal, 10).padding(.top, 18).padding(.bottom, 6)
    }

    private func item(_ s: Section, _ title: String, _ symbol: String, badge: Int = 0) -> some View {
        let selected = section == s
        return Button { withAnimation(.spring(duration: 0.35, bounce: 0.25)) { section = s } } label: {
            HStack(spacing: 10) {
                Image(systemName: symbol).font(.system(size: 13, weight: .semibold))
                    .foregroundStyle(HomeStyle.coral)
                    .frame(width: 20)
                Text(title).font(.system(size: 13, weight: .medium)).lineLimit(1)
                    .foregroundStyle(HomeStyle.text)
                    .fontWeight(selected ? .semibold : .medium)
                Spacer(minLength: 0)
                if badge > 0 {
                    Text("\(badge)").font(HomeStyle.mono(11)).foregroundStyle(.secondary)
                }
            }
            .padding(.horizontal, 10).frame(height: 32)
            .background {
                if selected {
                    // стекло с тонкой коралловой обводкой (без сплошной заливки)
                    GlassShape(shape: RoundedRectangle(cornerRadius: 10, style: .continuous), interactive: true)
                        .overlay(RoundedRectangle(cornerRadius: 10, style: .continuous).strokeBorder(HomeStyle.coral, lineWidth: 1.5))
                        .matchedGeometryEffect(id: "selection", in: selection)
                }
            }
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
    }

    // MARK: содержимое

    @ViewBuilder private var content: some View {
        switch section {
        case .settings:
            SettingsView(openToken: { section = .token }, openWidget: { section = .widgetDevices },
                         openPCGroup: { section = .pcGroup }) { section = .home }
                .frame(maxWidth: 760).frame(maxWidth: .infinity)
        case .widgetDevices:
            WidgetDevicesView { section = .settings }.frame(maxWidth: 760).frame(maxWidth: .infinity)
        case .pcGroup:
            WidgetDevicesView(mode: .pc) { section = .computer }.frame(maxWidth: 760).frame(maxWidth: .infinity)
        default:
            scroller {
                VStack(alignment: .leading, spacing: 26) {
                    UpdateBanner()
                    header
                    sectionBody
                }
                .padding(.horizontal, 32).padding(.vertical, 28)
                .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
            }
        }
    }

    @ViewBuilder private func scroller<C: View>(@ViewBuilder _ c: () -> C) -> some View {
        if widgetPreviewRender { c() } else { ScrollView { c() } }
    }

    private var title: String {
        switch section {
        case .home: return model.skipYandex ? "Рабочее место" : "Весь дом"
        case .favorites: return "Избранное"
        case .scenarios: return "Сценарии"
        case .computer: return "Компьютер"
        case .room(let id): return model.info?.rooms.first { $0.id == id }?.name ?? "Комната"
        default: return ""
        }
    }

    private var header: some View {
        HStack(alignment: .center, spacing: 12) {
            Text(title).font(.system(size: 30, weight: .bold, design: .rounded))
            Spacer()
            if let info = model.info, !model.skipYandex, section != .computer { summary(info) }
            if !model.skipYandex, section != .computer { AllColorsButton() }
            if model.loading { ProgressView().controlSize(.small) }
            CircleButton(symbol: "arrow.clockwise", help: "Обновить") { Task { await model.refresh() } }
        }
    }

    private func summary(_ info: UserInfo) -> some View {
        let lightsOn = info.lights.filter(\.isOn).count
        let temp = info.sensors.first { $0.instance == "temperature" }
        let hum = info.sensors.first { $0.instance == "humidity" }
        let ac = info.devices.first(where: \.isAC)
        return HStack(spacing: 8) {
            SummaryChip(symbol: lightsOn > 0 ? "lightbulb.fill" : "lightbulb", tint: HomeStyle.coral,
                        title: "Освещение", value: lightsOn > 0 ? "Горит \(lightsOn)" : "Выключено",
                        help: lightsOn > 0 ? "Выключить весь свет" : nil,
                        action: lightsOn > 0 ? { model.allLights(false) } : nil)
            if let temp {
                SummaryChip(symbol: "thermometer.medium", tint: HomeStyle.violet, title: "Климат",
                            value: [temp.formatted, hum?.formatted].compactMap { $0 }.joined(separator: " · "),
                            help: ac.map { "Открыть «\($0.name)»" },
                            action: ac.map { d in { LightPanel.show(deviceID: d.id) } })
            }
        }
    }

    private var favorites: [Device] {
        let fav = Set(SharedStore.favorites)
        return SharedStore.sorted((model.info?.devices ?? []).filter { fav.contains($0.id) && $0.canToggle })
    }

    @ViewBuilder private var sectionBody: some View {
        if section == .computer {
            ComputerPage { section = .pcGroup }
        } else if let info = model.info, !model.skipYandex {
            switch section {
            case .home:
                if SharedStore.pcConfig.isSet {
                    VStack(alignment: .leading, spacing: 12) {
                        HStack(spacing: 8) {
                            Image(systemName: "desktopcomputer").font(.system(size: 13, weight: .semibold)).foregroundStyle(HomeStyle.coral)
                            Text("КОМПЬЮТЕР").font(HomeStyle.caps(12)).tracking(1.6).foregroundStyle(HomeStyle.text.opacity(0.7))
                        }
                        if widgetPreviewRender {
                            FixedGrid(items: [PCSlot(id: 0)], columns: 3) { _ in PCTile() }
                        } else {
                            LazyVGrid(columns: [GridItem(.adaptive(minimum: 240, maximum: 340), spacing: 14)], alignment: .leading, spacing: 14) {
                                PCTile()
                                PCGroupTile(info: info) { section = .pcGroup }
                            }
                        }
                    }
                }
                if !favorites.isEmpty { block("Избранное", symbol: "star.fill", devices: favorites) }
                ForEach(info.devicesByRoom(\.canToggle), id: \.title) { room in
                    VStack(alignment: .leading, spacing: 12) {
                        RoomHeader(title: room.title, devices: room.devices) { on in
                            model.switchDevices(room.devices.filter(\.isOnline).map(\.id), on: on)
                        }
                        tiles(room.devices)
                    }
                }
            case .favorites:
                tiles(favorites)
            case .room(let id):
                let devices = SharedStore.sorted(info.devices.filter { $0.room == id && $0.canToggle })
                RoomHeader(title: "", devices: devices) { on in
                    model.switchDevices(devices.filter(\.isOnline).map(\.id), on: on)
                }
                tiles(devices)
            case .scenarios:
                ScenarioGrid(scenarios: (info.scenarios ?? []).filter { $0.isActive != false })
            case .computer:
                HStack(spacing: 14) {
                    PCTile().frame(maxWidth: 360)
                    PCGroupTile(info: info) { section = .pcGroup }.frame(maxWidth: 360)
                    Spacer()
                }
            default:
                EmptyView()
            }
        } else if !model.hasToken || model.skipYandex {
            // без Умного дома Яндекса: ПК и лампа по сети работают, устройств Яндекса нет
            VStack(alignment: .leading, spacing: 14) {
                if SharedStore.pcConfig.isSet { PCTile().frame(maxWidth: 360) }
                if !model.skipYandex { NoYandexCard { section = .token } }
            }
        } else if model.loading {
            ProgressView().frame(maxWidth: .infinity).padding(.top, 60)
        } else if let e = model.error {
            Label(e, systemImage: "exclamationmark.triangle.fill").foregroundStyle(.orange)
        }
    }

    private func block(_ title: String, symbol: String, devices: [Device]) -> some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack(spacing: 8) {
                Image(systemName: symbol).font(.system(size: 13, weight: .semibold)).foregroundStyle(HomeStyle.coral)
                Text(title.uppercased()).font(HomeStyle.caps(12)).tracking(1.6).foregroundStyle(HomeStyle.text.opacity(0.7))
            }
            tiles(devices)
        }
    }

    /// Сетка плиток под ширину окна
    @ViewBuilder private func tiles(_ devices: [Device]) -> some View {
        let ids = devices.map(\.id)
        if widgetPreviewRender {
            // превью не рисует LazyVGrid — фиксированные три колонки
            FixedGrid(items: devices, columns: 3) { DeviceTileButton(device: $0, neighbors: ids) }
        } else {
            LazyVGrid(columns: [GridItem(.adaptive(minimum: 240, maximum: 340), spacing: 14)], alignment: .leading, spacing: 14) {
                ForEach(devices) { DeviceTileButton(device: $0, neighbors: ids) }
            }
        }
    }
}

/// Сценарии Яндекса плитками
struct ScenarioGrid: View {
    @EnvironmentObject private var model: HomeModel
    let scenarios: [Scenario]
    var body: some View {
        LazyVGrid(columns: [GridItem(.adaptive(minimum: 220, maximum: 320), spacing: 14)], alignment: .leading, spacing: 14) {
            ForEach(scenarios) { s in
                Button { model.runScenario(s) } label: {
                    HStack(spacing: 12) {
                        Image(systemName: "play.fill").font(.system(size: 13, weight: .bold)).foregroundStyle(.white)
                            .frame(width: 34, height: 34).background(Circle().fill(HomeStyle.violet))
                        Text(s.name).font(.system(size: 14, weight: .semibold)).foregroundStyle(HomeStyle.text).lineLimit(2)
                        Spacer(minLength: 0)
                    }
                    .padding(12).frame(height: 62)
                    .background(TileBackground(isOn: false))
                }
                .buttonStyle(.plain)
            }
        }
    }
}

/// Сетка с заданным числом колонок без ленивой загрузки (для превью)
struct FixedGrid<Item: Identifiable, Cell: View>: View {
    let items: [Item]
    let columns: Int
    @ViewBuilder let cell: (Item) -> Cell
    var body: some View {
        let rows = stride(from: 0, to: items.count, by: columns).map { Array(items[$0..<min($0 + columns, items.count)]) }
        Grid(horizontalSpacing: 14, verticalSpacing: 14) {
            ForEach(rows.indices, id: \.self) { r in
                GridRow {
                    ForEach(rows[r]) { cell($0).frame(maxWidth: .infinity) }
                    ForEach(0..<(columns - rows[r].count), id: \.self) { _ in Color.clear.frame(maxWidth: .infinity, maxHeight: 1) }
                }
            }
        }
    }
}


private struct PCSlot: Identifiable { let id: Int }




/// Панель слева: тёмная, чуть светлее фона, с тонким светлым бликом по краю — как стекло,
/// но не меняется, когда окно неактивно
struct SidebarGlass: View {
    var body: some View {
        let shape = RoundedRectangle(cornerRadius: 22, style: .continuous)
        shape.fill(HomeStyle.sidebar)
            .overlay(shape.strokeBorder(
                LinearGradient(colors: [Color.white.opacity(0.16), Color.white.opacity(0.04), Color.white.opacity(0.08)],
                               startPoint: .top, endPoint: .bottom), lineWidth: 1))
            .shadow(color: .black.opacity(0.35), radius: 12, y: 4)
    }
}

/// Плашка сверху: «Вышло обновление Deskly 2.6. Обновить?» — Да / Нет.
/// «Нет» прячет её до следующей версии; обновиться можно и потом, в настройках.
struct UpdateBanner: View {
    @ObservedObject private var updater = Updater.shared
    @AppStorage("dismissedUpdate") private var dismissed = ""

    var body: some View {
        if let latest = updater.latest, updater.available, dismissed != latest || updater.state == .updating {
            HStack(spacing: 14) {
                Image(systemName: "arrow.down.circle.fill").font(.system(size: 22)).foregroundStyle(HomeStyle.coral)
                VStack(alignment: .leading, spacing: 2) {
                    Text("Доступна версия \(latest)")
                        .font(.system(size: 14, weight: .semibold)).foregroundStyle(HomeStyle.text)
                    Group {
                        switch updater.state {
                        case .updating: Text("Устанавливаем — приложение перезапустится через пару минут")
                        case .failed(let e): Text(e).foregroundStyle(.orange)
                        default: Text("Обновить сейчас?")
                        }
                    }
                    .font(.system(size: 12)).foregroundStyle(.secondary).lineLimit(2)
                }
                Spacer(minLength: 12)
                if updater.state == .updating {
                    ProgressView().controlSize(.small)
                } else {
                    Button { dismissed = latest } label: {
                        Text("Нет").font(.system(size: 13, weight: .semibold)).foregroundStyle(HomeStyle.text)
                            .padding(.horizontal, 16).frame(height: 32)
                            .background(Capsule().fill(HomeStyle.text.opacity(0.06)))
                            .overlay(Capsule().strokeBorder(HomeStyle.border, lineWidth: 1))
                    }
                    .buttonStyle(.plain)
                    Button { updater.update() } label: {
                        Text("Обновить").font(.system(size: 13, weight: .semibold)).foregroundStyle(.white)
                            .padding(.horizontal, 16).frame(height: 32)
                            .background(Capsule().fill(HomeStyle.coral))
                    }
                    .buttonStyle(.plain)
                }
            }
            .padding(.horizontal, 18).padding(.vertical, 14)
            .background(RoundedRectangle(cornerRadius: 16, style: .continuous).fill(HomeStyle.text.opacity(0.05)))
            .overlay(RoundedRectangle(cornerRadius: 16, style: .continuous).strokeBorder(HomeStyle.coral.opacity(0.6), lineWidth: 1.5))
            .transition(.move(edge: .top).combined(with: .opacity))
        }
    }
}

/// Карточка «Умный дом Яндекса не подключён» — для тех, кто пропустил подключение
struct NoYandexCard: View {
    let connect: () -> Void
    var body: some View {
        HStack(spacing: 16) {
            Image(systemName: "house").font(.system(size: 22, weight: .semibold)).foregroundStyle(HomeStyle.coral)
                .frame(width: 48, height: 48).background(Circle().fill(HomeStyle.text.opacity(0.06)))
            VStack(alignment: .leading, spacing: 3) {
                Text("Умный дом Яндекса не подключён").font(.system(size: 15, weight: .semibold)).foregroundStyle(HomeStyle.text)
                Text("Лампа на мониторе, цвета экрана и компьютер работают и без него. Если появится — подключите.")
                    .font(.system(size: 12)).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            }
            Spacer(minLength: 12)
            Button(action: connect) {
                Text("Подключить").font(.system(size: 13, weight: .semibold)).foregroundStyle(.white)
                    .padding(.horizontal, 16).frame(height: 32).background(Capsule().fill(HomeStyle.coral))
            }
            .buttonStyle(.plain)
        }
        .padding(18)
        .frame(maxWidth: 620, alignment: .leading)
        .background(TileBackground(isOn: false, radius: 16))
    }
}

/// Раздел «Компьютер»: включение и рабочий стол ПК, «Вместе с ПК», подсветка ПК (Deskly на Windows)
struct ComputerPage: View {
    @EnvironmentObject private var model: HomeModel
    @ObservedObject private var lan = LanPresence.shared
    let openGroup: () -> Void

    var body: some View {
        VStack(alignment: .leading, spacing: 18) {
            if SharedStore.pcConfig.isSet {
                HStack(spacing: 14) {
                    PCTile().frame(maxWidth: 360)
                    if let info = model.info, !model.skipYandex { PCGroupTile(info: info, open: openGroup).frame(maxWidth: 360) }
                }
            } else {
                hint("desktopcomputer", "Включение ПК не настроено",
                     "Укажите MAC-адрес и IP компьютера в Настройки → Компьютер — и включайте его отсюда одним нажатием.")
            }
            if lan.remoteRgb != nil {
                RemoteRgbCard()
            } else {
                hint("rainbow", "Подсветка ПК",
                     "Появится здесь, когда на компьютере с Windows запущен Deskly (1.6 или новее) с OpenRGB или док-станцией MCHOSE — в той же домашней сети.")
            }
        }
    }

    private func hint(_ symbol: String, _ title: String, _ text: String) -> some View {
        HStack(alignment: .top, spacing: 14) {
            Image(systemName: symbol).font(.system(size: 18, weight: .semibold)).foregroundStyle(HomeStyle.coral)
                .frame(width: 40, height: 40).background(Circle().fill(HomeStyle.text.opacity(0.06)))
            VStack(alignment: .leading, spacing: 4) {
                Text(title).font(.system(size: 14, weight: .semibold)).foregroundStyle(HomeStyle.text)
                Text(text).font(.system(size: 12)).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            }
        }
        .padding(16)
        .frame(maxWidth: 520, alignment: .leading)
        .background(TileBackground(isOn: false, radius: 16))
    }
}
