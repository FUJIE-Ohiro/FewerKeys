import AVFoundation
import SwiftUI

// The microphone supplies normalized 16 kHz mono samples. Work only on a completed
// buffer, never in the real-time callback. Keep no sample or filter state between takes.
enum NoiseMeter {
    enum Result: Equatable {
        case silent, clipping, unstable, quiet(Int), moderate(Int), loud(Int), hum(Int,Int)
    }

    private static let frame = 1600  // 100 ms
    private static let rate = 16000.0
    private static let mains = [50,60]

    private static func median(_ values:[Double]) -> Double {
        let sorted = values.sorted()
        return (sorted[(sorted.count-1)/2] + sorted[sorted.count/2])/2
    }

    private static func power(_ data:ArraySlice<Float>) -> Double {
        var sum = 0.0, squares = 0.0
        for value in data {
            let v = Double(value)
            sum += v
            squares += v*v
        }
        let mean = sum/Double(data.count)
        return max(0,squares/Double(data.count) - mean*mean)
    }

    private static func level(_ power:Double) -> Int {
        Int(max(-96,min(0,10 * log10(max(1e-10,power)))).rounded())
    }

    private static func downsample(_ data:ArraySlice<Float>) -> [Double] {
        var block = [Double]()
        block.reserveCapacity(frame/8)
        for start in stride(from:data.startIndex,to:data.endIndex,by:8) {
            var sum = 0.0
            for i in start..<(start+8) { sum += Double(data[i]) }
            block.append(sum/8)
        }
        let dc = block.reduce(0,+) / Double(block.count)
        return block.map { $0-dc }
    }

    // Single-frequency Goertzel estimate after averaging eight samples at a time.
    private static func tone(_ block:[Double], _ hz:Int) -> Double {
        let coeff = 2*cos(2*Double.pi*Double(hz)/(rate/8))
        var a = 0.0, b = 0.0
        for x in block { (a,b) = (x + coeff*a - b,a) }
        return 2*(a*a+b*b-coeff*a*b)/Double(block.count*block.count)
    }

    static func analyze(_ samples:[Float]) -> Result {
        guard (40000...56000).contains(samples.count), samples.allSatisfy({ $0.isFinite }) else { return .unstable }
        if samples.lazy.filter({ abs($0) >= 32760.0/32768.0 }).prefix(3).count == 3 { return .clipping }
        let rmsSquared = power(samples[...])
        guard rmsSquared >= 4.0/(32768*32768) else { return .silent }
        let db = level(rmsSquared)
        let frames = (0..<(samples.count/frame)).map { samples[($0*frame)..<(($0+1)*frame)] }
        let energies = frames.map(power).sorted()
        let floor = median(energies)
        let low = energies[energies.count/10], high = energies[9*energies.count/10]
        guard high <= 4*max(low,4.0/(32768*32768)), energies.last! <= 16*max(floor,4.0/(32768*32768)) else {
            return .unstable
        }
        if db <= -50 { return .quiet(db) }
        // Half-second windows distinguish mains hum from unrelated nearby tones.
        let blocks = frames.map(downsample)
        let groups = (0..<(blocks.count/5)).map { Array(blocks[($0*5)..<($0*5+5)].joined()) }
        var best = 0.0, target = 0, stableWindows = 0
        for nominal in mains {
            for hz in (nominal-2)...(nominal+2) {
                let powers = groups.map { tone($0,hz) }
                let candidate = median(powers)
                if candidate > best {
                    best = candidate
                    target = nominal
                    stableWindows = powers.filter { $0 >= 0.2*candidate }.count
                }
            }
        }
        if best >= 0.22*floor, level(best) >= -46, stableWindows >= groups.count-1 { return .hum(db,target) }
        return db <= -35 ? .moderate(db) : .loud(db)
    }

    private static func hum(_ samples:[Float]) -> Int? {
        // Bound the scan even on long dictations. Require the same peak in the
        // quiet frames and throughout the take, including both endpoints.
        let count = samples.count/frame
        let n = min(count,80)
        let starts = (0..<n).map { ((count-1)*$0/(n-1))*frame }
        let powers = starts.map { power(samples[$0..<($0+frame)]) }
        let order = powers.indices.sorted { powers[$0] < powers[$1] }
        let floor = powers[order[n/20]]
        guard floor >= 12100.0/(32768*32768), powers[order[17*n/20]] >= 1.4*floor else { return nil }
        let blocks = order.prefix(max(3,min(6,n/8))).map { i -> [Double] in
            let start = starts[i]
            return downsample(samples[start..<(start+frame)])
        }
        func score(_ hz:Int) -> Double { median(blocks.map { tone($0,hz) }) }
        let peak = score(50) >= score(60) ? 50 : 60
        guard score(peak) >= floor*0.10 else { return nil }
        var hz = peak, best = score(peak)
        for f in (peak-5)...(peak+5) {
            let value = score(f)
            if value > best { hz = f; best = value }
        }
        guard mains.contains(where:{ abs($0-hz) <= 2 }), best >= floor*0.22 else { return nil }
        var stable = 0
        for i in 0..<8 {
            let start = starts[(n-1)*i/7]
            if tone(downsample(samples[start..<(start+frame)]),hz) >= best*0.2 { stable += 1 }
        }
        return stable >= 7 ? hz : nil
    }

    static func filter(_ samples:[Float], enabled:Bool) -> [Float] {
        guard enabled, (16000...1472000).contains(samples.count), samples.allSatisfy({ $0.isFinite }),
              let hz = hum(samples) else { return samples }
        let r = exp(-Double.pi*5/rate)
        let pole = 2*r*cos(2*Double.pi*Double(hz)/rate)
        var z1 = 0.0, z2 = 0.0
        var output = [Float]()
        output.reserveCapacity(samples.count)
        for sample in samples {
            let x = Double(sample), scaled = r*x
            let y = scaled + z1
            z1 = z2 + pole*(y-x)
            z2 = scaled - r*r*y
            output.append(Float(max(-1,min(1,y))))
        }
        return output
    }
}

@MainActor final class NoiseController: ObservableObject {
    enum Stage {
        case idle, opening, listening(Int), failed, denied, cancelled, done(NoiseMeter.Result)
    }
    @Published private(set) var stage = Stage.idle
    @Published var enabled: Bool {
        didSet { if !State.isUITest { UserDefaults.standard.set(enabled,forKey:"reducePowerHum") } }
    }
    private var capture: Task<Void,Never>?
    private var microphone: Microphone?

    init() {
        enabled = !State.isUITest && UserDefaults.standard.bool(forKey:"reducePowerHum")
    }

    func filter(_ audio:[Float]) -> [Float] {
        NoiseMeter.filter(audio,enabled:enabled)
    }

    func cancel(_ s:State) {
        guard s.testingNoise else { return }
        capture?.cancel()
        _ = microphone?.end()
        microphone = nil
        capture = nil
        s.testingNoise = false
        stage = .cancelled
    }

    func start(_ s:State) {
        guard !State.isUITest, !s.testingNoise, s.phase == .idle, s.page == .settings else { return }
        s.testingNoise = true
        stage = .opening
        capture = Task { [weak self, weak s] in
            let allowed = await AVCaptureDevice.requestAccess(for:.audio)
            // Permission can arrive after cancellation or after a new test began.
            guard !Task.isCancelled, let self, let s else { return }
            guard allowed, s.page == .settings, s.phase == .idle else {
                stage = allowed ? .cancelled : .denied
                s.testingNoise = false
                capture = nil
                return
            }
            let mic = Microphone()
            do { try mic.start() }
            catch {
                stage = .failed
                s.testingNoise = false
                capture = nil
                return
            }
            microphone = mic
            let clock = ContinuousClock()
            let start = clock.now
            for step in 0..<3 {
                stage = .listening(3-step)
                do { try await clock.sleep(until:start.advanced(by:.seconds(step+1))) }
                catch { return } // cancel() already stopped this tap.
                guard !Task.isCancelled else { return }
            }
            let samples = mic.end()
            microphone = nil
            stage = samples.isEmpty ? .failed : .done(NoiseMeter.analyze(samples))
            capture = nil
            s.testingNoise = false
        }
    }
}

@MainActor struct NoiseSection: View {
    @ObservedObject var s:State
    @ObservedObject private var noise:NoiseController
    init(s:State) {
        self.s = s
        self.noise = s.noise
    }
    var body: some View {
        VStack(alignment:.leading,spacing:10) {
            HStack {
                Text(s.t("麦克风与降噪","Microphone and noise","マイクとノイズ軽減")).font(.headline)
                Spacer()
                if s.testingNoise {
                    ProgressView().controlSize(.small)
                    Button(s.t("取消测试","Cancel check","測定を中止")) { noise.cancel(s) }
                } else {
                    Button(s.t("测一下环境噪音","Check background noise","環境音を測る")) { noise.start(s) }
                }
            }
            Text(message).foregroundStyle(.secondary).fixedSize(horizontal:false,vertical:true)
            Toggle(s.t("减弱电源嗡声","Reduce electrical hum","電源ハム音を軽減"),isOn:$noise.enabled)
                .toggleStyle(.switch)
            DisclosureGroup(s.t("适用情况","When to use it","適用条件")) {
                Text(s.t("录音后仅减弱持续的 50 / 60 Hz 嗡声。人声和打字声会保留。自测始终使用未滤波的声音。",
                         "Reduces steady 50 / 60 Hz hum after recording. Voices and typing remain. The check always measures unfiltered audio.",
                         "録音後に 50 / 60 Hz の持続的なハム音だけを軽減します。話し声や打鍵音は残ります。測定には処理前の音を使います。"))
                    .frame(maxWidth:.infinity,alignment:.leading).foregroundStyle(.secondary)
            }
        }.onDisappear { noise.cancel(s) }
    }

    private var message:String {
        let t = s.t
        switch noise.stage {
        case .idle: return t("请保持安静 3 秒，只在本机分析，不保存录音。","Stay quiet for 3 seconds. Audio is checked locally and discarded.","3 秒間静かにしてください。音声は端末内で解析し、保存しません。")
        case .opening: return t("正在打开麦克风…","Opening microphone…","マイクを準備中…")
        case .listening(let n): return t("请保持安静，还剩 \(n) 秒","Stay quiet · \(n) s left","静かにしてください · 残り \(n) 秒")
        case .failed: return t("无法录音，请检查麦克风连接。","Cannot record. Check your microphone connection.","録音できません。マイクの接続を確認してください。")
        case .denied: return t("请在系统设置中允许麦克风访问。","Allow microphone access in System Settings.","システム設定でマイクの使用を許可してください。")
        case .cancelled: return t("已取消测试。","Check cancelled.","測定を中止しました。")
        case .done(let result):
            switch result {
            case .silent: return t("未检测到输入，请检查麦克风和静音设置。","No signal. Check your microphone and mute settings.","入力がありません。マイクとミュート設定を確認してください。")
            case .clipping: return t("输入过强，请调低麦克风增益后重测。","Input is clipping. Lower microphone gain and retry.","入力が強すぎます。マイクのゲインを下げて再測定してください。")
            case .unstable: return t("声音变化较大，请暂停说话和打字后重测。","Levels varied. Try again without speaking or typing.","話したり入力したりせずに再測定してください。")
            case .quiet(let db): return "\(db) dBFS · " + t("环境安静，通常无需降噪。","Quiet. No filter needed.","静かです。通常、ノイズ軽減は不要です。")
            case .moderate(let db): return "\(db) dBFS · " + t("有轻微底噪，试试靠近麦克风说话。","Some background noise. Try speaking closer to the microphone.","少し雑音があります。マイクに近づいて話してみてください。")
            case .loud(let db): return "\(db) dBFS · " + t("背景声较大，请远离噪声源或降低麦克风增益。","Loud background. Move away from noise or lower microphone gain.","周囲の音が大きめです。音源から離れるかゲインを下げてください。")
            case .hum(let db,let hz):
                let note = noise.enabled
                    ? t("可能有 \(hz) Hz 嗡声，已开启听写滤波。","Possible \(hz) Hz hum. The dictation filter is on.","\(hz) Hz のハム音の疑い。音声入力時の軽減機能はオンです。")
                    : t("可能有 \(hz) Hz 嗡声，可试用下方开关。","Possible \(hz) Hz hum. Try the filter below.","\(hz) Hz のハム音の疑い。下の軽減機能をお試しください。")
                return "\(db) dBFS · " + note
            }
        }
    }
}
