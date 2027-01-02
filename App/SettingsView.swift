import SwiftUI

// MARK: - Настройки: всё в одном месте

struct SettingsView: View {
    @EnvironmentObject private var model: HomeModel
    @ObservedObject private var lamp = Yeelight.shared
    @ObservedObject private var screen = ScreenSync.shared
    @ObservedObject private var lan = LanPresence.shared
    @ObservedObject private var updater = Updater.shared
    @State private var confirmUpdate = false
    let openToken: () -> Void
    let openWidget: () -> Void
    let openPCGroup: () -> Void
    let done: () -> Void


    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack(alignment: .firstTextBaseline) {
                Text("Настройки").font(.system(size: 30, weight: .heavy, design: .rounded)).foregroundStyle(HomeStyle.text)
                Spacer()
                DoneButton(action: done)
            }
            .padding([.horizontal, .top], 20).padding(.bottom, 12)
            scroller {
                VStack(alignment: .leading, spacing: 20) {
                    section("Обновления", "arrow.down.circle.fill") {
                        row("Версия", value: updater.current)
                        divider
                        // состояние проверки: проверяем / обновлений нет / найдено обновление
                        HStack(spacing: 8) {
                            switch updater.state {
                            case .checking:
                                ProgressView().controlSize(.small)
                                Text("Проверяем…").font(.system(size: 13, weight: .medium))
                            case .updating:
                                ProgressView().controlSize(.small)
                                Text("Устанавливаем — приложение перезапустится через пару минут").font(.system(size: 13, weight: .medium))
                            default:
                                if updater.available {
                                    Image(systemName: "sparkles").foregroundStyle(HomeStyle.coral)
                                    Text("Доступна версия \(updater.latest ?? "")").font(.system(size: 13, weight: .semibold))
                                } else if updater.lastCheck != nil {
                                    Image(systemName: "checkmark.circle.fill").foregroundStyle(HomeStyle.okGreen)
                                    Text("Обновлений нет").font(.system(size: 13, weight: .medium))
                                } else {
                                    Text("Ещё не проверяли").font(.system(size: 13, weight: .medium)).foregroundStyle(.secondary)
                                }
                            }
                            Spacer()
                            if updater.available {
                                Button { updater.update() } label: {
                                    Text("Обновить").font(.system(size: 12, weight: .semibold)).foregroundStyle(.white)
                                        .padding(.horizontal, 14).frame(height: 28).background(Capsule().fill(HomeStyle.coral))
                                }
                                .buttonStyle(.plain)
                                .disabled(updater.state == .updating)
                            } else {
                                Button(updater.lastCheck == nil ? "Проверить" : "Проверить снова") { Task { await updater.check() } }
                                    .controlSize(.small).disabled(updater.state == .checking)
                            }
                        }
                        .foregroundStyle(HomeStyle.text)
                        .padding(.horizontal, 11).frame(height: 46)
                        if updater.available, let notes = updater.notes, !notes.isEmpty {
                            divider
                            Text(notes).font(.system(size: 11)).foregroundStyle(.secondary)
                                .lineLimit(8).fixedSize(horizontal: false, vertical: true).padding(11)
                        }
                        if case .failed(let msg) = updater.state {
                            divider
                            Text(msg).font(.system(size: 11)).foregroundStyle(.orange).padding(11)
                                .fixedSize(horizontal: false, vertical: true)
                        }
                    }
                    .alert("Установить обновление \(updater.latest ?? "")?", isPresented: $confirmUpdate) {
                        Button("Установить") { updater.update() }
                        Button("Отмена", role: .cancel) {}
                    } message: {
                        Text("Приложение скачает новый код с GitHub, соберётся заново (пара минут) и перезапустится.")
                    }

                    // один раздел: включить/выключить Умный дом, под ним — его настройки
                    section("Умный дом Яндекса", "house.fill") {
                        toggleRow("Показывать Умный дом", isOn: Binding(get: { !model.skipYandex }, set: { model.skipYandex = !$0 }))
                        if model.skipYandex {
                            Text("Выключен: остаются компьютер, лампа на мониторе и цвета экрана.")
                                .font(.system(size: 11)).foregroundStyle(.secondary).padding(.horizontal, 11).padding(.bottom, 10)
                        } else {
                            divider
                        row("Умный дом", value: model.info.map { let n = $0.devices.count; return "\(n) " + (n % 10 == 1 && n % 100 != 11 ? "устройство" : (2...4).contains(n % 10) && !(12...14).contains(n % 100) ? "устройства" : "устройств") } ?? "—")
                        divider
                        button("Сменить ключ Яндекса", symbol: "key.fill", action: openToken)
                        divider
                        button("Открыть Умный дом в браузере", symbol: "safari") {
                            NSWorkspace.shared.open(URL(string: "https://yandex.ru/iot")!)
                        }
                        }
                    }

                    if !model.skipYandex {
                    section("Виджет", "square.grid.2x2.fill") {
                        WidgetDevicesSettings()
                    }
                    }

                    // один набор цветов — и для «любимых» в панелях ламп, и для «Один цвет»
                    section("Цвета", "paintpalette.fill") {
                        FavoriteColorsSettingsRow()
                        if !model.skipYandex {
                            Divider().padding(.leading, 11)
                            OneColorSettings()
                        }
                    }

                    section("Цвета экрана", "display") {
                        toggleRow("Цвета экрана сзади", isOn: Binding(get: { screen.enabled },
                                                                       set: { $0 ? screen.start() : screen.stop() }))
                        if let r = lan.remoteText {
                            Text(r).font(.system(size: 11)).foregroundStyle(.secondary)
                                .padding(.horizontal, 11).padding(.bottom, 10)
                        }
                        if ScreenSync.screens.count > 1 {
                            divider
                            ScreenPicker().padding(.horizontal, 11).frame(height: 44)
                        }
                    }

                    section("Компьютер", "desktopcomputer") {
                        PCSettings(openPCGroup: openPCGroup)
                    }

                    Button("Выйти из \(SharedStore.appTitle)") { NSApp.terminate(nil) }
                        .buttonStyle(.plain).font(.system(size: 13, weight: .medium)).foregroundStyle(.red)
                        .frame(maxWidth: .infinity)
                }
                .padding([.horizontal, .bottom], 20)
            }
        }
    }

    /// Превью не умеет рисовать ScrollView — там без прокрутки
    @ViewBuilder private func scroller<C: View>(@ViewBuilder _ c: () -> C) -> some View {
        if widgetPreviewRender { c() } else { ScrollView { c() } }
    }

    // MARK: строительные блоки

    private var divider: some View { Divider().padding(.leading, 11) }

    private func section<C: View>(_ title: String, _ symbol: String, @ViewBuilder _ content: () -> C) -> some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack(spacing: 7) {
                // значок фиксированной ширины — заголовки разделов начинаются ровно
                Image(systemName: symbol).frame(width: 16)
                Text(title.uppercased()).tracking(1.4)
            }
            .font(HomeStyle.caps(11))
            .foregroundStyle(HomeStyle.text.opacity(0.6))
            VStack(alignment: .leading, spacing: 0) { content() }
                .background(TileBackground(isOn: false, radius: 16))
        }
    }

    private func row(_ title: String, value: String) -> some View {
        HStack {
            Text(title).font(.system(size: 13, weight: .medium)).foregroundStyle(HomeStyle.text)
            Spacer()
            Text(value).font(.system(size: 12)).foregroundStyle(.secondary).lineLimit(1)
        }
        .padding(.horizontal, 11).frame(height: 44)
    }

    private func toggleRow(_ title: String, isOn: Binding<Bool>) -> some View {
        HStack {
            Text(title).font(.system(size: 13, weight: .medium)).foregroundStyle(HomeStyle.text)
            Spacer()
            Toggle("", isOn: isOn).toggleStyle(.switch).labelsHidden().controlSize(.small)
        }
        .padding(.horizontal, 11).frame(height: 44)
    }

    private func button(_ title: String, symbol: String, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            HStack {
                Image(systemName: symbol).frame(width: 18).foregroundStyle(HomeStyle.coral)
                Text(title).font(.system(size: 13, weight: .medium)).foregroundStyle(HomeStyle.text)
                Spacer()
                Image(systemName: "chevron.right").font(.system(size: 11, weight: .semibold)).foregroundStyle(.tertiary)
            }
            .padding(.horizontal, 11).frame(height: 44)
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
    }
}

struct DoneButton: View {
    let action: () -> Void
    var body: some View {
        Button("Готово", action: action)
            .buttonStyle(.plain)
            .font(.system(size: 13, weight: .semibold)).foregroundStyle(HomeStyle.inverse)
            .padding(.horizontal, 14).frame(height: 30)
            .background(Capsule().fill(HomeStyle.text))
    }
}

// MARK: - Подключение к Яндексу: три шага с кнопкой

struct TokenSetupView: View {
    @EnvironmentObject private var model: HomeModel
    let done: () -> Void
    let canCancel: Bool
    @State private var token = ""
    @State private var checking = false

    /// Приложение «Мой дом» на oauth.yandex.ru (доступ iot:view и iot:control).
    /// ID приложения не секрет: по нему Яндекс показывает, кто просит доступ.
    static let clientID = "e2facc28d9514149a45c020f4022726c"
    static var authURL: URL {
        URL(string: "https://oauth.yandex.ru/authorize?response_type=token&client_id=\(clientID)")!
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            HStack(spacing: 12) {
                Image(systemName: "house.fill").font(.system(size: 26, weight: .semibold)).foregroundStyle(.white)
                    .frame(width: 52, height: 52)
                    .background(RoundedRectangle(cornerRadius: 14, style: .continuous).fill(HomeStyle.coral))
                VStack(alignment: .leading, spacing: 2) {
                    Text("Подключите Умный дом Яндекса").font(.system(size: 20, weight: .bold)).foregroundStyle(HomeStyle.text)
                    Text("Это займёт минуту").font(.system(size: 13)).foregroundStyle(.secondary)
                }
            }

            step(1, "Нажмите кнопку — откроется страница Яндекса. Войдите и разрешите доступ к Умному дому.")
            Button { NSWorkspace.shared.open(Self.authURL) } label: {
                Label("Получить ключ на Яндексе", systemImage: "arrow.up.right.square")
                    .font(.system(size: 13, weight: .semibold)).foregroundStyle(.white)
                    .frame(maxWidth: .infinity).frame(height: 34)
                    .background(Capsule().fill(HomeStyle.coral))
            }
            .buttonStyle(.plain)

            step(2, "Яндекс покажет ключ (начинается на «y0_»). Скопируйте его.")
            step(3, "Вставьте сюда и нажмите «Подключить».")

            SecureField("y0_…", text: $token)
                .textFieldStyle(.roundedBorder)
                .onSubmit(save)
            if let error = model.error {
                Label(error, systemImage: "exclamationmark.triangle.fill").font(.caption).foregroundStyle(.orange)
                    .fixedSize(horizontal: false, vertical: true)
            }
            HStack {
                if canCancel { Button("Отмена", action: done) }
                else {
                    // у кого нет Умного дома Яндекса — приложение работает и без него
                    Button("Пропустить — без Умного дома Яндекса") { model.skipYandex = true; done() }
                        .buttonStyle(.plain).font(.system(size: 12, weight: .medium)).foregroundStyle(.secondary)
                }
                Spacer()
                if checking { ProgressView().controlSize(.small) }
                Button(action: save) {
                    Text("Подключить").font(.system(size: 13, weight: .semibold)).foregroundStyle(.white)
                        .padding(.horizontal, 16).frame(height: 32).background(Capsule().fill(HomeStyle.coral))
                }
                .buttonStyle(.plain)
                .keyboardShortcut(.defaultAction)
                .disabled(token.trimmingCharacters(in: .whitespaces).isEmpty || checking)
                .opacity(token.trimmingCharacters(in: .whitespaces).isEmpty || checking ? 0.5 : 1)
            }
            Text("Ключ хранится только на этом Mac и даёт доступ только к Умному дому. Отозвать его можно на id.yandex.ru → «Устройства и сервисы».")
                .font(.system(size: 11)).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
        }
        .padding(24)
    }

    private func step(_ n: Int, _ text: String) -> some View {
        HStack(alignment: .top, spacing: 10) {
            Text("\(n)").font(.system(size: 12, weight: .bold)).foregroundStyle(HomeStyle.text)
                .frame(width: 22, height: 22).background(Circle().fill(HomeStyle.text.opacity(0.18)))
            Text(text).font(.system(size: 13)).foregroundStyle(HomeStyle.text.opacity(0.9))
                .fixedSize(horizontal: false, vertical: true)
        }
    }

    private func save() {
        // можно вставить и ключ, и всю ссылку из адресной строки (…#access_token=…&…)
        var t = token.trimmingCharacters(in: .whitespacesAndNewlines)
        if let r = t.range(of: "access_token=") {
            t = String(t[r.upperBound...].prefix { $0 != "&" })
        }
        checking = true
        Task {
            if await model.saveToken(t) { token = ""; done() }
            checking = false
        }
    }
}


/// Настройки домашнего ПК: включение по сети и удалённый рабочий стол
struct PCSettings: View {
    let openPCGroup: () -> Void
    @State private var cfg = SharedStore.pcConfig
    @ObservedObject private var pc = PCController.shared

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            Text("Включение ПК по сети (Wake-on-LAN) и вход на его рабочий стол. В BIOS и Windows у ПК должно быть разрешено пробуждение по сети.")
                .font(.system(size: 11)).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                .padding(11)
            Divider().padding(.leading, 11)
            field("Название", "Домашний ПК", \.name)
            field("MAC-адрес", "AA:BB:CC:DD:EE:FF", \.mac)
            field("IP в домашней сети", "192.168.0.10", \.ip)
            field("Адрес дома в интернете", "необязательно, DDNS", \.ddnsHost)
            field("VPN в Tunnelblick", "необязательно", \.vpnName)
            HStack {
                Text("Файл рабочего стола").font(.system(size: 13, weight: .medium)).foregroundStyle(HomeStyle.text)
                Spacer()
                Text(cfg.rdpFile.isEmpty ? "по IP" : (cfg.rdpFile as NSString).lastPathComponent)
                    .font(.system(size: 12)).foregroundStyle(.secondary).lineLimit(1)
                Button("Выбрать…") { pickRDP() }.controlSize(.small)
                if !cfg.rdpFile.isEmpty { Button("×") { cfg.rdpFile = ""; save() }.controlSize(.small) }
            }
            .padding(.horizontal, 11).frame(height: 40)
            if cfg.isSet {
                Divider().padding(.leading, 11)
                HStack {
                    Text("Сейчас").font(.system(size: 13, weight: .medium)).foregroundStyle(HomeStyle.text)
                    Spacer()
                    Text(pc.status.title).font(.system(size: 12)).foregroundStyle(.secondary)
                }
                .padding(.horizontal, 11).frame(height: 40)
                if !HomeModel.shared.skipYandex {
                    Divider().padding(.leading, 11)
                    PCGroupSettings()
                }
            }
        }
    }

    /// Пробелы по краям убираем при сохранении, а не на каждое нажатие — иначе не набрать «Домашний ПК»
    private func field(_ title: String, _ placeholder: String, _ key: WritableKeyPath<PCConfig, String>) -> some View {
        HStack {
            Text(title).font(.system(size: 13, weight: .medium)).foregroundStyle(HomeStyle.text)
                .frame(width: 170, alignment: .leading)
            TextField(placeholder, text: Binding(get: { cfg[keyPath: key] },
                                                 set: { cfg[keyPath: key] = $0; save() }))
                .textFieldStyle(.roundedBorder).controlSize(.small)
        }
        .padding(.horizontal, 11).frame(height: 38)
    }

    @State private var saveTask: Task<Void, Never>?

    /// Сохраняем через полсекунды после последнего нажатия клавиши — не на каждую букву
    private func save() {
        saveTask?.cancel()
        saveTask = Task { @MainActor in
            try? await Task.sleep(for: .milliseconds(600))
            guard !Task.isCancelled else { return }
            var c = cfg
            for kp in [\PCConfig.name, \PCConfig.mac, \PCConfig.ip, \PCConfig.ddnsHost, \PCConfig.vpnName] { c[keyPath: kp] = c[keyPath: kp].trimmingCharacters(in: .whitespaces) }
            // роутер мог запомниться в фоне, пока открыты настройки — не затираем его
            c.homeRouterMAC = SharedStore.pcConfig.homeRouterMAC
            SharedStore.pcConfig = c
            PCController.shared.refresh()
        }
    }

    private func pickRDP() {
        let panel = NSOpenPanel()
        panel.allowedContentTypes = [.init(filenameExtension: "rdp") ?? .data]
        panel.canChooseDirectories = false
        if panel.runModal() == .OK, let url = panel.url { cfg.rdpFile = url.path; save() }
    }
}


/// «Вместе с ПК»: строка со стрелкой; по нажатию раскрывается список устройств
struct PCGroupSettings: View {
    @EnvironmentObject private var model: HomeModel
    @State private var picked = Set(SharedStore.pcLinkedDeviceIDs)
    @State private var turnOff = SharedStore.pcLinkedTurnOff
    @State private var expanded = false

    private var summary: String {
        let names = (model.info?.controllable ?? []).filter { picked.contains($0.id) }.map(\.name)
        return names.isEmpty ? "Не выбрано" : names.joined(separator: ", ")
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            Button { withAnimation(.snappy) { expanded.toggle() } } label: {
                HStack(spacing: 10) {
                    Image(systemName: "link").frame(width: 18).foregroundStyle(HomeStyle.coral)
                    Text("Вместе с ПК").font(.system(size: 13, weight: .medium)).foregroundStyle(HomeStyle.text)
                    Spacer(minLength: 12)
                    Text(summary).font(.system(size: 12)).foregroundStyle(.secondary).lineLimit(1)
                    Image(systemName: "chevron.right").font(.system(size: 11, weight: .semibold)).foregroundStyle(.tertiary)
                        .rotationEffect(.degrees(expanded ? 90 : 0))
                }
                .padding(.horizontal, 11).frame(height: 44).contentShape(Rectangle())
            }
            .buttonStyle(.plain)

            if expanded {
                Text("Отмеченные устройства включаются сами, когда включается компьютер — кнопкой в Deskly или на самом ПК.")
                    .font(.system(size: 11)).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                    .padding(.horizontal, 11).padding(.bottom, 8)
                Divider().padding(.leading, 11)
                HStack(spacing: 10) {
                    Image(systemName: "power").frame(width: 28).foregroundStyle(HomeStyle.coral)
                    Text("Выключать, когда ПК выключится").font(.system(size: 13, weight: .medium)).foregroundStyle(HomeStyle.text)
                    Spacer()
                    Toggle("", isOn: Binding(get: { turnOff }, set: { v in
                        guard v != turnOff else { return }
                        turnOff = v; SharedStore.pcLinkedTurnOff = v
                    })).toggleStyle(.switch).tint(HomeStyle.coral).labelsHidden().controlSize(.small)
                }
                .padding(.horizontal, 11).frame(height: 44)
                ForEach(model.info?.controllable ?? []) { d in
                    Divider().padding(.leading, 49)
                    DeviceToggleRow(device: d, isOn: Binding(
                        get: { picked.contains(d.id) },
                        set: { on in
                            guard on != picked.contains(d.id) else { return }
                            if on { picked.insert(d.id) } else { picked.remove(d.id) }
                            SharedStore.pcLinkedDeviceIDs = Array(picked)
                        }))
                }
            }
        }
    }
}

/// Строка устройства с картинкой (как в Яндексе) и переключателем
struct DeviceToggleRow: View {
    let device: Device
    @Binding var isOn: Bool
    var body: some View {
        HStack(spacing: 10) {
            DeviceImage(device: device, size: 28).frame(width: 28, height: 28)
            Text(device.name).font(.system(size: 13, weight: .medium)).foregroundStyle(HomeStyle.text).lineLimit(1)
            Spacer()
            Toggle("", isOn: $isOn).toggleStyle(.switch).tint(HomeStyle.coral).labelsHidden().controlSize(.small)
        }
        .padding(.horizontal, 11).frame(height: 44)
    }
}


/// «Устройства в виджете»: строка со стрелкой, по нажатию — список устройств
struct WidgetDevicesSettings: View {
    @EnvironmentObject private var model: HomeModel
    @State private var picked = Set(SharedStore.widgetDeviceIDs)
    @State private var expanded = false

    private var summary: String {
        let names = (model.info?.controllable ?? []).filter { picked.contains($0.id) }.map(\.name)
        return names.isEmpty ? "Как в настройках виджета" : names.joined(separator: ", ")
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            Button { withAnimation(.snappy) { expanded.toggle() } } label: {
                HStack(spacing: 10) {
                    Image(systemName: "square.grid.2x2").frame(width: 18).foregroundStyle(HomeStyle.coral)
                    Text("Устройства в виджете").font(.system(size: 13, weight: .medium)).foregroundStyle(HomeStyle.text)
                    Spacer(minLength: 12)
                    Text(summary).font(.system(size: 12)).foregroundStyle(.secondary).lineLimit(1)
                    Image(systemName: "chevron.right").font(.system(size: 11, weight: .semibold)).foregroundStyle(.tertiary)
                        .rotationEffect(.degrees(expanded ? 90 : 0))
                }
                .padding(.horizontal, 11).frame(height: 44).contentShape(Rectangle())
            }
            .buttonStyle(.plain)

            if expanded {
                Text(picked.isEmpty
                     ? "Ничего не выбрано — виджет показывает устройства по своим настройкам (правый клик по виджету → «Изменить»)."
                     : "Выбрано: \(picked.count). В средний виджет помещается 5, в большой — 8.")
                    .font(.system(size: 11)).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                    .padding(.horizontal, 11).padding(.bottom, 8)
                ForEach(model.info?.controllable ?? []) { d in
                    Divider().padding(.leading, 49)
                    DeviceToggleRow(device: d, isOn: Binding(
                        get: { picked.contains(d.id) },
                        set: { on in
                            guard on != picked.contains(d.id) else { return }
                            if on { picked.insert(d.id) } else { picked.remove(d.id) }
                            SharedStore.widgetDeviceIDs = Array(picked)
                        }))
                }
                if !picked.isEmpty {
                    Divider().padding(.leading, 11)
                    Button("Сбросить выбор") { picked = []; SharedStore.widgetDeviceIDs = [] }
                        .buttonStyle(.plain).font(.system(size: 12, weight: .medium)).foregroundStyle(HomeStyle.coral)
                        .padding(.horizontal, 11).frame(height: 38)
                }
            }
        }
    }
}
