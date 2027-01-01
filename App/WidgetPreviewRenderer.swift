// Отладка: рисует виджет в PNG, чтобы проверять дизайн без рабочего стола.
// Запуск: YandexHome --render-widget <папка>
import AppKit
import SwiftUI
import WidgetKit

@MainActor
enum WidgetPreviewRenderer {
    static func run(to dir: String) {
        widgetPreviewRender = true
        // для скриншотов можно подложить снимок дома из файла: PREVIEW_SNAPSHOT=<путь к JSON>
        let info = ProcessInfo.processInfo.environment["PREVIEW_SNAPSHOT"]
            .flatMap { try? Data(contentsOf: URL(fileURLWithPath: $0)) }
            .flatMap { try? JSONDecoder().decode(UserInfo.self, from: $0) } ?? SharedStore.loadSnapshot()
        let sizes: [(WidgetFamily, CGSize, String)] = [
            (.systemSmall, CGSize(width: 170, height: 170), "small"),
            (.systemMedium, CGSize(width: 364, height: 170), "medium"),
            (.systemLarge, CGSize(width: 364, height: 382), "large"),
            (.systemExtraLarge, CGSize(width: 768, height: 382), "xl"),
        ]
        for lightsOnly in [true, false] {
            var entry = HomeEntry.make(info, error: nil, pickedIDs: nil, roomID: nil, roomName: nil,
                                       lightsOnly: lightsOnly, showSensors: true, showScenarios: true, showPC: previewShowsPC)
            // своих сценариев может не быть — для проверки вёрстки рисуем примерные
            if entry.scenarios.isEmpty, !lightsOnly {
                entry.scenarios = ["Кино", "Спать", "Утро", "Работа"].map { Scenario(id: $0, name: $0, isActive: true) }
            }
            for (family, size, name) in sizes {
                let view = ZStack {
                    // примерно как обои и стекло системных виджетов
                    LinearGradient(colors: [Color(red: 0.17, green: 0.16, blue: 0.30), Color(red: 0.08, green: 0.08, blue: 0.14)],
                                   startPoint: .topLeading, endPoint: .bottomTrailing)
                    RoundedRectangle(cornerRadius: 22, style: .continuous)
                        .fill(Color.black.opacity(0.28))
                        .overlay(RoundedRectangle(cornerRadius: 22, style: .continuous).strokeBorder(Color.white.opacity(0.10), lineWidth: 0.5))
                        .padding(14)
                    HomeWidgetView(entry: entry, family: family)
                        .padding(16)
                        .frame(width: size.width, height: size.height)
                }
                .frame(width: size.width + 28, height: size.height + 28)
                .environment(\.colorScheme, .dark)
                let r = ImageRenderer(content: view)
                r.scale = 2
                if let img = r.nsImage, let tiff = img.tiffRepresentation,
                   let png = NSBitmapImageRep(data: tiff)?.representation(using: .png, properties: [:]) {
                    try? png.write(to: URL(fileURLWithPath: "\(dir)/widget-\(name)\(lightsOnly ? "" : "-all").png"))
                }
            }
        }
        // окошко лампы со сценами и экран выбора устройств
        HomeModel.shared.info = info
        if ProcessInfo.processInfo.environment["PREVIEW_SNAPSHOT"] != nil { HomeModel.shared.hasToken = true }
        func save<V: View>(_ v: V, _ name: String) {
            let r = ImageRenderer(content: v.environmentObject(HomeModel.shared)
                .background(Color(white: 0.16)).environment(\.colorScheme, .dark))
            r.scale = 2
            if let img = r.nsImage, let tiff = img.tiffRepresentation,
               let png = NSBitmapImageRep(data: tiff)?.representation(using: .png, properties: [:]) {
                try? png.write(to: URL(fileURLWithPath: "\(dir)/\(name).png"))
            }
        }
        if let lamp = info?.devices.first(where: { !$0.scenes.isEmpty }) {
            save(LightPanelView(deviceID: lamp.id) {}, "panel-scenes")
        }
        if let ac = info?.devices.first(where: \.isAC) {
            save(LightPanelView(deviceID: ac.id) {}, "panel-ac")
        }
        if let bar = info?.devices.first(where: { $0.isMonitorBar }) {
            save(LightPanelView(deviceID: bar.id) {}, "panel-bar")
        }
        save(WidgetDevicesView(scrollable: false) {}.frame(width: 440), "widget-devices")
        save(MenuContent(), "main-window")
        save(MainView().frame(width: 1180, height: 900), "main-wide")
        if ProcessInfo.processInfo.environment["PREVIEW_UPDATE"] != nil {
            Updater.shared.previewLatest("9.9")
            save(MainView().frame(width: 1180, height: 1300), "main-update")
        }
        let savedFavs = SharedStore.favoriteColors
        save(FavoriteColorsEditor(current: .init(rgb: 0xB45CFF), initialSlot: 3).frame(width: 300).padding(18).background(HomeStyle.offFill), "fav-editor")
        save(FavoriteColorsEditor(initialSlot: 0).frame(width: 300).padding(18).background(HomeStyle.offFill), "fav-editor-white")
        SharedStore.favoriteColors = savedFavs
        save(FavoriteColorsSettingsRow().frame(width: 460), "fav-settings")
        func saveLight<V: View>(_ v: V, _ name: String) {
            let r = ImageRenderer(content: v.environmentObject(HomeModel.shared).environment(\.colorScheme, .light))
            r.scale = 2
            if let img = r.nsImage, let tiff = img.tiffRepresentation,
               let png = NSBitmapImageRep(data: tiff)?.representation(using: .png, properties: [:]) {
                try? png.write(to: URL(fileURLWithPath: "\(dir)/\(name).png"))
            }
        }
        saveLight(MenuContent(), "main-window-light")
        if let lamp = info?.devices.first(where: { !$0.scenes.isEmpty }) {
            saveLight(LightPanelView(deviceID: lamp.id) {}.background(Color(white: 0.95)), "panel-scenes-light")
        }
        save(SettingsView(openToken: {}, openWidget: {}, openPCGroup: {}) {}.frame(width: 460).background(NeonBackground(colors: [])), "settings")
        save(TokenSetupView(done: {}, canCancel: true).frame(width: 460).background(NeonBackground(colors: [])), "token")
        save(WidgetDevicesView(mode: .pc, scrollable: false) {}.frame(width: 440), "pc-group")
        if let info { save(PCGroupTile(info: info) {}.frame(width: 200).padding(), "pc-group-tile") }
    }
}

@MainActor private var previewShowsPC: Bool { SharedStore.pcConfig.isSet }
