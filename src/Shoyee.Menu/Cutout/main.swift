// shoyee-cutout：Apple Vision 主体抠图，随 筱义.app 一起分发。
//
// 契约（与 src/Shoyee.Desktop/Media/Cutout/CutoutProcess.cs 对齐）：
//   shoyee-cutout <输入图> <输出png> [--feather N] [--no-decon]
//   退出码 0 = 成功，2 = 没识别出主体，1 = 失败（原因写 stderr）
//   输出必须是与原图同尺寸的 RGBA PNG —— 立绘的水平偏移依赖画布不变，不能按主体裁边。
//
// 用的是 VNGenerateForegroundInstanceMaskRequest，也就是预览 / 照片里「移除背景」的同一个引擎。
// 出完掩膜还要后处理，否则边缘会留背景色白边、外轮廓有像素锯齿：
//   1) 羽化 alpha（默认 1px，两遍盒式模糊）：抹掉锯齿，代价是大面积变软，所以默认只给 1px；
//   2) 取色去污染：半透明像素的 RGB 换成附近不透明像素的平均色，去掉背景渗色。
//   顺序不能反——羽化会新造出一圈半透明像素，必须先羽化再去污染，否则那圈还是带背景色。
// 这条经验来自对比实测（纯 Vision fringe 0.22/0.37 → 后处理后 0.01，且比 photocraft refineEdge 更不糊）。
//
// 由 build-app.sh 编译进 Contents/MacOS/shoyee-cutout，改这里要重新跑 install-app.sh。

import Foundation
import Vision
import CoreImage
import CoreGraphics
import CoreVideo
import ImageIO
import UniformTypeIdentifiers

func fail(_ message: String, code: Int32) -> Never {
    FileHandle.standardError.write(Data((message + "\n").utf8))
    exit(code)
}

// ---------- 参数 ----------
var feather = 1
var decontaminate = true
var positional: [String] = []
var index = 1
let arguments = CommandLine.arguments
while index < arguments.count {
    switch arguments[index] {
    case "--feather":
        index += 1
        guard index < arguments.count, let value = Int(arguments[index]) else {
            fail("--feather 缺值", code: 1)
        }
        feather = max(0, value)
    case "--no-decon":
        decontaminate = false
    case "-h", "--help":
        print("用法：shoyee-cutout <输入图> <输出png> [--feather N] [--no-decon]")
        exit(0)
    default:
        positional.append(arguments[index])
    }
    index += 1
}

guard positional.count == 2 else {
    fail("用法：shoyee-cutout <输入图> <输出png> [--feather N] [--no-decon]", code: 1)
}

let inputURL = URL(fileURLWithPath: positional[0])
let outputURL = URL(fileURLWithPath: positional[1])

// ---------- 1. 主体掩膜 ----------
// 按 EXIF 方向摆正，否则竖拍/带旋转标记的图会抠到旋转后的位置上
guard let source = CIImage(contentsOf: inputURL, options: [.applyOrientationProperty: true]) else {
    fail("读不到图片：\(inputURL.path)", code: 1)
}

guard #available(macOS 14.0, *) else {
    fail("系统版本过低：主体抠图需要 macOS 14 或更新。", code: 1)
}

let handler = VNImageRequestHandler(ciImage: source, options: [:])
let request = VNGenerateForegroundInstanceMaskRequest()
do {
    try handler.perform([request])
} catch {
    fail("Vision 请求失败：\(error.localizedDescription)", code: 1)
}

guard let result = request.results?.first, !result.allInstances.isEmpty else {
    fail("这张图没有识别出可抠的主体", code: 2)
}

let masked: CVPixelBuffer
do {
    // 多主体时全要：立绘场景里「另一个主体」通常是随身物件，按面积挑反而容易丢
    masked = try result.generateMaskedImage(
        ofInstances: result.allInstances,
        from: handler,
        croppedToInstancesExtent: false)
} catch {
    fail("生成掩膜失败：\(error.localizedDescription)", code: 1)
}

// ---------- 2. 取像素（反预乘成直通色） ----------
let extent = source.extent.integral
let width = Int(extent.width)
let height = Int(extent.height)
guard width > 0, height > 0 else {
    fail("图片尺寸异常", code: 1)
}

let image = CIImage(cvPixelBuffer: masked)
var pixels = [UInt8](repeating: 0, count: width * height * 4)
guard let colorSpace = CGColorSpace(name: CGColorSpace.sRGB) else {
    fail("无法创建 sRGB 色彩空间", code: 1)
}
CIContext().render(
    image,
    toBitmap: &pixels,
    rowBytes: width * 4,
    bounds: CGRect(x: 0, y: 0, width: width, height: height),
    format: .RGBA8,
    colorSpace: colorSpace)

// CIFormat.RGBA8 是预乘的；后面要按直通色替换 RGB，先除回去
func alpha(at offset: Int) -> Float {
    Float(pixels[offset + 3]) / 255
}

for offset in stride(from: 0, to: pixels.count, by: 4) {
    let a = alpha(at: offset)
    if a > 0.004 && a < 0.996 {
        for channel in 0..<3 {
            let value = Double(pixels[offset + channel]) / Double(a)
            pixels[offset + channel] = UInt8(min(255, value))
        }
    }
}

// ---------- 3. 羽化 alpha ----------
// 半径 1 跑两遍：足够抹掉 1px 级的轮廓台阶，又不像大半径那样把发丝糊成一片
if feather > 0 {
    for _ in 0..<2 {
        var result = pixels
        for y in 0..<height {
            for x in 0..<width {
                var sum = 0
                var count = 0
                for dy in -feather...feather {
                    let yy = y + dy
                    if yy < 0 || yy >= height { continue }
                    for dx in -feather...feather {
                        let xx = x + dx
                        if xx < 0 || xx >= width { continue }
                        sum += Int(pixels[(yy * width + xx) * 4 + 3])
                        count += 1
                    }
                }
                result[(y * width + x) * 4 + 3] = UInt8(sum / count)
            }
        }
        pixels = result
    }
}

// ---------- 4. 取色去污染 ----------
// 半透明像素染上的是背景色（白边/绿边），换成附近不透明像素的平均色
if decontaminate {
    let original = pixels
    let radius = 4
    for y in 0..<height {
        for x in 0..<width {
            let offset = (y * width + x) * 4
            let a = Float(original[offset + 3]) / 255
            if a <= 0.02 || a >= 0.98 { continue }

            var red: Float = 0, green: Float = 0, blue: Float = 0, count: Float = 0
            for dy in -radius...radius {
                let yy = y + dy
                if yy < 0 || yy >= height { continue }
                for dx in -radius...radius {
                    let xx = x + dx
                    if xx < 0 || xx >= width { continue }
                    let neighbour = (yy * width + xx) * 4
                    if Float(original[neighbour + 3]) / 255 > 0.97 {
                        red += Float(original[neighbour])
                        green += Float(original[neighbour + 1])
                        blue += Float(original[neighbour + 2])
                        count += 1
                    }
                }
            }

            // 附近没有足够的不透明像素时保持原色，避免细发丝被抹成一片
            if count < 4 { continue }
            pixels[offset] = UInt8(red / count)
            pixels[offset + 1] = UInt8(green / count)
            pixels[offset + 2] = UInt8(blue / count)
        }
    }
}

// ---------- 5. 写出 PNG ----------
guard let provider = CGDataProvider(data: Data(pixels) as CFData),
      let output = CGImage(
          width: width,
          height: height,
          bitsPerComponent: 8,
          bitsPerPixel: 32,
          bytesPerRow: width * 4,
          space: colorSpace,
          bitmapInfo: CGBitmapInfo(rawValue: CGImageAlphaInfo.last.rawValue),
          provider: provider,
          decode: nil,
          shouldInterpolate: false,
          intent: .defaultIntent),
      let destination = CGImageDestinationCreateWithURL(
          outputURL as CFURL, UTType.png.identifier as CFString, 1, nil) else {
    fail("写出 PNG 失败", code: 1)
}
CGImageDestinationAddImage(destination, output, nil)
guard CGImageDestinationFinalize(destination) else {
    fail("写出 PNG 失败：\(outputURL.path)", code: 1)
}

exit(0)
