import AppKit
import Foundation

/// Обновления: приложение смотрит последний выпуск (Release) на GitHub и, если он новее,
/// предлагает обновиться. По нажатию «Обновить» — `git pull` в папке с кодом и пересборка
/// (scripts/build.sh --relaunch). Готовую программу без платной подписи Apple раздавать
/// нельзя, поэтому обновление собирается на самом Mac — так же, как при установке.
///
/// Выпуски делает автор: теги вида `v2.1` (или `macos-v2.1`) в ветке macos открытого
/// репозитория. Тестовый закрытый репозиторий сюда не попадает — только проверенное.
@MainActor
final class Updater: ObservableObject {
    static let shared = Updater()
    static let repo = "gotik29/lighthub"

    enum State: Equatable { case idle, checking, updating, failed(String) }

    @Published private(set) var latest: String?
    @Published private(set) var notes: String?
    @Published private(set) var state: State = .idle
    @Published private(set) var lastCheck: Date?

    var current: String { Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "0" }
    var available: Bool { latest.map { Self.newer($0, than: current) } ?? false }
    /// Папка с кодом (её записывает scripts/build.sh)
    var sourcePath: String? { SharedStore.defaults.string(forKey: "sourcePath") }

    private var timer: Task<Void, Never>?

    /// Проверять при запуске и раз в 6 часов
    func startChecking() {
        timer?.cancel()
        timer = Task { [weak self] in
            while !Task.isCancelled {
                await self?.check()
                try? await Task.sleep(for: .seconds(6 * 3600))
            }
        }
    }

    func check() async {
        state = .checking
        defer { if state == .checking { state = .idle } }
        // чтобы «Проверяем…» было видно, а не мелькнуло
        try? await Task.sleep(for: .milliseconds(600))
        var req = URLRequest(url: URL(string: "https://api.github.com/repos/\(Self.repo)/releases/latest")!)
        req.setValue("application/vnd.github+json", forHTTPHeaderField: "Accept")
        req.timeoutInterval = 15
        guard let (data, resp) = try? await URLSession.shared.data(for: req) else {
            state = .failed("Не удалось проверить: нет связи с GitHub"); return
        }
        lastCheck = .now
        guard (resp as? HTTPURLResponse)?.statusCode == 200,
              let json = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              let tag = json["tag_name"] as? String else { return }
        latest = Self.version(from: tag)
        notes = (json["body"] as? String)?.trimmingCharacters(in: .whitespacesAndNewlines)
    }

    /// Скачать новый код и пересобрать. Приложение закроется и откроется уже обновлённым.
    func update() {
        guard let src = sourcePath, FileManager.default.fileExists(atPath: src + "/scripts/build.sh") else {
            state = .failed("Не знаю, где лежит код приложения. Соберите его один раз через scripts/build.sh.")
            return
        }
        state = .updating
        let log = NSTemporaryDirectory() + "lighthub-update.log"
        let p = Process()
        p.executableURL = URL(fileURLWithPath: "/bin/zsh")
        // nohup: build.sh закрывает само приложение, а сборка должна доработать
        p.arguments = ["-lc", "cd \(Self.quote(src)) && git pull --ff-only && nohup ./scripts/build.sh --relaunch > \(Self.quote(log)) 2>&1"]
        p.terminationHandler = { proc in
            Task { @MainActor in
                // сюда попадаем, только если сборка не закрыла приложение, то есть что-то пошло не так
                if proc.terminationStatus != 0 {
                    Updater.shared.state = .failed("Не получилось обновиться. Подробности: \(log)")
                }
            }
        }
        do { try p.run() } catch { state = .failed(error.localizedDescription) }
    }

    func openReleases() {
        NSWorkspace.shared.open(URL(string: "https://github.com/\(Self.repo)/releases")!)
    }

    // MARK: версии

    static func version(from tag: String) -> String {
        String(tag.drop { !$0.isNumber })
    }

    static func newer(_ a: String, than b: String) -> Bool {
        let x = a.split(separator: ".").map { Int($0) ?? 0 }, y = b.split(separator: ".").map { Int($0) ?? 0 }
        for i in 0..<max(x.count, y.count) {
            let l = i < x.count ? x[i] : 0, r = i < y.count ? y[i] : 0
            if l != r { return l > r }
        }
        return false
    }

    private static func quote(_ s: String) -> String { "'" + s.replacingOccurrences(of: "'", with: "'\\''") + "'" }
}
