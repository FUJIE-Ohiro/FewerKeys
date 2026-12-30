import Foundation

// Called only by the offline UI check. This never opens a microphone.
func noiseTests() {
    func tone(_ hz:Double, _ amplitude:Double, _ count:Int = 48000) -> [Float] {
        let step = 2*Double.pi*hz/16000
        return (0..<count).map { Float(amplitude*sin(Double($0)*step)) }
    }
    func strength(_ samples:[Float], _ hz:Double) -> Double {
        let step = 2*Double.pi*hz/16000
        var a = 0.0, b = 0.0
        for (i,v) in samples.enumerated() {
            a += Double(v)*cos(Double(i)*step)
            b += Double(v)*sin(Double(i)*step)
        }
        return 2*hypot(a,b)/Double(samples.count)
    }
    func speech(_ hz:Double) -> [Float] {
        var take = tone(hz,0.09,32000)
        let voice = tone(441,0.14,32000)
        for i in take.indices where (i/4800)%2 == 1 { take[i] += voice[i] }
        return take
    }
    precondition(NoiseMeter.analyze([]) == .unstable)
    precondition(NoiseMeter.analyze([Float](repeating:.nan,count:48000)) == .unstable)
    precondition(NoiseMeter.analyze([Float](repeating:0,count:48000)) == .silent)
    precondition(NoiseMeter.analyze([Float](repeating:0.12,count:48000)) == .silent)
    precondition(NoiseMeter.analyze(tone(50,1)) == .clipping)
    precondition(NoiseMeter.analyze(tone(110,0.002)) == .quiet(-57))
    precondition(NoiseMeter.analyze(tone(200,0.01)) == .moderate(-43))
    precondition(NoiseMeter.analyze(tone(55,0.06)) == .loud(-27))
    precondition(NoiseMeter.analyze(tone(60,0.06,16000) + tone(60,0.002,32000)) == .unstable)
    for hz in [49.5,50,51,58,60,61] {
        precondition(NoiseMeter.analyze(tone(hz,0.06)) == .hum(-27,hz < 55 ? 50 : 60))
    }
    for hz in [50.0,60,59.7] {
        let raw = speech(hz)
        precondition(NoiseMeter.filter(raw,enabled:false) == raw)
        let output = NoiseMeter.filter(raw,enabled:true)
        precondition(raw.count == output.count)
        precondition(strength(output,hz) < strength(raw,hz)*0.2)
        precondition(abs(strength(output,441)-strength(raw,441)) < 0.0005)
        precondition(NoiseMeter.filter(raw,enabled:true) == output)
    }
    for raw in [tone(50,0.1,15000),tone(60,0.09),speech(55),speech(137.3),speech(0)] {
        precondition(NoiseMeter.filter(raw,enabled:true) == raw)
    }
    print("Noise check, hum detection, filter bypass and signal preservation OK")
}
