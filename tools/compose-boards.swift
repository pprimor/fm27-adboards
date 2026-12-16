// Composes logo files onto board-sized PNGs. macOS only.
//
// usage: swift tools/compose-boards.swift <boards.json> <width> <height>
//
// boards.json (paths relative to the json file):
// {
//   "logos": "raw",            folder with source logos
//   "out": "pack",             pack folder to write into
//   "boards": [
//     { "logo": "puma.png", "to": "competition/55065660/01-puma.png", "bg": "#FFFFFF", "fill": 0.7, "copies": 0 }
//   ]
// }
// bg: "#RRGGBB" or "auto" (the logo's corner colour). bg2: optional bottom colour for a vertical gradient from bg. fill: logo height as a share of the board (default 0.7).
// copies: how many times the logo repeats across the board; 0 or missing = pick automatically.
// "to" may also be a list of paths, to put the same board in several folders.
import AppKit

struct Board: Decodable { let logo: String; let to: ToPaths; let bg: String?; let bg2: String?; let fill: Double?; let copies: Int? }
enum ToPaths: Decodable {
    case one(String), many([String])
    init(from d: Decoder) throws {
        let c = try d.singleValueContainer()
        if let s = try? c.decode(String.self) { self = .one(s) } else { self = .many(try c.decode([String].self)) }
    }
    var all: [String] { switch self { case .one(let s): return [s]; case .many(let a): return a } }
}
struct Spec: Decodable { let logos: String; let out: String; let boards: [Board] }

let args = CommandLine.arguments
guard args.count == 4, let W = Int(args[2]), let H = Int(args[3]) else {
    print("usage: compose-boards.swift boards.json width height"); exit(1)
}
let specURL = URL(fileURLWithPath: args[1])
let base = specURL.deletingLastPathComponent()
let spec = try JSONDecoder().decode(Spec.self, from: Data(contentsOf: specURL))

func rgba(_ img: CGImage) -> (data: [UInt8], w: Int, h: Int) {
    let w = img.width, h = img.height
    var data = [UInt8](repeating: 0, count: w * h * 4)
    let ctx = CGContext(data: &data, width: w, height: h, bitsPerComponent: 8, bytesPerRow: w * 4,
                        space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
    ctx.draw(img, in: CGRect(x: 0, y: 0, width: w, height: h))
    return (data, w, h)
}

/// Crops borders that match the corner colour (or are transparent), so padding in the source file doesn't shrink the logo.
func trim(_ img: CGImage) -> CGImage {
    let (d, w, h) = rgba(img)
    let c = Array(d[0..<4])
    func blank(_ x: Int, _ y: Int) -> Bool {
        let i = (y * w + x) * 4
        if d[i + 3] < 16 { return true }
        return abs(Int(d[i]) - Int(c[0])) + abs(Int(d[i + 1]) - Int(c[1])) + abs(Int(d[i + 2]) - Int(c[2])) < 40 && c[3] > 200
    }
    var minX = w, minY = h, maxX = -1, maxY = -1
    for y in 0..<h { for x in 0..<w where !blank(x, y) { minX = min(minX, x); maxX = max(maxX, x); minY = min(minY, y); maxY = max(maxY, y) } }
    if maxX < 0 { return img }
    return img.cropping(to: CGRect(x: minX, y: minY, width: maxX - minX + 1, height: maxY - minY + 1)) ?? img
}

func cornerColor(_ img: CGImage) -> NSColor {
    let (d, _, _) = rgba(img)
    if d[3] < 128 { return .white }
    return NSColor(srgbRed: CGFloat(d[0]) / 255, green: CGFloat(d[1]) / 255, blue: CGFloat(d[2]) / 255, alpha: 1)
}

func hex(_ s: String) -> NSColor {
    let v = Int(s.dropFirst(), radix: 16) ?? 0xFFFFFF
    return NSColor(srgbRed: CGFloat((v >> 16) & 255) / 255, green: CGFloat((v >> 8) & 255) / 255, blue: CGFloat(v & 255) / 255, alpha: 1)
}

for b in spec.boards {
    let src = base.appendingPathComponent(spec.logos).appendingPathComponent(b.logo)
    guard let ns = NSImage(contentsOf: src), let cg0 = ns.cgImage(forProposedRect: nil, context: nil, hints: nil) else {
        print("skip \(b.logo): cannot read"); continue
    }
    let bgColor = (b.bg == nil || b.bg == "auto") ? cornerColor(cg0) : hex(b.bg!)
    let logo = trim(cg0)

    let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: W, pixelsHigh: H, bitsPerSample: 8, samplesPerPixel: 4,
                               hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
    NSGraphicsContext.saveGraphicsState()
    let g = NSGraphicsContext(bitmapImageRep: rep)!
    NSGraphicsContext.current = g
    g.imageInterpolation = .high
    if let bg2 = b.bg2 {
        // Vertical gradient, bg at the top to bg2 at the bottom (for logos on a gradient).
        NSGradient(starting: hex(bg2), ending: bgColor)!.draw(in: NSRect(x: 0, y: 0, width: W, height: H), angle: 90)
    } else {
        bgColor.setFill(); NSRect(x: 0, y: 0, width: W, height: H).fill()
    }

    let fill = b.fill ?? 0.7
    let maxH = Double(H) * fill
    let aspect = Double(logo.width) / Double(logo.height)
    var lh = maxH, lw = lh * aspect
    // Auto copies: repeat compact logos so a long board isn't mostly empty.
    let slotAspect = Double(W) / Double(H)
    var copies = b.copies ?? 0
    if copies <= 0 { copies = max(1, min(3, Int(slotAspect / max(aspect * 1.8, 1.0)))) }
    let slotW = Double(W) / Double(copies)
    if lw > slotW * 0.85 { lw = slotW * 0.85; lh = lw / aspect }
    for i in 0..<copies {
        let cx = slotW * (Double(i) + 0.5)
        g.cgContext.draw(logo, in: CGRect(x: cx - lw / 2, y: (Double(H) - lh) / 2, width: lw, height: lh))
    }
    NSGraphicsContext.restoreGraphicsState()

    let png = rep.representation(using: .png, properties: [:])!
    for to in b.to.all {
        let dst = base.appendingPathComponent(spec.out).appendingPathComponent(to)
        try FileManager.default.createDirectory(at: dst.deletingLastPathComponent(), withIntermediateDirectories: true)
        try png.write(to: dst)
        print("\(to)  (\(copies)x)")
    }
}
