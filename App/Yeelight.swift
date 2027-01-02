import Foundation
import os
import Network
import SwiftUI

/// Прямое управление лампой Yeelight (Light Bar Pro, модель lamp15) по домашней сети — протокол
/// Yeelight LAN Control, порт 55443. Через Яндекс (Matter) видна только передняя лампа,
/// а задняя цветная подсветка доступна только так (команды bg_*).
@MainActor
final class Yeelight: ObservableObject {
    static let shared = Yeelight()

    @Published private(set) var reachable: Bool?        // nil — ещё не проверяли
    @Published private(set) var busy = false
    @Published private(set) var bgOn = false
    @Published private(set) var bgBright = 100
    @Published private(set) var bgRGB = 0xFFFFFF
    @Published private(set) var bgCT = 4000
    @Published private(set) var bgColorMode = true      // true — цвет, false — оттенок белого
    @Published private(set) var mainOn = false           // передняя часть
    @Published private(set) var bgFlowing = false        // сзади идёт эффект


    /// Цвет задней подсветки для интерфейса
    var bgColor: Color {
        if !bgColorMode { return WhitePreset.color(forKelvin: bgCT) }
        return Color(red: Double((bgRGB >> 16) & 0xFF) / 255, green: Double((bgRGB >> 8) & 0xFF) / 255,
                     blue: Double(bgRGB & 0xFF) / 255)
    }

    // MARK: состояние

    func refresh() async {
        do {
            let r = try await call("get_prop", Self.propKeys)
            guard r.count >= 8 else { return }
            apply(r)
            saveShared()
        } catch {
            reachable = false
        }
    }

    private static let propKeys = ["bg_power", "bg_bright", "bg_rgb", "bg_ct", "bg_lmode", "main_power", "bg_flowing", "bright"]

    /// Лампа ответила по делу — связь живая, паузу переподключения сбрасываем
    private func gotReply() {
        lastReply = .now
        retryDelay = 1
        hostCleared = false
        hostCleared = false
    }

    /// Присваиваем только изменившееся: каждое присваивание @Published перерисовывает все окна
    private func apply(_ r: [String]) {
        func set<T: Equatable>(_ kp: ReferenceWritableKeyPath<Yeelight, T>, _ v: T) { if self[keyPath: kp] != v { self[keyPath: kp] = v } }
        set(\.mainBright, Int(r[7]) ?? mainBright)
        set(\.mainOn, r[5] == "on")
        set(\.bgFlowing, r[6] == "1")
        set(\.bgOn, r[0] == "on")
        set(\.bgBright, Int(r[1]) ?? bgBright)
        set(\.bgRGB, Int(r[2]) ?? bgRGB)
        set(\.bgCT, Int(r[3]) ?? bgCT)
        set(\.bgColorMode, r[4] != "2")
        set(\.reachable, Optional(true))
    }

    @Published private(set) var mainBright = 100

    // MARK: живые изменения (пульт, приложение Yeelight, Алиса)

    private var listener: NWConnection?
    private var listenBuffer = Data()
    private var saveTask: Task<Void, Never>?
    private var heartbeat: Task<Void, Never>?
    private var connectTask: Task<Void, Never>?
    private var retryTask: Task<Void, Never>?
    private var retryDelay = 1.0
    private var hostCleared = false
    /// Переспросы состояния задней части: номер запроса → было ли изменение «чужим»
    private var bgChecks: [Int: Bool] = [:]
    private var bgCheckID = 7000
    /// Изменения, пришедшие в это время, — отклик на наши же команды
    private var ownUntil = Date.distantPast
    private var lastReply = Date.distantPast
    private var probeID = 9000

    /// Одно постоянное соединение: лампа присылает по нему {"method":"props",...} при любом изменении
    func startListening() {
        retryTask?.cancel()   // отложенный повтор не должен потом оборвать новое соединение
        listener?.cancel()
        connectTask?.cancel()
        connectTask = Task {
            var found = YeelightLAN.host
            if found == nil { found = await YeelightLAN.discover() }
            guard !Task.isCancelled else { return }
            guard let host = found else { return retryListening() }
            YeelightLAN.host = host
            // пока искали лампу, могли открыть другое соединение — старое закрываем, чтобы не занимать место
            listener?.cancel()
            // keepalive — чтобы заметить, если лампа пропала из сети (обесточили, отвалился Wi-Fi)
            let tcp = NWProtocolTCP.Options()
            tcp.enableKeepalive = true
            tcp.keepaliveIdle = 10
            tcp.keepaliveInterval = 5
            tcp.keepaliveCount = 2
            let conn = NWConnection(host: NWEndpoint.Host(host), port: 55443, using: NWParameters(tls: nil, tcp: tcp))
            listener = conn
            listenBuffer = Data()
            conn.stateUpdateHandler = { [weak self] st in
                switch st {
                case .ready:
                    Task { @MainActor in
                        // паузу между переподключениями сбрасываем только по настоящему ответу лампы
                        // (gotReply), а не по принятому TCP: «повисшая» лампа принимает, но молчит
                        if self?.listener === conn { self?.startHeartbeat(conn) }
                    }
                case .failed, .cancelled:
                    Task { @MainActor in if self?.listener === conn { self?.retryListening() } }
                case .waiting:
                    // при запуске бывает «Network is down»: не поднялось за 5 с — пересоздаём
                    Task { @MainActor in
                        try? await Task.sleep(for: .seconds(5))
                        if self?.listener === conn, conn.state != .ready { conn.cancel() }
                    }
                default: break
                }
            }
            conn.start(queue: .main)
            receive(conn)
        }
    }

    /// Лампа на секунды отваливается от Wi-Fi, а TCP об этом не знает. Раз в 10 с спрашиваем
    /// состояние по тому же соединению: нет ответа за 4 с — переподключаемся. Первый запрос
    /// сразу после подключения подтягивает всё, что поменялось, пока связи не было.
    private func startHeartbeat(_ conn: NWConnection) {
        heartbeat?.cancel()
        heartbeat = Task { [weak self] in
            while !Task.isCancelled {
                guard let self, self.listener === conn else { return }
                let sent = Date()
                self.probe(conn)
                // пока идут цвета экрана, лампа занята и отвечает медленнее — ждём дольше
                try? await Task.sleep(for: .seconds(ScreenSync.shared.enabled ? 10 : 4))
                guard !Task.isCancelled, self.listener === conn else { return }
                if self.lastReply < sent { conn.cancel(); return }
                try? await Task.sleep(for: .seconds(6))
            }
        }
    }

    /// Служебная команда лампе (режим «музыки» и т. п.)
    func command(_ method: String, _ params: [Any]) { sendOnListener(method, params) }

    private var saveSoon: Task<Void, Never>?
    private func scheduleSave() {
        saveSoon?.cancel()
        saveSoon = Task { try? await Task.sleep(for: .milliseconds(400)); if !Task.isCancelled { saveShared() } }
    }

    /// Команда по уже открытому соединению — лампа пускает всего 2–3 клиента, новое может не открыться
    private func sendOnListener(_ method: String, _ params: [Any]) {
        guard let conn = listener, conn.state == .ready else {
            queue.append((method, params)); drainQueue(); return
        }
        ownUntil = Date().addingTimeInterval(2)
        syncLog.info("send \(method, privacy: .public) \(String(describing: params), privacy: .public)")
        let msg: [String: Any] = ["id": 8000, "method": method, "params": params]
        guard var data = try? JSONSerialization.data(withJSONObject: msg) else { return }
        data.append(contentsOf: Array("\r\n".utf8))
        conn.send(content: data, completion: .contentProcessed { _ in })
    }

    private func probe(_ conn: NWConnection) {
        probeID = probeID >= 9999 ? 9000 : probeID + 1
        let msg: [String: Any] = ["id": probeID, "method": "get_prop", "params": Self.propKeys]
        guard var data = try? JSONSerialization.data(withJSONObject: msg) else { return }
        data.append(contentsOf: Array("\r\n".utf8))
        conn.send(content: data, completion: .contentProcessed { _ in })
    }

    var isListening: Bool { listener?.state == .ready && Date().timeIntervalSince(lastReply) < 25 }

    /// После сна Mac старое соединение мёртвое — открываем новое сразу, не дожидаясь проверки
    func reconnect() {
        heartbeat?.cancel()
        listener?.cancel()
        listener = nil
        startListening()
    }

    private func retryListening() {
        listener = nil
        heartbeat?.cancel()
        retryTask?.cancel()
        // не долбим лампу: 2, 4, 8… до 30 с, пока не ответит
        retryDelay = min(30, retryDelay * 2)
        // три неудачи подряд — роутер мог выдать лампе новый адрес: в следующий раз ищем заново
        // сбрасываем адрес один раз за серию неудач, а не на каждой попытке
        if retryDelay >= 16, !hostCleared { hostCleared = true; YeelightLAN.host = nil }
        let delay = retryDelay
        retryTask = Task {
            try? await Task.sleep(for: .seconds(delay))
            guard !Task.isCancelled else { return }
            startListening()
        }
    }

    private func receive(_ conn: NWConnection) {
        conn.receive(minimumIncompleteLength: 1, maximumLength: 4096) { [weak self] data, _, done, err in
            Task { @MainActor in
                guard let self, self.listener === conn else { return }
                if let data { self.listenBuffer.append(data); self.parseListen() }
                if done || err != nil { conn.cancel(); return }
                self.receive(conn)
            }
        }
    }

    private func parseListen() {
        while let nl = listenBuffer.firstIndex(of: UInt8(ascii: "\n")) {
            let line = listenBuffer[..<nl]
            listenBuffer.removeSubrange(...nl)
            guard let obj = try? JSONSerialization.jsonObject(with: Data(line)) as? [String: Any] else { continue }
            // исчерпан лимит команд на этом соединении — открываем новое
            if let err = obj["error"] as? [String: Any], (err["message"] as? String)?.contains("quota") == true {
                syncLog.info("quota exceeded — переподключаюсь")
                reconnect()
                return
            }
            if let id = obj["id"] as? Int, let external = bgChecks.removeValue(forKey: id),
               let r = obj["result"] as? [String], let v = r.first {
                // настоящее состояние задней части (см. ниже, почему переспрашиваем)
                gotReply()
                let on = v == "on", changed = on != bgOn
                bgOn = on
                saveShared()
                syncLog.info("bg_power real=\(v, privacy: .public) changed=\(changed) external=\(external)")
                // пульт выключил подсветку, пока шли цвета экрана, — выключаем их, а не шлём цвета в темноту
                if changed, external, !on, ScreenSync.shared.enabled { ScreenSync.shared.stopByRemote() }
                continue
            }
            if let id = obj["id"] as? Int, id >= 9000 {
                // живой ответ — только настоящий результат, а не ошибка
                guard obj["result"] != nil else { continue }
                gotReply()
                if let r = obj["result"] as? [String], r.count >= 8 {
                    let before = SharedStore.barState
                    apply(r); saveShared()
                    if before?.mainOn != mainOn { Task { await HomeModel.shared.refresh() } }
                }
                continue
            }
            guard obj["method"] as? String == "props", let p = obj["params"] as? [String: Any] else { continue }
            gotReply()
            let external = Date() > ownUntil
            func int(_ k: String) -> Int? { (p[k] as? Int) ?? (p[k] as? String).flatMap(Int.init) }
            if let v = p["main_power"] as? String { mainOn = v == "on" }
            // у пульта верхний шаг — 96 %: если прибавили до него, доводим до 100
            if let v = int("bright") {
                if (95...99).contains(v), v > mainBright { sendOnListener("set_bright", [100, "smooth", 300]) }
                mainBright = v
            }
            // прошивка врёт: на выключение задней части присылает bg_power "on" — переспрашиваем
            if p["bg_power"] != nil, let conn = listener, conn.state == .ready {
                bgCheckID = bgCheckID >= 7999 ? 7000 : bgCheckID + 1
                bgChecks[bgCheckID] = external
                conn.send(content: Data("{\"id\":\(bgCheckID),\"method\":\"get_prop\",\"params\":[\"bg_power\"]}\r\n".utf8),
                          completion: .contentProcessed { _ in })
            } else if let v = p["bg_power"] as? String { bgOn = v == "on" }
            let screenRunning = ScreenSync.shared.enabled
            if screenRunning, p.keys.allSatisfy({ ["bg_rgb", "bg_bright", "bg_hue", "bg_sat", "bg_lmode"].contains($0) }) {
                continue   // это отклик на цвета экрана, 4 раза в секунду — пропускаем
            }
            if let v = int("bg_bright") {
                if (95...99).contains(v), v > bgBright, !screenRunning { sendOnListener("bg_set_bright", [100, "smooth", 300]) }
                bgBright = v
            }
            if let v = int("bg_rgb") { bgRGB = v }
            if let v = int("bg_ct") { bgCT = v }
            if let v = int("bg_lmode") { bgColorMode = v != 2 }
            if let v = int("bg_flowing") { bgFlowing = v == 1 }
            reachable = true
            syncLog.info("props \(String(describing: p), privacy: .public) external=\(external)")
            // крутят яркость пультом — сообщения идут пачкой, сохраняем, когда затихнет
            saveTask?.cancel()
            saveTask = Task {
                try? await Task.sleep(for: .milliseconds(500))
                guard !Task.isCancelled else { return }
                saveShared()
                // передняя часть есть и в Яндексе — подтянем, чтобы плитки в приложении не отставали
                if p["main_power"] != nil { await HomeModel.shared.refresh() }
            }
        }
    }

    /// Состояние для виджета (кольцо из двух половин)
    func saveShared() {
        // цвета экрана меняют цвет сзади до 8 раз в секунду — виджет от этого не дёргаем
        let rgb = ScreenSync.shared.enabled ? (SharedStore.barState?.bgRGB ?? bgRGB) : bgRGB
        SharedStore.barState = .init(mainOn: mainOn, bright: mainBright, bgOn: bgOn, bgBright: bgBright,
                                     bgRGB: rgb, bgCT: bgCT, bgColorMode: bgColorMode, date: .now)
    }

    // MARK: команды

    /// Передняя часть — тоже напрямую: Яндекс выключает лампу целиком
    func setMainPower(_ on: Bool) {
        mainOn = on
        send("set_power", [on ? "on" : "off", "smooth", 300])
        refreshYandexSoon()
    }

    /// Обе части сразу
    func setAll(_ on: Bool) {
        mainOn = on; bgOn = on
        send("set_power", [on ? "on" : "off", "smooth", 300])
        send("bg_set_power", [on ? "on" : "off", "smooth", 300])
        refreshYandexSoon()
    }

    private func refreshYandexSoon() {
        Task {
            try? await Task.sleep(for: .seconds(1.5))
            await HomeModel.shared.refresh()
        }
    }

    /// Задняя часть как у другой лампы: только обычные команды, без эффектов — пульт не блокируется
    func applyBack(on: Bool, bright: Int, rgb: Int?, kelvin: Int?) {
        guard on else {
            if bgOn { bgOn = false; sendOnListener("bg_set_power", ["off", "smooth", 300]) }
            return
        }
        if !bgOn { bgOn = true; sendOnListener("bg_set_power", ["on", "smooth", 300]) }
        if let rgb, !(bgColorMode && bgRGB == rgb) {
            bgRGB = rgb; bgColorMode = true
            sendOnListener("bg_set_rgb", [max(1, rgb), "smooth", 300])
        } else if let kelvin {
            let k = min(6500, max(1700, kelvin))
            if bgColorMode || bgCT != k { bgCT = k; bgColorMode = false; sendOnListener("bg_set_ct_abx", [k, "smooth", 300]) }
        }
        let b = min(100, max(1, bright))
        if bgBright != b { bgBright = b; sendOnListener("bg_set_bright", [b, "smooth", 300]) }
        saveShared()
    }

    func setPower(_ on: Bool) {
        bgOn = on
        send("bg_set_power", [on ? "on" : "off", "smooth", 300])
    }

    func setBrightness(_ v: Int) {
        let v = min(100, max(1, v))
        bgBright = v
        if !bgOn { bgOn = true; send("bg_set_power", ["on", "smooth", 300]) }
        send("bg_set_bright", [v, "smooth", 300])
    }

    /// Любой цвет RGB сзади
    func setRGB(_ rgb: Int) {
        bgRGB = rgb; bgColorMode = true; bgFlowing = false
        if !bgOn { bgOn = true; send("bg_set_power", ["on", "smooth", 300]) }
        send("bg_set_rgb", [max(1, rgb), "smooth", 300])
    }

    /// Любимый цвет сзади
    func apply(_ fav: FavoriteColor) {
        if let k = fav.kelvin { setTemperature(k) } else if let rgb = fav.rgb { setRGB(rgb) }
    }

    /// Текущий цвет сзади как «любимый» — чтобы сохранить его в набор
    var currentFavorite: FavoriteColor { bgColorMode ? .init(rgb: bgRGB) : .init(kelvin: bgCT) }

    func setColor(hue: Int) {
        let rgb = Self.rgb(hue: hue)
        bgRGB = rgb; bgColorMode = true; bgFlowing = false
        if !bgOn { bgOn = true; send("bg_set_power", ["on", "smooth", 300]) }
        send("bg_set_rgb", [rgb, "smooth", 300])
    }

    func setTemperature(_ kelvin: Int) {
        let k = min(6500, max(1700, kelvin))
        bgCT = k; bgColorMode = false; bgFlowing = false
        if !bgOn { bgOn = true; send("bg_set_power", ["on", "smooth", 300]) }
        send("bg_set_ct_abx", [k, "smooth", 300])
    }

    // Команды по одной, по порядку (лампа принимает не больше 60 в минуту)
    private var queue: [(String, [Any])] = []
    private var draining = false

    private func send(_ method: String, _ params: [Any]) {
        // постоянное соединение живо — шлём по нему: новое соединение могло бы вытеснить другое
        // (лампа пускает всего 2–3)
        if isListening, let conn = listener {
            ownUntil = Date().addingTimeInterval(2)
            let msg: [String: Any] = ["id": 8000, "method": method, "params": params]
            guard var data = try? JSONSerialization.data(withJSONObject: msg) else { return }
            data.append(contentsOf: Array("\r\n".utf8))
            conn.send(content: data, completion: .contentProcessed { _ in })
            scheduleSave()
            return
        }
        queue.append((method, params))
        drainQueue()
    }

    private func drainQueue() {
        guard !draining else { return }
        draining = true
        Task {
            busy = true
            while !queue.isEmpty {
                let (m, p) = queue.removeFirst()
                ownUntil = Date().addingTimeInterval(3)
                defer { ownUntil = Date().addingTimeInterval(2) }
                do { _ = try await call(m, p); reachable = true }
                catch { reachable = false; queue.removeAll() }
            }
            busy = false
            draining = false
            saveShared()
        }
    }

    /// Команда лампе; если по сохранённому адресу её нет — ищем заново (адрес мог смениться)
    private func call(_ method: String, _ params: [Any]) async throws -> [String] {
        try await YeelightLAN.call(method, params)
    }

    // MARK: сеть

    private static func rgb(hue: Int) -> Int {
        let c = NSColor(hue: CGFloat(hue) / 360, saturation: 1, brightness: 1, alpha: 1).usingColorSpace(.sRGB)!
        return Int(c.redComponent * 255) << 16 | Int(c.greenComponent * 255) << 8 | Int(c.blueComponent * 255)
    }

}

let syncLog = Logger(subsystem: Bundle.main.bundleIdentifier ?? "deskly", category: "sync")
