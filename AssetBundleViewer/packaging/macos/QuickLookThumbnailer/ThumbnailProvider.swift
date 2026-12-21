import CoreGraphics
import Foundation
import QuickLookThumbnailing

enum ThumbnailError: Error {
    case decodeFailed
    case invalidImage
}

final class ThumbnailProvider: QLThumbnailProvider {
    override func provideThumbnail(
        for request: QLFileThumbnailRequest,
        _ handler: @escaping (QLThumbnailReply?, Error?) -> Void
    ) {
        let maxPoints = max(request.maximumSize.width, request.maximumSize.height)
        let maxPixels = UInt32(max(1, ceil(maxPoints * request.scale)))

        var buffer = AbThumbnailBuffer(
            width: 0,
            height: 0,
            is_alpha8: false,
            data: nil,
            len: 0
        )

        let ok = request.fileURL.withUnsafeFileSystemRepresentation { cPath -> Bool in
            guard let cPath else { return false }
            return ab_thumbnail_from_path(cPath, maxPixels, &buffer)
        }

        guard ok, let dataPtr = buffer.data, buffer.width > 0, buffer.height > 0, buffer.len > 0 else {
            handler(nil, ThumbnailError.decodeFailed)
            return
        }

        let width = Int(buffer.width)
        let height = Int(buffer.height)
        let isAlpha8 = buffer.is_alpha8
        let pixelData = Data(bytes: dataPtr, count: buffer.len)
        ab_thumbnail_free(buffer)

        guard let provider = CGDataProvider(data: pixelData as CFData) else {
            handler(nil, ThumbnailError.invalidImage)
            return
        }

        let colorSpace = CGColorSpace(name: CGColorSpace.sRGB) ?? CGColorSpaceCreateDeviceRGB()
        let bitmapInfo = CGBitmapInfo(
            rawValue: CGImageAlphaInfo.premultipliedLast.rawValue | CGBitmapInfo.byteOrder32Big.rawValue
        )

        guard let cgImage = CGImage(
            width: width,
            height: height,
            bitsPerComponent: 8,
            bitsPerPixel: 32,
            bytesPerRow: width * 4,
            space: colorSpace,
            bitmapInfo: bitmapInfo,
            provider: provider,
            decode: nil,
            shouldInterpolate: true,
            intent: .defaultIntent
        ) else {
            handler(nil, ThumbnailError.invalidImage)
            return
        }

        let scaleX = request.maximumSize.width / CGFloat(width)
        let scaleY = request.maximumSize.height / CGFloat(height)
        let fitScale = min(scaleX, scaleY)
        let contextSize = CGSize(
            width: max(1, floor(CGFloat(width) * fitScale)),
            height: max(1, floor(CGFloat(height) * fitScale))
        )

        let reply = QLThumbnailReply(contextSize: contextSize) { context -> Bool in
            // 使用 Core Graphics 当前上下文的裁剪边界，兼容不同缩放环境而无需手动乘 scale
            let clipRect = context.boundingBoxOfClipPath
            let rect = clipRect.isEmpty ? CGRect(origin: .zero, size: contextSize) : clipRect
            if isAlpha8 {
                context.setFillColor(CGColor(gray: 0.0, alpha: 1.0))
                context.fill(rect)
            }
            context.interpolationQuality = .high
            context.draw(cgImage, in: rect)
            return true
        }

        handler(reply, nil)
    }
}
