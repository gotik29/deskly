import Combine
import Foundation

/// Deskly на других компьютерах в домашней сети (Mac ⇄ Windows): кто сейчас шлёт на лампу
/// цвета экрана. Короткие сообщения по UDP, порт 47291, широковещательно.
/// Включили цвета экрана здесь — остальные останавливаются, чтобы не перебивать друг друга
/// на одной лампе (у неё лимит команд).
@MainActor
final class LanPresence: ObservableObject {
    static let shared = LanPresence()

    /// Цвета экрана идут с другого компьютера: его имя и система
    @Published private(set) var remoteScreen: (host: String, os: String)?

    private let port: UInt16 = 47291
    private let me = UUID().uuidString
    private var fd: Int32 = -1
    private var source: DispatchSourceRead?
    private var heartbeat: Timer?
    /// Когда включили свою трансляцию (для спора «кто главный»: главный — кто включил позже)
    private var since: TimeInterval = 0
    private var expiry: Date = .distantPast
    private var bag = Set<AnyCancellable>()
    private lazy var host = Host.current().localizedName ?? "Mac"

    func start() {
        guard fd < 0 else { return }
        fd = socket(AF_INET, SOCK_DGRAM, IPPROTO_UDP)
        guard fd >= 0 else { return }
        var yes: Int32 = 1
        setsockopt(fd, SOL_SOCKET, SO_REUSEADDR, &yes, socklen_t(MemoryLayout<Int32>.size))
        setsockopt(fd, SOL_SOCKET, SO_REUSEPORT, &yes, socklen_t(MemoryLayout<Int32>.size))
        setsockopt(fd, SOL_SOCKET, SO_BROADCAST, &yes, socklen_t(MemoryLayout<Int32>.size))
        var addr = sockaddr_in()
        addr.sin_family = sa_family_t(AF_INET)
        addr.sin_port = port.bigEndian
        addr.sin_addr.s_addr = INADDR_ANY
        let ok = withUnsafePointer(to: &addr) { $0.withMemoryRebound(to: sockaddr.self, capacity: 1) { bind(fd, $0, socklen_t(MemoryLayout<sockaddr_in>.size)) } }
        guard ok == 0 else {
            close(fd); fd = -1
            syncLog.info("LanPresence: порт 47291 занят — повторю через минуту")
            Timer.scheduledTimer(withTimeInterval: 60, repeats: false) { [weak self] _ in Task { @MainActor in self?.start() } }
            return
        }
        let src = DispatchSource.makeReadSource(fileDescriptor: fd, queue: .global(qos: .utility))
        let sock = fd
        src.setEventHandler { [weak self] in
            var buf = [UInt8](repeating: 0, count: 2048)
            let n = recv(sock, &buf, buf.count, 0)
            guard n > 0, let obj = try? JSONSerialization.jsonObject(with: Data(buf[0..<n])) as? [String: Any] else { return }
            Task { @MainActor in self?.handle(obj) }
        }
        src.resume()
        source = src

        // свои цвета экрана: сообщаем остальным
        ScreenSync.shared.$enabled.removeDuplicates().sink { [weak self] on in
            Task { @MainActor in self?.screenChanged(on) }
        }.store(in: &bag)
        // сообщение «я транслирую» живёт 25 с — без повтора считаем, что трансляция кончилась
        Timer.scheduledTimer(withTimeInterval: 5, repeats: true) { [weak self] _ in
            Task { @MainActor in
                guard let self, self.remoteScreen != nil, Date() > self.expiry else { return }
                self.remoteScreen = nil
            }
        }
    }

    private func screenChanged(_ on: Bool) {
        heartbeat?.invalidate(); heartbeat = nil
        if on {
            // забираем лампу себе: остальные пусть остановятся. UDP может потерять пакет — шлём трижды
            since = Date().timeIntervalSince1970
            for i in 0..<3 {
                DispatchQueue.main.asyncAfter(deadline: .now() + Double(i) * 0.3) { [weak self] in
                    Task { @MainActor in self?.send(["cmd": "stop-screen", "since": self?.since ?? 0]) }
                }
            }
            send(["screen": true, "since": since])
            heartbeat = Timer.scheduledTimer(withTimeInterval: 10, repeats: true) { [weak self] _ in
                Task { @MainActor in guard let self else { return }; self.send(["screen": true, "since": self.since]) }
            }
        } else {
            send(["screen": false])
        }
    }

    private func handle(_ m: [String: Any]) {
        guard m["deskly"] != nil, let id = m["id"] as? String, id != me else { return }
        // другая лампа — не наше дело
        if let lamp = m["lamp"] as? String, let mine = YeelightLAN.host, !lamp.isEmpty, lamp != mine { return }
        let host = m["host"] as? String ?? "компьютер"
        let os = m["os"] as? String ?? ""
        // старые версии не присылают время — считаем, что включили только что
        let theirSince = (m["since"] as? Double) ?? Date().timeIntervalSince1970
        if m["cmd"] as? String == "stop-screen", ScreenSync.shared.enabled, theirSince >= since {
            // другой компьютер включил цвета экрана позже нас — уступаем ему лампу (прежний цвет не возвращаем)
            ScreenSync.shared.stopByRemote()
        }
        // обе трансляции идут (пакет «остановись» потерялся): уступает тот, кто включил раньше
        if m["screen"] as? Bool == true, ScreenSync.shared.enabled, m["since"] is Double {
            if theirSince > since { ScreenSync.shared.stopByRemote() }
            else { send(["cmd": "stop-screen", "since": since]) }
        }
        if let screen = m["screen"] as? Bool {
            if screen { remoteScreen = (host, os); expiry = Date().addingTimeInterval(25) }
            else if remoteScreen?.host == host { remoteScreen = nil }
        }
    }

    private func send(_ extra: [String: Any]) {
        guard fd >= 0 else { return }
        var m: [String: Any] = ["deskly": 1, "id": me, "host": host, "os": "mac", "lamp": YeelightLAN.host ?? ""]
        for (k, v) in extra { m[k] = v }
        guard let data = try? JSONSerialization.data(withJSONObject: m) else { return }
        var addr = sockaddr_in()
        addr.sin_family = sa_family_t(AF_INET)
        addr.sin_port = port.bigEndian
        addr.sin_addr.s_addr = inet_addr("255.255.255.255")
        _ = data.withUnsafeBytes { p in
            withUnsafePointer(to: &addr) { $0.withMemoryRebound(to: sockaddr.self, capacity: 1) {
                sendto(fd, p.baseAddress, data.count, 0, $0, socklen_t(MemoryLayout<sockaddr_in>.size))
            } }
        }
    }

    /// Подпись для интерфейса: «Цвета экрана идут с «ИМЯ» (Windows)»
    var remoteText: String? {
        guard let r = remoteScreen, !ScreenSync.shared.enabled else { return nil }
        let os = r.os == "windows" ? "Windows" : r.os == "mac" ? "Mac" : ""
        return "Сейчас цвета экрана идут с «\(r.host)»" + (os.isEmpty ? "" : " (\(os))") + ". Включите здесь — там остановится."
    }
}
