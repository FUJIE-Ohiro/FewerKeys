import SwiftUI
import AppKit
import UniformTypeIdentifiers

struct DownloadView: View {
    @ObservedObject var s: State
    let model: Model
    private var transfer: Transfer { s.transfer }
    private var update: DownloadUpdate { transfer.update }
    private var done: Int64 { min(model.length, max(0, update.done)) }
    private var failed: Bool { transfer.status == .failed }
    private var sourceName: String { update.source == .mirror ? "ModelScope" : "Hugging Face" }
    private var importLabel: String { s.t("导入 GGUF…","Import GGUF…","GGUF を読み込む…") }

    var body: some View {
        VStack(alignment:.leading,spacing:10) {
            HStack {
                Image(systemName:model == .voice ? "waveform" : "wand.and.stars").foregroundStyle(.tint)
                Text(model == .voice ? "Qwen3-ASR 0.6B" : "Qwen3 4B").font(.headline)
                Text(model == .voice ? "850 MB" : "2.50 GB").foregroundStyle(.secondary)
                Spacer()
                Text(status).fontWeight(.medium).foregroundStyle(failed ? Color.orange : Color.primary)
                    .multilineTextAlignment(.trailing)
            }
            if model == .voice && transfer.status == .idle {
                let ram = ProcessInfo.processInfo.physicalMemory / (1024*1024*1024)
                Text("\(ram) GB · " + (ram >= 16 ?
                    s.t("推荐语音识别 + 4B 整理","Recommended: speech + 4B editing","おすすめは音声認識と 4B 編集") :
                    s.t("建议先试原文输入","Try raw dictation first","まずは原文入力がおすすめです")))
                Text(s.t("先安装语音模型，之后可选装整理模型。录音和文字只在本机处理。",
                         "Install speech first. Editing is optional. Audio and text stay on this Mac.",
                         "音声モデルの取得後に編集モデルを追加できます。音声と文章は Mac 内で処理します。"))
            }
            if transfer.busy || done > 0 || transfer.status == .paused { progress }
            if failed {
                Text("\(reason) [\(update.code)]").textSelection(.enabled)
            }
            if transfer.busy {
                activeControls
            } else {
                setupControls
            }
            if model == .writer && transfer.busy {
                Text(s.t("下载时仍可在「听写」中使用原文输入。","Raw dictation remains available in Dictate.","取得中も「音声入力」で原文を入力できます。"))
                    .foregroundStyle(.secondary)
            } else if !transfer.busy {
                Text(s.t("安装前校验 SHA-256，安装后可离线使用。","Verified with SHA-256 before installation. Works offline.",
                         "インストール前に SHA-256 を検証します。取得後はオフラインで使えます。"))
                    .font(.callout).foregroundStyle(.secondary)
            }
        }.padding().background(.quaternary,in:RoundedRectangle(cornerRadius:14))
    }

    private var status: String {
        switch transfer.status {
        case .idle:
            return model == .voice ? s.t("语音识别","Speech","音声認識") :
                s.t("AI 整理 · 可选","AI editing · optional","AI 編集 · 任意")
        case .pausing: return s.t("正在暂停…","Pausing…","一時停止中…")
        case .cancelling: return s.t("正在取消…","Cancelling…","キャンセル中…")
        case .paused: return s.t("已暂停","Paused","一時停止")
        case .cancelled: return s.t("已取消","Cancelled","キャンセル済み")
        case .failed:
            return transfer.importing ? s.t("导入失败","Import failed","読み込み失敗") :
                s.t("下载失败","Download failed","取得失敗") + " · " + sourceName
        case .active:
            switch update.phase {
            case .downloading: return s.t("正在下载","Downloading","ダウンロード中")
            case .importing: return s.t("正在导入","Importing","読み込み中")
            case .verifying: return s.t("正在校验 SHA-256","Verifying SHA-256","SHA-256 を検証中")
            case .waiting: return s.t("\(update.wait) 秒后自动重试","Retrying in \(update.wait) s","\(update.wait) 秒後に再試行")
            }
        }
    }

    private var progress: some View {
        VStack(alignment:.leading,spacing:6) {
            ProgressView(value:Double(done), total:Double(model.length)).accessibilityLabel(status)
            HStack {
                Text("\(100 * done / model.length)%  ·  " + String(format:"%.1f / %.1f MB", Double(done)/1e6, Double(model.length)/1e6))
                Spacer()
                if transfer.status == .active {
                    switch update.phase {
                    case .downloading: Text(rate)
                    case .waiting:
                        Text(s.t("第 \(update.retry) 次重试","Retry \(update.retry)","再試行 \(update.retry) 回目") + " [\(update.code)]")
                    case .verifying: ProgressView().controlSize(.small)
                    case .importing: Text(s.t("本地文件","Local file","ローカルファイル"))
                    }
                } else if done > 0 && !transfer.busy {
                    Text(s.t("已保留下载进度","Download saved","取得済みデータを保持"))
                }
            }.font(.callout).monospacedDigit().foregroundStyle(.secondary)
        }
    }

    private var rate: String {
        guard update.speed.isFinite, update.speed > 0 else {
            return s.t("正在估算剩余时间…","Estimating time left…","残り時間を計算中…")
        }
        let speed = update.speed >= 1e6 ? String(format:"%.1f MB/s",update.speed/1e6) :
            String(format:"%.1f KB/s",update.speed/1e3)
        let seconds = Int(min(31_536_000, ceil(Double(model.length - done)/update.speed)))
        let hours = seconds >= 3600 ? "\(seconds/3600):" : ""
        let clock = hours + String(format:"%02d:%02d",seconds/60%60,seconds%60)
        return speed + "  ·  " + s.t("约剩 \(clock)","~\(clock) left","残り約 \(clock)")
    }

    private var activeControls: some View {
        HStack {
            Text(transfer.importing ? model.file : sourceName).font(.callout).lineLimit(1).truncationMode(.middle)
            Spacer()
            if transfer.canPause {
                Button(s.t("暂停","Pause","一時停止")) { s.stopTransfer(pausing:true) }
            }
            Button(s.t("取消","Cancel","キャンセル")) { s.stopTransfer() }.disabled(transfer.status != .active)
        }
    }

    private var setupControls: some View {
        VStack(alignment:.leading,spacing:10) {
            if model == .writer {
                Picker(s.t("下载源","Source","配信元"),selection:$s.writerSource) {
                    Text(s.t("自动","Auto","自動")).tag(TransferSource.auto)
                    Text("Hugging Face").tag(TransferSource.primary)
                    Text("ModelScope").tag(TransferSource.mirror)
                }.pickerStyle(.segmented)
            }
            HStack {
                if model == .voice { Text("Hugging Face").foregroundStyle(.secondary) }
                Spacer()
                Button(importLabel) { chooseFile() }.help(model.file)
                Button(actionLabel) { s.install(model) }.buttonStyle(.borderedProminent)
            }
        }
    }

    private var actionLabel: String {
        if failed && !transfer.importing { return s.t("重试","Retry","再試行") }
        if done > 0 || transfer.status == .paused { return s.t("继续下载","Resume","再開") }
        return s.t("下载","Download","ダウンロード")
    }

    private func chooseFile() {
        guard let window = NSApp.mainWindow, !transfer.busy else { return }
        let panel = NSOpenPanel()
        panel.allowedContentTypes = [UTType(filenameExtension:"gguf") ?? .data]
        panel.canChooseDirectories = false
        panel.allowsMultipleSelection = false
        panel.title = importLabel
        panel.message = s.t("请选择与下列版本一致的完整模型文件。","Choose a complete model matching this version.",
                            "次のバージョンと一致する完全なモデルファイルを選んでください。") + "\n" + model.file
        panel.beginSheetModal(for:window) { result in
            guard result == .OK, let url = panel.url, url.pathExtension.lowercased() == "gguf" else { return }
            s.install(model, importing:url)
        }
    }

    private var reason: String {
        if update.code == "IMPORT" || (transfer.importing && update.code == "VERIFY") {
            return s.t("请选择与此版本一致的完整文件。","Choose a complete file matching this version.","このバージョンと一致する完全なファイルを選んでください。") + " " + model.file
        }
        switch update.code {
        case "DISK": return s.t("磁盘空间不足，请腾出空间后重试。","Free up disk space, then retry.","空き容量を確保して再試行してください。")
        case "WRITE": return s.t("无法保存文件，请检查目录权限和磁盘空间。","Cannot save the file. Check folder permissions and free space.","保存できません。フォルダーの権限と空き容量を確認してください。")
        case "EXISTS": return s.t("同名文件已存在，未覆盖。请移走后重试。","An existing file was left untouched. Move it aside and retry.","同名のファイルがあります。移動してから再試行してください。")
        case "VERIFY": return s.t("校验失败，请重新下载。","Verification failed. Download the file again.","検証に失敗しました。再度ダウンロードしてください。")
        case "DNS": return s.t("无法解析下载地址，请检查网络和 DNS 设置。","Cannot resolve the server address. Check your network and DNS settings.","配信元のアドレスを解決できません。ネットワークと DNS 設定を確認してください。")
        case "TLS": return s.t("安全连接失败，请检查系统时间和网络。","Secure connection failed. Check your system time and network.","安全な接続に失敗しました。システム時刻とネットワークを確認してください。")
        case "TIMEOUT": return s.t("连接超时，请检查网络后重试。","Connection timed out. Check your network and retry.","接続がタイムアウトしました。ネットワークを確認して再試行してください。")
        case "CONNECT", "INTERRUPTED": return s.t("连接中断或无法连接，请确认电脑已联网。","Connection lost or unavailable. Check your internet connection.","接続できません。ネットワークを確認してください。")
        case "RANGE": return s.t("下载源未能续传，请重试。","The source could not resume this file. Retry the download.","配信元でダウンロードを再開できません。再試行してください。")
        default:
            if update.code.hasPrefix("HTTP ") {
                return s.t("服务器未能提供文件，请稍后重试。","The server could not provide this file. Try again later.","サーバーから取得できません。後で再試行してください。")
            }
            return s.t("请检查网络与磁盘空间后重试。","Check your network and free disk space, then retry.","ネットワークと空き容量を確認して再試行してください。")
        }
    }
}
