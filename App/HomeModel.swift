import AppKit
import Foundation
import SwiftUI

@MainActor
final class HomeModel: ObservableObject {
    static let shared = HomeModel()
    @Published var info: UserInfo?
    @Published var error: String?
    @Published var loading = false
    @Published var hasToken: Bool
    /// Без Умного дома Яндекса: приложение работает дальше (лампа по сети, ПК, цвета экрана)
    @Published var skipYandex: Bool = SharedStore.skipYandex {
        didSet {
            SharedStore.skipYandex = skipYandex
            SharedStore.reloadWidgets()
            // включили обратно — сразу свежие данные, не ждём следующего опроса
            if !skipYandex { Task { await refresh() } }
        }
    }
    /// Показывать экран подключения ключа
    var needsToken: Bool { !hasToken && !skipYandex }

    private var pollTask: Task<Void, Never>?

    init() {
        info = SharedStore.loadSnapshot()
        hasToken = SharedStore.token != nil
        startPolling()
    }

    /// Раз в 20 с, пока приложение запущено, — чтобы виджет видел изменения,
    /// сделанные из Алисы или приложения Яндекса. После сна Mac — сразу.
    private func startPolling() {
        pollTask?.cancel()
        pollTask = Task { [weak self] in
            while !Task.isCancelled {
                await self?.refresh()
                try? await Task.sleep(for: .seconds(20))
            }
        }
        NSWorkspace.shared.notificationCenter.addObserver(forName: NSWorkspace.didWakeNotification, object: nil, queue: .main) { _ in
            Task { @MainActor in
                // сеть поднимается не сразу после пробуждения
                try? await Task.sleep(for: .seconds(4))
                Yeelight.shared.reconnect()
                await HomeModel.shared.refresh()
            }
        }
    }

    private var refreshTask: Task<Void, Never>?

    /// Обновление из Яндекса. Его зовут из многих мест (таймер, сон, лампа, панель) — если оно уже идёт,
    /// ждём его, а не запускаем второе: иначе старый ответ мог перезаписать новый.
    func refresh() async {
        if let running = refreshTask { return await running.value }
        let task = Task { await self.refreshNow() }
        refreshTask = task
        await task.value
        refreshTask = nil
    }

    private func refreshNow() async {
        // Умный дом выключен в настройках — облако не опрашиваем
        guard !skipYandex, let api = SharedStore.api else { return }
        loading = true
        defer { loading = false }
        do {
            let fresh = try await api.userInfo()
            let old = info
            SharedStore.saveSnapshot(fresh)
            info = SharedStore.loadSnapshot() ?? fresh
            error = nil
            if old != info { SharedStore.reloadWidgets() }
        } catch {
            self.error = error.localizedDescription
        }
        // лампа на монитор: обе части читаем напрямую — так виджет видит и нажатия пульта
        // (если постоянное соединение живо, оно и так сверяется с лампой раз в 10 с — лишнее не открываем:
        // лампа пускает всего 2–3 клиента)
        // отдельное соединение здесь больше не открываем: пока постоянное переподключается,
        // лишние соединения как раз и «забивали» лампу (она пускает 2–3 клиента)
    }

    func saveToken(_ token: String) async -> Bool {
        let t = token.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !t.isEmpty else { return false }
        do {
            let fresh = try await YandexAPI(token: t).userInfo()
            SharedStore.token = t
            SharedStore.saveSnapshot(fresh)
            info = fresh
            hasToken = true
            skipYandex = false
            error = nil
            SharedStore.reloadWidgets()
            return true
        } catch {
            self.error = error.localizedDescription
            return false
        }
    }

    func forgetToken() {
        SharedStore.token = nil
        hasToken = false
        SharedStore.reloadWidgets()
    }

    // MARK: Команды

    /// Поменялись избранное или порядок — перерисовать окно
    func layoutChanged() { objectWillChange.send() }

    func send(_ device: Device, _ actions: [YandexAPI.Action]) {
        run([(device.id, actions)])
    }

    func toggle(_ device: Device, _ on: Bool) {
        // у лампы на монитор Яндекс управляет только передней частью — заднюю выключаем вместе с ней
        if device.isMonitorBar { Yeelight.shared.setPower(on) }
        send(device, [.onOff(on)])
    }

    func setBrightness(_ device: Device, _ value: Int) { lightCommand(device, .brightness(value)) }

    func setTemperature(_ device: Device, _ kelvin: Int) {
        guard let range = device.temperatureRange else { return }
        lightCommand(device, .temperature(min(max(kelvin, range.lowerBound), range.upperBound)))
    }

    func setColor(_ device: Device, hue: Int) {
        if device.colorModel == "rgb" {
            lightCommand(device, .rgb(Self.rgb(hue: Double(hue))))
        } else {
            lightCommand(device, .hsv(h: hue, s: 100, v: 100))
        }
    }

    /// Любой цвет RGB (лампы с моделью hsv — пересчитываем)
    func setRGB(_ device: Device, _ rgb: Int) {
        if device.colorModel == "rgb" {
            lightCommand(device, .rgb(rgb))
        } else {
            let c = NSColor(red: CGFloat((rgb >> 16) & 255) / 255, green: CGFloat((rgb >> 8) & 255) / 255,
                            blue: CGFloat(rgb & 255) / 255, alpha: 1)
            lightCommand(device, .hsv(h: Int(c.hueComponent * 360), s: max(1, Int(c.saturationComponent * 100)), v: 100))
        }
    }

    /// Любимый цвет: белый — температурой, цвет — RGB (если лампа умеет)
    func apply(_ fav: FavoriteColor, to device: Device) {
        if let k = fav.kelvin, device.temperatureRange != nil { setTemperature(device, k) }
        else if let rgb = fav.rgb, device.colorModel != nil, !device.isMonitorBar { setRGB(device, rgb) }
    }

    /// Один цвет для всего включённого света (и задней подсветки лампы на мониторе)
    func applyToAll(_ fav: FavoriteColor) {
        // только отмеченные в настройках («Один цвет»); ничего не отмечено — все лампы
        for d in info?.lights ?? [] where d.isOn && d.isOnline && !d.isMonitorBar && SharedStore.inOneColor(d.id) { apply(fav, to: d) }
        let lamp = Yeelight.shared
        if SharedStore.oneColorBacklight, lamp.reachable == true, lamp.bgOn { lamp.apply(fav) }
        if let bar = info?.lights.first(where: \.isMonitorBar), bar.isOn, fav.kelvin != nil, SharedStore.inOneColor(bar.id) {
            apply(fav, to: bar)
        }
    }

    /// Включить/выключить сразу несколько устройств (группа «Вместе с ПК»)
    func switchDevices(_ ids: [String], on: Bool) {
        if info?.devices.contains(where: { ids.contains($0.id) && $0.isMonitorBar }) == true { Yeelight.shared.setPower(on) }
        run(ids.map { ($0, [YandexAPI.Action.onOff(on)]) })
    }

    func setScene(_ device: Device, _ id: String) {
        lightCommand(device, .scene(id))
    }

    // MARK: Кондиционер

    func setACTemperature(_ device: Device, _ t: Int) {
        let r = device.targetTempRange
        send(device, [.targetTemperature(min(max(t, r.lowerBound), r.upperBound))])
    }
    func setACMode(_ device: Device, _ mode: String) { send(device, [.onOff(true), .mode("thermostat", mode)]) }
    func setFanSpeed(_ device: Device, _ speed: String) { send(device, [.mode("fan_speed", speed)]) }

    func allLights(_ on: Bool) {
        guard let info else { return }
        let ids = info.lights.filter { $0.isOn != on && $0.isOnline }.map(\.id)
        run(ids.map { ($0, [YandexAPI.Action.onOff(on)]) })
    }

    func runScenario(_ s: Scenario) {
        Task {
            do { try await HomeActions.runScenario(s.id); try? await Task.sleep(for: .seconds(2)); await refresh() }
            catch { self.error = error.localizedDescription }
        }
    }

    // MARK: Очередь команд
    // Лампы по Matter (через Станцию) теряют связь, если засыпать их командами: несколько
    // запросов одновременно или «включись» + цвет в одной пачке. Поэтому команды уходят
    // строго по одной с паузой, а частые нажатия схлопываются — уходит последнее значение.

    private struct Job {
        var deviceID: String
        var actions: [YandexAPI.Action]
        /// не отправлять раньше — ждём, пока пользователь перестанет щёлкать
        var notBefore: Date
        /// не сливать со следующими командами (например, «включись» перед цветом)
        var sealed = false
    }
    private var jobs: [Job] = []
    private var draining = false
    private var lastSent: [String: Date] = [:]
    /// Устройства, которым сейчас уходит команда — для «Отправляю…» в окошке
    @Published private(set) var sending: Set<String> = []
    /// Последняя ошибка по устройству — показываем в окошке
    @Published private(set) var deviceError: [String: String] = [:]

    private static let debounce = 0.6
    private static let minGap = 1.2

    private func run(_ commands: [(deviceID: String, actions: [YandexAPI.Action])]) {
        for c in commands { enqueue(c.deviceID, c.actions) }
    }

    private func enqueue(_ deviceID: String, _ actions: [YandexAPI.Action], wait: Double = 0, sealed: Bool = false) {
        guard !actions.isEmpty else { return }
        // мгновенно показываем новое состояние
        for a in actions { info?.apply(deviceID: deviceID, type: a.type, instance: a.state.instance, value: a.state.value) }
        deviceError[deviceID] = nil
        let notBefore = Date().addingTimeInterval(wait)
        if let last = jobs.indices.last, jobs[last].deviceID == deviceID, !jobs[last].sealed {
            // ещё не отправлено — заменяем старое значение того же умения новым
            var merged = jobs[last].actions.filter { old in
                !actions.contains { $0.type == old.type && $0.state.instance == old.state.instance }
            }
            merged += actions
            jobs[last].actions = merged
            jobs[last].notBefore = max(jobs[last].notBefore, notBefore)
        } else {
            jobs.append(Job(deviceID: deviceID, actions: actions, notBefore: notBefore, sealed: sealed))
        }
        drain()
    }

    private func drain() {
        guard !draining else { return }
        draining = true
        Task {
            var failed = false
            while let first = jobs.first {
                // ждём паузу после последнего нажатия и интервал между командами одному устройству
                let gapUntil = lastSent[first.deviceID]?.addingTimeInterval(Self.minGap) ?? .distantPast
                let until = max(first.notBefore, gapUntil)
                if until > Date() {
                    try? await Task.sleep(for: .seconds(until.timeIntervalSinceNow))
                    continue   // за время ожидания команду могли поменять — берём свежую
                }
                let job = jobs.removeFirst()
                sending.insert(job.deviceID)
                do {
                    try await HomeActions.send([(job.deviceID, job.actions)])
                    error = nil
                } catch {
                    failed = true
                    let name = info?.devices.first { $0.id == job.deviceID }?.name ?? "Устройство"
                    deviceError[job.deviceID] = "\(name) не отвечает — возможно, пропала связь с ним"
                    self.error = deviceError[job.deviceID]
                    // остальные команды этому устройству не копим
                    jobs.removeAll { $0.deviceID == job.deviceID }
                }
                lastSent[job.deviceID] = Date()
                sending.remove(job.deviceID)
            }
            draining = false
            SharedStore.reloadWidgets()
            if failed { await refresh() }
        }
    }

    /// Команда лампе: горит — только сама настройка; выключена — сначала включаем, потом настройка.
    /// Настройки ждут паузы в нажатиях, чтобы не засыпать лампу командами.
    private func lightCommand(_ device: Device, _ action: YandexAPI.Action) {
        let current = info?.devices.first { $0.id == device.id } ?? device
        if !current.isOn {
            enqueue(device.id, [.onOff(true)], sealed: true)
        }
        enqueue(device.id, [action], wait: Self.debounce)
    }

    private static func rgb(hue: Double) -> Int {
        let c = NSColor(hue: hue / 360, saturation: 1, brightness: 1, alpha: 1).usingColorSpace(.sRGB) ?? .white
        let r = Int((c.redComponent * 255).rounded()), g = Int((c.greenComponent * 255).rounded()), b = Int((c.blueComponent * 255).rounded())
        return (r << 16) | (g << 8) | b
    }
}
