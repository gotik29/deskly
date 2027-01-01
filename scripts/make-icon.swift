// Рисует иконку LightHub (1024×1024) по сетке иконок macOS и сохраняет PNG.
// Чёрная плитка со стеклянным бликом, белое кольцо (как кольца виджета) с коралловым
// кончиком и светящаяся точка в центре — «источник света».
// Запуск: swift scripts/make-icon.swift <out.png>
import AppKit

let size: CGFloat = 1024
let out = CommandLine.arguments.count > 1 ? CommandLine.arguments[1] : "icon-1024.png"

let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: Int(size), pixelsHigh: Int(size),
                           bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false,
                           colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
NSGraphicsContext.saveGraphicsState()
NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)
let ctx = NSGraphicsContext.current!.cgContext
let coral = NSColor(srgbRed: 1.0, green: 0.42, blue: 0.29, alpha: 1)

// Плитка по сетке macOS: 824×824 в центре, скругление ~185, мягкая тень
let tile = NSRect(x: 100, y: 100, width: 824, height: 824)
let shape = NSBezierPath(roundedRect: tile, xRadius: 185, yRadius: 185)
ctx.saveGState()
ctx.setShadow(offset: CGSize(width: 0, height: -14), blur: 30, color: NSColor.black.withAlphaComponent(0.35).cgColor)
NSColor.black.setFill(); shape.fill()
ctx.restoreGState()

ctx.saveGState()
shape.addClip()
// глубокий чёрный с лёгким подъёмом кверху
NSGradient(colors: [NSColor(white: 0.17, alpha: 1), NSColor(white: 0.03, alpha: 1)])!.draw(in: tile, angle: -90)
// тёплый отсвет снизу справа — свет кольца на стекле
NSGradient(colors: [coral.withAlphaComponent(0.22), coral.withAlphaComponent(0)])!
    .draw(fromCenter: NSPoint(x: 700, y: 330), radius: 0, toCenter: NSPoint(x: 700, y: 330), radius: 520, options: [])
// стеклянный блик сверху
NSGradient(colors: [NSColor.white.withAlphaComponent(0.13), NSColor.white.withAlphaComponent(0)])!
    .draw(in: NSRect(x: tile.minX, y: tile.midY + 40, width: tile.width, height: tile.height / 2 - 40), angle: -90)
ctx.restoreGState()

// тонкая светлая кромка плитки
let rim = NSBezierPath(roundedRect: tile.insetBy(dx: 1.5, dy: 1.5), xRadius: 184, yRadius: 184)
rim.lineWidth = 3
NSGradient(colors: [NSColor.white.withAlphaComponent(0.35), NSColor.white.withAlphaComponent(0.04)])!
    .draw(in: rim.copyOutline(), angle: -90)

// кольцо
let c = NSPoint(x: 512, y: 512), r: CGFloat = 235, w: CGFloat = 62
func arc(_ from: CGFloat, _ to: CGFloat) -> NSBezierPath {
    let p = NSBezierPath()
    p.appendArc(withCenter: c, radius: r, startAngle: from, endAngle: to, clockwise: true)
    p.lineWidth = w; p.lineCapStyle = .round
    return p
}
// дорожка
NSColor.white.withAlphaComponent(0.10).setStroke()
let track = NSBezierPath(); track.appendArc(withCenter: c, radius: r, startAngle: 0, endAngle: 360)
track.lineWidth = w; track.stroke()
// белая дуга (яркость) — от верха по часовой на ~260°
ctx.saveGState()
ctx.setShadow(offset: .zero, blur: 40, color: NSColor.white.withAlphaComponent(0.45).cgColor)
NSColor.white.setStroke(); arc(90, -150).stroke()
ctx.restoreGState()
// коралловый кончик со свечением
ctx.saveGState()
ctx.setShadow(offset: .zero, blur: 50, color: coral.withAlphaComponent(0.95).cgColor)
coral.setStroke(); arc(-150, -172).stroke()
ctx.restoreGState()

// центр — источник света
ctx.saveGState()
ctx.setShadow(offset: .zero, blur: 70, color: NSColor.white.withAlphaComponent(0.85).cgColor)
NSColor.white.setFill()
NSBezierPath(ovalIn: NSRect(x: c.x - 62, y: c.y - 62, width: 124, height: 124)).fill()
ctx.restoreGState()

NSGraphicsContext.restoreGraphicsState()
try! rep.representation(using: .png, properties: [:])!.write(to: URL(fileURLWithPath: out))
print("ok \(out)")

extension NSBezierPath {
    /// Контур обводки как фигура — чтобы залить её градиентом
    func copyOutline() -> NSBezierPath {
        let cg = self.cgPath.copy(strokingWithWidth: lineWidth, lineCap: .butt, lineJoin: .round, miterLimit: 10)
        return NSBezierPath(cgPath: cg)
    }
}
