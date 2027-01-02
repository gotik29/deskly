import AppKit
import CoreMedia
import Network
import ScreenCaptureKit
import SwiftUI

/// Задняя подсветка лампы на мониторе повторяет цвета экрана (как «эмбилайт»).
///
/// Экран снимаем через ScreenCaptureKit в крошечном размере (48×27, 12 кадров в секунду) — это почти
/// не нагружает Mac. Средний цвет считаем с упором на яркие и насыщенные пиксели, сглаживаем.
/// Режима «музыки» (set_music) у Light Bar Pro нет, а лимит — 60 команд на одно соединение
/// («client quota exceeded»). Проверено: новое соединение получает новые 60. Поэтому цвета шлём
/// по отдельному «быстрому» соединению и переоткрываем его каждые 55 команд — 1 обновление
/// в секунду с плавным переходом. Яркость всегда 100 %: иначе на стене подсветку не видно.
/// Эффекты (bg_start_cf) не используем — они отключают пульт.
@MainActor
final class ScreenSync: NSObject, ObservableObject {
    static let shared = ScreenSync()

    @Published private(set) var enabled = false
    @Published private(set) var problem: String?

    private var stream: SCStream?
    private let output = FrameOutput()
    private lazy var streamWatcher = StreamWatcher { [weak self] stopped in
        // macOS остановила запись (сон, отключили монитор) — запускаем заново
        Task { @MainActor in
            guard let self, self.enabled, stopped === self.stream else { return }
            self.stream = nil
            self.restartCapture()
        }
    }
    /// Пользователь хочет, чтобы подсветка шла (держим отдельно от enabled на время запуска)
    private var wanted = false
    private var startTask: Task<Void, Never>?
    private var restartTask: Task<Void, Never>?
    private var wakeObserver: Any?
    /// С какого момента ждём ответа лампы на быстром соединении (nil — всё отвечено)
    private var awaitingSince: Date?
    private var saved: (on: Bool, rgb: Int, bright: Int, colorMode: Bool, ct: Int)?

    // сглаженный цвет 0…1 и яркость 1…100
    private var r = 0.0, g = 0.0, b = 0.0, lum = 0.5
    private var sentRGB = -1
    private var lastColor = Date.distantPast
    private var fast: NWConnection?
    private var fastBroken = false
    /// Сколько раз подряд соединение не удалось
    private var failures = 0
    private var fastRetryAt = Date.distantPast

    func toggle() { enabled ? stop() : start() }

    func start() {
        guard !enabled, !wanted else { return }
        wanted = true
        problem = nil
        failures = 0; fastRetryAt = .distantPast   // после прошлого раза не ждём зря
        startTask = Task {
            do {
                try await startCapture()
                // пока запускали, подсветку могли выключить — тогда не включаем
                guard wanted, !Task.isCancelled else {
                    let s = stream; stream = nil; try? await s?.stopCapture(); return
                }
                let lamp = Yeelight.shared
                saved = (lamp.bgOn, lamp.bgRGB, lamp.bgBright, lamp.bgColorMode, lamp.bgCT)
                if !lamp.bgOn { lamp.setPower(true) }
                sentRGB = -1
                enabled = true
                fastSend("bg_set_bright", [100, "smooth", 300])
                observeWake()
            } catch let e as SCStreamError where e.code == .userDeclined {
                fail("Разрешите \(SharedStore.appTitle) запись экрана: Системные настройки → Конфиденциальность → Запись экрана")
            } catch {
                fail("Не получилось начать: \(error.localizedDescription)")
            }
        }
    }

    /// Запись остановилась — пробуем снова: через 1, 2, 4… до 30 с
    private func restartCapture() {
        restartTask?.cancel()
        restartTask = Task {
            var delay = 1.0
            while !Task.isCancelled, enabled, stream == nil {
                try? await Task.sleep(for: .seconds(delay))
                guard !Task.isCancelled, enabled, stream == nil else { return }
                if (try? await startCapture()) != nil { return }
                delay = min(30, delay * 2)
            }
        }
    }

    private func observeWake() {
        guard wakeObserver == nil else { return }
        let nc = NSWorkspace.shared.notificationCenter
        wakeObserver = nc.addObserver(forName: NSWorkspace.didWakeNotification, object: nil, queue: .main) { _ in
            Task { @MainActor in
                let me = ScreenSync.shared
                guard me.enabled else { return }
                // после сна и соединение с лампой, и запись экрана могли умереть
                me.fast?.cancel(); me.fast = nil
                let s = me.stream; me.stream = nil
                try? await s?.stopCapture()
                me.restartCapture()
            }
        }
    }

    /// Экраны для выбора: номер и название («LG UltraFine», «Встроенный дисплей Retina»)
    static var screens: [(id: UInt32, name: String)] {
        NSScreen.screens.compactMap { s in
            guard let n = s.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? NSNumber else { return nil }
            return (n.uint32Value, s.localizedName)
        }
    }

    /// Выбрали другой экран — если подсветка уже идёт, переключаемся сразу
    func selectScreen(_ id: UInt32) {
        SharedStore.screenSyncDisplay = id
        guard enabled else { return }
        let old = stream
        stream = nil
        Task {
            try? await old?.stopCapture()
            do { try await startCapture() } catch { fail("Не получилось переключить экран: \(error.localizedDescription)") }
        }
    }

    /// Подсветку выключили пультом — цвета экрана выключаем, но прежний цвет не возвращаем
    /// (иначе лампа снова включилась бы)
    func stopByRemote() {
        saved = nil
        stop()
    }

    func stop() {
        wanted = false
        startTask?.cancel(); restartTask?.cancel()
        guard enabled else { return }
        enabled = false
        let s = stream
        stream = nil
        Task { try? await s?.stopCapture() }
        fast?.cancel(); fast = nil; fastBroken = false
        // возвращаем подсветку, какой она была до включения
        if let s = saved {
            Yeelight.shared.applyBack(on: s.on, bright: s.bright,
                                      rgb: s.colorMode ? s.rgb : nil, kelvin: s.colorMode ? nil : s.ct)
        }
        saved = nil
    }

    private func fail(_ message: String) {
        problem = message
        wanted = false
        restartTask?.cancel()
        let s = stream
        stream = nil
        Task { try? await s?.stopCapture() }
        // отдельное соединение с лампой закрываем — у неё всего 2–3 места
        fast?.cancel(); fast = nil; fastBroken = false
        if enabled, let sv = saved {
            Yeelight.shared.applyBack(on: sv.on, bright: sv.bright, rgb: sv.colorMode ? sv.rgb : nil, kelvin: sv.colorMode ? nil : sv.ct)
        }
        saved = nil
        enabled = false
    }

    // MARK: экран

    private func startCapture() async throws {
        let content = try await SCShareableContent.excludingDesktopWindows(false, onScreenWindowsOnly: true)
        // экран из настроек; если не выбран или отключён — первый внешний, иначе встроенный
        let chosen = SharedStore.screenSyncDisplay
        guard let display = content.displays.first(where: { $0.displayID == chosen })
                ?? content.displays.first(where: { CGDisplayIsBuiltin($0.displayID) == 0 }) ?? content.displays.first
        else { throw CocoaError(.featureUnsupported) }
        let filter = SCContentFilter(display: display, excludingWindows: [])
        let cfg = SCStreamConfiguration()
        cfg.width = 48
        cfg.height = 27
        cfg.minimumFrameInterval = CMTime(value: 1, timescale: 12)
        cfg.pixelFormat = kCVPixelFormatType_32BGRA
        cfg.showsCursor = false
        cfg.queueDepth = 3
        output.onFrame = { [weak self] rgb in
            Task { @MainActor in self?.frame(rgb) }
        }
        let s = SCStream(filter: filter, configuration: cfg, delegate: streamWatcher)
        try s.addStreamOutput(output, type: .screen, sampleHandlerQueue: output.queue)
        try await s.startCapture()
        stream = s
    }

    private func frame(_ c: (r: Double, g: Double, b: Double, lum: Double)) {
        guard enabled else { return }
        // сглаживание: цвет меняется плавно, но успевает за сменой сцены
        let k = 0.45
        r += (c.r - r) * k; g += (c.g - g) * k; b += (c.b - b) * k
        lum += (c.lum - lum) * k
        // цвет — на полную насыщенность по самому яркому каналу, яркость отдельно
        let mx = max(r, g, b, 0.001)
        let rgb = (Int(r / mx * 255) << 16) | (Int(g / mx * 255) << 8) | Int(b / mx * 255)
        let now = Date()
        // до 8 раз в секунду, только если цвет заметно изменился
        if colorDistance(rgb, sentRGB) > 12, now.timeIntervalSince(lastColor) >= 1.05 {
            // не чаще раза в секунду: это 60 команд в минуту — ровно лимит одного соединения,
            // переоткрывать его не нужно вовсе, и лампа не перегружается
            // переход короткий: во время плавного перехода лампа не слушает пульт — после него
            // остаётся ~0,7 с тишины, и нажатие пульта успевает пройти
            fastSend("bg_set_rgb", [max(1, rgb), "smooth", 300])
            sentRGB = rgb; lastColor = now
        }
    }

    /// Команда по «быстрому» соединению. Переоткрываем его, только когда лампа ответит
    /// «client quota exceeded» (60 команд на соединение) или оно оборвётся: лампа пускает
    /// всего 2–3 соединения и освобождает закрытые не сразу — частые переоткрытия её «забивали».
    private func fastSend(_ method: String, _ params: [Any]) {
        guard let host = YeelightLAN.host else { return }
        // лампа отвечает на каждую команду; если 2 с после отправки ответов нет — соединение мёртвое
        // лампа не отвечает уже 8 с подряд — соединение мёртвое (раньше было 2 с — слишком
        // поспешно: частые переоткрытия перегружали лампу, и она переставала пускать совсем)
        if let c = fast, !fastBroken, let since = awaitingSince, Date().timeIntervalSince(since) > 8 {
            markBroken(c)
        }
        if fast == nil || fastBroken {
            guard Date() > fastRetryAt else { return }
            openFast(host)
        }
        guard let fast, fast.state == .ready || fast.state == .preparing || fast.state == .setup else { return }
        let msg: [String: Any] = ["id": 1, "method": method, "params": params]
        guard var data = try? JSONSerialization.data(withJSONObject: msg) else { return }
        data.append(contentsOf: Array("\r\n".utf8))
        fast.send(content: data, completion: .contentProcessed { _ in })
        if awaitingSince == nil { awaitingSince = .now }
    }

    private func openFast(_ host: String) {
        fast?.cancel()
        fastBroken = false
        let c = NWConnection(host: NWEndpoint.Host(host), port: 55443, using: .tcp)
        c.stateUpdateHandler = { [weak self] st in
            switch st {
            case .failed, .cancelled, .waiting:
                Task { @MainActor in self?.markBroken(c) }
            default: break
            }
        }
        // ответы лампы читаем: «quota exceeded» — пора на новое соединение
        func drain() {
            c.receive(minimumIncompleteLength: 1, maximumLength: 65536) { [weak self] data, _, done, err in
                if let data, let text = String(data: data, encoding: .utf8) {
                    Task { @MainActor in
                        self?.awaitingSince = nil
                        self?.failures = 0
                        if self?.problem?.hasPrefix("Лампа не отвечает") == true { self?.problem = nil }
                        if text.contains("quota") { self?.markBroken(c) }
                    }
                }
                if done || err != nil { Task { @MainActor in self?.markBroken(c) }; return }
                drain()
            }
        }
        c.start(queue: .main)
        drain()
        fast = c
        awaitingSince = nil
    }

    private func markBroken(_ c: NWConnection) {
        guard fast === c, !fastBroken else { return }
        fastBroken = true
        awaitingSince = nil
        c.cancel()
        // даём лампе освободить место; если не отвечает раз за разом — пауза растёт до 30 с
        failures += 1
        let pause = min(30, 3 * pow(2, Double(max(0, failures - 1))))
        fastRetryAt = Date().addingTimeInterval(pause)
        if failures >= 3 { problem = "Лампа не отвечает — жду и пробую снова" }
    }

    private func colorDistance(_ a: Int, _ b: Int) -> Int {
        guard b >= 0 else { return .max }
        return abs((a >> 16 & 255) - (b >> 16 & 255)) + abs((a >> 8 & 255) - (b >> 8 & 255)) + abs((a & 255) - (b & 255))
    }

}

/// Кадры экрана → средний цвет. Работает на своей очереди, не на главной.
private final class FrameOutput: NSObject, SCStreamOutput, @unchecked Sendable {
    let queue = DispatchQueue(label: "screen-sync")
    var onFrame: (((r: Double, g: Double, b: Double, lum: Double)) -> Void)?

    func stream(_ stream: SCStream, didOutputSampleBuffer sb: CMSampleBuffer, of type: SCStreamOutputType) {
        guard type == .screen, let px = sb.imageBuffer else { return }
        CVPixelBufferLockBaseAddress(px, .readOnly)
        defer { CVPixelBufferUnlockBaseAddress(px, .readOnly) }
        guard let base = CVPixelBufferGetBaseAddress(px) else { return }
        let w = CVPixelBufferGetWidth(px), h = CVPixelBufferGetHeight(px), row = CVPixelBufferGetBytesPerRow(px)
        let p = base.assumingMemoryBound(to: UInt8.self)
        var sr = 0.0, sg = 0.0, sb2 = 0.0, sw = 0.0, sl = 0.0
        for y in 0..<h {
            for x in 0..<w {
                let o = y * row + x * 4
                let b = Double(p[o]) / 255, g = Double(p[o + 1]) / 255, r = Double(p[o + 2]) / 255
                let mx = max(r, g, b), mn = min(r, g, b)
                sl += 0.2126 * r + 0.7152 * g + 0.0722 * b
                // яркие и насыщенные пиксели важнее серых и тёмных — иначе всё сливается в бежевый
                let weight = 0.05 + (mx - mn) * mx * 4
                sr += r * weight; sg += g * weight; sb2 += b * weight; sw += weight
            }
        }
        let n = Double(w * h)
        guard sw > 0, n > 0 else { return }
        onFrame?((sr / sw, sg / sw, sb2 / sw, sl / n))
    }
}


/// Следит, не остановила ли macOS запись экрана
private final class StreamWatcher: NSObject, SCStreamDelegate, @unchecked Sendable {
    let onStop: (SCStream) -> Void
    init(onStop: @escaping (SCStream) -> Void) { self.onStop = onStop }
    func stream(_ stream: SCStream, didStopWithError error: Error) { onStop(stream) }
}
