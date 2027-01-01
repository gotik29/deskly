import Foundation
import Network

/// Связь с лампой Yeelight Light Bar Pro по домашней сети (LAN Control, TCP 55443).
/// Общая для приложения и виджета: адрес лампы хранится в App Group.
enum YeelightLAN {
    static var host: String? {
        get { SharedStore.defaults.string(forKey: "yeelightHost") ?? UserDefaults.standard.string(forKey: "yeelightHost") }
        set { SharedStore.defaults.set(newValue, forKey: "yeelightHost") }
    }

    /// Команда по сохранённому адресу, а если лампы там нет — ищем её заново
    @discardableResult
    static func call(_ method: String, _ params: [Any]) async throws -> [String] {
        if let host {
            // лампа пускает лишь несколько соединений сразу и иногда молча закрывает лишнее — пробуем ещё раз
            for attempt in 0..<2 {
                if let r = try? await request(host: host, method: method, params: params) { return r }
                if attempt == 0 { try? await Task.sleep(for: .milliseconds(800)) }
            }
        }
        guard let found = await discover() else { throw URLError(.cannotFindHost) }
        host = found
        return try await request(host: found, method: method, params: params)
    }

    /// Задняя подсветка: Яндекс её не видит, поэтому включаем и выключаем её сами
    static func setBackPower(_ on: Bool) async {
        _ = try? await call("bg_set_power", [on ? "on" : "off", "smooth", 300])
    }

    /// Поиск лампы: широковещательный запрос SSDP на 239.255.255.250:1982
    static func discover() async -> String? {
        await Task.detached { () -> String? in
            let fd = socket(AF_INET, SOCK_DGRAM, IPPROTO_UDP)
            guard fd >= 0 else { return nil }
            defer { close(fd) }
            var addr = sockaddr_in()
            addr.sin_family = sa_family_t(AF_INET)
            addr.sin_port = in_port_t(1982).bigEndian
            addr.sin_addr.s_addr = inet_addr("239.255.255.250")
            let msg = "M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1982\r\nMAN: \"ssdp:discover\"\r\nST: wifi_bulb\r\n"
            // запрос повторяем каждые полсекунды, ответы ждём до 4 секунд
            var buf = [UInt8](repeating: 0, count: 2048)
            let deadline = Date().addingTimeInterval(4)
            var tv2 = timeval(tv_sec: 0, tv_usec: 500_000)
            setsockopt(fd, SOL_SOCKET, SO_RCVTIMEO, &tv2, socklen_t(MemoryLayout<timeval>.size))
            while Date() < deadline {
                _ = msg.withCString { p in
                    withUnsafePointer(to: &addr) {
                        $0.withMemoryRebound(to: sockaddr.self, capacity: 1) {
                            sendto(fd, p, strlen(p), 0, $0, socklen_t(MemoryLayout<sockaddr_in>.size))
                        }
                    }
                }
                while true {
                let n = recv(fd, &buf, buf.count, 0)
                guard n > 0 else { break }
                let text = String(decoding: buf[0..<n], as: UTF8.self)
                // ищем именно Light Bar Pro, остальные лампы Yeelight пропускаем
                guard text.contains("model: lamp15") || text.contains("bg_set_rgb"),
                      let loc = text.range(of: "yeelight://") else { continue }
                let rest = text[loc.upperBound...]
                if let colon = rest.firstIndex(of: ":") { return String(rest[..<colon]) }
                }
            }
            return nil
        }.value
    }

    /// Один запрос по TCP: ждём строку ответа с нашим id, не дольше 3 секунд
    static func request(host: String, method: String, params: [Any]) async throws -> [String] {
        let id = Int.random(in: 1...9999)
        let body = try JSONSerialization.data(withJSONObject: ["id": id, "method": method, "params": params])
        let conn = NWConnection(host: NWEndpoint.Host(host), port: 55443, using: .tcp)
        let once = Once()
        return try await withCheckedThrowingContinuation { (c: CheckedContinuation<[String], Error>) in
            let finish: (Result<[String], Error>) -> Void = { r in
                guard once.take() else { return }
                conn.cancel()
                c.resume(with: r)
            }
            let q = DispatchQueue(label: "yeelight")
            q.asyncAfter(deadline: .now() + 3) { finish(.failure(URLError(.timedOut))) }
            var received = Data()
            func receive() {
                conn.receive(minimumIncompleteLength: 1, maximumLength: 4096) { data, _, done, err in
                    if let data { received.append(data) }
                    for line in received.split(separator: UInt8(ascii: "\n")) {
                        guard let obj = try? JSONSerialization.jsonObject(with: Data(line)) as? [String: Any],
                              obj["id"] as? Int == id else { continue }   // уведомления props пропускаем
                        if let res = obj["result"] as? [Any] {
                            finish(.success(res.map { "\($0)" }))
                        } else {
                            finish(.failure(URLError(.badServerResponse)))
                        }
                        return
                    }
                    if let err { finish(.failure(err)); return }
                    if done { finish(.failure(URLError(.networkConnectionLost))); return }
                    receive()
                }
            }
            conn.stateUpdateHandler = { st in
                switch st {
                case .ready:
                    conn.send(content: body + Data("\r\n".utf8), completion: .contentProcessed { err in
                        if let err { finish(.failure(err)) }
                    })
                    receive()
                case .failed(let e), .waiting(let e): finish(.failure(e))
                default: break
                }
            }
            conn.start(queue: q)
        }
    }
}

/// Сигнал от виджета приложению: «выключи/включи лампу на монитор целиком».
/// Виджету в песочнице macOS может не дать доступ к домашней сети, а приложение работает в фоне и такой доступ имеет.
/// Виджет просит приложение покрасить весь свет в цвет (он лежит в SharedStore.pendingColor)
enum ColorSignal {
    static let name = SharedStore.groupID + ".color"
    static func post() {
        CFNotificationCenterPostNotification(CFNotificationCenterGetDarwinNotifyCenter(), CFNotificationName(name as CFString), nil, nil, true)
    }
    static func observe(_ handler: @escaping () -> Void) {
        ColorSignal.handler = handler
        CFNotificationCenterAddObserver(CFNotificationCenterGetDarwinNotifyCenter(), nil, { _, _, _, _, _ in
            DispatchQueue.main.async { ColorSignal.handler?() }
        }, name as CFString, nil, .deliverImmediately)
    }
    nonisolated(unsafe) private static var handler: (() -> Void)?
}

enum BarSignal {
    // имя сигнала — от группы приложений, чтобы разные сборки не слышали друг друга
    static let on = SharedStore.groupID + ".bar.on"
    static let off = SharedStore.groupID + ".bar.off"

    static func post(_ turnOn: Bool) {
        CFNotificationCenterPostNotification(CFNotificationCenterGetDarwinNotifyCenter(),
                                             CFNotificationName((turnOn ? on : off) as CFString), nil, nil, true)
    }

    /// Подписка в приложении
    static func observe(_ handler: @escaping (Bool) -> Void) {
        BarSignal.handler = handler
        let center = CFNotificationCenterGetDarwinNotifyCenter()
        for name in [on, off] {
            CFNotificationCenterAddObserver(center, nil, { _, _, name, _, _ in
                let turnOn = (name?.rawValue as String?) == BarSignal.on
                DispatchQueue.main.async { BarSignal.handler?(turnOn) }
            }, name as CFString, nil, .deliverImmediately)
        }
    }
    nonisolated(unsafe) private static var handler: ((Bool) -> Void)?
}

/// Защита от повторного resume
private final class Once: @unchecked Sendable {
    private var used = false
    private let lock = NSLock()
    func take() -> Bool { lock.lock(); defer { lock.unlock() }; if used { return false }; used = true; return true }
}
