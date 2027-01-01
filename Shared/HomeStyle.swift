// Общий стиль в духе приложения «Дом» от Apple: светлая плитка — включено, тёмная — выключено.
import AppKit
import SwiftUI

enum HomeStyle {
    /// Цвет под тему системы: тёмная — первый, светлая — второй
    static func dynamic(_ dark: NSColor, _ light: NSColor) -> Color {
        Color(nsColor: NSColor(name: nil) { ap in
            ap.bestMatch(from: [.darkAqua, .aqua]) == .darkAqua ? dark : light
        })
    }
    private static func w(_ a: CGFloat) -> NSColor { NSColor(white: 1, alpha: a) }
    private static func k(_ a: CGFloat) -> NSColor { NSColor(white: 0, alpha: a) }

    // тёмная тема: тёмные плитки, включённая чуть светлее (как в Яндексе);
    // светлая: белые плитки на светло-сером фоне (как в «Доме» Apple)
    // «неон и стекло»: плитки — полупрозрачное стекло, включённая светится цветом своей лампы
    static let onFill = dynamic(w(0.10), w(0.85))
    static let offFill = dynamic(w(0.045), w(0.5))
    static let onTitle = dynamic(w(0.96), k(0.88))
    static let onSubtitle = dynamic(w(0.62), k(0.55))
    static let offTitle = dynamic(w(0.92), k(0.8))
    static let offSubtitle = dynamic(w(0.5), k(0.45))
    /// Основной текст окна и «обратный» ему (текст на кнопке цвета текста)
    static let text = dynamic(w(1), k(0.88))
    static let inverse = dynamic(k(1), w(1))
    /// Акценты на чёрно-белой основе: коралловый (главный) и фиолетовый
    static let coral = Color(red: 1.0, green: 0.42, blue: 0.29)
    static let violet = Color(red: 0.55, green: 0.36, blue: 0.96)
    static let accent = violet
    /// Кнопка питания у включённого устройства
    static let powerOn = coral

    static let accentGradient = LinearGradient(colors: [coral, violet], startPoint: .leading, endPoint: .trailing)
    /// «В сети» у индикаторов — смысловой зелёный
    static let okGreen = Color(red: 0.25, green: 0.85, blue: 0.45)

    /// Фон окна: чёрный (светлая тема — белый с серым)
    static let background = LinearGradient(
        colors: [dynamic(NSColor(white: 0.07, alpha: 1), NSColor(white: 0.97, alpha: 1)),
                 dynamic(NSColor(white: 0.015, alpha: 1), NSColor(white: 0.89, alpha: 1))],
        startPoint: .top, endPoint: .bottom)

    /// Цифры — моноширинные, как на приборной панели
    static func mono(_ size: CGFloat, _ weight: Font.Weight = .semibold) -> Font {
        .system(size: size, weight: weight, design: .monospaced)
    }
    /// Заголовки разделов — мелкие прописные с разрядкой
    static func caps(_ size: CGFloat = 11) -> Font { .system(size: size, weight: .bold, design: .rounded) }
}

extension Device {
    /// Цвет устройства для иконки: у ламп — реальный цвет свечения
    var tint: Color {
        // как в «Доме»: включённая лампа — всегда жёлтая иконка, цвет свечения виден на ползунке
        // чёрно-белый стиль: включённый свет — белый кружок с чёрным значком
        if isLight { return .white }
        switch type {
        case let t where t.hasPrefix("devices.types.socket"): return Color(red: 0.20, green: 0.78, blue: 0.35)
        case let t where t.hasPrefix("devices.types.thermostat"): return acColor
        case let t where t.hasPrefix("devices.types.media_device"): return Color(red: 0.35, green: 0.45, blue: 1.0)
        default: return Color(red: 0.20, green: 0.78, blue: 0.35)
        }
    }

    /// Цвет кондиционера по режиму, как в «Доме»: холод — голубой, тепло — оранжевый
    var acColor: Color {
        switch thermostatMode {
        case "heat": return Color(red: 1.0, green: 0.58, blue: 0.0)
        case "auto": return Color(red: 0.20, green: 0.78, blue: 0.35)
        case "dry": return Color(red: 0.19, green: 0.78, blue: 0.75)
        case "fan_only": return Color(white: 0.85)
        default: return Color(red: 0.25, green: 0.70, blue: 1.0)
        }
    }

    /// Цвет свечения лампы из color_setting (hsv / rgb / temperature_k), по умолчанию — тёплый жёлтый
    var lightColor: Color {
        let warm = Color(red: 1.0, green: 0.78, blue: 0.20)
        guard let st = colorCapability?.state, let v = st.value else { return warm }
        switch st.instance {
        case "hsv":
            let h = v["h"]?.number ?? 45, s = v["s"]?.number ?? 100
            return Color(hue: h / 360, saturation: max(0.35, s / 100), brightness: 1)
        case "rgb":
            guard let n = v.number else { return warm }
            let i = Int(n)
            return Color(red: Double((i >> 16) & 255) / 255, green: Double((i >> 8) & 255) / 255, blue: Double(i & 255) / 255)
        case "scene":
            return ScenePalette.colors(v.string ?? "").first ?? warm
        case "temperature_k":
            let k = v.number ?? 2700
            // тёплый → холодный: от янтарного к голубовато-белому
            let t = min(max((k - 2700) / (6500 - 2700), 0), 1)
            return Color(red: 1.0 - 0.25 * t, green: 0.76 + 0.16 * t, blue: 0.30 + 0.70 * t)
        default:
            return warm
        }
    }

    /// Текущая цветовая температура / оттенок лампы — чтобы отметить выбранный кружок
    var currentKelvin: Int? {
        guard let st = colorCapability?.state, st.instance == "temperature_k", let v = st.value?.number else { return nil }
        return Int(v)
    }
    var currentHue: Int? {
        guard let st = colorCapability?.state, let v = st.value else { return nil }
        if st.instance == "hsv" { return v["h"]?.number.map { Int($0) } }
        if st.instance == "rgb", let n = v.number {
            let i = Int(n); let r = Double((i >> 16) & 255) / 255, g = Double((i >> 8) & 255) / 255, b = Double(i & 255) / 255
            let mx = max(r, g, b), mn = min(r, g, b), d = mx - mn
            guard d > 0 else { return nil }
            var h: Double = mx == r ? (g - b) / d : (mx == g ? 2 + (b - r) / d : 4 + (r - g) / d)
            h *= 60; if h < 0 { h += 360 }
            return Int(h)
        }
        return nil
    }

    /// Подпись под названием, как в «Доме»: «15%», «Выкл», «Не в сети»
    var statusText: String {
        if !isOnline { return "Не в сети" }
        if !canToggle { return "" }
        if !isOn { return "Выкл" }
        if isAC, let t = targetTemp { return "\(t)°" }
        if let b = brightness { return "\(b)%" }
        return "Вкл"
    }
}

/// Круг с иконкой устройства
struct DeviceIcon: View {
    let symbol: String
    let isOn: Bool
    let tint: Color
    var size: CGFloat = 34

    var body: some View {
        ZStack {
            Circle().fill(isOn ? tint : HomeStyle.text.opacity(0.10))
            Image(systemName: symbol)
                .font(.system(size: size * 0.46, weight: .semibold))
                .foregroundStyle(isOn ? (tint == .white ? Color.black : Color.white) : HomeStyle.text.opacity(0.65))
                .shadow(color: isOn ? .black.opacity(0.15) : .clear, radius: 1, y: 0.5)
        }
        .frame(width: size, height: size)
    }
}

/// Фон плитки
struct TileBackground: View {
    let isOn: Bool
    var radius: CGFloat = 16
    /// Цвет свечения включённого устройства (цвет его света)
    var glow: Color? = nil

    var body: some View {
        let shape = RoundedRectangle(cornerRadius: radius, style: .continuous)
        let lit = isOn ? (glow ?? HomeStyle.coral) : nil
        shape
            .fill(isOn ? HomeStyle.onFill : HomeStyle.offFill)
            // цветной отсвет изнутри снизу — как свет лампы на стекле
            .overlay(
                shape.fill(RadialGradient(colors: [(lit ?? .clear).opacity(0.28), .clear],
                                          center: .bottomLeading, startRadius: 4, endRadius: radius * 11))
            )
            // рамка: сверху светлее (блик стекла), у включённых — неон цвета света
            .overlay(
                shape.strokeBorder(
                    LinearGradient(colors: lit.map { [$0.opacity(0.9), $0.opacity(0.25)] }
                                       ?? [HomeStyle.text.opacity(0.16), HomeStyle.text.opacity(0.03)],
                                   startPoint: .topLeading, endPoint: .bottomTrailing),
                    lineWidth: isOn ? 1 : 0.6)
            )
            .shadow(color: (lit ?? .clear).opacity(0.45), radius: 16, y: 4)
    }
}

/// Фон окна: тёмное стекло и пятна света цветом включённых ламп
struct NeonBackground: View {
    var colors: [Color]
    var body: some View {
        ZStack {
            HomeStyle.background
            GeometryReader { g in
                let list = colors.isEmpty ? [HomeStyle.violet.opacity(0.5), HomeStyle.coral.opacity(0.35)] : Array(colors.prefix(3))
                ForEach(list.indices, id: \.self) { i in
                    Circle()
                        .fill(list[i].opacity(colors.isEmpty ? 0.22 : 0.26))
                        .frame(width: g.size.width * 0.8, height: g.size.width * 0.8)
                        .blur(radius: 110)
                        .offset(x: [-0.35, 0.45, -0.1][i % 3] * g.size.width,
                                y: [-0.15, 0.25, 0.65][i % 3] * g.size.height)
                }
            }
        }
        .animation(.easeInOut(duration: 1.2), value: colors.count)
    }
}

/// Неоновая точка-индикатор: «Облако ●», «Сеть ●»
struct StatusDot: View {
    let title: String
    let ok: Bool?
    var body: some View {
        let c: Color = ok == true ? HomeStyle.okGreen : (ok == false ? .orange : .gray)
        HStack(spacing: 5) {
            Circle().fill(c).frame(width: 6, height: 6).shadow(color: c, radius: 4)
            Text(title).font(HomeStyle.caps(10)).tracking(1.2).foregroundStyle(HomeStyle.text.opacity(0.6))
        }
        .padding(.horizontal, 8).frame(height: 20)
        .background(Capsule().fill(HomeStyle.text.opacity(0.06)))
        .overlay(Capsule().strokeBorder(HomeStyle.text.opacity(0.08), lineWidth: 0.5))
    }
}

/// Цвета сцен лампы — ими переливается кольцо в виджете и ползунок в окошке
enum ScenePalette {
    static func colors(_ id: String) -> [Color] {
        func c(_ hex: Int) -> Color {
            Color(red: Double((hex >> 16) & 255) / 255, green: Double((hex >> 8) & 255) / 255, blue: Double(hex & 255) / 255)
        }
        switch id {
        case "northern": return [c(0x2EF2A0), c(0x1FC8F0), c(0x8B5CF6)]
        case "romance": return [c(0xFF4F8B), c(0xE0245E), c(0xB14CF0)]
        case "fire", "candle": return [c(0xFF3B1F), c(0xFF8A1F), c(0xFFC93C)]
        case "lava_lamp": return [c(0x9B30FF), c(0xFF2E9A), c(0xFF7A1A)]
        case "night": return [c(0x3B2FD9), c(0x1E3A8A), c(0x6D4AFF)]
        case "reading": return [c(0xFFE7B8), c(0xFFF4DE)]
        case "rainbow", "party", "equalizer", "gaming":
            return [c(0xFF3B30), c(0xFF9500), c(0xFFCC00), c(0x34C759), c(0x32ADE6), c(0xAF52DE)]
        case "breath": return [c(0x5AC8FA), c(0x7AA7FF)]
        case "pulse": return [c(0xFF2D55), c(0xFF6B8A)]
        case "pendulum": return [c(0x3F7BFF), c(0xA55CFF)]
        case "summer": return [c(0xFFD60A), c(0xFF9F0A), c(0x30D158)]
        case "christmas_tree": return [c(0x30D158), c(0xFF3B30), c(0xFFD60A)]
        case "miracle": return [c(0xB45CFF), c(0x4F7BFF), c(0xFF5CC8)]
        case "christmas": return [c(0xFF3B30), c(0xFFFFFF), c(0x30D158)]
        case "jungle": return [c(0x30D158), c(0x9BE15D)]
        case "ocean", "sea": return [c(0x0A84FF), c(0x40E0D0)]
        default: return [c(0xB45CFF), c(0xFF5CC8)]
        }
    }
}

extension Device {
    /// Лампа на монитор Yeelight Light Bar Pro: спереди только белый свет, сзади цветная подсветка
    var isMonitorBar: Bool {
        // выбрано в настройках; если нет — угадываем по названию
        if let bar = SharedStore.barDeviceID { return id == bar }
        let n = name.lowercased()
        return isLight && (n.contains("монитор") || n.contains("light bar") || n.contains("lightbar") || n.contains("monitor"))
    }

    /// Картинка устройства (Shared/Images; в личной сборке — ещё Personal/DeviceImages); нет картинки — рисуем значок
    var imageName: String? {
        let n = name.lowercased()
        if isLight {
            if isMonitorBar { return "device-lightbar" }
            if n.contains("лампа") || n.contains("ночник") || type.hasSuffix(".lamp") { return "device-lamp" }
            return "device-bulb"
        }
        switch type {
        case let t where t.hasPrefix("devices.types.thermostat.ac"): return "device-ac"
        case let t where t.hasPrefix("devices.types.socket"): return "device-socket"
        case let t where t.hasPrefix("devices.types.media_device.tv"): return "device-tv"
        case let t where t.hasPrefix("devices.types.hub"): return "device-hub"
        case let t where t.hasPrefix("devices.types.smart_speaker"): return "device-station"
        case let t where t.hasPrefix("devices.types.remote") || t.hasPrefix("devices.types.media_device"): return "device-remote"
        default: return nil
        }
    }
}

/// Картинка устройства; выключенное — приглушённое
struct DeviceImage: View {
    let device: Device
    var size: CGFloat = 56

    var body: some View {
        if let name = device.imageName, let img = NSImage(named: name) {
            Image(nsImage: img)
                .resizable().interpolation(.high).scaledToFit()
                .frame(width: size, height: size)
                .opacity(device.isOn || !device.canToggle ? 1 : 0.55)
                .saturation(device.isOn ? 1 : 0.6)
        } else {
            DeviceIcon(symbol: device.symbol, isOn: device.isOn, tint: device.tint, size: size * 0.75)
                .frame(width: size, height: size)
        }
    }
}
