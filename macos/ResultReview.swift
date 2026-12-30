import SwiftUI

struct EditableResult: View {
    @ObservedObject var s:State
    @ObservedObject var learning:LocalLearning
    @SwiftUI.State private var draft = ""
    var body: some View {
        if s.reviewingText {
            TextEditor(text:$draft)
                .font(.system(size:15)).frame(minHeight:90,maxHeight:240)
                .padding(6).overlay(RoundedRectangle(cornerRadius:8).stroke(Color.secondary.opacity(0.3)))
            HStack {
                Text(canLearn ? s.t("仅提取可确认的短词修改","Only short corrections become candidates","短い修正だけを候補にします") :
                    s.t("仅修改本页文字","Edit this result only","この結果のみ編集"))
                    .font(.callout).foregroundStyle(.secondary)
                Spacer()
                Button(s.t("取消","Cancel","キャンセル")) { close() }
                Button(s.t("保存修改","Save edits","変更を保存")) {
                    let updated = draft.trimmingCharacters(in:.whitespacesAndNewlines)
                    if updated != s.output {
                        if canLearn {
                            learning.resetTake()
                            learning.correction(LocalLearning.pad,original:s.output,edited:updated)
                            s.editableTake = false
                        }
                        s.output = updated
                        s.notice = ""
                    }
                    close()
                }.buttonStyle(.borderedProminent)
                 .disabled(draft.trimmingCharacters(in:.whitespacesAndNewlines).isEmpty || draft.count > 4096)
            }
        } else {
            Text(s.output).font(.system(size:15)).lineSpacing(4).textSelection(.enabled)
            Button(s.t("修改文字","Edit text","テキストを修正")) {
                draft = s.output
                s.reviewingText = true
            }.disabled(s.phase != .idle || s.output.count > 4096)
        }
    }
    private var canLearn:Bool { learning.enabled && s.editableTake }
    private func close() { s.reviewingText = false; draft = "" }
}

struct LearningNotice:View {
    @ObservedObject var s:State
    @ObservedObject var learning:LocalLearning
    private var description:String {
        switch learning.feedback {
        case .idle: return s.t("本机学习已开启","Learning on this Mac","この Mac で学習中")
        case .watching: return s.t("正在等待本次修正 · 最多 20 秒","Waiting for an edit · Up to 20 seconds","今回の修正を待機中 · 最長 20 秒")
        case .pending: return s.t("已提取词对，等待确认","Correction ready for review","修正候補を確認してください")
        case .skipped: return s.t("未检测到可学习的词对","No reliable word change detected","学習できる修正はありません")
        case .cancelled: return s.t("已取消本次学习","Learning cancelled for this take","今回の学習を取り消しました")
        case .reviewed: return s.t("已记录这次修正","Correction recorded","修正を記録しました")
        }
    }
    var body:some View {
        if learning.failure || learning.enabled {
            HStack {
                Text(learning.failure ? s.t("本机学习已暂停，请检查个性化设置","Learning paused. Check Personalize.","学習を停止しました。個人設定を確認してください。") : description)
                    .font(.callout).foregroundStyle(.secondary)
                Spacer()
                if learning.canUndo && !learning.failure {
                    Button(s.t("取消本次学习","Undo this sample","今回の学習を取消")) { learning.undoLast() }
                }
                Button(s.t("个性化","Personalize","個人設定")) { s.page = .personalize }
            }.disabled(s.reviewingText || s.phase != .idle)
        }
    }
}
