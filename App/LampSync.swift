import AppKit
import SwiftUI

/// Задняя подсветка лампы на мониторе и «Лампа» на столе — одно целое: цвет, яркость, вкл/выкл.
/// Передняя часть в этом не участвует.
///
/// «Лампа» → задняя часть: раз в 3 с спрашиваем у Яндекса её состояние и, если оно поменялось,
/// ставим задней части такой же цвет и яркость по домашней сети. Только обычные команды
/// (без эффектов bg_start_cf), поэтому пульт лампы на мониторе продолжает работать.
///
/// Пульт → «Лампа»: лампа на мониторе сама присылает каждое изменение. Всё, что пришло не в ответ
/// на наши команды (пульт, приложение Yeelight, Алиса), повторяем на «Лампе» через Яндекс.
@MainActor
final class LampSync: ObservableObject {
    static let shared = LampSync()
    static var lampID: String { SharedStore.syncLampID }
    private static let key = "lampSync"

    @Published var enabled: Bool {
        didSet {
            SharedStore.defaults.set(enabled, forKey: Self.key)
            enabled ? start() : stop()
        }
    }

    private struct Look: Equatable {
        var on: Bool, bright: Int, rgb: Int?, kelvin: Int?
    }

    private var poll: Task<Void, Never>?
    private var last: Look?
    /// После команды «Лампе» облако какое-то время отдаёт её старое состояние — не верим ему
    private var holdUntil = Date.distantPast
    private var pendingPower: Bool?
    private var pendingBright: Int?
    private var mirrorTask: Task<Void, Never>?

    private init() {
        enabled = SharedStore.defaults.bool(forKey: Self.key)
    }

    /// Забыть последнее состояние лампы — при следующем опросе перенести его на подсветку заново
    func resync() { last = nil }

    /// Сменили лампу в настройках
    func restart() { if enabled { start() } }

    /// Вызывается при запуске приложения
    func resume() {
        if enabled { start() }
    }

    private func start() {
        Yeelight.shared.onExternal = { [weak self] p in self?.mirror(p) }
        last = nil
        poll?.cancel()
        poll = Task { [weak self] in
            while !Task.isCancelled {
                var delay = 4.0
                if let self { delay = await self.tick() } else { return }
                try? await Task.sleep(for: .seconds(delay))
            }
        }
    }

    private func stop() {
        poll?.cancel(); poll = nil
        mirrorTask?.cancel()
        Yeelight.shared.onExternal = nil
    }

    // MARK: «Лампа» → задняя часть

    private func tick() async -> Double {
        guard let api = SharedStore.api else { return 10 }
        do {
            let d = try await api.device(Self.lampID)
            guard Date() > holdUntil, Yeelight.shared.reachable == true else { return 4 }
            // облако на минуту потеряло «Лампу» — это не «выключили», заднюю часть не трогаем
            guard d.isOnline else { return 5 }
            // сзади сейчас цвета экрана — «Лампу» не переносим
            guard !ScreenSync.shared.enabled else { return 8 }
            let look = Self.look(d)
            if look != last {
                last = look
                Yeelight.shared.applyBack(on: look.on, bright: look.bright, rgb: look.rgb, kelvin: look.kelvin)
            }
            return 4
        } catch {
            return 10   // облако сбоит — не долбим его
        }
    }

    private static func look(_ d: Device) -> Look {
        var look = Look(on: d.isOn, bright: d.brightness ?? 100, rgb: nil, kelvin: nil)
        guard let st = d.colorCapability?.state, let v = st.value else { return look }
        switch st.instance {
        case "rgb": look.rgb = v.number.map { Int($0) }
        case "hsv":
            if let h = v["h"]?.number, let s = v["s"]?.number {
                look.rgb = rgb(NSColor(hue: h / 360, saturation: s / 100, brightness: 1, alpha: 1))
            }
        case "temperature_k": look.kelvin = v.number.map { Int($0) }
        case "scene":
            // у сцен переливы — сзади ставим их главный цвет, без эффекта (эффект отключил бы пульт)
            if let id = v.string, let c = ScenePalette.colors(id).first { look.rgb = rgb(NSColor(c)) }
        default: break
        }
        return look
    }

    private static func rgb(_ c: NSColor) -> Int {
        let c = c.usingColorSpace(.sRGB) ?? .white
        let r = Int((c.redComponent * 255).rounded()), g = Int((c.greenComponent * 255).rounded()),
            b = Int((c.blueComponent * 255).rounded())
        return (r << 16) | (g << 8) | b
    }

    // MARK: пульт лампы на мониторе → «Лампа»

    private func mirror(_ p: [String: Any]) {
        guard !ScreenSync.shared.enabled else { return }
        func int(_ k: String) -> Int? { (p[k] as? Int) ?? (p[k] as? String).flatMap(Int.init) }
        // только задняя часть: передняя живёт сама по себе и «Лампу» не трогает
        if let v = p["bg_power"] as? String { pendingPower = v == "on" }
        if let b = int("bg_bright") { pendingBright = b >= 95 ? 100 : max(1, b) }
        guard pendingPower != nil || pendingBright != nil else { return }
        holdUntil = Date().addingTimeInterval(6)
        // пульт шлёт изменения пачкой, пока крутят яркость — отправляем, когда затихнет
        mirrorTask?.cancel()
        mirrorTask = Task { [weak self] in
            try? await Task.sleep(for: .milliseconds(400))
            guard !Task.isCancelled, let self else { return }
            var actions: [YandexAPI.Action] = []
            if let on = self.pendingPower { actions.append(.onOff(on)) }
            if let b = self.pendingBright, self.pendingPower != false { actions.append(.brightness(b)) }
            self.pendingPower = nil; self.pendingBright = nil
            self.holdUntil = Date().addingTimeInterval(6)
            do { try await SharedStore.api?.perform([(Self.lampID, actions)]); syncLog.info("mirror ok \(String(describing: actions), privacy: .public)") }
            catch { syncLog.error("mirror fail \(error.localizedDescription, privacy: .public)") }
            self.holdUntil = Date().addingTimeInterval(4)
            await HomeModel.shared.refresh()
        }
    }
}
