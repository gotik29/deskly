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

    /// Подсветка ПК на Windows, которой можно управлять отсюда
    struct RemoteRgb: Equatable {
        var host: String; var mode: String; var color: Int; var effect: String?; var devices: Int; var at: Date
        /// На ПК настроен редактор подсветки — есть режим «Свой»
        var custom = false
        /// Эффекты, которые умеет Deskly на Windows (id, название); пусто — старая версия, берём свой список
        var effects: [[String]] = []
    }
    @Published private(set) var remoteRgb: RemoteRgb?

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
    /// Своя широковещательная копия вернулась — сокет живой
    private var lastEcho: Date = .distantPast
    private var pingAt: Date = .distantPast
    private var wired = false
    /// Поколение включения цвета экрана — отложенные «остановись» после выключения не шлём
    private var screenGen = 0

    /// Закрыть и открыть сокет заново (после запуска при входе macOS иногда не пускает пакеты в первый сокет)
    func restart() {
        if let src = source { src.cancel(); source = nil }   // fd закроет обработчик отмены
        else if fd >= 0 { close(fd) }
        fd = -1
        start()
    }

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
            syncLog.notice("LanPresence: порт 47291 занят — повторю через минуту")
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
        src.setCancelHandler { close(sock) }
        src.resume()
        source = src
        // владелец fd теперь source: закрывает его при отмене
        syncLog.notice("LanPresence: сокет открыт")
        ping()

        guard !wired else { return }
        wired = true
        // самопроверка: раз в 30 с шлём себе «пинг»; своя копия не вернулась — сокет глухой, открываем заново
        Timer.scheduledTimer(withTimeInterval: 30, repeats: true) { [weak self] _ in
            Task { @MainActor in self?.ping() }
        }

        // свои цвета экрана: сообщаем остальным
        ScreenSync.shared.$enabled.removeDuplicates().sink { [weak self] on in
            Task { @MainActor in self?.screenChanged(on) }
        }.store(in: &bag)
        // сообщение «я транслирую» живёт 25 с — без повтора считаем, что трансляция кончилась
        Timer.scheduledTimer(withTimeInterval: 5, repeats: true) { [weak self] _ in
            Task { @MainActor in
                guard let self else { return }
                if let r = self.remoteRgb, Date().timeIntervalSince(r.at) > 35 { self.remoteRgb = nil }
                guard self.remoteScreen != nil, Date() > self.expiry else { return }
                self.remoteScreen = nil
            }
        }
    }

    private func ping() {
        pingAt = Date()
        send(["ping": 1])
        DispatchQueue.main.asyncAfter(deadline: .now() + 5) { [weak self] in
            Task { @MainActor in
                guard let self, self.lastEcho < self.pingAt else { return }
                syncLog.notice("LanPresence: своя копия не вернулась — открываю сокет заново")
                self.restart()
            }
        }
    }

    private func screenChanged(_ on: Bool) {
        heartbeat?.invalidate(); heartbeat = nil
        screenGen += 1
        if on {
            // забираем лампу себе: остальные пусть остановятся. UDP может потерять пакет — шлём трижды
            since = Date().timeIntervalSince1970
            let gen = screenGen
            for i in 0..<3 {
                DispatchQueue.main.asyncAfter(deadline: .now() + Double(i) * 0.3) { [weak self] in
                    Task { @MainActor in
                        guard let self, self.screenGen == gen, ScreenSync.shared.enabled else { return }
                        self.send(["cmd": "stop-screen", "since": self.since])
                    }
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
        guard m["deskly"] != nil, let id = m["id"] as? String else { return }
        if id == me { lastEcho = Date(); return }
        let host = m["host"] as? String ?? "компьютер"
        let os = m["os"] as? String ?? ""
        // подсветка ПК адресуется по имени компьютера — от лампы не зависит
        if let st = m["rgbState"] as? [String: Any] {
            if remoteRgb == nil || remoteRgb?.host != host { syncLog.notice("LanPresence: подсветка ПК «\(host, privacy: .public)» на связи") }
            remoteRgb = RemoteRgb(host: host, mode: st["mode"] as? String ?? "none", color: st["color"] as? Int ?? 0,
                                  effect: st["effect"] as? String, devices: st["devices"] as? Int ?? 0, at: Date(),
                                  custom: st["custom"] as? Bool ?? false,
                                  effects: (st["effects"] as? [[String]])?.filter { $0.count == 2 } ?? [])
        }
        // цвета экрана: другая лампа — не наше дело
        if let lamp = m["lamp"] as? String, let mine = YeelightLAN.host, !lamp.isEmpty, !mine.isEmpty, lamp != mine { return }
        // старые версии не присылают время — считаем, что включили только что
        let theirSince = (m["since"] as? Double) ?? Date().timeIntervalSince1970
        if m["cmd"] as? String == "stop-screen", ScreenSync.shared.enabled, theirSince >= since {
            // другой компьютер включил цвета экрана позже нас — уступаем ему лампу (прежний цвет не возвращаем)
            ScreenSync.shared.stopByRemote()
        }
        // обе трансляции идут (пакет «остановись» потерялся): уступает тот, кто включил раньше
        if m["screen"] as? Bool == true, ScreenSync.shared.enabled, m["since"] is Double {
            // включили почти одновременно (часы могут расходиться) — решает id, чтобы уступил ровно один
            let theyWin = abs(theirSince - since) < 2 ? id.lowercased() > me.lowercased() : theirSince > since
            if theyWin { ScreenSync.shared.stopByRemote() }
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

    /// Управление подсветкой ПК: режим или цвет (ПК отвечает новым состоянием)
    func sendRgb(mode: String? = nil, color: Int? = nil, effect: String? = nil) {
        guard let r = remoteRgb else { return }
        var m: [String: Any] = ["cmd": "rgb", "to": r.host]
        if let effect { m["effect"] = effect; remoteRgb?.effect = effect; remoteRgb?.mode = "effect" }
        if let mode { m["mode"] = mode; remoteRgb?.mode = mode }
        if let color { m["color"] = color; remoteRgb?.color = color; remoteRgb?.mode = "color" }
        send(m)
    }

    /// Подпись для интерфейса: «Цвета экрана идут с «ИМЯ» (Windows)»
    var remoteText: String? {
        guard let r = remoteScreen, !ScreenSync.shared.enabled else { return nil }
        let os = r.os == "windows" ? "Windows" : r.os == "mac" ? "Mac" : ""
        return "Сейчас цвета экрана идут с «\(r.host)»" + (os.isEmpty ? "" : " (\(os))") + ". Включите здесь — там остановится."
    }
}

import SwiftUI

/// Подсветка компьютера на Windows — управление с Mac (режим и любимые цвета)
struct RemoteRgbCard: View {
    @ObservedObject private var lan = LanPresence.shared

    /// «Свой» — раскраска из редактора подсветки на Windows, если он настроен
    private func modes(_ r: LanPresence.RemoteRgb) -> [(String, String)] {
        var m = [("off", "Выкл"), ("color", "Цвет"), ("effect", "Эффект"), ("lamp", "Лампа"), ("screen", "Экран")]
        if r.custom || r.mode == "custom" { m.insert(("custom", "Свой"), at: 3) }
        return m
    }

    private func effects(_ r: LanPresence.RemoteRgb) -> [(String, String)] {
        if !r.effects.isEmpty { return r.effects.map { ($0[0], $0[1]) } }
        return [("wave", "Волна"), ("rainbow", "Радуга"), ("breath", "Дыхание"), ("flow", "Переливы"), ("fire", "Огонь"), ("neon", "Неон")]
    }

    var body: some View {
        if let r = lan.remoteRgb {
            VStack(alignment: .leading, spacing: 12) {
                HStack(spacing: 8) {
                    Image(systemName: "rainbow").font(.system(size: 13, weight: .semibold)).foregroundStyle(HomeStyle.coral)
                    Text("ПОДСВЕТКА ПК").font(HomeStyle.caps(12)).tracking(1.6).foregroundStyle(HomeStyle.text.opacity(0.7))
                    Spacer()
                    Text("«\(r.host)»").font(.system(size: 11)).foregroundStyle(.secondary).lineLimit(1)
                }
                HStack(spacing: 6) {
                    ForEach(modes(r), id: \.0) { id, title in
                        let sel = r.mode == id
                        Button { lan.sendRgb(mode: id) } label: {
                            Text(title).font(.system(size: 12, weight: .semibold)).foregroundStyle(sel ? .white : HomeStyle.text)
                                .frame(maxWidth: .infinity).frame(height: 30)
                                .background(Capsule().fill(sel ? HomeStyle.coral : HomeStyle.text.opacity(0.06)))
                                .overlay(Capsule().strokeBorder(sel ? Color.clear : HomeStyle.border, lineWidth: 1))
                        }
                        .buttonStyle(.plain)
                    }
                }
                if r.mode == "effect", r.effect != nil {
                    // эффекты рисует Deskly на Windows
                    LazyVGrid(columns: [GridItem(.adaptive(minimum: 76), spacing: 6)], spacing: 6) {
                        ForEach(effects(r), id: \.0) { id, title in
                            let sel = r.effect == id
                            Button { lan.sendRgb(effect: id) } label: {
                                Text(title).font(.system(size: 11, weight: .semibold)).foregroundStyle(sel ? .white : HomeStyle.text)
                                    .lineLimit(1).minimumScaleFactor(0.8)
                                    .frame(maxWidth: .infinity).frame(height: 26)
                                    .background(Capsule().fill(sel ? HomeStyle.violet : HomeStyle.text.opacity(0.06)))
                            }
                            .buttonStyle(.plain)
                        }
                    }
                }
                if r.devices == 0 {
                    Text("На ПК не найдено устройств подсветки — проверьте OpenRGB").font(.system(size: 11.5)).foregroundStyle(.secondary)
                }
                LazyVGrid(columns: [GridItem(.adaptive(minimum: 28, maximum: 28), spacing: 9)], alignment: .leading, spacing: 9) {
                    ForEach(SharedStore.favoriteColors.compactMap(\.rgb), id: \.self) { rgb in
                        Button { lan.sendRgb(color: rgb) } label: {
                            Circle().fill(Color(red: Double(rgb >> 16 & 255) / 255, green: Double(rgb >> 8 & 255) / 255, blue: Double(rgb & 255) / 255))
                                .frame(width: 28, height: 28)
                                .overlay(Circle().strokeBorder(r.mode == "color" && r.color == rgb ? Color.white : HomeStyle.border, lineWidth: r.mode == "color" && r.color == rgb ? 2 : 1))
                        }
                        .buttonStyle(.plain)
                    }
                }
            }
            .padding(16)
            .frame(maxWidth: 440, alignment: .leading)
            .background(TileBackground(isOn: false, radius: 16))
        }
    }
}
