import SwiftUI
import AppKit
import UniformTypeIdentifiers
import ApplicationServices

// Only the app picker enumerates running applications. Persist just the user's
// approved bundle identifiers and names, never the list of other running apps.
@MainActor
struct PersonalizeView: View {
    @ObservedObject var s: State
    @ObservedObject var learning: LocalLearning
    @SwiftUI.State private var showingApps = false
    @SwiftUI.State private var showingPrompt = false
    @SwiftUI.State private var drafting: TermDraft?
    @SwiftUI.State private var deletion: Removal?
    @SwiftUI.State private var exportNotice = ""

    private enum Removal: Identifiable {
        case app(String), pair(LearnedPair), everything
        var id: String {
            switch self {
            case let .app(id): return "app-" + id
            case let .pair(pair): return pair.id.uuidString
            case .everything: return "all"
            }
        }
    }
    private var pending: [LearnedPair] { learning.pairs.filter { !$0.approved } }
    private var approved: [LearnedPair] { learning.pairs.filter { $0.approved } }
    private var appIDs: [String] { learning.apps.keys.sorted() }
    private var appNames: String { appIDs.compactMap { learning.apps[$0] }.joined(separator:" · ") }

    var body: some View {
        VStack(alignment:.leading,spacing:17) {
            if learning.failure {
                Label(s.t("本机数据读写失败，学习已暂停。请检查磁盘空间和文件权限。",
                          "Learning paused. Check disk space and file permissions.",
                          "読み書きできず学習を停止しました。空き容量とアクセス権を確認してください。"),
                      systemImage:"exclamationmark.triangle").foregroundStyle(.orange)
            }
            consent
            if learning.enabled || !appIDs.isEmpty {
                permissions
                Divider()
            }
            if learning.enabled || !learning.pairs.isEmpty {
                vocabulary
                Divider()
            }
            prompt
            Divider()
            data
        }
        .alert(item:$deletion) { item in removalAlert(item) }
        .sheet(isPresented:$showingApps) { AppPicker(s:s, learning:learning) }
        .sheet(isPresented:$showingPrompt) { PromptSheet(s:s, learning:learning) }
        .sheet(item:$drafting) { draft in TermSheet(s:s, learning:learning, draft:draft) }
    }

    private var consent: some View {
        VStack(alignment:.leading,spacing:9) {
            Toggle(isOn:Binding(get:{ learning.enabled }, set:{ learning.setEnabled($0) })) {
                Label(s.t("本机学习","Learn on this Mac","この Mac で学習"),systemImage:"person.crop.circle.badge.checkmark")
                    .font(.headline)
            }.toggleStyle(.switch).disabled(learning.failure)
            Text(s.t("从听写页和已授权应用中学习你改过的短词。词对只存本机，经你确认后才提示本地 AI，不会一律替换。",
                     "Learn short corrections in Dictate and approved apps. Pairs stay on this Mac. Only confirmed pairs guide local AI. They never force a replacement.",
                     "音声入力画面と許可したアプリで短い語句の修正を学習します。保存先はこの Mac のみ。確認した語句だけを端末の AI に提案し、一律の置換はしません。"))
                .font(.callout).foregroundStyle(.secondary).fixedSize(horizontal:false,vertical:true)
            if !learning.enabled && appIDs.isEmpty {
                Text(s.t("首次开启只在听写页学习，其他应用需单独授权。",
                         "Start with Dictate only. Other apps need separate approval.",
                         "最初の対象は音声入力画面のみです。他のアプリは別途許可してください。")).font(.callout)
            } else if !learning.enabled {
                Text(s.t("重新开启后恢复授权，浏览器包含所有网站。",
                         "Resuming restores access to these apps, including all sites in approved browsers.",
                         "再開時に以下の許可が戻ります。ブラウザでは全サイトが対象です。") + "\n" + appNames)
                    .font(.callout).fixedSize(horizontal:false,vertical:true)
            }
        }.frame(maxWidth:.infinity,alignment:.leading).padding(16).background(Color(red:0.025,green:0.47,blue:0.38).opacity(0.075),in:RoundedRectangle(cornerRadius:14))
    }

    private var permissions: some View {
        VStack(alignment:.leading,spacing:9) {
            HStack {
                Text(s.t("应用授权","App access","アプリの許可")).font(.headline)
                Spacer()
                Button(s.t("选择应用…","Choose apps…","アプリを選択…")) { showingApps = true }
                    .disabled(!learning.enabled || learning.failure || appIDs.count >= 40)
            }
            if appIDs.isEmpty {
                Text(s.t("目前仅在内置听写页学习。可一次选择多个应用。",
                         "Only the built-in pad is active. You can choose several apps at once.",
                         "現在は音声入力画面のみが対象です。アプリをまとめて追加できます。")).foregroundStyle(.secondary)
            } else {
                DisclosureGroup {
                    ForEach(appIDs,id:\.self) { id in
                        HStack {
                            VStack(alignment:.leading,spacing:2) {
                                Text(learning.apps[id] ?? id)
                                Text(id).foregroundStyle(.secondary).font(.callout)
                            }
                            Spacer()
                            Button(s.t("撤销授权","Revoke","許可を取り消す")) { deletion = .app(id) }
                        }.padding(.vertical,4)
                    }
                } label: {
                    Text(appNames).lineLimit(1).truncationMode(.tail)
                }
                if learning.enabled && !State.isUITest && (!s.automatic || !AXIsProcessTrusted()) {
                    Button(s.t("跨应用学习需要自动输入和辅助功能权限，前往设置",
                               "Enable automatic insertion and Accessibility in Settings to learn in other apps.",
                               "他のアプリで学習するには設定で自動入力とアクセシビリティを有効にします。")) {
                        s.page = .settings
                    }.buttonStyle(.link)
                }
            }
        }
    }

    private var vocabulary: some View {
        VStack(alignment:.leading,spacing:11) {
            HStack {
                Text(s.t("我的词库","My vocabulary","マイ辞書")).font(.headline)
                Spacer()
                Button(s.t("添加词条…","Add a pair…","語句を追加…")) { drafting = TermDraft(nil) }
                    .disabled(learning.failure || learning.pairs.count >= 200)
            }
            if learning.pairs.isEmpty {
                Text(s.t("有新的修正时会放在这里，等你确认。",
                         "New corrections appear here for your review.",
                         "修正された語句がここに表示されます。内容を確認してください。")).foregroundStyle(.secondary)
            }
            if !s.writer && !learning.pairs.isEmpty {
                Button(s.t("安装 4B 模型后可在 AI 整理中使用词库",
                           "Install 4B to use your vocabulary in AI editing",
                           "辞書を AI 編集に活用するには 4B を取得してください")) {
                    s.page = .models
                }.buttonStyle(.link)
            }
            if hasConflict {
                Text(s.t("同一范围的同一个词有多种改法时，AI 会跳过。请编辑或移除冲突词条。",
                         "Conflicting corrections in the same scope are skipped. Edit or remove a pair to resolve them.",
                         "同じ範囲で修正先が複数ある語句は除外されます。編集または削除してください。"))
                    .foregroundStyle(.orange).font(.callout)
            }
            if !pending.isEmpty {
                Text(s.t("待确认","For review","確認待ち") + " · \(pending.count)").foregroundStyle(.secondary)
                ForEach(pending) { row in pairRow(row) }
            }
            if !approved.isEmpty {
                DisclosureGroup(s.t("已确认","Confirmed","確認済み") + " · \(approved.count)") {
                    ForEach(approved) { row in pairRow(row).padding(.top,8) }
                }
            }
        }
    }

    private var hasConflict: Bool {
        let terms = approved
        return terms.contains { a in
            terms.contains { b in
                a.source == b.source && a.target != b.target && (a.scope == b.scope || a.shared || b.shared)
            }
        }
    }

    private func pairRow(_ row: LearnedPair) -> some View {
        HStack(spacing:10) {
            VStack(alignment:.leading,spacing:4) {
                Text(row.source + " → " + row.target).fontWeight(.medium)
                HStack(spacing:5) {
                    Text(row.scope == LocalLearning.pad ? s.t("听写页","Dictate","音声入力画面") : learning.apps[row.scope] ?? row.scope)
                    if row.shared { Text(s.t("· 已共享","· Shared","· 共有中")) }
                    if row.count > 1 { Text("× \(row.count)") }
                }.foregroundStyle(.secondary).font(.callout)
            }
            Spacer()
            if !row.approved {
                Button(s.t("确认","Confirm","確認")) { learning.approve(row.id,shared:false) }
                    .buttonStyle(.borderedProminent)
            }
            Button(s.t("编辑","Edit","編集")) { drafting = TermDraft(row) }
            Button(role:.destructive) { deletion = .pair(row) } label: { Image(systemName:"trash") }
                .accessibilityLabel(s.t("移除词条","Remove pair","語句を削除"))
        }.disabled(learning.failure)
    }

    private var prompt: some View {
        HStack {
            VStack(alignment:.leading,spacing:5) {
                Text(s.t("我的提示词","My prompt","マイプロンプト")).font(.headline)
                Text(s.t("只影响本地 AI 整理，暂停学习后仍生效。",
                         "Applies to local AI editing even when learning is paused.",
                         "端末の AI 編集にのみ適用され、学習停止中も有効です。")).foregroundStyle(.secondary)
            }
            Spacer()
            Button(s.t("编辑提示词…","Edit prompt…","編集…")) { showingPrompt = true }.disabled(learning.failure)
        }
    }

    private var data: some View {
        DisclosureGroup(s.t("学习统计与数据","Activity and data","学習状況とデータ")) {
            VStack(alignment:.leading,spacing:9) {
                let stats = learning.stats
                LabeledContent(s.t("参与学习","Learning attempts","学習の試行")) { Text("\(stats.attempts)") }
                LabeledContent(s.t("检测到修正","Corrections observed","修正を検出")) { Text("\(stats.observed)") }
                LabeledContent(s.t("跳过或未捕获","Skipped or missed","対象外または未検出")) { Text("\(stats.skipped)") }
                LabeledContent(s.t("向 AI 提示词对","Pairs suggested to AI","AI に語句を提案")) { Text("\(stats.suggested)") }
                LabeledContent(s.t("AI 采纳","Accepted by AI","AI が採用")) { Text("\(stats.applied)") }
                Divider()
                Text(s.t("备份为明文 JSON，包含词对和应用标识。请妥善保管。",
                         "Backups contain word pairs and app identifiers in plain-text JSON. Keep them private.",
                         "バックアップは語句とアプリ識別子を含む平文 JSON です。大切に保管してください。"))
                    .font(.callout).foregroundStyle(.secondary)
                HStack {
                    Button(s.t("导出词库…","Export pairs…","辞書を書き出す…")) { exportPairs() }
                        .disabled(learning.failure || learning.pairs.isEmpty || State.isUITest)
                    Spacer()
                    Button(s.t("清空个性化数据…","Clear personal data…","個人設定をすべて消去…"),role:.destructive) {
                        deletion = .everything
                    }
                }
                if !exportNotice.isEmpty { Text(exportNotice).font(.callout).foregroundStyle(.secondary) }
            }.padding(.top,10)
        }
    }

    private func exportPairs() {
        guard !State.isUITest, let window = NSApp.keyWindow else { return }
        let panel = NSSavePanel()
        panel.allowedContentTypes = [.json]
        panel.nameFieldStringValue = "FewerKeys-words.json"
        panel.beginSheetModal(for:window) { response in
            guard response == .OK, let url = panel.url else { return }
            do {
                try learning.export(to:url)
                exportNotice = s.t("已导出。","Export complete.","書き出しました。")
            } catch {
                exportNotice = s.t("导出失败，请检查保存位置。","Could not export. Check the destination.","保存先を確認してください。")
            }
        }
    }

    private func removalAlert(_ action: Removal) -> Alert {
        let title: String, note: String
        switch action {
        case let .app(id):
            title = s.t("撤销授权？","Revoke access?","許可を取り消しますか？")
            note = (learning.apps[id] ?? id) + "\n" + s.t("同时移除来自此应用的词条，包括已共享的词条。",
                "This also removes pairs from this app, including shared ones.","このアプリの語句は共有中のものも含め削除します。")
        case let .pair(pair):
            title = s.t("移除词条？","Remove pair?","語句を削除しますか？")
            note = pair.source + " → " + pair.target
        case .everything:
            title = s.t("清空个性化数据？","Clear personalization?","個人設定を消去しますか？")
            note = s.t("清除授权、词库、统计和自定义提示词。听写历史和已导出的文件需另行删除。",
                       "Removes app access, pairs, counts and your prompt. History and exported files are separate.",
                       "許可、語句、集計、カスタムプロンプトを消去します。履歴と書き出したファイルは残ります。")
        }
        return Alert(title:Text(title),message:Text(note),
                     primaryButton:.destructive(Text(s.t("确认移除","Remove","削除"))) {
            switch action {
            case let .app(id): learning.revoke(id)
            case let .pair(pair): learning.remove(pair.id)
            case .everything: learning.clear()
            }
            exportNotice = ""
        },secondaryButton:.cancel(Text(s.t("取消","Cancel","キャンセル"))))
    }
}

@MainActor
private struct AppPicker: View {
    @ObservedObject var s: State
    @ObservedObject var learning: LocalLearning
    @Environment(\.dismiss) private var dismiss
    @SwiftUI.State private var options = [String:String]()
    @SwiftUI.State private var selection = Set<String>()

    private func refresh() {
        guard !State.isUITest else { return }
        var found = [String:String]()
        for app in NSWorkspace.shared.runningApplications {
            guard app.activationPolicy == .regular, !app.isTerminated,
                  app.processIdentifier != getpid(), app.bundleURL?.isFileURL == true,
                  let id = app.bundleIdentifier, id != Bundle.main.bundleIdentifier,
                  learning.apps[id] == nil, LocalLearning.canAuthorize(id) else { continue }
            found[id] = app.localizedName ?? id
        }
        options = found
        selection.formIntersection(found.keys)
    }

    var body: some View {
        VStack(alignment:.leading,spacing:13) {
            HStack {
                Text(s.t("从已打开的应用中选择","Choose from open apps","起動中のアプリを選択")).font(.title3.bold())
                Spacer()
                Button(s.t("刷新","Refresh","更新")) { refresh() }
            }
            Text(s.t("允许在自动输入后的 20 秒内检查你对本次文字的修正。浏览器授权包含所有网站。部分输入框无法检测，将跳过。",
                     "For up to 20 seconds after insertion, check edits to this dictation only. Browser access covers all sites. Unsupported fields are skipped.",
                     "自動入力直後の最長20秒間、今回の入力範囲の修正を確認します。ブラウザでは全サイトが対象です。非対応の入力欄は除きます。"))
                .fixedSize(horizontal:false,vertical:true).foregroundStyle(.secondary)
            ScrollView {
                VStack(alignment:.leading,spacing:10) {
                    if options.isEmpty {
                        Text(s.t("没有可添加的应用。打开应用后点刷新。",
                                 "No apps to add. Open an app and refresh.",
                                 "追加できるアプリがありません。起動してから更新してください。"))
                            .foregroundStyle(.secondary)
                    }
                    ForEach(options.keys.sorted(by:{ (options[$0] ?? $0) < (options[$1] ?? $1) }),id:\.self) { id in
                        Toggle(isOn:Binding(get:{ selection.contains(id) }, set:{ value in
                            if value { selection.insert(id) } else { selection.remove(id) }
                        })) {
                            VStack(alignment:.leading,spacing:2) {
                                Text(options[id] ?? id)
                                Text(id).font(.callout).foregroundStyle(.secondary)
                            }
                        }.toggleStyle(.checkbox)
                            .disabled(!selection.contains(id) && selection.count + learning.apps.count >= 40)
                    }
                }.frame(maxWidth:.infinity,alignment:.leading).padding(10)
            }.frame(height:194).background(Color.secondary.opacity(0.08),in:RoundedRectangle(cornerRadius:9))
            HStack {
                Text("\(selection.count + learning.apps.count) / 40").foregroundStyle(.secondary)
                Spacer()
                Button(s.t("取消","Cancel","キャンセル")) { dismiss() }.keyboardShortcut(.cancelAction)
                Button(s.t("允许所选应用","Allow selected","選択したアプリを許可") + " (\(selection.count))") {
                    learning.authorize(options.filter { selection.contains($0.key) })
                    dismiss()
                }.disabled(selection.isEmpty || !learning.enabled || s.phase != .idle)
                    .buttonStyle(.borderedProminent)
            }
        }.padding(22).frame(width:486).onAppear { refresh() }
    }
}

private struct TermDraft: Identifiable {
    let id = UUID()
    let existing: UUID?
    var scope: String
    var source: String
    var target: String
    var shared: Bool

    @MainActor init(_ row: LearnedPair?) {
        existing = row?.id
        scope = row?.scope ?? LocalLearning.pad
        source = row?.source ?? ""
        target = row?.target ?? ""
        shared = row?.shared ?? false
    }
}

@MainActor
private struct TermSheet: View {
    @ObservedObject var s: State
    @ObservedObject var learning: LocalLearning
    @SwiftUI.State var draft: TermDraft
    @Environment(\.dismiss) private var dismiss
    @SwiftUI.State private var invalid = false

    var body: some View {
        VStack(alignment:.leading,spacing:14) {
            Text(s.t("确认词条","Review pair","語句を確認")).font(.title3.bold())
            Picker(s.t("来源","Source","対象"),selection:$draft.scope) {
                Text(s.t("听写页","Dictate","音声入力画面")).tag(LocalLearning.pad)
                ForEach(learning.apps.keys.sorted(),id:\.self) { id in Text(learning.apps[id] ?? id).tag(id) }
            }.disabled(draft.existing != nil)
            HStack {
                TextField(s.t("识别用词","Original term","元の語句"),text:$draft.source)
                Image(systemName:"arrow.right")
                TextField(s.t("希望使用的词","Preferred term","希望の語句"),text:$draft.target)
            }.textFieldStyle(.roundedBorder)
            Text(s.t("每个词 2–24 个字，限汉字、假名或英文单词。",
                     "Use 2–24 characters per term. Enter English words, Chinese characters or kana.",
                     "各語句は漢字・かな、または英単語で2〜24文字です。"))
                .font(.callout).foregroundStyle(.secondary)
            Toggle(s.t("也在其他已授权应用和听写页提示此词",
                       "Also suggest this pair in other approved apps and Dictate",
                       "他の許可済みアプリと音声入力画面でも候補にする"),isOn:$draft.shared)
                .toggleStyle(.checkbox)
            if invalid {
                Text(s.t("保存失败，请检查词条格式、重复项和存储空间。",
                         "Could not save. Check for invalid or duplicate terms and available disk space.",
                         "保存できません。形式、重複、空き容量を確認してください。")).foregroundStyle(.orange)
            }
            HStack {
                Spacer()
                Button(s.t("取消","Cancel","キャンセル")) { dismiss() }.keyboardShortcut(.cancelAction)
                Button(s.t("确认并保存","Confirm and save","確認して保存")) {
                    if learning.savePair(id:draft.existing,scope:draft.scope,
                                         source:draft.source.trimmingCharacters(in:.whitespacesAndNewlines),
                                         target:draft.target.trimmingCharacters(in:.whitespacesAndNewlines),
                                         shared:draft.shared) {
                        dismiss()
                    } else { invalid = true }
                }.disabled(s.phase != .idle).buttonStyle(.borderedProminent)
            }
        }.padding(22).frame(width:466)
    }
}

@MainActor
private struct PromptSheet: View {
    @ObservedObject var s: State
    @ObservedObject var learning: LocalLearning
    @Environment(\.dismiss) private var dismiss
    @SwiftUI.State private var draft = ""
    @SwiftUI.State private var invalid = false

    var body: some View {
        VStack(alignment:.leading,spacing:11) {
            HStack {
                Text(s.t("我的提示词","My prompt","マイプロンプト")).font(.title3.bold())
                Spacer()
                Text("\(draft.count) / 1600").foregroundStyle(.secondary)
            }
            Text(s.t("保存后用于下次本地 AI 整理。恢复默认后也需点保存。",
                     "Save to apply to the next local AI edit. Save after restoring the default too.",
                     "保存すると次の端末内 AI 編集から適用されます。初期値に戻した場合も保存してください。"))
                .foregroundStyle(.secondary)
            TextEditor(text:$draft).font(.body).padding(5).frame(height:175)
                .overlay(RoundedRectangle(cornerRadius:8).stroke(Color.secondary.opacity(0.3)))
            if invalid {
                Text(s.t("无法保存，请检查内容和存储空间。","Cannot save. Check the text and available space.",
                         "保存できません。内容と空き容量を確認してください。")).foregroundStyle(.orange)
            }
            HStack {
                Button(s.t("恢复默认","Restore default","初期値に戻す")) { draft = Writer.prompt; invalid = false }
                Spacer()
                Button(s.t("取消","Cancel","キャンセル")) { dismiss() }.keyboardShortcut(.cancelAction)
                Button(s.t("保存","Save","保存")) {
                    if learning.savePrompt(draft) { dismiss() } else { invalid = true }
                }.buttonStyle(.borderedProminent)
                    .disabled(s.phase != .idle || draft.trimmingCharacters(in:.whitespacesAndNewlines).isEmpty || draft.count > 1600)
            }
        }.padding(22).frame(width:500).onAppear { draft = learning.prompt }
    }
}
