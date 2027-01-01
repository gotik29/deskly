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


extension Notification.Name {
    /// Поменяли набор любимых цветов
    static let favoritesChanged = Notification.Name("favoritesChanged")
}

/// Строка из шести любимых цветов. Правый клик по кружку — сохранить туда текущий цвет.
struct FavoriteRow: View {
    var whitesOnly = false
    /// Текущий цвет устройства: выделяется в строке, его можно сохранить в набор
    let current: FavoriteColor?
    let pick: (FavoriteColor) -> Void
    @State private var favs = SharedStore.favoriteColors
    @State private var editing = false

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            Text("ЛЮБИМЫЕ").font(HomeStyle.caps(10)).tracking(1.4).foregroundStyle(.secondary)
            HStack(spacing: 9) {
                ForEach(favs.indices, id: \.self) { i in
                    let f = favs[i]
                    let usable = !whitesOnly || f.kelvin != nil
                    Button { pick(f) } label: {
                        ColorDot(color: f.color, selected: f == current, outlined: f.kelvin != nil)
                    }
                    .buttonStyle(.plain)
                    .disabled(!usable).opacity(usable ? 1 : 0.2)
                    .help(usable ? "\(f.name) · правый клик — сохранить сюда текущий цвет" : "Эта лампа спереди светит только белым")
                    .contextMenu {
                        if let c = current {
                            Button("Сохранить сюда текущий цвет") { set(i, c) }
                        }
                        Button("Вернуть стандартный") { set(i, FavoriteColor.defaults[i]) }
                    }
                }
                Button { editing = true } label: {
                    Image(systemName: "pencil").font(.system(size: 12, weight: .bold)).foregroundStyle(HomeStyle.text)
                        .frame(width: 30, height: 30)
                        .background(Circle().fill(HomeStyle.text.opacity(0.07)))
                        .overlay(Circle().strokeBorder(HomeStyle.border, lineWidth: 1))
                }
                .buttonStyle(.plain)
                .help("Изменить любимые цвета")
                .popover(isPresented: $editing, arrowEdge: .bottom) {
                    FavoriteColorsEditor(current: current).frame(width: 330).padding(16)
                }
            }
        }
        .onReceive(NotificationCenter.default.publisher(for: .favoritesChanged)) { _ in favs = SharedStore.favoriteColors }
    }

    private func set(_ i: Int, _ c: FavoriteColor) {
        favs[i] = c
        SharedStore.favoriteColors = favs
        NotificationCenter.default.post(name: .favoritesChanged, object: nil)
    }
}

/// Кнопка «Один цвет»: весь включённый свет — одним цветом
struct AllColorsButton: View {
    @EnvironmentObject private var model: HomeModel
    @State private var show = false
    var body: some View {
        Button { show.toggle() } label: {
            Label("Один цвет", systemImage: "paintpalette.fill")
                .font(.system(size: 12, weight: .semibold)).foregroundStyle(HomeStyle.text)
                .padding(.horizontal, 12).frame(height: 32)
                .background(Capsule().fill(HomeStyle.offFill))
                .overlay(Capsule().strokeBorder(HomeStyle.border, lineWidth: 1))
        }
        .buttonStyle(.plain)
        .help("Сделать весь включённый свет одного цвета")
        .popover(isPresented: $show, arrowEdge: .bottom) {
            VStack(alignment: .leading, spacing: 16) {
                VStack(alignment: .leading, spacing: 3) {
                    Text("Один цвет для всего света").font(.system(size: 15, weight: .bold))
                    Text("Включённые лампы и задняя подсветка станут одного цвета. Лампы, которые умеют только белый, примут белые оттенки.")
                        .font(.system(size: 11)).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                }
                FavoriteRow(current: nil) { model.applyToAll($0) }
                SpectrumStrip(kind: .hue, value: nil) { model.applyToAll(.fromHue($0)) }
                SpectrumStrip(kind: .temperature(2700...6500), value: nil) { model.applyToAll(.init(kelvin: $0)) }
            }
            .padding(20).frame(width: 320)
        }
    }
}

/// Редактор любимых цветов: выбрать кружок и задать цвет кодом HEX, числами RGB, из палитры
/// или белым по температуре. Тот же редактор — в настройках.
struct FavoriteColorsEditor: View {
    /// Текущий цвет лампы — можно сохранить его в выбранный кружок
    var current: FavoriteColor? = nil
    @State private var favs = SharedStore.favoriteColors
    @State private var slot = 0
    @State private var hex = ""
    @State private var r = 255.0
    @State private var g = 255.0
    @State private var b = 255.0

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text("Любимые цвета").font(.system(size: 15, weight: .bold))
            // кружки: какой меняем
            HStack(spacing: 10) {
                ForEach(favs.indices, id: \.self) { i in
                    Button { select(i) } label: {
                        ColorDot(color: favs[i].color, selected: i == slot, outlined: favs[i].kelvin != nil)
                    }
                    .buttonStyle(.plain)
                }
            }
            .padding(.bottom, 2)

            Picker("", selection: Binding(get: { favs[slot].kelvin == nil ? 0 : 1 }, set: { mode in
                if mode == 1 { update(.init(kelvin: 4000)) } else { update(.init(rgb: rgbInt)) }
            })) {
                Text("Цвет").tag(0)
                Text("Белый").tag(1)
            }
            .pickerStyle(.segmented).labelsHidden()

            if let k = favs[slot].kelvin {
                VStack(alignment: .leading, spacing: 6) {
                    HStack {
                        Text("Температура").font(.system(size: 12, weight: .medium))
                        Spacer()
                        Text(String(k) + " K").font(HomeStyle.mono(12))
                    }
                    Slider(value: Binding(get: { Double(k) }, set: { update(.init(kelvin: Int($0 / 100) * 100)) }),
                           in: 1700...6500)
                    Text("Тёплый ← → холодный").font(.system(size: 10)).foregroundStyle(.secondary)
                }
            } else {
                HStack(spacing: 10) {
                    Text("HEX").font(.system(size: 12, weight: .medium)).frame(width: 34, alignment: .leading)
                    TextField("#FF6B4A", text: $hex)
                        .textFieldStyle(.roundedBorder).font(HomeStyle.mono(12))
                        .onSubmit { applyHex() }
                        .onChange(of: hex) { _, v in if Self.parseHex(v) != nil { applyHex() } }
                    ColorPicker("", selection: Binding(get: { favs[slot].color }, set: { c in
                        let f = FavoriteColor.from(c); update(f); syncFields(f)
                    }), supportsOpacity: false).labelsHidden()
                        .help("Выбрать из палитры")
                }
                channel("R", $r); channel("G", $g); channel("B", $b)
            }

            HStack {
                if let current {
                    Button("Взять цвет лампы") { update(current); syncFields(current) }.controlSize(.small)
                }
                Spacer()
                Button("Стандартные") { favs = FavoriteColor.defaults; save(); select(slot) }.controlSize(.small)
            }
        }
        .onAppear { select(0) }
    }

    private var rgbInt: Int { (Int(r) << 16) | (Int(g) << 8) | Int(b) }

    private func channel(_ name: String, _ value: Binding<Double>) -> some View {
        HStack(spacing: 10) {
            Text(name).font(HomeStyle.mono(12)).frame(width: 34, alignment: .leading)
            Slider(value: value, in: 0...255) { editing in if !editing { commitRGB() } }
            TextField("", value: value, format: .number.precision(.fractionLength(0)))
                .textFieldStyle(.roundedBorder).font(HomeStyle.mono(12)).frame(width: 52)
                .onSubmit { commitRGB() }
        }
    }

    private func select(_ i: Int) {
        slot = i
        syncFields(favs[i])
    }

    private func syncFields(_ f: FavoriteColor) {
        guard let v = f.rgb else { return }
        r = Double((v >> 16) & 255); g = Double((v >> 8) & 255); b = Double(v & 255)
        hex = String(format: "#%06X", v)
    }

    private func commitRGB() {
        let f = FavoriteColor(rgb: rgbInt)
        update(f); hex = String(format: "#%06X", rgbInt)
    }

    private func applyHex() {
        guard let v = Self.parseHex(hex) else { return }
        let f = FavoriteColor(rgb: v); update(f)
        r = Double((v >> 16) & 255); g = Double((v >> 8) & 255); b = Double(v & 255)
    }

    private func update(_ f: FavoriteColor) {
        favs[slot] = f
        save()
    }

    private func save() {
        SharedStore.favoriteColors = favs
        NotificationCenter.default.post(name: .favoritesChanged, object: nil)
    }

    /// «#FF6B4A», «FF6B4A», «ff6b4a», «#F64» — в число RGB
    static func parseHex(_ text: String) -> Int? {
        var t = text.trimmingCharacters(in: .whitespaces).uppercased()
        if t.hasPrefix("#") { t.removeFirst() }
        if t.count == 3 { t = t.map { "\($0)\($0)" }.joined() }
        guard t.count == 6, let v = Int(t, radix: 16) else { return nil }
        return v
    }
}

/// Настройка «Один цвет»: какие лампы и подсветка перекрашиваются одной кнопкой
struct OneColorSettings: View {
    @EnvironmentObject private var model: HomeModel
    @State private var picked = Set(SharedStore.oneColorDeviceIDs)
    @State private var backlight = SharedStore.oneColorBacklight

    private var lights: [Device] {
        (model.info?.lights ?? []).filter { $0.colorModel != nil || $0.temperatureRange != nil }
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            Text(picked.isEmpty
                 ? "Сейчас — все лампы. Отметьте нужные, чтобы «Один цвет» красил только их."
                 : "«Один цвет» красит только отмеченные лампы.")
                .font(.system(size: 11)).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                .padding(11)
            ForEach(lights) { d in
                Divider().padding(.leading, 11)
                row(d.name, symbol: d.symbol, isOn: Binding(
                    get: { picked.isEmpty || picked.contains(d.id) },
                    set: { on in
                        // первое снятие галочки: «все» превращаются в явный список без этой лампы
                        if picked.isEmpty { picked = Set(lights.map(\.id)) }
                        if on { picked.insert(d.id) } else { picked.remove(d.id) }
                        if picked.count == lights.count { picked = [] }
                        SharedStore.oneColorDeviceIDs = Array(picked)
                    }))
            }
            if lights.contains(where: \.isMonitorBar) {
                Divider().padding(.leading, 11)
                row("Задняя подсветка лампы на мониторе", symbol: "rays", isOn: Binding(
                    get: { backlight },
                    set: { backlight = $0; SharedStore.oneColorBacklight = $0 }))
            }
        }
    }

    private func row(_ title: String, symbol: String, isOn: Binding<Bool>) -> some View {
        HStack(spacing: 10) {
            Image(systemName: symbol).frame(width: 18).foregroundStyle(HomeStyle.coral)
            Text(title).font(.system(size: 13, weight: .medium)).foregroundStyle(HomeStyle.text).lineLimit(1)
            Spacer()
            Toggle("", isOn: isOn).toggleStyle(.switch).tint(HomeStyle.coral).labelsHidden().controlSize(.small)
        }
        .padding(.horizontal, 11).frame(height: 42)
    }
}
