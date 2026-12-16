// Makes a simple text board PNG. macOS only.
// usage: swift tools/make-board.swift <out.png> <width> <height> <#background> <#text> "<TEXT>" ["<small text>"]
import AppKit

let a = CommandLine.arguments
guard a.count >= 7, let w = Int(a[2]), let h = Int(a[3]) else {
    print("usage: make-board.swift out.png width height #bg #fg TEXT [subtitle]"); exit(1)
}
func color(_ hex: String) -> NSColor {
    let v = Int(hex.dropFirst(), radix: 16) ?? 0
    return NSColor(srgbRed: CGFloat((v >> 16) & 255) / 255, green: CGFloat((v >> 8) & 255) / 255, blue: CGFloat(v & 255) / 255, alpha: 1)
}
let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: w, pixelsHigh: h, bitsPerSample: 8, samplesPerPixel: 4,
                           hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
NSGraphicsContext.saveGraphicsState()
NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)
color(a[4]).setFill(); NSRect(x: 0, y: 0, width: w, height: h).fill()

let title = a[6], sub = a.count > 7 ? a[7] : ""
var size = CGFloat(h) * (sub.isEmpty ? 0.62 : 0.5)
func attrs(_ s: CGFloat, _ weight: NSFont.Weight) -> [NSAttributedString.Key: Any] {
    [.font: NSFont.systemFont(ofSize: s, weight: weight), .foregroundColor: color(a[5]), .kern: s * 0.04]
}
// Shrink until it fits with margins.
while (title as NSString).size(withAttributes: attrs(size, .black)).width > CGFloat(w) * 0.9 { size -= 1 }
let t = (title as NSString).size(withAttributes: attrs(size, .black))
let subSize = CGFloat(h) * 0.17
let s = (sub as NSString).size(withAttributes: attrs(subSize, .semibold))
let total = t.height + (sub.isEmpty ? 0 : s.height * 0.9)
let top = (CGFloat(h) + total) / 2
(title as NSString).draw(at: NSPoint(x: (CGFloat(w) - t.width) / 2, y: top - t.height), withAttributes: attrs(size, .black))
if !sub.isEmpty {
    (sub as NSString).draw(at: NSPoint(x: (CGFloat(w) - s.width) / 2, y: top - t.height - s.height * 0.9), withAttributes: attrs(subSize, .semibold))
}
NSGraphicsContext.restoreGraphicsState()
try! rep.representation(using: .png, properties: [:])!.write(to: URL(fileURLWithPath: a[1]))
