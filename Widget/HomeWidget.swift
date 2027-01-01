import AppIntents
import SwiftUI
import WidgetKit

@main
struct YandexHomeWidgets: WidgetBundle {
    var body: some Widget {
        HomeWidget()
    }
}

struct HomeWidget: Widget {
    var body: some WidgetConfiguration {
        AppIntentConfiguration(kind: "HomeWidget", intent: HomeWidgetConfig.self, provider: HomeProvider()) { entry in
            WidgetRoot(entry: entry)
                // полупрозрачное стекло, как у «Аккумуляторов» и «Погоды»
                .containerBackground(for: .widget) { Color.black.opacity(0.32) }
        }
        .configurationDisplayName(SharedStore.appTitle)
        .description("Свет, устройства Яндекса и домашний ПК: нажмите, чтобы включить или выключить.")
        .supportedFamilies([.systemSmall, .systemMedium, .systemLarge, .systemExtraLarge])
    }
}

// MARK: - Поставщик данных

struct HomeProvider: AppIntentTimelineProvider {
    func placeholder(in context: Context) -> HomeEntry { .placeholder }

    func snapshot(for configuration: HomeWidgetConfig, in context: Context) async -> HomeEntry {
        if context.isPreview, SharedStore.token == nil { return .placeholder }
        let result = await SharedStore.fetch(maxAge: 60)
        return entry(result.info, result.error, configuration)
    }

    func timeline(for configuration: HomeWidgetConfig, in context: Context) async -> Timeline<HomeEntry> {
        let result = await SharedStore.fetch(maxAge: 20)
        return Timeline(entries: [entry(result.info, result.error, configuration)],
                        policy: .after(.now.addingTimeInterval(15 * 60)))
    }

    private func entry(_ info: UserInfo?, _ error: String?, _ c: HomeWidgetConfig) -> HomeEntry {
        HomeEntry.make(info, error: error, pickedIDs: c.devices?.map(\.id), roomID: c.room?.id, roomName: c.room?.name,
                       lightsOnly: c.lightsOnly, showSensors: c.showSensors, showScenarios: c.showScenarios, showPC: c.showPC)
    }
}

/// Берёт размер и режим отрисовки из окружения виджета
struct WidgetRoot: View {
    @Environment(\.widgetFamily) private var family
    @Environment(\.widgetRenderingMode) private var mode
    let entry: HomeEntry
    var body: some View { HomeWidgetView(entry: entry, family: family, fullColor: mode == .fullColor) }
}
