// Рисует свои картинки устройств Deskly (256×256, без фона): объёмные, с мягким светом,
// чтобы смотрелись на тёмных плитках. Свои — значит их можно распространять (картинки
// приложения Яндекса — нельзя, они только в личной сборке).
// Запуск: swift scripts/make-device-images.swift <папка>  → own-<тип>.png и sheet.png (обзор)
import AppKit

let S: CGFloat = 256
let outDir = CommandLine.arguments.count > 1 ? CommandLine.arguments[1] : "."

func c(_ hex: Int, _ a: CGFloat = 1) -> NSColor {
    NSColor(srgbRed: CGFloat(hex >> 16 & 255) / 255, green: CGFloat(hex >> 8 & 255) / 255, blue: CGFloat(hex & 255) / 255, alpha: a)
}
func rr(_ x: CGFloat, _ y: CGFloat, _ w: CGFloat, _ h: CGFloat, _ r: CGFloat) -> NSBezierPath {
    NSBezierPath(roundedRect: NSRect(x: x, y: y, width: w, height: h), xRadius: r, yRadius: r)
}
func oval(_ x: CGFloat, _ y: CGFloat, _ w: CGFloat, _ h: CGFloat) -> NSBezierPath {
    NSBezierPath(ovalIn: NSRect(x: x, y: y, width: w, height: h))
}
/// Заливка вертикальным градиентом (сверху → вниз)
func vfill(_ p: NSBezierPath, _ top: NSColor, _ bottom: NSColor) {
    NSGradient(starting: top, ending: bottom)!.draw(in: p, angle: -90)
}
/// Заливка горизонтальным градиентом (слева → справа), несколько цветов
func hfill(_ p: NSBezierPath, _ colors: [NSColor]) {
    NSGradient(colors: colors)!.draw(in: p, angle: 0)
}
func rfill(_ p: NSBezierPath, _ inner: NSColor, _ outer: NSColor, at: NSPoint) {
    NSGradient(starting: inner, ending: outer)!.draw(in: p, relativeCenterPosition: at)
}
func stroke(_ p: NSBezierPath, _ col: NSColor, _ w: CGFloat) { col.setStroke(); p.lineWidth = w; p.stroke() }
/// Мягкая тень-пятно под предметом
func floorShadow(_ cx: CGFloat, _ y: CGFloat, _ w: CGFloat) {
    let p = oval(cx - w / 2, y - 7, w, 14)
    NSGradient(starting: NSColor.black.withAlphaComponent(0.45), ending: NSColor.black.withAlphaComponent(0))!
        .draw(in: p, relativeCenterPosition: .zero)
}
/// Блик: полупрозрачная белая полоса
func gloss(_ p: NSBezierPath, _ a: CGFloat = 0.35) {
    NSGradient(starting: NSColor.white.withAlphaComponent(a), ending: NSColor.white.withAlphaComponent(0))!.draw(in: p, angle: -90)
}
func withShadow(_ blur: CGFloat = 10, _ dy: CGFloat = -4, _ a: CGFloat = 0.4, _ body: () -> Void) {
    let ctx = NSGraphicsContext.current!.cgContext
    ctx.saveGState()
    ctx.setShadow(offset: CGSize(width: 0, height: dy), blur: blur, color: NSColor.black.withAlphaComponent(a).cgColor)
    body()
    ctx.restoreGState()
}

// MARK: - устройства (координаты: 0,0 — низ слева)

let white1 = c(0xFFFFFF), white2 = c(0xD9DCE3), metal1 = c(0xE6E8EC), metal2 = c(0x8C9099)
let dark1 = c(0x3A3D44), dark2 = c(0x17181C)

var drawings: [(String, () -> Void)] = []

// лампочка
drawings.append(("bulb", {
    floorShadow(128, 30, 70)
    // цоколь
    let base = rr(103, 40, 50, 56, 10)
    hfill(base, [metal2, metal1, c(0xB8BCC4), metal2])
    for i in 0..<4 { stroke(NSBezierPath(rect: NSRect(x: 103, y: 50 + CGFloat(i) * 11, width: 50, height: 0.5)), c(0x6E727A, 0.8), 2) }
    vfill(rr(115, 28, 26, 16, 7), dark1, dark2)
    // колба
    let glass = NSBezierPath()
    glass.move(to: NSPoint(x: 106, y: 96))
    glass.curve(to: NSPoint(x: 62, y: 160), controlPoint1: NSPoint(x: 100, y: 122), controlPoint2: NSPoint(x: 62, y: 128))
    glass.curve(to: NSPoint(x: 194, y: 160), controlPoint1: NSPoint(x: 62, y: 250), controlPoint2: NSPoint(x: 194, y: 250))
    glass.curve(to: NSPoint(x: 150, y: 96), controlPoint1: NSPoint(x: 194, y: 128), controlPoint2: NSPoint(x: 156, y: 122))
    glass.close()
    withShadow(26, 0, 0.0) {}
    rfill(glass, c(0xFFFBEA), c(0xFFC25C), at: NSPoint(x: -0.15, y: 0.35))
    gloss(oval(84, 168, 48, 40), 0.55)
}))

// настольная лампа
drawings.append(("lamp", {
    floorShadow(128, 30, 120)
    vfill(oval(70, 24, 116, 26), metal1, metal2)                         // основание
    hfill(rr(122, 40, 12, 96, 6), [metal2, metal1, metal2])             // ножка
    // абажур
    let shade = NSBezierPath()
    shade.move(to: NSPoint(x: 92, y: 212)); shade.line(to: NSPoint(x: 164, y: 212))
    shade.line(to: NSPoint(x: 200, y: 128)); shade.line(to: NSPoint(x: 56, y: 128)); shade.close()
    withShadow(8, -3, 0.35) { hfill(shade, [c(0xE9DCC4), c(0xFFF6E6), c(0xD8C7A8)]) }
    // свет из-под абажура
    rfill(oval(58, 116, 140, 26), c(0xFFE7A8), c(0xFFC25C, 0.9), at: .zero)
    gloss(shade, 0.25)
}))

// люстра / потолочный свет
drawings.append(("ceiling", {
    hfill(rr(124, 196, 8, 44, 4), [metal2, metal1, metal2])             // подвес
    vfill(rr(104, 232, 48, 12, 6), metal1, metal2)
    let dome = NSBezierPath()
    dome.move(to: NSPoint(x: 40, y: 120))
    dome.curve(to: NSPoint(x: 216, y: 120), controlPoint1: NSPoint(x: 44, y: 226), controlPoint2: NSPoint(x: 212, y: 226))
    dome.close()
    withShadow(10, -4, 0.4) { vfill(dome, c(0xFFFFFF), c(0xC9CDD6)) }
    gloss(dome, 0.45)
    rfill(oval(58, 96, 140, 46), c(0xFFF4D6), c(0xFFC25C, 0.85), at: NSPoint(x: 0, y: 0.3))   // светящийся низ
    // мягкое свечение вниз
    let glow = NSBezierPath()
    glow.move(to: NSPoint(x: 70, y: 112)); glow.line(to: NSPoint(x: 186, y: 112)); glow.line(to: NSPoint(x: 220, y: 30)); glow.line(to: NSPoint(x: 36, y: 30)); glow.close()
    NSGradient(starting: c(0xFFD98A, 0.35), ending: c(0xFFD98A, 0))!.draw(in: glow, angle: -90)
}))

// светодиодная лента
drawings.append(("strip", {
    floorShadow(128, 40, 150)
    let wave = NSBezierPath()
    wave.move(to: NSPoint(x: 30, y: 90))
    wave.curve(to: NSPoint(x: 128, y: 150), controlPoint1: NSPoint(x: 70, y: 210), controlPoint2: NSPoint(x: 100, y: 60))
    wave.curve(to: NSPoint(x: 226, y: 170), controlPoint1: NSPoint(x: 160, y: 240), controlPoint2: NSPoint(x: 200, y: 110))
    let ctx = NSGraphicsContext.current!.cgContext
    ctx.saveGState()
    ctx.setShadow(offset: .zero, blur: 18, color: c(0x8B5CF6, 0.9).cgColor)
    ctx.addPath(wave.cgPath); ctx.setLineWidth(24); ctx.setLineCap(.round)
    ctx.replacePathWithStrokedPath(); ctx.clip()
    let g = NSGradient(colors: [c(0xFF6B4A), c(0xFF4FA3), c(0x8B5CF6), c(0x2F7BFF), c(0x2EF2A0)])!
    g.draw(in: NSRect(x: 0, y: 0, width: S, height: S), angle: 20)
    ctx.restoreGState()
    // светодиоды
    func cubic(_ a: NSPoint, _ b: NSPoint, _ c2: NSPoint, _ d: NSPoint, _ t: CGFloat) -> NSPoint {
        let u = 1 - t
        return NSPoint(x: u*u*u*a.x + 3*u*u*t*b.x + 3*u*t*t*c2.x + t*t*t*d.x, y: u*u*u*a.y + 3*u*u*t*b.y + 3*u*t*t*c2.y + t*t*t*d.y)
    }
    let segs: [(NSPoint, NSPoint, NSPoint, NSPoint)] = [
        (NSPoint(x: 30, y: 90), NSPoint(x: 70, y: 210), NSPoint(x: 100, y: 60), NSPoint(x: 128, y: 150)),
        (NSPoint(x: 128, y: 150), NSPoint(x: 160, y: 240), NSPoint(x: 200, y: 110), NSPoint(x: 226, y: 170)),
    ]
    for sgm in segs {
        for t in stride(from: 0.1, to: 0.95, by: 0.16) {
            let p = cubic(sgm.0, sgm.1, sgm.2, sgm.3, CGFloat(t))
            NSColor.white.withAlphaComponent(0.9).setFill(); oval(p.x - 3.5, p.y - 3.5, 7, 7).fill()
        }
    }
}))

// розетка
drawings.append(("socket", {
    floorShadow(128, 34, 150)
    let plate = rr(48, 40, 160, 160, 34)
    withShadow(10, -5, 0.4) { vfill(plate, white1, white2) }
    let well = oval(74, 66, 108, 108)
    rfill(well, c(0xE3E6EC), c(0xF7F8FA), at: NSPoint(x: 0, y: -0.3))
    stroke(well, c(0xC4C8D0), 2)
    dark1.setFill(); oval(98, 112, 16, 16).fill(); oval(142, 112, 16, 16).fill()
    c(0x30D158).setFill(); oval(181, 176, 9, 9).fill()
    gloss(rr(48, 120, 160, 80, 34), 0.5)
}))

// выключатель
drawings.append(("switch", {
    floorShadow(128, 34, 150)
    let plate = rr(48, 40, 160, 160, 34)
    withShadow(10, -5, 0.4) { vfill(plate, white1, white2) }
    let key = rr(78, 64, 100, 112, 18)
    withShadow(6, -3, 0.25) { vfill(key, c(0xFFFFFF), c(0xE4E7EC)) }
    stroke(NSBezierPath(rect: NSRect(x: 92, y: 120, width: 72, height: 0.5)), c(0xC9CDD6), 2)
    c(0xFF6B4A).setFill(); rr(120, 150, 16, 6, 3).fill()
    gloss(rr(48, 120, 160, 80, 34), 0.5)
}))

// кондиционер
drawings.append(("ac", {
    let body = rr(22, 118, 212, 80, 24)
    withShadow(12, -6, 0.45) { vfill(body, white1, c(0xCDD1D9)) }
    vfill(rr(40, 128, 176, 14, 7), dark1, dark2)                        // щель
    for i in 0..<3 { stroke(NSBezierPath(rect: NSRect(x: 44, y: 150 + CGFloat(i) * 9, width: 150, height: 0.5)), c(0xC9CDD6), 2) }
    c(0x5AC8FA).setFill(); rr(196, 176, 20, 8, 4).fill()
    gloss(rr(22, 160, 212, 38, 24), 0.55)
    // поток воздуха
    for x in [84, 128, 172] as [CGFloat] {
        let w = NSBezierPath()
        w.move(to: NSPoint(x: x, y: 110))
        w.curve(to: NSPoint(x: x, y: 46), controlPoint1: NSPoint(x: x - 16, y: 90), controlPoint2: NSPoint(x: x + 16, y: 66))
        w.lineCapStyle = .round
        stroke(w, c(0x5AC8FA, 0.85), 6)
    }
}))

// телевизор
drawings.append(("tv", {
    floorShadow(128, 30, 130)
    hfill(rr(118, 36, 20, 40, 4), [metal2, metal1, metal2])
    vfill(rr(70, 28, 116, 14, 7), metal1, metal2)
    let frame = rr(20, 70, 216, 136, 14)
    withShadow(10, -5, 0.45) { vfill(frame, c(0x2A2C31), c(0x101114)) }
    let screen = rr(28, 78, 200, 120, 8)
    hfill(screen, [c(0x3B2FD9), c(0x8B5CF6), c(0xFF4FA3)])
    let shine = NSBezierPath()
    shine.move(to: NSPoint(x: 28, y: 198)); shine.line(to: NSPoint(x: 140, y: 198)); shine.line(to: NSPoint(x: 90, y: 78)); shine.line(to: NSPoint(x: 28, y: 78)); shine.close()
    NSColor.white.withAlphaComponent(0.12).setFill(); shine.fill()
}))

// умная колонка
drawings.append(("station", {
    floorShadow(128, 30, 130)
    let body = rr(66, 34, 124, 170, 30)
    withShadow(10, -5, 0.45) { hfill(body, [c(0x2B2D33), c(0x4A4D55), c(0x2B2D33)]) }
    // ткань — точки
    c(0x1C1D21, 0.8).setFill()
    for yy in stride(from: 48, to: 180, by: 11) { for xx in stride(from: 80, to: 180, by: 11) { oval(CGFloat(xx), CGFloat(yy), 4, 4).fill() } }
    // кольцо света сверху
    let top = oval(66, 190, 124, 26)
    vfill(top, c(0x55585F), c(0x2B2D33))
    let ring = oval(74, 194, 108, 18)
    let ctx = NSGraphicsContext.current!.cgContext
    ctx.saveGState(); ctx.setShadow(offset: .zero, blur: 14, color: c(0x8B5CF6).cgColor)
    stroke(ring, c(0xA78BFA), 5); ctx.restoreGState()
}))

// пульт
drawings.append(("remote", {
    floorShadow(128, 26, 80)
    let body = rr(92, 28, 72, 200, 34)
    withShadow(10, -5, 0.45) { hfill(body, [c(0x26282D), c(0x44474F), c(0x26282D)]) }
    c(0xFF6B4A).setFill(); oval(114, 186, 28, 28).fill()
    let ring = oval(104, 112, 48, 48); stroke(ring, c(0x6C7079), 5)
    c(0x55585F).setFill(); oval(120, 128, 16, 16).fill()
    for yy in [76, 56] as [CGFloat] { c(0x55585F).setFill(); rr(106, yy, 18, 10, 5).fill(); rr(132, yy, 18, 10, 5).fill() }
    gloss(rr(92, 150, 72, 78, 34), 0.18)
}))

// хаб / шлюз
drawings.append(("hub", {
    floorShadow(128, 50, 170)
    let side = rr(44, 60, 168, 60, 30)
    vfill(side, c(0xD3D7DE), c(0xA9AEB8))
    let top = oval(44, 92, 168, 56)
    withShadow(6, -2, 0.2) { rfill(top, white1, c(0xDADDE3), at: NSPoint(x: -0.2, y: 0.3)) }
    let ctx = NSGraphicsContext.current!.cgContext
    ctx.saveGState(); ctx.setShadow(offset: .zero, blur: 10, color: c(0x8B5CF6).cgColor)
    stroke(oval(104, 112, 48, 16), c(0xA78BFA), 4); ctx.restoreGState()
}))

// датчик
drawings.append(("sensor", {
    floorShadow(128, 48, 130)
    let body = oval(58, 56, 140, 140)
    withShadow(10, -5, 0.4) { rfill(body, white1, c(0xCFD3DA), at: NSPoint(x: -0.25, y: 0.35)) }
    let eye = oval(104, 102, 48, 48)
    rfill(eye, c(0x4A4D55), c(0x17181C), at: NSPoint(x: -0.3, y: 0.3))
    NSColor.white.withAlphaComponent(0.6).setFill(); oval(114, 130, 10, 8).fill()
    c(0x30D158).setFill(); oval(124, 74, 8, 8).fill()
}))

// робот-пылесос
drawings.append(("vacuum", {
    floorShadow(128, 64, 200)
    let side = rr(30, 72, 196, 48, 24)
    vfill(side, c(0x3A3D44), c(0x1B1C20))
    let top = oval(30, 94, 196, 70)
    withShadow(6, -2, 0.3) { rfill(top, c(0x55585F), c(0x26282D), at: NSPoint(x: -0.2, y: 0.4)) }
    let bump = oval(104, 128, 48, 22)
    vfill(bump, c(0x6C7079), c(0x2B2D33))
    c(0x2EF2A0).setFill(); oval(124, 108, 8, 8).fill()
}))

// увлажнитель
drawings.append(("humidifier", {
    floorShadow(128, 30, 120)
    let body = rr(76, 34, 104, 140, 40)
    withShadow(10, -5, 0.4) { hfill(body, [c(0xCFD3DA), white1, c(0xCFD3DA)]) }
    let water = rr(84, 44, 88, 60, 30)
    hfill(water, [c(0x5AC8FA, 0.5), c(0xA5E4FF, 0.7), c(0x5AC8FA, 0.5)])
    vfill(oval(96, 164, 64, 18), c(0x8C9099), c(0x55585F))
    for (dx, h) in [(-18.0, 44.0), (0.0, 60.0), (18.0, 44.0)] as [(CGFloat, CGFloat)] {
        let m = NSBezierPath()
        m.move(to: NSPoint(x: 128 + dx, y: 184))
        m.curve(to: NSPoint(x: 128 + dx, y: 184 + h), controlPoint1: NSPoint(x: 128 + dx - 14, y: 184 + h * 0.4), controlPoint2: NSPoint(x: 128 + dx + 14, y: 184 + h * 0.6))
        m.lineCapStyle = .round
        stroke(m, NSColor.white.withAlphaComponent(0.75), 7)
    }
}))

// очиститель воздуха
drawings.append(("purifier", {
    floorShadow(128, 26, 120)
    let body = rr(74, 30, 108, 196, 26)
    withShadow(10, -5, 0.4) { hfill(body, [c(0xCFD3DA), white1, c(0xCFD3DA)]) }
    c(0xB4B9C2).setFill()
    for yy in stride(from: 48, to: 170, by: 12) { rr(90, CGFloat(yy), 76, 4, 2).fill() }
    vfill(oval(86, 196, 84, 22), c(0x55585F), c(0x2B2D33))
    c(0x30D158).setFill(); oval(124, 178, 8, 8).fill()
}))

// шторы
drawings.append(("curtain", {
    hfill(rr(24, 212, 208, 10, 5), [metal2, metal1, metal2])
    func panel(_ x: CGFloat, _ w: CGFloat) {
        let p = NSBezierPath()
        p.move(to: NSPoint(x: x, y: 212)); p.line(to: NSPoint(x: x + w, y: 212))
        p.curve(to: NSPoint(x: x + w * 0.7, y: 36), controlPoint1: NSPoint(x: x + w, y: 120), controlPoint2: NSPoint(x: x + w * 0.6, y: 90))
        p.line(to: NSPoint(x: x + w * 0.05, y: 36))
        p.close()
        withShadow(8, -3, 0.35) { hfill(p, [c(0x7C5CE0), c(0xA78BFA), c(0x6D4AD8), c(0xA78BFA), c(0x7C5CE0)]) }
    }
    panel(32, 84)
    let ctx = NSGraphicsContext.current!.cgContext
    ctx.saveGState(); ctx.translateBy(x: 256, y: 0); ctx.scaleBy(x: -1, y: 1); panel(32, 84); ctx.restoreGState()
}))

// чайник
drawings.append(("kettle", {
    floorShadow(128, 30, 140)
    vfill(rr(58, 28, 140, 18, 9), c(0x3A3D44), c(0x17181C))             // подставка
    let body = NSBezierPath()
    body.move(to: NSPoint(x: 72, y: 46)); body.line(to: NSPoint(x: 184, y: 46))
    body.curve(to: NSPoint(x: 168, y: 176), controlPoint1: NSPoint(x: 192, y: 110), controlPoint2: NSPoint(x: 182, y: 160))
    body.line(to: NSPoint(x: 88, y: 176))
    body.curve(to: NSPoint(x: 72, y: 46), controlPoint1: NSPoint(x: 74, y: 160), controlPoint2: NSPoint(x: 64, y: 110))
    body.close()
    withShadow(10, -5, 0.4) { hfill(body, [c(0xBFC3CB), white1, c(0xBFC3CB)]) }
    let handle = NSBezierPath()
    handle.move(to: NSPoint(x: 180, y: 160)); handle.curve(to: NSPoint(x: 184, y: 66), controlPoint1: NSPoint(x: 226, y: 160), controlPoint2: NSPoint(x: 226, y: 66))
    handle.lineCapStyle = .round; stroke(handle, c(0x3A3D44), 14)
    vfill(rr(92, 172, 72, 16, 8), c(0x55585F), c(0x2B2D33))
    hfill(rr(104, 60, 10, 90, 5), [c(0x5AC8FA, 0.5), c(0xA5E4FF, 0.9), c(0x5AC8FA, 0.5)])   // окошко воды
}))

// другое устройство
drawings.append(("other", {
    floorShadow(128, 40, 150)
    let body = rr(56, 48, 144, 144, 34)
    withShadow(10, -5, 0.4) { vfill(body, white1, c(0xCDD1D9)) }
    gloss(rr(56, 130, 144, 62, 34), 0.5)
    let arc = NSBezierPath()
    arc.appendArc(withCenter: NSPoint(x: 128, y: 116), radius: 30, startAngle: 125, endAngle: 55, clockwise: false)
    arc.lineCapStyle = .round; stroke(arc, c(0xFF6B4A), 10)
    let bar = NSBezierPath(); bar.move(to: NSPoint(x: 128, y: 120)); bar.line(to: NSPoint(x: 128, y: 156))
    bar.lineCapStyle = .round; stroke(bar, c(0xFF6B4A), 10)
}))

// MARK: - сохранение

func render(_ draw: () -> Void, background: NSColor? = nil) -> NSBitmapImageRep {
    let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: Int(S), pixelsHigh: Int(S), bitsPerSample: 8, samplesPerPixel: 4,
                               hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
    NSGraphicsContext.saveGraphicsState()
    NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)
    if let background { background.setFill(); NSRect(x: 0, y: 0, width: S, height: S).fill() }
    draw()
    NSGraphicsContext.restoreGraphicsState()
    return rep
}

try? FileManager.default.createDirectory(atPath: outDir, withIntermediateDirectories: true)
for (name, draw) in drawings {
    let rep = render(draw)
    try! rep.representation(using: .png, properties: [:])!.write(to: URL(fileURLWithPath: "\(outDir)/own-\(name).png"))
}
// обзорный лист на тёмном фоне, как на плитках
let cols = 6, rows = (drawings.count + cols - 1) / cols
let sheet = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: cols * 200, pixelsHigh: rows * 200, bitsPerSample: 8, samplesPerPixel: 4,
                             hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
NSGraphicsContext.saveGraphicsState()
NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: sheet)
c(0x212121).setFill(); NSRect(x: 0, y: 0, width: cols * 200, height: rows * 200).fill()
for (i, (name, _)) in drawings.enumerated() {
    let img = NSImage(contentsOfFile: "\(outDir)/own-\(name).png")!
    let x = CGFloat(i % cols) * 200 + 20, y = CGFloat(rows - 1 - i / cols) * 200 + 20
    img.draw(in: NSRect(x: x, y: y, width: 160, height: 160))
}
NSGraphicsContext.restoreGraphicsState()
try! sheet.representation(using: .png, properties: [:])!.write(to: URL(fileURLWithPath: "\(outDir)/sheet.png"))
print("готово: \(drawings.count) картинок")
