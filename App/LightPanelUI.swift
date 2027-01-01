import AppKit
import SwiftUI

// Элементы панели лампы: карточка части, полоса яркости, полосы белого и цвета.
// Как в приложениях для ламп: цвет выбирается на спектре в любой точке, а не из набора кружков.

/// Карточка части лампы: заголовок, крупный процент, переключатель и содержимое
struct PartCard<Content: View>: View {
    let title: String
    let status: String
    let isOn: Bool
    var disabled = false
    let toggle: () -> Void
    @ViewBuilder let content: () -> Content

    var body: some View {
        VStack(alignment: .leading, spacing: 18) {
            HStack(alignment: .center) {
                VStack(alignment: .leading, spacing: 2) {
                    Text(title.uppercased()).font(HomeStyle.caps(11)).tracking(1.5).foregroundStyle(.secondary)
                        .lineLimit(1)
                    Text(status).font(HomeStyle.mono(24, .semibold)).foregroundStyle(HomeStyle.text)
                        .contentTransition(.numericText()).animation(.snappy, value: status)
                }
                Spacer()
                Toggle("", isOn: Binding(get: { isOn }, set: { _ in toggle() }))
                    .toggleStyle(.switch).tint(HomeStyle.coral).labelsHidden()
                    .disabled(disabled)
            }
            content()
        }
        .padding(18)
        .frame(width: 320, alignment: .topLeading)
        .background(TileBackground(isOn: false, radius: 18))
    }
}

/// Горизонтальная полоса яркости, закрашенная цветом света
struct BrightnessBar: View {
    @Binding var level: Double
    let color: Color
    @Binding var dragging: Bool
    let commit: (Int) -> Void

    var body: some View {
        let light = Self.isLight(color)
        GeometryReader { g in
            ZStack(alignment: .leading) {
                Capsule().fill(HomeStyle.text.opacity(0.07))
                Capsule().fill(color)
                    .frame(width: max(46, g.size.width * level / 100))
                    .opacity(level > 0 ? 1 : 0)
                HStack {
                    Image(systemName: level > 0 ? "sun.max.fill" : "sun.min")
                        .foregroundStyle(level > 0 && light ? Color.black.opacity(0.7) : HomeStyle.text.opacity(0.8))
                    Spacer()
                    Text(level > 0 ? "\(Int(level))%" : "выкл").font(HomeStyle.mono(13))
                        .foregroundStyle(level > 86 && light ? Color.black.opacity(0.7) : HomeStyle.text.opacity(0.8))
                }
                .font(.system(size: 14, weight: .semibold))
                .padding(.horizontal, 15)
            }
            .contentShape(Capsule())
            .gesture(DragGesture(minimumDistance: 0)
                .onChanged { v in
                    dragging = true
                    level = snapLevel(v.location.x / g.size.width * 100)
                }
                .onEnded { _ in
                    dragging = false
                    commit(Int(level))
                })
        }
        .frame(height: 46)
        .help("Яркость — тяните влево-вправо")
    }

    static func isLight(_ c: Color) -> Bool {
        guard let n = NSColor(c).usingColorSpace(.sRGB) else { return true }
        return 0.2126 * n.redComponent + 0.7152 * n.greenComponent + 0.0722 * n.blueComponent > 0.6
    }
}

/// Полоса выбора: спектр цветов или белый от тёплого к холодному
struct SpectrumStrip: View {
    enum Kind { case hue, temperature(ClosedRange<Int>) }
    let kind: Kind
    /// Текущее значение (оттенок 0…360 или кельвины); nil — сейчас выбран не этот режим
    let value: Double?
    let pick: (Int) -> Void
    @State private var drag: Double?

    private var title: String {
        if case .hue = kind { return "ЦВЕТ" } else { return "БЕЛЫЙ" }
    }
    private var stops: [Color] {
        switch kind {
        case .hue: return stride(from: 0, through: 360, by: 30).map { Color(hue: Double($0) / 360, saturation: 0.9, brightness: 1) }
        case .temperature:
            return [Color(red: 1, green: 0.62, blue: 0.27), Color(red: 1, green: 0.84, blue: 0.64),
                    Color(red: 1, green: 0.97, blue: 0.93), Color(red: 0.80, green: 0.88, blue: 1)]
        }
    }
    private var position: Double? {
        guard let value else { return nil }
        switch kind {
        case .hue: return value / 360
        case .temperature(let r): return (value - Double(r.lowerBound)) / Double(max(1, r.upperBound - r.lowerBound))
        }
    }
    private func result(_ p: Double) -> Int {
        switch kind {
        case .hue: return Int((p * 360).rounded()) % 360
        case .temperature(let r): return r.lowerBound + Int((p * Double(r.upperBound - r.lowerBound)).rounded())
        }
    }
    private func color(at p: Double) -> Color {
        switch kind {
        case .hue: return Color(hue: p, saturation: 0.9, brightness: 1)
        case .temperature:
            // между соседними опорными цветами
            let i = min(stops.count - 2, Int(p * Double(stops.count - 1)))
            return stops[p < 0.5 ? i : i + 1]
        }
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 7) {
            Text(title).font(HomeStyle.caps(10)).tracking(1.4).foregroundStyle(.secondary)
            GeometryReader { g in
                let knob: CGFloat = 30
                ZStack(alignment: .leading) {
                    Capsule().fill(LinearGradient(colors: stops, startPoint: .leading, endPoint: .trailing))
                        .frame(height: 22)
                    if let p = drag ?? position {
                        Circle().fill(color(at: min(1, max(0, p))))
                            .frame(width: knob, height: knob)
                            .overlay(Circle().strokeBorder(Color.white, lineWidth: 3))
                            .shadow(color: .black.opacity(0.35), radius: 2, y: 1)
                            .offset(x: CGFloat(min(1, max(0, p))) * (g.size.width - knob))
                    }
                }
                .frame(maxHeight: .infinity)
                .contentShape(Rectangle())
                .gesture(DragGesture(minimumDistance: 0)
                    .onChanged { v in drag = min(1, max(0, (v.location.x - knob / 2) / (g.size.width - knob))) }
                    .onEnded { _ in
                        if let d = drag { pick(result(d)) }
                        drag = nil
                    })
            }
            .frame(height: 30)
        }
    }
}

/// Строка с переключателем внутри карточки
struct ToggleRow: View {
    let title: String
    let help: String
    @Binding var isOn: Bool
    var body: some View {
        HStack {
            Text(title).font(.system(size: 13, weight: .medium)).foregroundStyle(HomeStyle.text)
            Spacer()
            Toggle("", isOn: $isOn).toggleStyle(.switch).tint(HomeStyle.coral).labelsHidden().controlSize(.small)
        }
        .help(help)
    }
}


/// Выбор экрана, с которого задняя подсветка берёт цвета
struct ScreenPicker: View {
    @State private var selected = SharedStore.screenSyncDisplay
    var body: some View {
        let screens = ScreenSync.screens
        // не выбран или отключён — показываем тот, что возьмётся сам (первый внешний)
        let current = screens.contains { $0.id == selected } ? selected
            : (screens.first { CGDisplayIsBuiltin($0.id) == 0 }?.id ?? screens.first?.id ?? 0)
        HStack {
            Text("Экран").font(.system(size: 13, weight: .medium)).foregroundStyle(HomeStyle.text)
            Spacer()
            Picker("", selection: Binding(get: { current }, set: { selected = $0; ScreenSync.shared.selectScreen($0) })) {
                ForEach(screens, id: \.id) { s in Text(s.name).tag(s.id) }
            }
            .labelsHidden().frame(maxWidth: 190)
        }
        .help("С какого экрана задняя подсветка берёт цвета")
    }
}
