import SwiftUI
import AVFoundation

@main enum App {
    @MainActor static func main() {
        let args = CommandLine.arguments
        if args.contains("--self-test") { smoke(); return }
        if args.count == 3 && args[1] == "--synthetic" {
            Task.detached {
                do { try await synthetic(args[2]); exit(0) }
                catch { print("Integration check failed:", error); exit(1) }
            }
            dispatchMain()
        }
        // AppKit must own the main run loop, outside any running main-queue job.
        if args.contains("--ui-test") { setbuf(stdout,nil); print("Launching UI check") }
        launch()
    }
    @MainActor static func launch() {
        let app = NSApplication.shared
        let delegate = Delegate()
        app.delegate = delegate
        app.setActivationPolicy(.regular)
        withExtendedLifetime(delegate) { app.run() }
    }
}

enum Phase { case idle, permission, recording, decoding, editing, downloading, checking }
@MainActor final class State: ObservableObject {
    @Published var language = UserDefaults.standard.integer(forKey:"locale") {
        didSet { UserDefaults.standard.set(language,forKey:"locale"); refreshMenu() }
    }
    @Published var phase = Phase.idle
    @Published var raw = ""
    @Published var output = ""
    @Published var notice = ""
    @Published var level = 0.0
    @Published var progress = 0.0
    @Published var seconds = 0
    @Published var voice = Model.voice.installed
    @Published var writer = Model.writer.installed
    @Published var automatic = UserDefaults.standard.object(forKey:"automatic") as? Bool ?? true {
        didSet { UserDefaults.standard.set(automatic,forKey:"automatic") }
    }
    @Published var keysOK = true
    @Published var accessibility = AXIsProcessTrusted()
    @Published var shortcut = UserDefaults.standard.object(forKey:"key") as? Int ?? 49 {
        didSet { UserDefaults.standard.set(shortcut,forKey:"key"); configure() }
    }
    @Published var items = [(raw:String, output:String)]()
    var smart = false
    var destination: Destination?
    let recognizer = Recognizer()
    let editor = Writer()
    var microphone: Microphone?
    var keys: Keys?
    var ticker: Task<Void,Never>?
    var download: Task<Void,Never>?
    var present: () -> Void = {}
    var refreshMenu: () -> Void = {}
    var overlay: (Bool) -> Void = {_ in}
    var title: String {
        switch phase {
        case .idle: return t("准备就绪","Ready","準備完了")
        case .downloading: return t("下载并校验模型","Downloading & verifying","ダウンロード・検証中")
        case .checking: return t("正在校验本地模型…","Checking local models…","モデルを検証中…")
        case .permission: return t("等待麦克风权限","Allow microphone access","マイクの許可を待っています")
        case .recording: return "\(seconds) / 90 s · " + t("正在听","Listening","録音中")
        case .decoding: return t("加载模型并识别…","Loading & transcribing…","モデル読み込み・認識中…")
        case .editing: return t("本地 AI 整理中…","Editing locally…","端末内で編集中…")
        }
    }
    var key: String { shortcut == 49 ? t("空格","Space","スペース") : (shortcut == 2 ? "D" : "J") }
    func t(_ zh:String,_ en:String,_ ja:String) -> String { language == 2 ? en : (language == 3 ? ja : zh) }
    func configure() {
        guard language != 0, voice else { keys = nil; return }
        if keys == nil {
            keys = Keys()
            keys?.action = { [weak self] smart in self?.toggle(smart, hot:true) }
        }
        keysOK = keys?.configure(shortcut) == true
    }
    func install(_ model: Model) {
        guard phase == .idle else { return }
        phase = .downloading
        notice = ""
        progress = 0
        download = Task {
            do {
                try await model.install { value in
                    Task { @MainActor in self.progress = value }
                }
                if model == .voice { voice = model.installed } else { writer = model.installed }
                configure()
            } catch {
                if !Task.isCancelled {
                    notice = t("模型下载或校验失败，请检查网络与磁盘空间后重试。","Download or verification failed. Check your connection and disk space.","取得または検証に失敗しました。通信と空き容量をご確認ください。")
                }
            }
            phase = .idle
            download = nil
        }
    }
    func checkModels() {
        guard phase == .idle, voice else { return }
        phase = .checking
        notice = ""
        Task {
            for model in Model.allCases where model == .voice || writer {
                do { try await model.checkInstalledFile() }
                catch {
                    if model == .voice { voice = false } else { writer = false }
                    configure()
                    notice = t("模型损坏或缺失，请重新下载。","A model is damaged or missing. Download it again.","モデルが破損しているか見つかりません。再取得してください。")
                    phase = .idle
                    return
                }
            }
            notice = t("本地模型校验通过。","Local models verified.","モデルを検証しました。")
            phase = .idle
        }
    }
    func startAttempt() {
        raw = ""
        output = ""
        level = 0
        seconds = 0
        notice = ""
        destination = nil
        phase = .permission
    }
    func toggle(_ useAI: Bool, hot:Bool = false) {
        if phase == .recording { finish(); return }
        guard phase == .idle, voice, language != 0 else { return }
        guard !useAI || writer else {
            notice = t("请先下载 4B 整理模型，或使用原文。","Download 4B first or use raw dictation.","先に 4B を取得するか、原文入力を選んでください。")
            present()
            return
        }
        startAttempt()
        smart = useAI
        destination = hot && automatic ? Destination.current() : nil
        Task {
            guard await AVCaptureDevice.requestAccess(for:.audio) else {
                failed(t("请在系统设置的隐私与安全性中允许麦克风。","Allow Microphone in System Settings → Privacy & Security.","システム設定の「プライバシーとセキュリティ」でマイクを許可してください。"))
                return
            }
            let mic = Microphone()
            do { try mic.start() } catch {
                failed(t("无法启动麦克风。请在系统设置的「声音 → 输入」检查设备。","Could not start the microphone. Check System Settings → Sound → Input.","マイクを開始できません。「システム設定 → サウンド → 入力」を確認してください。"))
                return
            }
            microphone = mic
            seconds = 0
            phase = .recording
            overlay(true)
            let start = ProcessInfo.processInfo.systemUptime
            ticker = Task {
                while !Task.isCancelled && phase == .recording {
                    if mic.interrupted() { finish(); break }
                    seconds = Int(ProcessInfo.processInfo.systemUptime-start)
                    level = mic.meter()
                    if seconds >= 90 { finish(); break }
                    try? await Task.sleep(for:.milliseconds(80))
                }
            }
        }
    }
    func failed(_ message:String) {
        destination = nil
        level = 0
        phase = .idle
        overlay(false)
        notice = message
        present()
    }
    func finish(cancel:Bool = false) {
        guard let mic = microphone, phase == .recording else { return }
        ticker?.cancel()
        ticker = nil
        let interrupted = mic.interrupted()
        let audio = mic.end()
        microphone = nil
        level = 0
        if cancel { phase = .idle; overlay(false); destination = nil; return }
        if interrupted {
            failed(t("麦克风输入中断，本次未写入。请检查设备后重新录音。","Microphone input stopped. Nothing inserted. Check the input and record again.","マイク入力が中断したため挿入しませんでした。デバイスを確認して再録音してください。"))
            return
        }
        phase = .decoding
        Task {
            do {
                let text = try await recognizer.recognize(audio)
                raw = text
                output = text
                var review = false
                if smart {
                    phase = .editing
                    do { output = try await editor.edit(text) }
                    catch Failure.tooLong {
                        review = true
                        notice = t("超过 1200 字，已保留原文。请分段录音。","Over 1,200 characters. Original kept. Try shorter recordings.","1,200 文字を超えたため原文を保持しました。分けて録音してください。")
                    }
                    catch {
                        review = true
                        notice = t("整理未完成，已保留原文。若反复失败，请校验本地模型。","Editing failed. Original kept. If this repeats, verify local models.","編集できず原文を保持しました。繰り返す場合はモデルを検証してください。")
                    }
                }
                items.insert((text,output),at:0)
                items = Array(items.prefix(10))
                let inserted = !review && (destination?.insert(output) == true)
                destination = nil
                phase = .idle
                overlay(false)
                if !inserted {
                    if !review { notice = t("结果已保留，可在下面复制。","Result ready. Copy it below.","結果を下からコピーできます。") }
                    present()
                } else {
                    notice = t("已发送到原输入框，请核对。","Sent to original field. Check the result.","元の入力欄に送信しました。ご確認ください。")
                }
            } catch Failure.model {
                failed(t("语音模型加载失败。请校验模型并检查可用内存。","Could not load the speech model. Verify local models and check available memory.","音声モデルを読み込めません。モデルと空きメモリを確認してください。"))
            } catch {
                failed(t("未能识别，本次未写入。请检查麦克风音量后重试。","No speech recognized. Nothing inserted. Check the microphone level and retry.","認識できず、挿入しませんでした。入力音量を確認してもう一度お試しください。"))
            }
        }
    }
    func copy(_ text:String) {
        NSPasteboard.general.clearContents()
        notice = NSPasteboard.general.setString(text,forType:.string)
            ? t("已复制","Copied","コピーしました")
            : t("复制失败，请选中文字手动复制。","Copy failed. Select the text and copy it manually.","コピーできなかったため、手動でコピーしてください。")
    }
    func quit() {
        download?.cancel()
        finish(cancel:true)
        editor.lifetime.terminate()
    }
}

@MainActor final class Delegate: NSObject, NSApplicationDelegate, NSWindowDelegate {
    let state = State()
    var window: NSWindow!
    var panel: NSPanel!
    var status: NSStatusItem!
    func applicationDidFinishLaunching(_ notification: Notification) {
        window = NSWindow(contentRect:NSRect(x:0,y:0,width:580,height:592), styleMask:[.titled,.closable,.miniaturizable,.resizable],backing:.buffered,defer:false)
        window.title = "FewerKeys"
        window.isReleasedWhenClosed = false
        window.delegate = self
        window.contentView = NSHostingView(rootView:Home(s:state))
        window.center()
        panel = NSPanel(contentRect:NSRect(x:0,y:0,width:318,height:52),styleMask:[.nonactivatingPanel,.borderless],backing:.buffered,defer:false)
        panel.level = .floating
        panel.hidesOnDeactivate = false
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.collectionBehavior = [.canJoinAllSpaces,.fullScreenAuxiliary]
        panel.contentView = NSHostingView(rootView:Meter(s:state))
        state.overlay = { [weak self] visible in
            guard let p = self?.panel else { return }
            if visible, let frame = NSScreen.main?.visibleFrame {
                p.setFrameOrigin(NSPoint(x:frame.midX-159,y:frame.minY+52))
                p.orderFrontRegardless()
            } else { p.orderOut(nil) }
        }
        state.present = { [weak self] in self?.show() }
        status = NSStatusBar.system.statusItem(withLength:NSStatusItem.squareLength)
        status.button?.image = NSImage(systemSymbolName:"waveform",accessibilityDescription:"FewerKeys")
        status.button?.target = self
        status.button?.action = #selector(show)
        let menu = NSMenu()
        let appItem = menu.addItem(withTitle:"FewerKeys",action:nil,keyEquivalent:"")
        let appMenu = NSMenu()
        appMenu.addItem(withTitle:"FewerKeys",action:#selector(show),keyEquivalent:"0").target = self
        let quitItem = appMenu.addItem(withTitle:"",action:#selector(NSApplication.terminate(_:)),keyEquivalent:"q")
        state.refreshMenu = { [weak self] in
            guard let self else { return }
            quitItem.title = self.state.t("退出","Quit","終了")+" FewerKeys"
        }
        state.refreshMenu()
        appItem.submenu = appMenu
        NSApp.mainMenu = menu
        state.configure()
        show()
        if CommandLine.arguments.contains("--ui-test") {
            print("Window initialized")
            DispatchQueue.main.asyncAfter(deadline:.now()+0.8) {
                precondition(self.window.isVisible)
                let saved = self.state.language
                for (locale, label) in [(2,"Quit"),(3,"終了"),(1,"退出")] {
                    self.state.language = locale
                    precondition(quitItem.title == label + " FewerKeys")
                }
                self.state.voice = true
                self.state.writer = true
                self.state.output = "previous"
                self.state.raw = "earlier"
                self.state.items = [("earlier", "previous")]
                self.state.startAttempt()
                self.state.failed("no audio")
                precondition(self.state.raw.isEmpty && self.state.output.isEmpty)
                precondition(self.state.items.first?.output == "previous" && self.state.phase == .idle)
                precondition(self.state.notice == "no audio" && !self.panel.isVisible)
                print("UI locale switch and failed recording recovery OK")
                self.state.phase = .recording
                self.state.overlay(true)
                DispatchQueue.main.asyncAfter(deadline:.now()+0.8) {
                    precondition(self.panel.isVisible)
                    self.state.language = saved
                    print("AppKit and floating control smoke test OK")
                    NSApp.terminate(nil)
                }
            }
        }
    }
    func applicationDidBecomeActive(_ notification: Notification) {
        state.accessibility = AXIsProcessTrusted()
    }
    @objc func show() {
        NSApp.activate(ignoringOtherApps:true)
        window.makeKeyAndOrderFront(nil)
    }
    func applicationShouldHandleReopen(_ sender:NSApplication,hasVisibleWindows flag:Bool) -> Bool { show(); return true }
    func applicationShouldTerminate(_ sender:NSApplication) -> NSApplication.TerminateReply {
        if CommandLine.arguments.contains("--ui-test") { print("Quit requested") }
        state.quit()
        return .terminateNow
    }
}
