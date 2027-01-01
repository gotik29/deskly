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
        .frame(maxHeight: .infinity, alignment: .top)
        .background(TileBackground(isOn: false, radius: 16))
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
                ForEach(favs.indices.filter { !whitesOnly || favs[$0].kelvin != nil }, id: \.self) { i in
                    let f = favs[i]
                    let usable = true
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
                        if i < FavoriteColor.defaults.count {
                            Button("Вернуть стандартный") { set(i, FavoriteColor.defaults[i]) }
                        }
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
                    FavoriteColorsEditor(current: current).frame(width: 300).padding(18)
                        .presentationBackground(HomeStyle.offFill)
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

/// Компактный редактор любимых цветов: выбрать кружок, затем код HEX / R G B / палитра
/// или белый по температуре — всё в нескольких строках.
struct FavoriteColorsEditor: View {
    /// Текущий цвет лампы — можно сохранить его в выбранный кружок
    var current: FavoriteColor? = nil
    var initialSlot = 0
    @State private var favs = SharedStore.favoriteColors
    @State private var slot = 0
    @State private var hex = ""
    @State private var r = 255
    @State private var g = 255
    @State private var b = 255

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            // кружки набора и «+»
            HStack(spacing: 10) {
                ForEach(favs.indices, id: \.self) { i in
                    Button { select(i) } label: {
                        Circle().fill(favs[i].color).frame(width: 28, height: 28)
                            .overlay(Circle().strokeBorder(HomeStyle.border, lineWidth: 1))
                            .overlay(Circle().strokeBorder(HomeStyle.text, lineWidth: 2).padding(-4).opacity(i == slot ? 1 : 0))
                    }
                    .buttonStyle(.plain)
                }
                if favs.count < 6 {
                    Button {
                        favs.append(current ?? .init(rgb: 0xFFFFFF)); save(); select(favs.count - 1)
                    } label: {
                        Image(systemName: "plus").font(.system(size: 12, weight: .bold)).foregroundStyle(.secondary)
                            .frame(width: 28, height: 28)
                            .overlay(Circle().strokeBorder(HomeStyle.text.opacity(0.35), style: StrokeStyle(lineWidth: 1.2, dash: [3, 3])))
                    }
                    .buttonStyle(.plain).help("Добавить цвет (до шести)")
                }
                Spacer(minLength: 0)
            }

            Picker("", selection: Binding(get: { favs[slot].kelvin == nil ? 0 : 1 }, set: { mode in
                update(mode == 1 ? .init(kelvin: 4000) : .init(rgb: rgbInt))
            })) {
                Text("Цвет").tag(0)
                Text("Белый").tag(1)
            }
            .pickerStyle(.segmented).labelsHidden().frame(maxWidth: .infinity)

            if let k = favs[slot].kelvin {
                VStack(alignment: .leading, spacing: 8) {
                    HStack {
                        Circle().fill(favs[slot].color).frame(width: 36, height: 36)
                            .overlay(Circle().strokeBorder(HomeStyle.border, lineWidth: 1))
                        Text(String(k) + " K").font(.system(size: 17, weight: .semibold)).monospacedDigit()
                        Spacer()
                        Text(k < 3300 ? "тёплый" : k < 5000 ? "нейтральный" : "холодный")
                            .font(.system(size: 12)).foregroundStyle(.secondary)
                    }
                    Slider(value: Binding(get: { Double(k) }, set: { update(.init(kelvin: Int($0 / 100) * 100)) }),
                           in: 1700...6500)
                        .tint(HomeStyle.coral)
                }
            } else {
                HStack(spacing: 10) {
                    // образец цвета — он же кнопка палитры
                    ZStack {
                        Circle().fill(favs[slot].color).frame(width: 36, height: 36)
                            .overlay(Circle().strokeBorder(HomeStyle.border, lineWidth: 1))
                        ColorPicker("", selection: Binding(get: { favs[slot].color }, set: { c in
                            if let n = FavoriteColor.from(c).rgb, n != favs[slot].rgb { setRGB(n) }
                        }), supportsOpacity: false)
                        .labelsHidden().opacity(0.02).frame(width: 36, height: 36)
                    }
                    .help("Открыть палитру")
                    VStack(alignment: .leading, spacing: 3) {
                        Text("HEX").font(.system(size: 10, weight: .semibold)).foregroundStyle(.secondary)
                        TextField("#FF6B4A", text: $hex)
                            .textFieldStyle(.roundedBorder).font(HomeStyle.mono(13))
                            .onChange(of: hex) { _, v in
                                if let n = Self.parseHex(v), n != favs[slot].rgb { setRGB(n) }
                            }
                    }
                }
                HStack(spacing: 10) {
                    number("R", $r); number("G", $g); number("B", $b)
                }
            }

            Divider()
            HStack {
                if let current {
                    Button { update(current); syncFields(current) } label: {
                        Label("Взять цвет лампы", systemImage: "eyedropper")
                    }
                    .controlSize(.small)
                }
                Spacer()
                if favs.count > 1 {
                    Button(role: .destructive) {
                        favs.remove(at: slot); save(); select(min(slot, favs.count - 1))
                    } label: {
                        Image(systemName: "trash")
                    }
                    .controlSize(.small).help("Удалить этот цвет")
                }
            }
        }
        .onAppear { select(initialSlot) }
    }

    private var rgbInt: Int { (r << 16) | (g << 8) | b }

    private func number(_ name: String, _ value: Binding<Int>) -> some View {
        VStack(alignment: .leading, spacing: 3) {
            Text(name).font(.system(size: 10, weight: .semibold)).foregroundStyle(.secondary)
            TextField(name, value: Binding(get: { value.wrappedValue },
                                           set: { v in
                                               // поле может «записать» то же значение при появлении — это не правка
                                               let n = min(255, max(0, v))
                                               guard n != value.wrappedValue else { return }
                                               value.wrappedValue = n; setRGB(rgbInt)
                                           }),
                      format: .number)
                .textFieldStyle(.roundedBorder).font(HomeStyle.mono(13))
        }
        .help(name + " (0–255)")
    }

    private func select(_ i: Int) {
        slot = min(max(0, i), favs.count - 1)
        syncFields(favs[slot])
    }

    private func syncFields(_ f: FavoriteColor) {
        guard let v = f.rgb else { return }
        r = (v >> 16) & 255; g = (v >> 8) & 255; b = v & 255
        hex = String(format: "#%06X", v)
    }

    private func setRGB(_ v: Int) {
        r = (v >> 16) & 255; g = (v >> 8) & 255; b = v & 255
        let h = String(format: "#%06X", v)
        if Self.parseHex(hex) != v { hex = h }
        update(.init(rgb: v))
    }

    private func update(_ f: FavoriteColor) {
        guard favs[slot] != f else { return }
        favs[slot] = f; save()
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

/// Строка для настроек: шесть кружков и карандаш; нажатие открывает компактный редактор
struct FavoriteColorsSettingsRow: View {
    @State private var favs = SharedStore.favoriteColors
    @State private var slot = 0
    @State private var show = false
    var body: some View {
        HStack(spacing: 9) {
            Text("Набор цветов").font(.system(size: 13, weight: .medium)).foregroundStyle(HomeStyle.text)
            Spacer()
            ForEach(favs.indices, id: \.self) { i in
                Button { slot = i; show = true } label: {
                    Circle().fill(favs[i].color).frame(width: 22, height: 22)
                        .overlay(Circle().strokeBorder(HomeStyle.border, lineWidth: 1))
                }
                .buttonStyle(.plain).help(favs[i].name)
            }
            if favs.count < 6 {
                Button {
                    favs.append(.init(kelvin: 4000))
                    SharedStore.favoriteColors = favs
                    NotificationCenter.default.post(name: .favoritesChanged, object: nil)
                    slot = favs.count - 1; show = true
                } label: {
                    Image(systemName: "plus").font(.system(size: 11, weight: .bold)).foregroundStyle(HomeStyle.text)
                        .frame(width: 22, height: 22)
                        .overlay(Circle().strokeBorder(HomeStyle.border, style: StrokeStyle(lineWidth: 1, dash: [3])))
                }
                .buttonStyle(.plain).help("Добавить цвет (до шести)")
            }
            Button { show = true } label: {
                Image(systemName: "pencil").font(.system(size: 11, weight: .bold)).foregroundStyle(HomeStyle.text)
                    .frame(width: 22, height: 22).background(Circle().fill(HomeStyle.text.opacity(0.08)))
            }
            .buttonStyle(.plain).help("Изменить")
        }
        .padding(.horizontal, 11).frame(height: 44)
        .popover(isPresented: $show, arrowEdge: .bottom) {
            FavoriteColorsEditor(initialSlot: slot).frame(width: 300).padding(18)
                .presentationBackground(HomeStyle.offFill)
        }
        .onReceive(NotificationCenter.default.publisher(for: .favoritesChanged)) { _ in favs = SharedStore.favoriteColors }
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

    @State private var expanded = false

    private var summary: String {
        var names = picked.isEmpty ? ["Все лампы"] : lights.filter { picked.contains($0.id) }.map(\.name)
        if backlight, lights.contains(where: \.isMonitorBar) { names.append("подсветка") }
        return names.joined(separator: ", ")
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            Button { withAnimation(.snappy) { expanded.toggle() } } label: {
                HStack(spacing: 10) {
                    Image(systemName: "paintpalette").frame(width: 18).foregroundStyle(HomeStyle.coral)
                    Text("Лампы для «Один цвет»").font(.system(size: 13, weight: .medium)).foregroundStyle(HomeStyle.text)
                    Spacer(minLength: 12)
                    Text(summary).font(.system(size: 12)).foregroundStyle(.secondary).lineLimit(1)
                    Image(systemName: "chevron.right").font(.system(size: 11, weight: .semibold)).foregroundStyle(.tertiary)
                        .rotationEffect(.degrees(expanded ? 90 : 0))
                }
                .padding(.horizontal, 11).frame(height: 44).contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            if expanded { list }
        }
    }

    @ViewBuilder private var list: some View {
            Text(picked.isEmpty
                 ? "Сейчас — все лампы. Отметьте нужные, чтобы «Один цвет» красил только их."
                 : "«Один цвет» красит только отмеченные лампы.")
                .font(.system(size: 11)).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                .padding(.horizontal, 11).padding(.bottom, 8)
            ForEach(lights) { d in
                Divider().padding(.leading, 11)
                DeviceToggleRow(device: d, isOn: Binding(
                    get: { picked.isEmpty || picked.contains(d.id) },
                    set: { on in
                        guard on != (picked.isEmpty || picked.contains(d.id)) else { return }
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
                    set: { v in guard v != backlight else { return }; backlight = v; SharedStore.oneColorBacklight = v }))
            }
    }

    private func row(_ title: String, symbol: String, isOn: Binding<Bool>) -> some View {
        HStack(spacing: 10) {
            Image(systemName: symbol).font(.system(size: 15, weight: .semibold)).frame(width: 28).foregroundStyle(HomeStyle.coral)
            Text(title).font(.system(size: 13, weight: .medium)).foregroundStyle(HomeStyle.text).lineLimit(1)
            Spacer()
            Toggle("", isOn: isOn).toggleStyle(.switch).tint(HomeStyle.coral).labelsHidden().controlSize(.small)
        }
        .padding(.horizontal, 11).frame(height: 44)
    }
}
