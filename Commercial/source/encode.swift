// Encodes frames/NNNN.jpg (1920x1080, 30 fps) + music.wav into an H.264/AAC MP4 with AVFoundation.
// Usage: swift encode.swift <framesDir> <music.wav> <out.mp4>
import AVFoundation
import CoreGraphics
import ImageIO
import Foundation

let args = CommandLine.arguments
let framesDir = args[1], musicPath = args[2], outPath = args[3]
let W = 1920, H = 1080, fps: Int32 = 30
let tmpVideo = URL(fileURLWithPath: outPath + ".video.mp4")
try? FileManager.default.removeItem(at: tmpVideo)

// ---- pass 1: video only
let writer = try AVAssetWriter(outputURL: tmpVideo, fileType: .mp4)
let input = AVAssetWriterInput(mediaType: .video, outputSettings: [
    AVVideoCodecKey: AVVideoCodecType.h264,
    AVVideoWidthKey: W, AVVideoHeightKey: H,
    AVVideoCompressionPropertiesKey: [AVVideoAverageBitRateKey: 16_000_000, AVVideoProfileLevelKey: AVVideoProfileLevelH264HighAutoLevel],
])
input.expectsMediaDataInRealTime = false
let adaptor = AVAssetWriterInputPixelBufferAdaptor(assetWriterInput: input, sourcePixelBufferAttributes: [
    kCVPixelBufferPixelFormatTypeKey as String: kCVPixelFormatType_32ARGB, kCVPixelBufferWidthKey as String: W, kCVPixelBufferHeightKey as String: H,
])
writer.add(input)
writer.startWriting()
writer.startSession(atSourceTime: .zero)

let files = try FileManager.default.contentsOfDirectory(atPath: framesDir).filter { $0.hasSuffix(".jpg") }.sorted()
for (i, f) in files.enumerated() {
    let url = URL(fileURLWithPath: framesDir).appendingPathComponent(f)
    guard let src = CGImageSourceCreateWithURL(url as CFURL, nil), let img = CGImageSourceCreateImageAtIndex(src, 0, nil) else { fatalError("bad frame \(f)") }
    while !input.isReadyForMoreMediaData { Thread.sleep(forTimeInterval: 0.002) }
    var pb: CVPixelBuffer?
    CVPixelBufferPoolCreatePixelBuffer(nil, adaptor.pixelBufferPool!, &pb)
    CVPixelBufferLockBaseAddress(pb!, [])
    let ctx = CGContext(data: CVPixelBufferGetBaseAddress(pb!), width: W, height: H, bitsPerComponent: 8, bytesPerRow: CVPixelBufferGetBytesPerRow(pb!),
                        space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.noneSkipFirst.rawValue)!
    ctx.draw(img, in: CGRect(x: 0, y: 0, width: W, height: H))
    CVPixelBufferUnlockBaseAddress(pb!, [])
    adaptor.append(pb!, withPresentationTime: CMTime(value: CMTimeValue(i), timescale: fps))
}
input.markAsFinished()
let done = DispatchSemaphore(value: 0)
writer.finishWriting { done.signal() }
done.wait()
guard writer.status == .completed else { fatalError("video write failed: \(String(describing: writer.error))") }
print("video ok (\(files.count) frames)")

// ---- pass 2: add the music
let comp = AVMutableComposition()
let vAsset = AVURLAsset(url: tmpVideo), aAsset = AVURLAsset(url: URL(fileURLWithPath: musicPath))
let vTrack = vAsset.tracks(withMediaType: .video)[0], aTrack = aAsset.tracks(withMediaType: .audio)[0]
let range = CMTimeRange(start: .zero, duration: vAsset.duration)
let cv = comp.addMutableTrack(withMediaType: .video, preferredTrackID: kCMPersistentTrackID_Invalid)!
try cv.insertTimeRange(range, of: vTrack, at: .zero)
let ca = comp.addMutableTrack(withMediaType: .audio, preferredTrackID: kCMPersistentTrackID_Invalid)!
try ca.insertTimeRange(CMTimeRange(start: .zero, duration: min(aAsset.duration, vAsset.duration)), of: aTrack, at: .zero)

let out = URL(fileURLWithPath: outPath)
try? FileManager.default.removeItem(at: out)
let export = AVAssetExportSession(asset: comp, presetName: AVAssetExportPresetHighestQuality)!
export.outputURL = out
export.outputFileType = .mp4
let done2 = DispatchSemaphore(value: 0)
export.exportAsynchronously { done2.signal() }
done2.wait()
guard export.status == .completed else { fatalError("export failed: \(String(describing: export.error))") }
try? FileManager.default.removeItem(at: tmpVideo)
print("done: \(outPath)")
