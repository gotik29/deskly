import SwiftUI

// Плитки «Домашний ПК» и «Вместе с ПК» в главном окне

struct PCTile: View {
    @ObservedObject private var pc = PCController.shared
    @State private var hover = false
    private var isOn: Bool { pc.status == .on }

    var body: some View {
        Button { pc.wakeAndConnect() } label: {
            HStack(spacing: 10) {
                DeviceIcon(symbol: "desktopcomputer", isOn: isOn || pc.status == .waking,
                           tint: pc.status == .waking ? .orange : Color(red: 0.20, green: 0.78, blue: 0.35))
                VStack(alignment: .leading, spacing: 1) {
                    Text(SharedStore.pcConfig.name).font(.system(size: 13, weight: .semibold))
                        .foregroundStyle(isOn ? HomeStyle.onTitle : HomeStyle.offTitle)
                    Text(pc.status.title).font(.system(size: 12))
                        .foregroundStyle(isOn ? HomeStyle.onSubtitle : HomeStyle.offSubtitle)
                }
                Spacer(minLength: 0)
            }
            .padding(.horizontal, 10).frame(height: 62)
            // рамка нейтральная: коралловая выглядела как выбранный пункт меню
            .background(TileBackground(isOn: isOn, glow: .white.opacity(0.7)))
            .scaleEffect(hover ? 1.02 : 1)
            .animation(.spring(duration: 0.2), value: hover)
            .animation(.spring(duration: 0.25), value: pc.status)
            .contentShape(RoundedRectangle(cornerRadius: 16, style: .continuous))
        }
        .buttonStyle(.plain)
        .onHover { hover = $0 }
        .help(isOn ? "Открыть рабочий стол" : "Включить ПК и подключиться")
    }
}

struct PCGroupTile: View {
    let info: UserInfo
    let open: () -> Void
    @State private var hover = false

    var body: some View {
        let ids = Set(SharedStore.pcLinkedDeviceIDs)
        let names = info.devices.filter { ids.contains($0.id) }.map(\.name)
        Button(action: open) {
            HStack(spacing: 10) {
                DeviceIcon(symbol: "link", isOn: !names.isEmpty, tint: .blue)
                VStack(alignment: .leading, spacing: 1) {
                    Text("Вместе с ПК").font(.system(size: 13, weight: .semibold))
                        .foregroundStyle(HomeStyle.offTitle)
                    Text(names.isEmpty ? "Не настроено" : names.joined(separator: ", "))
                        .font(.system(size: 12)).foregroundStyle(HomeStyle.offSubtitle).lineLimit(1)
                }
                Spacer(minLength: 0)
            }
            .padding(.horizontal, 10).frame(height: 62)
            .background(TileBackground(isOn: false))
            .scaleEffect(hover ? 1.02 : 1)
            .animation(.spring(duration: 0.2), value: hover)
            .contentShape(RoundedRectangle(cornerRadius: 16, style: .continuous))
        }
        .buttonStyle(.plain)
        .onHover { hover = $0 }
        .help("Устройства, которые включаются вместе с компьютером")
    }
}
