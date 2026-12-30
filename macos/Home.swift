import SwiftUI
import AppKit

private let jade = Color(red:0.025,green:0.47,blue:0.38)
private let paper = Color(nsColor:.textBackgroundColor)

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
                    .accessibilityLabel(s.t("完成","Finish","完了"))
                Button { s.finish(cancel:true) } label:{ Image(systemName:"xmark") }
                    .accessibilityLabel(s.t("取消录音","Cancel recording","録音をキャンセル"))
            }
        }.buttonStyle(.plain).foregroundStyle(.white).padding(.horizontal,14).frame(height:46)
            .background(.black.opacity(0.88),in:Capsule())
    }
}

struct Home: View {
    @ObservedObject var s: State
    var body: some View {
        Group {
            if s.language == 0 { welcome }
            else {
                HStack(spacing:0) {
                    sidebar.disabled(s.reviewingText)
                    Divider()
                    ScrollView {
                        VStack(alignment:.leading,spacing:20) {
                            HStack {
                                Text(title(s.page)).font(.system(size:24,weight:.bold))
                                Spacer()
                                if s.page == .dictate && s.writer && s.phase == .idle {
                                    Picker(s.t("听写模式","Mode","入力モード"),selection:$s.useEditor) {
                                        Text(s.t("原文","Raw","原文")).tag(false)
                                        Text(s.t("AI 整理","AI edit","AI 編集")).tag(true)
                                    }.labelsHidden().pickerStyle(.segmented).frame(width:163)
                                }
                            }
                            switch s.page {
                            case .dictate: DictationView(s:s)
                            case .models: ModelsView(s:s)
                            case .settings: SettingsView(s:s)
                            case .personalize: PersonalizeView(s:s,learning:s.learning).disabled(s.phase != .idle)
                            case .history: HistoryView(s:s)
                            }
                        }
                        .frame(maxWidth:700,alignment:.leading).padding(28)
                        .frame(maxWidth:.infinity)
                    }.id(s.page).background(paper)
                }
            }
        }.frame(minWidth:716,maxWidth:.infinity,minHeight:488,maxHeight:.infinity).tint(jade)
    }

    private var welcome: some View {
        VStack(spacing:21) {
            Image(nsImage:NSApp.applicationIconImage).resizable().frame(width:76,height:76)
            Text("随口写  ·  FewerKeys  ·  こえうち").font(.title.bold())
            Text("选择语言   /   Choose a language   /   言語を選択").foregroundStyle(.secondary)
            HStack(spacing:12) {
                ForEach(Array(["简体中文","English","日本語"].enumerated()),id:\.offset) { i,text in
                    Button { s.language = i+1 } label:{ Text(text).frame(width:98) }
                        .controlSize(.large)
                }
            }
        }
    }

    private func title(_ page:Page) -> String {
        switch page {
        case .dictate: return s.t("听写","Dictate","音声入力")
        case .history: return s.t("历史记录","History","履歴")
        case .personalize: return s.t("个性化","Personalize","個人設定")
        case .models: return s.t("模型","Models","モデル")
        case .settings: return s.t("设置","Settings","設定")
        }
    }

    private func link(_ page:Page, _ icon:String) -> some View {
        let selected = s.page == page
        return Button {
            s.page = page
        } label: {
            HStack(spacing:11) {
                Image(systemName:icon).frame(width:18)
                Text(title(page)).fontWeight(selected ? .semibold : .regular)
                Spacer()
                if page == .models && s.pendingModel != nil && (s.transfer.busy || s.transfer.status == .failed) {
                    if s.transfer.busy { ProgressView().controlSize(.mini) }
                    else { Image(systemName:"exclamationmark.circle.fill").foregroundStyle(.orange) }
                }
                if page == .dictate && s.phase == .recording {
                    Circle().fill(.red).frame(width:8,height:8)
                }
            }.padding(.horizontal,13).frame(height:39)
                .foregroundStyle(selected ? accent : Color.primary)
                .background(jade.opacity(selected ? 0.13 : 0),in:RoundedRectangle(cornerRadius:10))
                .contentShape(Rectangle())
        }.buttonStyle(.plain)
            .accessibilityAddTraits(selected ? .isSelected : [])
    }

    @Environment(\.colorScheme) private var scheme
    private var accent: Color { scheme == .dark ? .mint : jade }
    private var sidebar: some View {
        VStack(alignment:.leading,spacing:6) {
            HStack(spacing:7) {
                Image(nsImage:NSApp.applicationIconImage).resizable().frame(width:34,height:34)
                Text("FewerKeys").font(.system(size:17,weight:.semibold))
            }.padding(.horizontal,7).padding(.bottom,18)
            link(.dictate,"waveform").disabled(!s.voice)
            link(.history,"clock.arrow.circlepath").disabled(!s.voice)
            link(.personalize,"person.crop.circle")
            link(.models,"square.3.layers.3d")
            Spacer()
            link(.settings,"gearshape")
            Divider().padding(.vertical,7)
            HStack {
                VStack(alignment:.leading,spacing:5) {
                    HStack(spacing:6) {
                        Circle().fill(jade).frame(width:7,height:7)
                        Text(s.t("本地处理","On device","端末内で処理")).font(.headline)
                    }
                    Text(s.voice ? (s.writer ? "0.6B + 4B" : "ASR 0.6B") : s.t("待安装","Setup","未設定"))
                        .font(.callout).foregroundStyle(.secondary)
                }
                Spacer()
                Button { NSApp.terminate(nil) } label:{ Image(systemName:"power").padding(6) }
                    .buttonStyle(.plain).help(s.t("退出","Quit","終了")+" FewerKeys")
                    .accessibilityLabel(s.t("退出","Quit","終了"))
            }.padding(.horizontal,9)
        }.padding(.horizontal,12).padding(.vertical,22).frame(width:178)
            .background(jade.opacity(0.045)).background(paper)
    }
}

// The side bars are quiet while processing. During capture their height follows the live mic level.
private struct Wave: View {
    let level: Double
    var body: some View {
        Canvas { context, size in
            let n = max(2,Int(size.width / 6))
            for i in 0..<n {
                let x = CGFloat(i) / CGFloat(n-1)
                let ripple = 0.45 * abs(sin(31.0 * Double(x)))
                let pattern = CGFloat(0.25 + ripple + 0.3 * abs(cos(49.0 * Double(x))))
                let h = 3 + CGFloat(level) * x * pattern * (size.height-3)
                let bar = CGRect(x:x*(size.width-3),y:(size.height-h)/2,width:3,height:h)
                context.fill(Path(roundedRect:bar,cornerRadius:1.5),with:.color(.mint.opacity(0.24 + 0.68 * Double(x))))
            }
        }.frame(height:66).accessibilityHidden(true)
    }
}

private struct DictationView: View {
    @ObservedObject var s: State
    private var listening: Bool { s.phase == .recording }
    private var ready: Bool { s.phase == .idle }
    private var action: String {
        if listening { return s.t("完成录音","Finish recording","録音を終了") }
        return s.t("点击开始听写","Click to dictate","クリックして音声入力")
    }
    private var amplitude: Double { listening ? s.level : (ready ? 0.8 : 0) }

    var body: some View {
        VStack(alignment:.leading,spacing:18) {
            recorder.disabled(s.reviewingText || s.testingNoise)
            if !s.notice.isEmpty {
                Text(s.notice).font(.callout).foregroundStyle(.secondary).textSelection(.enabled)
            }
            result
            LearningNotice(s:s,learning:s.learning)
            if !s.keysOK && !s.reviewingText {
                Button(s.t("快捷键冲突，前往设置","Shortcut conflict · Open settings","キーが競合しています。設定を開く")) { s.page = .settings }
            }
            if !s.writer { optionalModel.disabled(s.reviewingText) }
        }
    }

    private var trigger: some View {
        Button { s.toggle(s.useAI) } label: {
            ZStack {
                Circle().stroke((listening ? Color.red : jade).opacity(0.12),lineWidth:8)
                Circle().fill(listening ? Color.red : jade).padding(7)
                if ready || listening {
                    Image(systemName:listening ? "stop.fill" : "mic.fill")
                        .font(.system(size:29,weight:.medium)).foregroundStyle(.white)
                } else {
                    ProgressView().controlSize(.regular).environment(\.colorScheme,.dark)
                }
            }.frame(width:91,height:91).contentShape(Circle())
        }.buttonStyle(.plain).disabled(!ready && !listening)
            .accessibilityLabel(ready || listening ? action : s.title)
            .help(ready || listening ? action : s.title)
    }

    private var recorder: some View {
        VStack(spacing:15) {
            HStack(spacing:18) {
                Wave(level:amplitude)
                trigger
                Wave(level:amplitude).scaleEffect(x:-1,y:1)
            }.padding(.horizontal,14)
            if ready || listening {
                Button(action) { s.toggle(s.useAI) }
                    .buttonStyle(.plain).font(.title3.bold())
            } else { Text(s.title).font(.title3.bold()) }
            HStack(spacing:18) {
                if ready {
                    shortcut(false)
                    if s.writer { shortcut(true) }
                } else if listening {
                    Text(s.title).monospacedDigit()
                    Button(s.t("取消","Cancel","キャンセル")) { s.finish(cancel:true) }.keyboardShortcut(.cancelAction)
                }
            }.frame(height:26)
        }.padding(26).frame(maxWidth:.infinity)
            .background(LinearGradient(colors:[jade.opacity(0.10),jade.opacity(0.04)],startPoint:.top,endPoint:.bottom),
                        in:RoundedRectangle(cornerRadius:18))
    }

    private func shortcut(_ edit: Bool) -> some View {
        Button { s.toggle(edit) } label: {
            HStack(spacing:7) {
                Text((edit ? "⌥ ⇧ " : "⌥ ") + s.key).fontWeight(.medium)
                    .padding(.vertical,4).padding(.horizontal,8)
                    .background(paper,in:RoundedRectangle(cornerRadius:5))
                Text(edit ? s.t("AI 整理","AI edit","AI 編集") : s.t("原文","Raw","原文"))
                    .foregroundStyle(.secondary)
            }.contentShape(Rectangle())
        }.buttonStyle(.plain)
    }

    private var result: some View {
        VStack(alignment:.leading,spacing:14) {
            if s.output.isEmpty {
                Text(s.t("在这里试说一句，或在其他应用的输入框按快捷键听写。",
                         "Try a sentence here, or use a shortcut in another app’s text field.",
                         "ここで試すか、他のアプリの入力欄でショートカットを押してください。"))
                    .foregroundStyle(.secondary)
            } else {
                HStack {
                    Button(s.t("复制结果","Copy result","結果をコピー")) { s.copy(s.output) }
                        .buttonStyle(.borderedProminent)
                    Button(s.t("复制原文","Copy original","原文をコピー")) { s.copy(s.raw) }
                    Spacer()
                    Button(s.t("清除","Clear","消去")) { s.clearResult() }
                }.disabled(!ready || s.reviewingText)
                EditableResult(s:s,learning:s.learning)
                if s.output != s.raw {
                    DisclosureGroup(s.t("查看原文","Show original","原文を見る")) {
                        Text(s.raw).textSelection(.enabled).frame(maxWidth:.infinity,alignment:.leading).padding(.top,7)
                    }.id(s.raw)
                }
            }
        }.frame(maxWidth:.infinity,minHeight:84,alignment:.topLeading)
            .padding(16).overlay(RoundedRectangle(cornerRadius:12).stroke(Color.secondary.opacity(0.25)))
    }

    private var optionalModel: some View {
        Button { s.page = .models } label: {
            HStack(spacing:10) {
                Image(systemName:"wand.and.stars")
                Text(s.t("本地 AI 整理","On-device AI editing","端末内で AI 編集")).fontWeight(.medium)
                Spacer()
                if s.transfer.busy {
                    ProgressView(value:Double(s.transfer.update.done),total:Double(Model.writer.length)).frame(width:80)
                } else if s.transfer.status == .failed {
                    Text(s.t("下载失败，查看详情","Download failed · Details","取得失敗・詳細")).foregroundStyle(.orange)
                } else {
                    Text(s.t("查看 4B 模型","View 4B model","4B モデルを見る")).foregroundStyle(.secondary)
                }
                Image(systemName:"chevron.right").font(.caption)
            }.padding(.vertical,9).contentShape(Rectangle())
        }.buttonStyle(.plain)
    }
}

private struct HistoryView: View {
    @ObservedObject var s: State
    @SwiftUI.State private var confirmClear = false
    @SwiftUI.State private var copied: UUID?
    private var clear: String { s.t("清空历史","Clear history","履歴を消去") }
    var body: some View {
        VStack(alignment:.leading,spacing:16) {
            HStack {
                Text(s.t("仅保留最近 10 条，退出时清空。","Last 10 entries · Cleared on quit","直近 10 件のみ。終了時に消去します。"))
                    .foregroundStyle(.secondary)
                Spacer()
                if !s.items.isEmpty {
                    Button(clear, role:.destructive) { confirmClear = true }
                        .disabled(s.phase != .idle)
                        .confirmationDialog(clear,isPresented:$confirmClear) {
                            Button(clear,role:.destructive) { s.items.removeAll(); s.clearResult() }
                            Button(s.t("取消","Cancel","キャンセル"),role:.cancel) {}
                        } message: {
                            Text(s.t("同时清除当前听写结果。","The current result will also be cleared.","現在の入力結果も消去します。"))
                        }
                }
            }
            if s.items.isEmpty {
                VStack(spacing:12) {
                    Image(systemName:"clock.arrow.circlepath").font(.largeTitle).foregroundStyle(.secondary)
                    Text(s.t("还没有听写记录","No dictations yet","履歴はありません")).font(.headline)
                    Button(s.t("前往听写","Go to Dictate","音声入力へ")) { s.page = .dictate }
                }.frame(maxWidth:.infinity,minHeight:248)
            }
            ForEach(s.items) { item in
                Divider()
                entry(item)
            }
        }
    }

    private func entry(_ item: Entry) -> some View {
        VStack(alignment:.leading,spacing:10) {
            HStack {
                Text(item.time,style:.time).monospacedDigit().foregroundStyle(.secondary)
                Spacer()
                Button(copied == item.id ? s.t("已复制","Copied","コピー済み") : s.t("复制","Copy","コピー")) {
                    s.copy(item.output,notify:false)
                    copied = item.id
                }
                Button(s.t("在听写中打开","Open in Dictate","音声入力で開く")) { s.restore(item) }
            }.disabled(s.phase != .idle)
            Text(item.output).font(.system(size:15)).textSelection(.enabled).lineSpacing(3)
            if item.raw != item.output {
                DisclosureGroup(s.t("查看原文","Show original","原文を見る")) {
                    Text(item.raw).textSelection(.enabled).foregroundStyle(.secondary)
                        .frame(maxWidth:.infinity,alignment:.leading).padding(.top,6)
                }
            }
        }
    }
}

private struct ModelsView: View {
    @ObservedObject var s: State
    var body: some View {
        VStack(alignment:.leading,spacing:17) {
            if s.voice { installed(.voice) }
            if s.voice && s.writer { installed(.writer) }
            if let model = s.pendingModel {
                DownloadView(s:s,model:model).id(model)
            }
            if s.voice {
                Button {
                    s.page = .dictate
                } label: {
                    Label(s.t("前往听写","Go to Dictate","音声入力へ"),systemImage:"waveform")
                }.controlSize(.large).buttonStyle(.borderedProminent)
            }
        }
    }

    private func installed(_ model: Model) -> some View {
        VStack(alignment:.leading,spacing:11) {
            HStack {
                Image(systemName:model == .voice ? "waveform" : "wand.and.stars").foregroundStyle(.tint)
                Text(model == .voice ? "Qwen3-ASR 0.6B" : "Qwen3 4B").font(.headline)
                Spacer()
                Label(s.t("已安装","Installed","取得済み"),systemImage:"checkmark.circle.fill")
                    .font(.callout).foregroundStyle(.secondary)
            }
            Text(model == .voice ?
                 s.t("将语音转为文字。","Transcribe your voice on this Mac.","話した内容を文字に変換します。") :
                 s.t("整理口头重复和改口，保留原意。","Clean up repetitions and self-corrections.","繰り返しや言い直しを整えます。"))
                .foregroundStyle(.secondary)
            DisclosureGroup(s.t("模型详情","Model details","モデルの詳細")) {
                Text(model.file).textSelection(.enabled).font(.callout.monospaced())
                    .frame(maxWidth:.infinity,alignment:.leading).padding(.top,6)
            }
        }.padding(18).background(jade.opacity(0.075),in:RoundedRectangle(cornerRadius:14))
    }
}

private struct SettingsView: View {
    @ObservedObject var s: State
    var body: some View {
        VStack(alignment:.leading,spacing:19) {
            HStack {
                Text(s.t("界面语言","Language","表示言語")).font(.headline)
                Spacer()
                Picker(s.t("界面语言","Language","表示言語"),selection:$s.language) {
                    Text("简体中文").tag(1)
                    Text("English").tag(2)
                    Text("日本語").tag(3)
                }.labelsHidden().frame(width:164)
            }
            Divider()
            shortcuts
            Divider()
            NoiseSection(s:s)
            Divider()
            insertion
            Divider()
            Label(s.t("关闭窗口后仍可听写，点菜单栏波形图标重新打开。",
                      "Dictate with this window closed. Reopen it from the menu bar waveform.",
                      "閉じても入力できます。メニューバーの波形から開けます。"),systemImage:"menubar.rectangle")
                .foregroundStyle(.secondary)
        }.disabled(s.phase != .idle)
    }

    private var shortcuts: some View {
        VStack(alignment:.leading,spacing:12) {
            Text(s.t("听写快捷键","Dictation shortcuts","ショートカット")).font(.headline)
            Picker(s.t("原文","Raw","原文"),selection:$s.shortcut) {
                Text("⌥ "+s.t("空格","Space","スペース")).tag(49)
                Text("⌥ D").tag(2)
                Text("⌥ J").tag(38)
            }.pickerStyle(.segmented)
            if s.writer {
                Text(s.t("AI 整理","AI edit","AI 編集")+"    ⌥ ⇧ "+s.key)
            }
            Text(s.t("按一次开始，再按一次结束。","Press once to start and again to finish.","一度押すと開始、もう一度押すと終了します。"))
                .foregroundStyle(.secondary)
            if !s.keysOK {
                Text(s.t("快捷键冲突，请换一组。","Shortcut conflict. Choose another pair.","別のキーを選択してください。")).foregroundStyle(.orange)
            }
        }
    }

    private var insertion: some View {
        VStack(alignment:.leading,spacing:12) {
            Text(s.t("自动输入","Automatic insertion","自動入力")).font(.headline)
            Toggle(s.t("使用快捷键时，写回原输入框","Insert into the original field when using a shortcut","ショートカット時に元の入力欄へ挿入"),isOn:$s.automatic)
                .toggleStyle(.switch)
            if s.automatic {
                Text(s.t("切换窗口或输入框不支持时，可在听写页复制结果。",
                         "If you switch windows or the field is unsupported, copy the result from Dictate.",
                         "ウィンドウを切り替えた場合や非対応の入力欄では「音声入力」からコピーできます。"))
                    .foregroundStyle(.secondary)
                Button(s.t("打开辅助功能设置","Open Accessibility settings","アクセシビリティ設定を開く")) {
                    NSWorkspace.shared.open(URL(string:"x-apple.systempreferences:com.apple.preference.security?Privacy_Accessibility")!)
                }
            }
        }
    }
}
