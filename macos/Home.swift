import SwiftUI
import AppKit

private let jade = Color(red:0.02,green:0.51,blue:0.40)
struct Meter: View {
    @ObservedObject var s: State
    var body: some View {
        HStack(spacing:12) {
            if s.phase == .recording {
                Image(systemName:"mic.fill")
                ProgressView(value:s.level).frame(width:48).tint(.mint)
            } else { ProgressView().controlSize(.small) }
            Text(s.title).font(.callout).monospacedDigit()
            if s.phase == .recording {
                Button { s.finish() } label:{ Image(systemName:"stop.circle.fill") }
                Button { s.finish(cancel:true) } label:{ Image(systemName:"xmark") }
            }
        }.buttonStyle(.plain).foregroundStyle(.white).padding(.horizontal,14).frame(height:46)
            .background(.black.opacity(0.88),in:Capsule())
    }
}

struct Home: View {
    @ObservedObject var s: State
    var body: some View {
        VStack(spacing:16) {
            HStack {
                Image(nsImage:NSApp.applicationIconImage).resizable().frame(width:44,height:44)
                Text("FewerKeys").font(.title.bold())
                Spacer()
                Picker("",selection:$s.language) {
                    if s.language == 0 { Text("Language").tag(0) }
                    Text("简体中文").tag(1)
                    Text("English").tag(2)
                    Text("日本語").tag(3)
                }.labelsHidden().frame(width:120).disabled(s.phase != .idle)
                .onChange(of:s.language) { _,_ in s.notice = ""; s.configure() }
            }
            if s.language == 0 {
                Spacer()
                Image(systemName:"waveform").font(.system(size:48)).foregroundStyle(jade)
                Text("随口写  ·  FewerKeys  ·  こえうち").font(.title2.bold())
                Text("选择语言   /   Choose a language   /   言語を選択")
                HStack {
                    ForEach(Array(["简体中文","English","日本語"].enumerated()),id:\.offset) { i,text in
                        Button(text) { s.language = i+1 }.controlSize(.large)
                    }
                }
                Spacer()
            } else {
                ScrollView {
                    VStack(alignment:.leading,spacing:16) {
                        if s.voice { recorder }
                        if !s.notice.isEmpty { Text(s.notice).foregroundStyle(.primary).textSelection(.enabled) }
                        if let model = s.pendingModel { DownloadView(s:s,model:model) }
                        if s.voice { settings }
                    }.frame(maxWidth:.infinity,alignment:.leading).padding(3)
                }
                HStack {
                    Image(systemName:"lock.shield")
                    Text(s.t("本地处理 · 关闭窗口后仍可听写","On device · Dictate with the window closed","端末内で処理 · 閉じても入力可能"))
                    Spacer()
                    Button(s.t("退出","Quit","終了")) { NSApp.terminate(nil) }
                }.foregroundStyle(.secondary)
            }
        }.padding(22).frame(minWidth:490,minHeight:460).tint(jade)
    }

    var recorder: some View {
        VStack(alignment:.leading,spacing:12) {
            HStack {
                if s.phase == .recording {
                    ProgressView(value:s.level).frame(width:60)
                } else if s.phase != .idle { ProgressView().controlSize(.small) }
                Text(s.title).font(.headline)
                Spacer()
                if s.phase == .recording {
                    Button(s.t("取消","Cancel","キャンセル")) { s.finish(cancel:true) }.keyboardShortcut(.cancelAction)
                    Button(s.t("完成","Finish","完了")) { s.finish() }.buttonStyle(.borderedProminent)
                }
            }
            if s.phase != .recording {
                HStack {
                    Button(s.t("原文","Raw","原文")+"  ⌥\(s.key)") { s.toggle(false) }
                    if s.writer {
                        Button(s.t("AI 整理","AI edit","AI 編集")+"  ⌥⇧\(s.key)") { s.toggle(true) }.buttonStyle(.borderedProminent)
                    }
                }.controlSize(.large).disabled(s.phase != .idle)
            }
            Text(s.output.isEmpty ? s.t("轻按一次开始，再按一次结束。请在录音指示出现后说话。","Press once to start and again to stop. Speak after the mic appears.","一度押して録音、もう一度押して完了。マイク表示後に話してください。") : s.output)
                .textSelection(.enabled).frame(maxWidth:.infinity,minHeight:64,alignment:.topLeading)
                .padding(12).background(Color(nsColor:.textBackgroundColor),in:RoundedRectangle(cornerRadius:10))
            if !s.output.isEmpty {
                HStack {
                    Button(s.t("复制结果","Copy result","結果をコピー")) { s.copy(s.output) }
                    Button(s.t("复制原文","Copy original","原文をコピー")) { s.copy(s.raw) }
                    Spacer()
                    Button(s.t("清除","Clear","消去")) { s.raw = ""; s.output = ""; s.notice = "" }
                }.disabled(s.phase != .idle)
            }
        }.padding().background(jade.opacity(0.09),in:RoundedRectangle(cornerRadius:14))
    }

    var settings: some View {
        VStack(alignment:.leading,spacing:10) {
            if !s.items.isEmpty {
                DisclosureGroup(s.t("本次历史 · 退出清空","Session history · Cleared on quit","履歴 · 終了時に消去")) {
                    ForEach(s.items.indices,id:\.self) { i in
                        Button(String(s.items[i].output.prefix(60))) {
                            s.raw = s.items[i].raw
                            s.output = s.items[i].output
                        }.lineLimit(1)
                    }
                    Button(s.t("清空历史","Clear history","履歴を消去")) { s.items = []; s.raw = ""; s.output = "" }
                }
            }
            Picker(s.t("快捷键","Shortcut","ショートカット"),selection:$s.shortcut) {
                Text("⌥ "+s.t("空格","Space","スペース")).tag(49)
                Text("⌥ D").tag(2)
                Text("⌥ J").tag(38)
            }.pickerStyle(.segmented)
            if !s.keysOK { Text(s.t("快捷键冲突，请换一组。","Shortcut conflict. Select another pair.","別のキーを選択してください。")).foregroundStyle(.orange) }
            Toggle(s.t("用快捷键时，尝试写回原输入框","Insert into the original field on shortcut","ショートカット時に元の入力欄へ挿入"),isOn:$s.automatic)
            if s.automatic {
                Text(s.t("仅在支持的输入框中生效。切换窗口或缺少辅助功能权限时，请手动复制。","Supported fields only. Copy manually if you switch windows or deny Accessibility.","対応する入力欄のみ。画面を切り替えた場合や権限がない場合はコピーしてください。")).foregroundStyle(.secondary)
                Button(s.t("打开辅助功能设置","Open Accessibility settings","アクセシビリティ設定を開く")) {
                    NSWorkspace.shared.open(URL(string:"x-apple.systempreferences:com.apple.preference.security?Privacy_Accessibility")!)
                }
            }
        }.disabled(s.phase != .idle)
    }
}
