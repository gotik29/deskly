// Домашний ПК: включение по сети (Wake-on-LAN) дома, через VPN (Tunnelblick) или через интернет,
// проверка, включён ли он (порт удалённого рабочего стола 3389), и открытие рабочего стола.
// Настройки — в приложении (Настройки → Компьютер), хранятся в SharedStore.pcConfig.
import AppKit
import Foundation

fileprivate let logPath = NSTemporaryDirectory() + "lighthub-pc.log"

fileprivate func log(_ text: String) {
    let f = DateFormatter(); f.dateFormat = "yyyy-MM-dd HH:mm:ss"
    let line = "\(f.string(from: Date())) [app] \(text)\n"
    if let h = FileHandle(forWritingAtPath: logPath) {
        h.seekToEndOfFile(); h.write(line.data(using: .utf8)!); h.closeFile()
    } else {
        try? line.write(toFile: logPath, atomically: true, encoding: .utf8)
    }
}

fileprivate func appleScript(_ source: String) {
    var err: NSDictionary?
    NSAppleScript(source: source)?.executeAndReturnError(&err)
    if let err = err { log("AppleScript: \(err)") }
}

fileprivate func notify(_ text: String) {
    log(text)
    appleScript("display notification \"\(text)\" with title \"\(cfg.name)\"")
}

fileprivate func alert(_ text: String) {
    log(text)
    let show = {
        NSApp.activate(ignoringOtherApps: true)
        let a = NSAlert(); a.messageText = cfg.name; a.informativeText = text
        a.runModal()
    }
    if Thread.isMainThread { show() } else { DispatchQueue.main.sync(execute: show) }
}

fileprivate func run(_ path: String, _ args: [String]) -> String {
    let p = Process(); p.executableURL = URL(fileURLWithPath: path); p.arguments = args
    let pipe = Pipe(); p.standardOutput = pipe; p.standardError = Pipe()
    try? p.run(); p.waitUntilExit()
    return String(data: pipe.fileHandleForReading.readDataToEndOfFile(), encoding: .utf8) ?? ""
}

/// TCP-соединение с таймаутом. Возвращает 0 при успехе, иначе errno.
fileprivate func tcpConnect(_ host: String, _ port: UInt16, timeout: Double) -> Int32 {
    let fd = socket(AF_INET, SOCK_STREAM, 0)
    if fd < 0 { return errno }
    defer { close(fd) }
    let flags = fcntl(fd, F_GETFL, 0); _ = fcntl(fd, F_SETFL, flags | O_NONBLOCK)
    var addr = sockaddr_in(); addr.sin_family = sa_family_t(AF_INET); addr.sin_port = port.bigEndian
    inet_pton(AF_INET, host, &addr.sin_addr)
    let r = withUnsafePointer(to: &addr) {
        $0.withMemoryRebound(to: sockaddr.self, capacity: 1) { connect(fd, $0, socklen_t(MemoryLayout<sockaddr_in>.size)) }
    }
    if r == 0 { return 0 }
    if errno != EINPROGRESS { return errno }
    var pfd = pollfd(fd: fd, events: Int16(POLLOUT), revents: 0)
    if poll(&pfd, 1, Int32(timeout * 1000)) <= 0 { return ETIMEDOUT }
    var err: Int32 = 0; var len = socklen_t(MemoryLayout<Int32>.size)
    getsockopt(fd, SOL_SOCKET, SO_ERROR, &err, &len)
    return err
}

fileprivate func sendUDP(_ data: [UInt8], to host: String, port: UInt16) -> Bool {
    let fd = socket(AF_INET, SOCK_DGRAM, 0)
    if fd < 0 { return false }
    defer { close(fd) }
    var on: Int32 = 1
    setsockopt(fd, SOL_SOCKET, SO_BROADCAST, &on, socklen_t(MemoryLayout<Int32>.size))
    var addr = sockaddr_in(); addr.sin_family = sa_family_t(AF_INET); addr.sin_port = port.bigEndian
    inet_pton(AF_INET, host, &addr.sin_addr)
    let n = data.withUnsafeBytes { buf in
        withUnsafePointer(to: &addr) {
            $0.withMemoryRebound(to: sockaddr.self, capacity: 1) {
                sendto(fd, buf.baseAddress, data.count, 0, $0, socklen_t(MemoryLayout<sockaddr_in>.size))
            }
        }
    }
    if n < 0 { log("sendto \(host): errno \(errno)") }
    return n >= 0
}

fileprivate func resolve(_ host: String) -> String? {
    var hints = addrinfo(); hints.ai_family = AF_INET
    var res: UnsafeMutablePointer<addrinfo>?
    guard getaddrinfo(host, nil, &hints, &res) == 0, let ai = res else { return nil }
    defer { freeaddrinfo(res) }
    var sin = ai.pointee.ai_addr.withMemoryRebound(to: sockaddr_in.self, capacity: 1) { $0.pointee }
    var buf = [CChar](repeating: 0, count: Int(INET_ADDRSTRLEN))
    inet_ntop(AF_INET, &sin.sin_addr, &buf, socklen_t(INET_ADDRSTRLEN))
    return String(cString: buf)
}

fileprivate func httpGet(_ url: String) -> String? {
    var req = URLRequest(url: URL(string: url)!); req.timeoutInterval = 2
    let sem = DispatchSemaphore(value: 0); var out: String?
    URLSession.shared.dataTask(with: req) { d, _, _ in
        if let d = d { out = String(data: d, encoding: .utf8) }; sem.signal()
    }.resume()
    _ = sem.wait(timeout: .now() + 3)
    return out
}

fileprivate func normMac(_ m: String) -> String {
    m.lowercased().split(separator: ":").map { $0.count == 1 ? "0" + $0 : String($0) }.joined(separator: ":")
}

// MARK: - логика

/// Настройки читаем каждый раз: их могут поменять в приложении
fileprivate var cfg: PCConfig { SharedStore.pcConfig }
fileprivate var wolPort: UInt16 { UInt16(cfg.wolPort) }

fileprivate enum Home { case yes, no, noPermission }

fileprivate func gatewayMAC(_ iface: String) -> (gw: String, mac: String?, connectErr: Int32)? {
    let gw = run("/usr/sbin/ipconfig", ["getoption", iface, "router"]).trimmingCharacters(in: .whitespacesAndNewlines)
    if gw.isEmpty { return nil }
    // соединение с роутером обновит запись ARP (и при первом запуске вызовет запрос разрешения)
    let e = tcpConnect(gw, 80, timeout: 2)
    let arp = run("/usr/sbin/arp", ["-n", gw])
    let mac = arp.split(separator: " ").map(String.init).first { $0.filter { $0 == ":" }.count == 5 }.map(normMac)
    return (gw, mac, e)
}

/// Дома ли Mac: роутер тот же, что был, когда ПК отвечал напрямую (запоминается сам)
fileprivate func atHome() -> Home {
    for iface in (0...8).map({ "en\($0)" }) {
        guard let g = gatewayMAC(iface) else { continue }
        log("\(iface): роутер \(g.gw) \(g.mac ?? "—") connect=\(g.connectErr)")
        if let mac = g.mac, !cfg.homeRouterMAC.isEmpty, mac == normMac(cfg.homeRouterMAC) { return .yes }
        if g.connectErr == EHOSTUNREACH && g.mac == nil { return .noPermission }
    }
    return .no
}

/// ПК ответил не через VPN — значит, мы дома: запоминаем роутер
fileprivate func learnHomeRouter() {
    guard !run("/sbin/route", ["-n", "get", cfg.ip]).contains("utun") else { return }
    for iface in (0...8).map({ "en\($0)" }) {
        if let mac = gatewayMAC(iface)?.mac {
            if mac != cfg.homeRouterMAC {
                var c = cfg; c.homeRouterMAC = mac; SharedStore.pcConfig = c
                log("домашний роутер: \(mac)")
            }
            return
        }
    }
}

fileprivate func vpnUp() -> Bool { !cfg.ip.isEmpty && run("/sbin/route", ["-n", "get", cfg.ip]).contains("utun") }

fileprivate func connectVPN() -> Bool {
    if vpnUp() { return true }
    guard !cfg.vpnName.isEmpty else { return false }
    notify("Подключаю VPN до дома…")
    appleScript("tell application \"Tunnelblick\" to connect \"\(cfg.vpnName)\"")
    for _ in 0..<45 { if vpnUp() { return true }; Thread.sleep(forTimeInterval: 1) }
    return false
}

fileprivate func magicPacket() -> [UInt8] {
    let hex = cfg.mac.replacingOccurrences(of: ":", with: "").replacingOccurrences(of: "-", with: "")
    var mac = [UInt8](); var i = hex.startIndex
    while i < hex.endIndex { let j = hex.index(i, offsetBy: 2); mac.append(UInt8(hex[i..<j], radix: 16)!); i = j }
    return [UInt8](repeating: 0xff, count: 6) + Array([[UInt8]](repeating: mac, count: 16).joined())
}

fileprivate func rdpReady() -> Bool { !cfg.ip.isEmpty && tcpConnect(cfg.ip, 3389, timeout: 1.5) == 0 }

/// Широковещательный адрес домашней сети: x.y.z.255 по IP компьютера
fileprivate var broadcast: String { cfg.ip.split(separator: ".").prefix(3).joined(separator: ".") + ".255" }

fileprivate func sendWake(home: Bool) -> String? {
    let p = magicPacket()
    if home {
        for t in [broadcast, "255.255.255.255", cfg.ip] { _ = sendUDP(p, to: t, port: wolPort) }
        return "дома"
    }
    var sent: [String] = []
    if connectVPN() {
        for _ in 0..<3 { _ = sendUDP(p, to: cfg.ip, port: wolPort) }
        sent.append("через VPN")
    }
    if !cfg.ddnsHost.isEmpty, let ip = resolve(cfg.ddnsHost) {
        for _ in 0..<3 { _ = sendUDP(p, to: ip, port: wolPort) }
        sent.append("через интернет")
    }
    return sent.isEmpty ? nil : sent.joined(separator: " и ")
}

// MARK: - сценарий «включить и подключиться»

fileprivate enum PCState { case on, off, away, waking }

fileprivate var busy = false

/// Включает ПК (если нужно) и открывает рабочий стол. Вызывать не с главного потока.
fileprivate func work(onState: @escaping (PCState) -> Void) {
    if busy { return }
    busy = true; defer { busy = false }
    let home = atHome()
    if home == .noPermission {
        alert("macOS не пускает \(SharedStore.appTitle) в домашнюю сеть.\n\nОткройте Системные настройки → Конфиденциальность и безопасность → Локальная сеть, включите \(SharedStore.appTitle) и запустите приложение снова.")
        NSWorkspace.shared.open(URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_LocalNetwork")!)
        return
    }
    if !rdpReady() {
        onState(.waking)
        guard let where_ = sendWake(home: home == .yes) else {
            onState(.away)
            alert(cfg.vpnName.isEmpty && cfg.ddnsHost.isEmpty
                  ? "Вы не дома, а способ включить ПК издалека не настроен: укажите VPN или адрес в интернете в настройках."
                  : "Не получилось: VPN до дома не подключился. Если включён другой VPN с Kill Switch — выключите его."); return
        }
        notify("Сигнал отправлен (\(where_)), жду загрузки ПК…")
        let deadline = Date().addingTimeInterval(150)
        while !rdpReady() {
            if Date() > deadline { onState(.off); alert("ПК не ответил за 2,5 минуты."); return }
            Thread.sleep(forTimeInterval: 3)
        }
        Thread.sleep(forTimeInterval: 5)
        notify("ПК включён, открываю рабочий стол")
    }
    onState(.on)
    openDesktop()
}


/// Открыть удалённый рабочий стол: свой .rdp-файл или созданный на лету по IP
fileprivate func openDesktop() {
    if !cfg.rdpFile.isEmpty, FileManager.default.fileExists(atPath: cfg.rdpFile) {
        NSWorkspace.shared.open(URL(fileURLWithPath: cfg.rdpFile)); return
    }
    let path = NSTemporaryDirectory() + "\(cfg.name).rdp"
    try? "full address:s:\(cfg.ip)\nprompt for credentials:i:1\n".write(toFile: path, atomically: true, encoding: .utf8)
    NSWorkspace.shared.open(URL(fileURLWithPath: path))
}

// MARK: - Модель для интерфейса и виджета

@MainActor
final class PCController: ObservableObject {
    static let shared = PCController()
    @Published private(set) var status: PCStatus = SharedStore.pcStatus ?? .unknown
    private var lastHomeCheck = Date.distantPast
    private var lastHome = Home.no
    private var timer: Timer?

    private init() {
        refresh()
        timer = Timer.scheduledTimer(withTimeInterval: 10, repeats: true) { _ in
            Task { @MainActor in PCController.shared.refresh() }
        }
    }

    private var offSince: Date?
    private var offCheck: Task<Void, Never>?

    private func set(_ s: PCStatus) {
        guard s != status || SharedStore.pcStatus != s else { SharedStore.pcStatus = s; return }
        linkedDevices(from: status, to: s)
        status = s
        SharedStore.pcStatus = s
        SharedStore.reloadWidgets()
    }

    /// Группа «Вместе с ПК»: ПК включился — включаем устройства; выключился — по желанию выключаем.
    /// Короткие пропадания ПК (одна неудачная проверка) не считаются: выключенным он должен
    /// побыть хотя бы 30 секунд, тогда и включение потом засчитается заново.
    private func linkedDevices(from old: PCStatus, to new: PCStatus) {
        let ids = SharedStore.pcLinkedDeviceIDs
        if new == .off, old == .on {
            offSince = Date()
            offCheck?.cancel()
            offCheck = Task { @MainActor in
                try? await Task.sleep(for: .seconds(60))
                guard !Task.isCancelled, self.status == .off else { return }
                if SharedStore.pcLinkedTurnOff, !ids.isEmpty { HomeModel.shared.switchDevices(ids, on: false) }
            }
        }
        if new == .on {
            offCheck?.cancel()
            let wasReallyOff = old == .waking || (old == .off && Date().timeIntervalSince(offSince ?? .distantPast) > 30)
            if wasReallyOff, !ids.isEmpty { HomeModel.shared.switchDevices(ids, on: true) }
            offSince = nil
        }
        // ПК уже был выключен, когда мы это увидели (запуск Mac, возврат домой) — считаем выключенным давно
        if new == .off, old != .on, offSince == nil { offSince = .distantPast }
    }

    /// Фоновая проверка: отвечает ли ПК; дома ли Mac — раз в минуту
    func refresh() {
        guard cfg.isSet else { return }
        if busy || status == .waking { return }
        let needHome = Date().timeIntervalSince(lastHomeCheck) > 60
        Task.detached {
            let on = rdpReady()
            if on, needHome { learnHomeRouter() }
            let home: Home? = (!on && needHome) ? atHome() : nil
            let vpn = on ? true : vpnUp()
            await MainActor.run {
                if on, needHome { self.lastHome = .yes; self.lastHomeCheck = Date() }
                if let home { self.lastHome = home; self.lastHomeCheck = Date() }
                if on { self.set(.on) } else { self.set(self.lastHome == .no && !vpn ? .away : .off) }
            }
        }
    }

    /// Включить (если нужно) и открыть рабочий стол
    func wakeAndConnect() {
        Task.detached {
            work { st in
                let s: PCStatus = { switch st { case .on: return .on; case .off: return .off; case .away: return .away; case .waking: return .waking } }()
                Task { @MainActor in PCController.shared.set(s) }
            }
            await MainActor.run { PCController.shared.refresh() }
        }
    }
}
