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

enum Phase { case idle, permission, recording, decoding, editing, downloading }
@MainActor final class State: ObservableObject {
    @Published var language = UserDefaults.standard.integer(forKey:"locale") {
        didSet { UserDefaults.standard.set(language,forKey:"locale") }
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
    var overlay: (Bool) -> Void = {_ in}
    var title: String {
        switch phase {
        case .idle: return t("准备就绪","Ready","準備完了")
        case .downloading: return t("下载并校验模型","Downloading & verifying","ダウンロード・検証中")
        case .permission: return t("等待麦克风权限","Allow microphone access","マイクの許可を待っています")
        case .recording: return "\(seconds) / 90 s · " + t("正在听","Listening","録音中")
        case .decoding: return t("加载模型并识别…","Loading & transcribing…","モデル読み込み・認識中…")
        case .editing: return t("本地 AI 整理中…","Editing locally…","端末内で編集中…")
        }
    }
    var key: String { shortcut == 49 ? t("空格","Space","スペース") : (shortcut == 2 ? "D" : "J") }
    func t(_ zh:String,_ en:String,_ ja:String) -> String { language == 2 ? en : (language == 3 ? ja : zh) }
    func configure() {
        guard language != 0, voice else { return }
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
                voice = Model.voice.installed
                writer = Model.writer.installed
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
    func toggle(_ useAI: Bool, hot:Bool = false) {
        if phase == .recording { finish(); return }
        guard phase == .idle, voice, language != 0 else { return }
        guard !useAI || writer else {
            notice = t("请先下载 4B 整理模型，或使用原文。","Download 4B first or use raw dictation.","先に 4B を取得するか、原文入力を選んでください。")
            present()
            return
        }
        smart = useAI
        destination = hot && automatic ? Destination.current() : nil
        notice = ""
        phase = .permission
        Task {
            guard await AVCaptureDevice.requestAccess(for:.audio) else {
                phase = .idle
                notice = t("请在系统设置的隐私与安全性中允许麦克风。","Allow Microphone in System Settings → Privacy & Security.","システム設定の「プライバシーとセキュリティ」でマイクを許可してください。")
                present()
                return
            }
            let mic = Microphone()
            do { try mic.start() } catch { failed(); return }
            microphone = mic
            seconds = 0
            phase = .recording
            overlay(true)
            let start = ProcessInfo.processInfo.systemUptime
            ticker = Task {
                while !Task.isCancelled && phase == .recording {
                    seconds = Int(ProcessInfo.processInfo.systemUptime-start)
                    level = mic.meter()
                    if seconds >= 90 { finish(); break }
                    try? await Task.sleep(for:.milliseconds(80))
                }
            }
        }
    }
    func failed() {
        phase = .idle
        overlay(false)
        notice = t("未能识别。请检查麦克风、音量和可用内存。","Check your microphone, input level and free memory.","マイク、音量、空きメモリをご確認ください。")
        present()
    }
    func finish(cancel:Bool = false) {
        guard let mic = microphone, phase == .recording else { return }
        ticker?.cancel()
        ticker = nil
        let audio = mic.end()
        microphone = nil
        if cancel { phase = .idle; overlay(false); destination = nil; return }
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
                    catch {
                        review = true
                        notice = t("整理未完成，已保留原文。","Editing failed. Original preserved.","編集できなかったため、原文を保持しました。")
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
            } catch { failed() }
        }
    }
    func copy(_ text:String) {
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setString(text,forType:.string)
        notice = t("已复制","Copied","コピーしました")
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
        appMenu.addItem(withTitle:state.t("退出","Quit","終了")+" FewerKeys",action:#selector(NSApplication.terminate(_:)),keyEquivalent:"q")
        appItem.submenu = appMenu
        NSApp.mainMenu = menu
        state.configure()
        show()
        if CommandLine.arguments.contains("--ui-test") {
            print("Window initialized")
            DispatchQueue.main.asyncAfter(deadline:.now()+0.8) {
                precondition(self.window.isVisible)
                self.state.language = 1
                self.state.voice = true
                self.state.writer = true
                self.state.phase = .recording
                self.state.overlay(true)
                DispatchQueue.main.asyncAfter(deadline:.now()+0.8) {
                    precondition(self.panel.isVisible)
                    print("AppKit and floating control smoke test OK")
                    NSApp.terminate(nil)
                }
            }
        }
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
