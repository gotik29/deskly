// Рисует иконку LightHub (1024×1024) по сетке иконок macOS и сохраняет PNG.
// Плоский стиль, без градиентов: чёрная плитка, белый монитор с лампой-панелью сверху
// и подсветка за экраном двумя акцентами — коралловым и фиолетовым. Это то, что делает
// приложение: свет в комнате и подсветка цветами экрана.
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
let violet = NSColor(srgbRed: 0.55, green: 0.36, blue: 0.96, alpha: 1)
let ink = NSColor(white: 0.07, alpha: 1)

func rr(_ r: NSRect, _ radius: CGFloat) -> NSBezierPath { NSBezierPath(roundedRect: r, xRadius: radius, yRadius: radius) }

// плитка по сетке macOS: 824×824, скругление ~185, мягкая тень
let tile = NSRect(x: 100, y: 100, width: 824, height: 824)
let shape = rr(tile, 185)
ctx.saveGState()
ctx.setShadow(offset: CGSize(width: 0, height: -14), blur: 30, color: NSColor.black.withAlphaComponent(0.35).cgColor)
ink.setFill(); shape.fill()
ctx.restoreGState()
ctx.saveGState()
shape.addClip()

// подсветка за экраном: слева коралловая, справа фиолетовая (плоские цвета)
let halo = NSRect(x: 222, y: 352, width: 580, height: 400)
ctx.saveGState()
rr(halo, 70).addClip()
coral.setFill(); NSRect(x: halo.minX, y: halo.minY, width: halo.width / 2, height: halo.height).fill()
violet.setFill(); NSRect(x: halo.midX, y: halo.minY, width: halo.width / 2, height: halo.height).fill()
ctx.restoreGState()

// монитор: белая рамка, тёмный экран, подставка
let monitor = NSRect(x: 262, y: 392, width: 500, height: 320)
NSColor.white.setFill(); rr(monitor, 38).fill()
ink.setFill(); rr(monitor.insetBy(dx: 24, dy: 24), 18).fill()
NSColor.white.setFill()
rr(NSRect(x: 482, y: 300, width: 60, height: 100), 10).fill()      // ножка
rr(NSRect(x: 392, y: 268, width: 240, height: 44), 22).fill()      // основание

// лампа-панель на мониторе
NSColor.white.setFill(); rr(NSRect(x: 372, y: 730, width: 280, height: 42), 21).fill()
// луч света на экран — плоский треугольник-веер
let beam = NSBezierPath()
beam.move(to: NSPoint(x: 420, y: 730)); beam.line(to: NSPoint(x: 604, y: 730))
beam.line(to: NSPoint(x: 690, y: 420)); beam.line(to: NSPoint(x: 334, y: 420)); beam.close()
ctx.saveGState()
rr(monitor.insetBy(dx: 24, dy: 24), 18).addClip()
NSColor.white.withAlphaComponent(0.16).setFill(); beam.fill()
ctx.restoreGState()

ctx.restoreGState()
NSGraphicsContext.restoreGraphicsState()
try! rep.representation(using: .png, properties: [:])!.write(to: URL(fileURLWithPath: out))
print("ok \(out)")
