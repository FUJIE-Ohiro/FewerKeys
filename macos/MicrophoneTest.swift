import AVFoundation
import Foundation

// No AVAudioEngine or permission prompt. Use the real, stateful tap converter.
func testMicrophone() {
    let start = ContinuousClock.now
    for rate in [44100, 48000] {
        let channels: AVAudioChannelCount = rate == 44100 ? 1 : 2
        let format = AVAudioFormat(standardFormatWithSampleRate:Double(rate), channels:channels)!
        let stream = try! Microphone.Stream(format)
        stream.started(at:start)
        let frames = rate / 100
        let buf = AVAudioPCMBuffer(pcmFormat:format,frameCapacity:AVAudioFrameCount(frames))!
        buf.frameLength = buf.frameCapacity
        for i in 0..<100 {
            for j in 0..<frames {
                let phase = 2 * Double.pi * 440 * Double(i*frames+j) / Double(rate)
                for c in 0..<Int(channels) { buf.floatChannelData![c][j] = Float(sin(phase)*0.1) }
            }
            stream.receive(buf, at:start.advanced(by:.milliseconds(i*10)))
        }
        let audio = stream.result()
        precondition((15744...16256).contains(audio.count) && audio.contains { abs($0) > 0.04 })
        precondition(stream.meter() > 0)
        // Real callbacks continue to arrive even during a long silent pause.
        for c in 0..<Int(channels) {
            for j in 0..<frames { buf.floatChannelData![c][j] = 0 }
        }
        for i in 100..<400 { stream.receive(buf, at:start.advanced(by:.milliseconds(i*10))) }
        precondition(!stream.interrupted(running:true,at:start.advanced(by:.seconds(4))))
        precondition(stream.interrupted(running:true,at:start.advanced(by:.seconds(6))))
        precondition(stream.result().isEmpty)

        let stopped = try! Microphone.Stream(format)
        stopped.started(at:start)
        precondition(stopped.interrupted(running:false,at:start))
        precondition(stopped.interrupted(running:true,at:start))
        let changed = try! Microphone.Stream(AVAudioFormat(standardFormatWithSampleRate:16000,channels:1)!)
        changed.started(at:start)
        changed.receive(buf,at:start)
        precondition(changed.interrupted(running:true,at:start))
    }
    print("Microphone 44.1/48 kHz conversion, silence, device changes and interruptions OK")
}
