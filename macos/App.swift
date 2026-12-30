import SwiftUI
import AVFoundation

@main enum App {
    @MainActor static func main() {
        let args = CommandLine.arguments
        if args.contains("--self-test") { smoke(); return }
        let isSynthetic = args.count == 3 && args[1] == "--synthetic"
        if isSynthetic || args.contains("--download-test") {
            Task.detached {
                do {
                    if isSynthetic { try await synthetic(args[2]) }
                    else { try await downloadTests() }
                    exit(0)
                }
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

enum Phase { case idle, permission, recording, decoding, editing }

enum Page: CaseIterable { case dictate, history, personalize, models, settings }

struct Entry: Identifiable {
    let id = UUID()
    let raw: String
    let output: String
    let time = Date()
}

struct Transfer {
    enum Status { case idle, active, pausing, cancelling, paused, cancelled, failed }
    var status: Status = .idle
    var update = DownloadUpdate()
    var importing = false
    var busy: Bool { status == .active || status == .pausing || status == .cancelling }
    var canPause: Bool {
        status == .active && !importing && (update.phase == .downloading || update.phase == .waiting)
    }
}

@MainActor final class State: ObservableObject {
    static let isUITest = CommandLine.arguments.contains("--ui-test")
    private static let preferences: UserDefaults? = isUITest ? nil : .standard
    @Published var language = State.preferences?.integer(forKey:"locale") ?? 0 {
        didSet {
            Self.preferences?.set(language,forKey:"locale")
            notice = ""
            configure()
            translateEditMenu()
            NSApp.mainMenu?.items.first?.submenu?.item(withTag:101)?.title = t("退出","Quit","終了")+" FewerKeys"
        }
    }
    let learning = LocalLearning(store:State.isUITest ? nil : LearningStore())
    let noise = NoiseController()
    @Published var testingNoise = false
    @Published var editableTake = false
    @Published var reviewingText = false
    private var takeScope: String?
    @Published var phase = Phase.idle
    @Published var raw = ""
    @Published var output = ""
    @Published var notice = ""
    @Published var level = 0.0
    @Published private(set) var transfer = Transfer()
    @Published var writerSource: TransferSource = .auto
    @Published var seconds = 0
    @Published var voice = !State.isUITest && Model.voice.installed
    @Published var writer = !State.isUITest && Model.writer.installed
    @Published var automatic = State.preferences?.object(forKey:"automatic") as? Bool ?? true {
        didSet { Self.preferences?.set(automatic,forKey:"automatic") }
    }
    @Published var keysOK = true
    @Published var shortcut = State.preferences?.object(forKey:"key") as? Int ?? 49 {
        didSet { Self.preferences?.set(shortcut,forKey:"key"); configure() }
    }
    @Published var page: Page = .dictate
    @Published var items = [Entry]()
    @Published var useEditor = false
    var useAI: Bool { writer && useEditor }
    func restore(_ entry: Entry) {
        guard phase == .idle else { return }
        editableTake = false
        reviewingText = false
        raw = entry.raw
        output = entry.output
        notice = ""
        page = .dictate
    }
    func clearResult() {
        guard phase == .idle else { return }
        editableTake = false
        reviewingText = false
        raw = ""
        output = ""
        notice = ""
    }
    private var hotInsertionRequested = false
    var smart = false
    var destination: Destination?
    let recognizer = Recognizer()
    let editor = Writer()
    var microphone: Microphone?
    var keys: Keys?
    var ticker: Task<Void,Never>?
    private var download: Task<Void,Never>?
    private var transferID: UUID?
    var present: () -> Void = {}
    var overlay: (Bool) -> Void = {_ in}
    init() {
        if !Self.isUITest { restoreProgress() }
        useEditor = writer
        page = voice ? .dictate : .models
    }
    var title: String {
        switch phase {
        case .idle: return t("准备就绪","Ready","準備完了")
        case .permission: return t("等待麦克风权限","Allow microphone access","マイクの許可を待っています")
        case .recording: return "\(seconds) / 90 s · " + t("正在听","Listening","録音中")
        case .decoding: return t("加载模型并识别…","Loading & transcribing…","モデル読み込み・認識中…")
        case .editing: return t("本地 AI 整理中…","Editing locally…","端末内で編集中…")
        }
    }
    var key: String { shortcut == 49 ? t("空格","Space","スペース") : (shortcut == 2 ? "D" : "J") }
    func t(_ zh:String,_ en:String,_ ja:String) -> String { language == 2 ? en : (language == 3 ? ja : zh) }
    func translateEditMenu() {
        guard let root = NSApp.mainMenu?.items.last, let menu = root.submenu, menu.items.count == 6 else { return }
        root.title = t("编辑","Edit","編集")
        menu.title = root.title
        let titles = [t("撤销","Undo","取り消す"),t("重做","Redo","やり直す"),t("剪切","Cut","カット"),
                      t("复制","Copy","コピー"),t("粘贴","Paste","ペースト"),t("全选","Select All","すべて選択")]
        for (item,title) in zip(menu.items,titles) { item.title = title }
    }
    func configure() {
        guard !Self.isUITest, language != 0, voice else { return }
        if keys == nil {
            keys = Keys()
            keys?.action = { [weak self] smart in self?.toggle(smart, hot:true) }
        }
        keysOK = keys?.configure(shortcut) == true
    }
    var pendingModel: Model? {
        if !voice { return .voice }
        return writer ? nil : .writer
    }
    private func restoreProgress() {
        let saved = pendingModel?.partialBytes ?? 0
        transfer = Transfer(status:saved > 0 ? .paused : .idle, update:DownloadUpdate(done:saved))
    }
    func install(_ model: Model, importing url: URL? = nil) {
        let source: TransferSource = model == .voice ? .primary : writerSource
        startTransfer(model, importing:url != nil) { progress in
            try await model.install(source:source, importing:url, progress:progress)
        }
    }
    // Only the worker's completion releases the download slot. Pause and cancel
    // can take time while network handles and partial files are being closed.
    fileprivate func startTransfer(_ model: Model, importing: Bool,
        operation: @escaping (@escaping @Sendable (DownloadUpdate) -> Void) async throws -> Void) {
        guard model == pendingModel, download == nil else { return }
        let id = UUID()
        transferID = id
        let initial = DownloadUpdate(phase:importing ? .importing : .downloading,
                                     done:importing ? 0 : transfer.update.done,
                                     source:model == .writer && writerSource == .mirror ? .mirror : .primary)
        transfer = Transfer(status:.active, update:initial, importing:importing)
        download = Task {
            defer {
                transferID = nil
                download = nil
            }
            do {
                try Task.checkCancellation()
                try await operation { [weak self] value in
                    Task { @MainActor in
                        guard let self, self.transferID == id, self.transfer.status == .active else { return }
                        self.transfer.update = value
                    }
                }
                if model == .voice {
                    voice = Model.voice.installed
                    if voice && page == .models { page = .dictate }
                    configure()
                } else {
                    writer = Model.writer.installed
                    useEditor = writer
                }
                restoreProgress()
            } catch {
                let saved = Self.isUITest ? transfer.update.done : model.partialBytes
                let source = transfer.update.source
                if Task.isCancelled {
                    let paused = transfer.status == .pausing
                    transfer = Transfer(status:paused ? .paused : .cancelled, update:DownloadUpdate(done:saved))
                } else {
                    let code = (error as? DownloadFailure)?.code ?? (importing ? "IMPORT" : "TRANSFER")
                    transfer = Transfer(status:.failed, update:DownloadUpdate(done:saved, source:source, code:code),
                                        importing:importing)
                }
            }
        }
    }
    func stopTransfer(pausing: Bool = false) {
        guard let download, transfer.status == .active, !pausing || transfer.canPause else { return }
        transfer.status = pausing ? .pausing : .cancelling
        download.cancel()
    }
    func toggle(_ useAI: Bool, hot:Bool = false) {
        if phase == .recording { finish(); return }
        if hot && (testingNoise || reviewingText) { present(); return }
        guard phase == .idle, !testingNoise, !reviewingText, voice, language != 0 else { return }
        guard !useAI || writer else {
            notice = t("请先下载 4B 整理模型，或使用原文。","Download 4B first or use raw dictation.","先に 4B を取得するか、原文入力を選んでください。")
            page = .dictate
            present()
            return
        }
        learning.resetTake()
        editableTake = false
        smart = useAI
        hotInsertionRequested = hot && automatic
        destination = hotInsertionRequested ? Destination.current() : nil
        // A missing or unauthorized target must not inherit the pad's vocabulary.
        takeScope = nil
        if learning.enabled {
            if !hot { takeScope = LocalLearning.pad }
            else if let target = destination, let bundle = NSRunningApplication(processIdentifier:target.pid)?.bundleIdentifier,
                    learning.allowed(bundle) { takeScope = bundle }
        }
        notice = ""
        phase = .permission
        Task {
            guard await AVCaptureDevice.requestAccess(for:.audio) else {
                phase = .idle
                destination = nil
                notice = t("请在系统设置的隐私与安全性中允许麦克风。","Allow Microphone in System Settings → Privacy & Security.","システム設定の「プライバシーとセキュリティ」でマイクを許可してください。")
                page = .dictate
                present()
                return
            }
            let mic = Microphone()
            do { try mic.start() } catch { failed(); return }
            microphone = mic
            seconds = 0
            level = 0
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
        destination = nil
        page = .dictate
        present()
    }
    func finish(cancel:Bool = false) {
        guard let mic = microphone, phase == .recording else { return }
        ticker?.cancel()
        ticker = nil
        let captured = mic.end()
        microphone = nil
        if cancel { phase = .idle; overlay(false); destination = nil; return }
        phase = .decoding
        Task {
            do {
                let text = try await recognizer.recognize(noise.filter(captured))
                raw = text
                output = text
                var review = false
                if smart {
                    phase = .editing
                    do {
                        let context = learning.context(text,scope:takeScope)
                        output = try await editor.edit(text,context:context)
                        learning.recordUse(context,output:output)
                    }
                    catch {
                        review = true
                        notice = t("整理未完成，已保留原文。","Editing failed. Original preserved.","編集できなかったため、原文を保持しました。")
                    }
                }
                items.insert(Entry(raw:text,output:output),at:0)
                items = Array(items.prefix(10))
                let single = Destination.singleLine(output)
                var prepared = false
                if !review, let scope = takeScope, learning.allowed(scope), let target = destination,
                   NSRunningApplication(processIdentifier:target.pid)?.bundleIdentifier == scope {
                    prepared = learning.watch.prepare(target,output:single)
                }
                let inserted = !review && (destination?.insert(output) == true)
                if inserted, let scope = takeScope {
                    if prepared { learning.observe(scope,original:single) }
                    else { learning.skip(scope) }
                } else {
                    learning.watch.cancel()
                }
                editableTake = takeScope == LocalLearning.pad && learning.enabled
                takeScope = nil
                destination = nil
                phase = .idle
                overlay(false)
                if !inserted {
                    page = .dictate
                    if !review && hotInsertionRequested {
                        notice = t("未能自动输入，请复制结果。","Couldn’t insert automatically. Copy the result.","自動入力できませんでした。結果をコピーしてください。")
                    }
                    present()
                } else {
                    notice = t("已发送到原输入框，请核对。","Sent to original field. Check the result.","元の入力欄に送信しました。ご確認ください。")
                }
            } catch { failed() }
        }
    }
    func copy(_ text:String, notify:Bool = true) {
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setString(text,forType:.string)
        if notify { notice = t("已复制","Copied","コピーしました") }
    }
    func quit() {
        noise.cancel(self)
        learning.resetTake()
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
        window = NSWindow(contentRect:NSRect(x:0,y:0,width:896,height:628), styleMask:[.titled,.closable,.miniaturizable,.resizable],backing:.buffered,defer:false)
        window.title = "FewerKeys"
        window.isReleasedWhenClosed = false
        window.delegate = self
        window.contentView = NSHostingView(rootView:Home(s:state))
        window.contentMinSize = NSSize(width:716,height:488)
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
        appMenu.addItem(withTitle:state.t("退出","Quit","終了")+" FewerKeys",action:#selector(NSApplication.terminate(_:)),keyEquivalent:"q").tag = 101
        appItem.submenu = appMenu
        let edit = menu.addItem(withTitle:"Edit",action:nil,keyEquivalent:"")
        let actions = NSMenu(title:"Edit")
        edit.submenu = actions
        for (title, action, key) in [("Undo","undo:","z"),("Redo","redo:","Z"),
             ("Cut","cut:","x"),("Copy","copy:","c"),("Paste","paste:","v"),("Select All","selectAll:","a")] {
            actions.addItem(withTitle:title,action:Selector(action),keyEquivalent:key)
        }
        NSApp.mainMenu = menu
        state.translateEditMenu()
        state.configure()
        show()
        if State.isUITest { Task { await checkUI() } }
    }
    // Only --ui-test uses this path. Its state is synthetic and never loads user preferences.
    private func captureUI(_ name:String) throws {
        guard State.isUITest, let path = ProcessInfo.processInfo.environment["FEWERKEYS_UI_DIR"], !path.isEmpty else { return }
        let directory = URL(fileURLWithPath:path,isDirectory:true)
        try FileManager.default.createDirectory(at:directory,withIntermediateDirectories:true)
        guard let view = window.contentView, let image = view.bitmapImageRepForCachingDisplay(in:view.bounds)
        else { throw CocoaError(.fileWriteUnknown) }
        view.cacheDisplay(in:view.bounds,to:image)
        guard let data = image.representation(using:.png,properties:[:]) else { throw CocoaError(.fileWriteUnknown) }
        try data.write(to:directory.appendingPathComponent(name + ".png"))
    }
    private func checkUI() async {
        print("Window initialized")
        noiseTests()
        editRangeTests()
        learningTests()
        state.testingNoise = true
        state.voice = true
        state.language = 1
        state.toggle(false)
        precondition(state.phase == .idle)
        state.voice = false
        state.language = 0
        state.testingNoise = false
        try? await Task.sleep(for:.milliseconds(800))
        precondition(window.isVisible)
        precondition(state.language == 0 && state.page == .models && state.pendingModel == .voice)
        state.language = 1
        try? await Task.sleep(for:.milliseconds(200))
        state.voice = true
        state.page = .dictate
        state.writer = false
        state.startTransfer(.writer, importing:false) { report in
            report(DownloadUpdate(done:850_000_000, speed:5_000_000, source:.mirror))
            do { try await Task.sleep(for:.seconds(30)) }
            catch {
                report(DownloadUpdate()) // A late update must not reset the saved count.
                throw error
            }
        }
        state.phase = .recording
        state.level = 0.7
        state.page = .models
        state.overlay(true)
        try? await Task.sleep(for:.milliseconds(800))
        precondition(panel.isVisible && state.transfer.canPause)
        precondition(state.transfer.update.source == .mirror)
        state.stopTransfer(pausing:true)
        state.startTransfer(.writer, importing:false) { _ in preconditionFailure("Overlapping transfers") }
        try? await Task.sleep(for:.milliseconds(400))
        precondition(state.transfer.status == .paused && state.transfer.update.done == 850_000_000)
        state.startTransfer(.writer, importing:false) { report in
            report(DownloadUpdate(phase:.waiting, done:850_000_000, retry:1, wait:2, code:"TIMEOUT"))
            try await Task.sleep(for:.milliseconds(400))
            throw DownloadFailure(code:"TIMEOUT")
        }
        try? await Task.sleep(for:.milliseconds(800))
        precondition(state.transfer.status == .failed && state.transfer.update.code == "TIMEOUT")
        precondition(state.phase == .recording && panel.isVisible)
        state.overlay(false)
        state.phase = .idle
        window.appearance = NSAppearance(named:.aqua)
        let sample = Entry(raw:"Tomorrow, no, today.",output:"Today.")
        state.items = [sample]
        state.writer = true
        state.useEditor = true
        precondition(state.useAI && state.pendingModel == nil)
        precondition(!state.learning.enabled)
        for locale in 1...3 {
            state.language = locale
            window.setContentSize(locale == 2 ? window.contentMinSize : NSSize(width:896,height:628))
            for page in Page.allCases {
                state.page = page
                try? await Task.sleep(for:.milliseconds(160))
                window.contentView?.layoutSubtreeIfNeeded()
                precondition(window.isVisible && state.page == page)
                if locale == 1 {
                    do {
                        if page == .dictate { try captureUI("home") }
                        if page == .models { try captureUI("models") }
                        if page == .history { try captureUI("history") }
                        if page == .personalize {
                            try captureUI("personalize")
                            state.learning.setEnabled(true)
                            state.learning.correction(LocalLearning.pad, original:"请缺了会议时间。",edited:"请确认会议时间。")
                            try? await Task.sleep(for:.milliseconds(220))
                            try captureUI("learning")
                            state.learning.clear()
                        }
                        if page == .settings { try captureUI("settings") }
                    } catch { fatalError("QA image failed: \(error)") }
                }
            }
            state.page = .history
            state.phase = .editing
            state.restore(sample)
            precondition(state.page == .history && state.output.isEmpty)
            state.phase = .idle
            state.restore(sample)
            precondition(state.page == .dictate && state.output == sample.output && state.raw == sample.raw)
            try? await Task.sleep(for:.milliseconds(180))
            state.clearResult()
            precondition(state.output.isEmpty && state.raw.isEmpty && state.items.count == 1)
        }
        print("Three locales, five pages, history, background transfer and floating controls OK")
        NSApp.terminate(nil)
    }
    @objc func show() {
        NSApp.activate(ignoringOtherApps:true)
        window.makeKeyAndOrderFront(nil)
    }
    func windowWillClose(_ notification:Notification) {
        if notification.object as? NSWindow === window { state.noise.cancel(state) }
    }
    func windowWillMiniaturize(_ notification:Notification) {
        if notification.object as? NSWindow === window { state.noise.cancel(state) }
    }
    func applicationShouldHandleReopen(_ sender:NSApplication,hasVisibleWindows flag:Bool) -> Bool { show(); return true }
    func applicationShouldTerminate(_ sender:NSApplication) -> NSApplication.TerminateReply {
        if CommandLine.arguments.contains("--ui-test") { print("Quit requested") }
        state.quit()
        return .terminateNow
    }
}
