import Foundation

/// Клиент API Умного дома Яндекса: https://yandex.ru/dev/dialogs/smart-home/doc/concepts/platform-user-info
struct YandexAPI: Sendable {
    let token: String
    private let base = URL(string: "https://api.iot.yandex.net/v1.0/")!

    struct Action: Encodable, Sendable {
        var type: String
        var state: State
        struct State: Encodable, Sendable {
            var instance: String
            var value: JSONValue
        }
        init(type: String, instance: String, value: JSONValue) {
            self.type = type
            self.state = State(instance: instance, value: value)
        }

        static func onOff(_ on: Bool) -> Action { .init(type: Cap.onOff, instance: "on", value: .bool(on)) }
        static func brightness(_ v: Int) -> Action {
            .init(type: Cap.range, instance: "brightness", value: .number(Double(min(max(v, 1), 100))))
        }
        static func temperature(_ k: Int) -> Action { .init(type: Cap.color, instance: "temperature_k", value: .number(Double(k))) }
        static func hsv(h: Int, s: Int, v: Int) -> Action {
            .init(type: Cap.color, instance: "hsv",
                  value: .object(["h": .number(Double(h)), "s": .number(Double(s)), "v": .number(Double(v))]))
        }
        static func rgb(_ rgb: Int) -> Action { .init(type: Cap.color, instance: "rgb", value: .number(Double(rgb))) }
        static func scene(_ id: String) -> Action { .init(type: Cap.color, instance: "scene", value: .string(id)) }
        /// Кондиционер: целевая температура, режим (thermostat) и скорость вентилятора (fan_speed)
        static func targetTemperature(_ t: Int) -> Action { .init(type: Cap.range, instance: "temperature", value: .number(Double(t))) }
        static func mode(_ instance: String, _ value: String) -> Action { .init(type: Cap.mode, instance: instance, value: .string(value)) }
    }

    enum APIError: LocalizedError {
        case unauthorized
        case http(Int, String)
        case api(String)

        var errorDescription: String? {
            switch self {
            case .unauthorized: return "Токен не подходит или истёк. Получите новый."
            case .http(let code, let msg): return "Ошибка Яндекса \(code): \(msg)"
            case .api(let msg): return msg
            }
        }
    }

    // MARK: Запросы

    func userInfo() async throws -> UserInfo {
        let data = try await request("user/info")
        return try JSONDecoder().decode(UserInfo.self, from: data).mergingGroups()
    }

    /// Состояние одного устройства
    func device(_ id: String) async throws -> Device {
        try JSONDecoder().decode(Device.self, from: try await request("devices/\(id)"))
    }

    /// Одно или несколько устройств одним запросом
    func perform(_ commands: [(deviceID: String, actions: [Action])]) async throws {
        struct Body: Encodable {
            struct D: Encodable { var id: String; var actions: [Action] }
            var devices: [D]
        }
        struct GroupBody: Encodable { var actions: [Action] }
        // группы — отдельным запросом на каждую
        for c in commands where GroupID.isGroup(c.deviceID) {
            let data = try await request("groups/\(GroupID.raw(c.deviceID))/actions", method: "POST",
                                         body: try JSONEncoder().encode(GroupBody(actions: c.actions)))
            try checkDeviceResults(data)
        }
        let single = commands.filter { !GroupID.isGroup($0.deviceID) }
        guard !single.isEmpty else { return }
        let body = try JSONEncoder().encode(Body(devices: single.map { .init(id: $0.deviceID, actions: $0.actions) }))
        do {
            try checkDeviceResults(try await request("devices/actions", method: "POST", body: body))
        } catch where Self.isTransient(error) {
            // облако Xiaomi/Яндекса иногда не отвечает с первого раза — один повтор
            try await Task.sleep(for: .milliseconds(700))
            try checkDeviceResults(try await request("devices/actions", method: "POST", body: body))
        }
    }

    func runScenario(_ id: String) async throws {
        _ = try await request("scenarios/\(id)/actions", method: "POST", body: Data("{}".utf8))
    }

    // MARK: Внутреннее

    private func request(_ path: String, method: String = "GET", body: Data? = nil) async throws -> Data {
        var req = URLRequest(url: base.appendingPathComponent(path))
        req.httpMethod = method
        // команды устройствам: если лампа не на связи, Яндекс долго ждёт её — не держим очередь дольше 8 с
        req.timeoutInterval = method == "POST" ? 8 : 15
        req.setValue("Bearer \(token)", forHTTPHeaderField: "Authorization")
        if let body {
            req.httpBody = body
            req.setValue("application/json", forHTTPHeaderField: "Content-Type")
        }
        let (data, resp) = try await URLSession.shared.data(for: req)
        let code = (resp as? HTTPURLResponse)?.statusCode ?? 0
        if code == 401 || code == 403 { throw APIError.unauthorized }
        guard (200..<300).contains(code) else {
            if code >= 500, let m = Self.message(from: data) { throw APIError.api(Self.human(m)) }
            throw APIError.http(code, Self.message(from: data) ?? HTTPURLResponse.localizedString(forStatusCode: code))
        }
        if let status = (try? JSONDecoder().decode(JSONValue.self, from: data))?["status"]?.string, status != "ok" {
            throw APIError.api(Self.message(from: data).map { Self.human($0) } ?? "Яндекс вернул ошибку")
        }
        return data
    }

    /// Яндекс отвечает 200, даже если конкретное устройство не выполнило команду
    private func checkDeviceResults(_ data: Data) throws {
        guard let json = try? JSONDecoder().decode(JSONValue.self, from: data),
              case .array(let devices)? = json["devices"] else { return }
        for d in devices {
            guard case .array(let caps)? = d["capabilities"] else { continue }
            for c in caps {
                let result = c["state"]?["action_result"]
                if result?["status"]?.string == "ERROR" {
                    let msg = result?["error_message"]?.string ?? result?["error_code"]?.string ?? "устройство не ответило"
                    throw APIError.api(Self.human(msg, device: d["id"]?.string))
                }
            }
        }
    }

    /// Яндекс отдаёт внутренние тексты («send directive … DEVICE_NOT_CONNECTED») — переводим на человеческий
    static func human(_ raw: String, device id: String? = nil) -> String {
        let name = id.flatMap { id in SharedStore.loadSnapshot()?.devices.first { $0.id == id }?.name }
        let who = name.map { "«\($0)»" } ?? "Устройство"
        let r = raw.uppercased()
        if r.contains("DEVICE_UNREACHABLE") || r.contains("NOT_CONNECTED") || r.contains("OFFLINE") || r.contains("NO_DEVICE_RESPONSE") {
            return "\(who) не в сети — проверьте Wi-Fi и питание"
        }
        if r.contains("DEADLINE") || r.contains("PROVIDER") || r.contains("TIMEOUT") {
            return "Облако не ответило вовремя — попробуйте ещё раз"
        }
        if r.contains("INVALID_VALUE") || r.contains("NOT_SUPPORTED") { return "\(who) не умеет такую команду" }
        return "Не получилось: \(raw)"
    }

    static func isTransient(_ error: Error) -> Bool {
        if let u = error as? URLError { return [.timedOut, .networkConnectionLost, .cannotConnectToHost].contains(u.code) }
        if case APIError.api(let m) = error { return m.hasPrefix("Облако") }
        if case APIError.http(let code, _) = error { return code >= 500 }
        return false
    }

    private static func message(from data: Data) -> String? {
        guard let json = try? JSONDecoder().decode(JSONValue.self, from: data) else { return nil }
        return json["message"]?.string
    }
}
