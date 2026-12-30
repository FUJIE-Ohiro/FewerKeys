# FewerKeys · Mac Preview 4.1

[Download on GitHub](https://github.com/FUJIE-Ohiro/FewerKeys/releases/tag/mac-preview-4.1) · [Windows](https://github.com/FUJIE-Ohiro/FewerKeys/releases/tag/p12-basic) · [English](#english) · [日本語](#日本語)

**Assets** · [FewerKeys-Mac-Preview-4.1-arm64.zip](https://github.com/FUJIE-Ohiro/FewerKeys/releases/download/mac-preview-4.1/FewerKeys-Mac-Preview-4.1-arm64.zip) · [SHA256SUMS.txt](https://github.com/FUJIE-Ohiro/FewerKeys/releases/download/mac-preview-4.1/SHA256SUMS.txt)

支持 **Apple 芯片（M1 及以后）与 macOS 14 或更新版本**。Intel Mac、iPhone 和 iPad 暂不支持。Mac 版独立运行，无需安装 Python、Handy 或其他模型管理器。麦克风和跨应用输入仍需要真实设备试用反馈。

[首次打开图解与本地 ZIP 核对](https://localvoice.test53578325.chatgpt.site/install.html?lang=zh#mac) · [Code signing policy](../docs/code-signing.md) · [隐私与卸载](../docs/privacy.md)

![Mac 听写窗口，选择原文或 AI 整理后点击麦克风](../docs/mac-dictation.png)

## 安装与首次听写

1. 下载上方两个文件，[校验 ZIP](#verify--校验--検証) 后解压。升级前先按 ⌘ Q 退出旧版，再把 FewerKeys.app 拖到“应用程序”。已有模型可沿用。从 Preview 2 或 3 升级可尝试续传。若自动输入失效，请在系统设置中检查辅助功能授权。此预览版只有临时签名，未经 Apple 公证。若 macOS 拦截启动，请先核对来源并阅读 [Apple 安全说明](https://support.apple.com/zh-cn/102445)。不要关闭系统安全保护。
2. 选择简体中文、English 或日本語，下载或[导入](#gguf)语音模型 Qwen3-ASR 0.6B（850 MB）。装好即可离线听写。内存 16 GB 及以上可再试本地 AI 整理。可选的 Qwen3 4B（2.50 GB）在后台下载时，仍可用原文输入。
3. 从侧栏进入「听写」，点麦克风并允许录音。看到录音浮窗后说话，再点一次麦克风结束。结果留在主窗口，可直接复制。单次最多 90 秒。浮窗显示音量，× 取消本次录音。
4. 需要直接输入时，请在“系统设置 → 隐私与安全性 → 辅助功能”授权 FewerKeys。打开文本编辑，点击空白输入框，按一次 **⌥ 空格** 开始，再按一次结束。**⌥ ⇧ 空格** 使用本地 AI 整理。与其他软件冲突时，可将空格换成 D 或 J。
5. 只对系统能确认的原窗口、原输入框尝试写入。切换应用、无权限、密码框、部分浏览器或聊天软件可能无法写入。可在应用里复制结果或原文。请核对 AI 改动，尤其是数字、否定、改口和指令。

从侧栏打开「历史记录」可找回本次运行的听写，打开「模型」管理下载，在「设置」切换语言、快捷键和自动输入。关闭主窗口后可继续使用快捷键。点菜单栏波形图标重新打开，⌘ Q 退出。历史最多保留最近 10 条，仅存在于本次进程内，退出即清空。麦克风音频在内存中处理，不保存录音。手动复制的文字仍可能留在系统剪贴板中。模型位于 `~/Library/Application Support/FewerKeys/Models/`。本地推理服务只监听回环地址，空闲约 90 秒释放模型。

此版本暂未接入 Windows 版的 SenseVoice、第三方 API 或持久历史。不会上传用户录音和听写结果。请勿在问题反馈中附加个人录音、敏感内容或密钥。

<a id="learn"></a>
## 试一下个性化和麦克风

- **先在应用里试。** 在「个性化」打开「本机学习」，回「听写」新录一句。点「修改文字」，改一个短词并保存。到「个性化」核对待确认词对。确认后，本地 AI 整理会在语境合适时参考它，原文输入保持原样。点「取消本次学习」可撤回刚才的样本。使用词对和自定义提示词需要装好 4B。
- **在其他应用试。** 打开自动输入并允许系统辅助功能，在「个性化」里一次勾选需要的应用并确认。授权浏览器涵盖其中所有网站。先在文本编辑的普通文档末尾用快捷键输入，20 秒内将光标移到这句话中间，换一个等长短词，停约 2 秒，再查看「个性化」里的候选和统计。跨应用检测仍属试验功能，未在实体 Mac 上验证。
- **学习范围。** 仅尝试检查能验证边界的末尾单行插入（4～256 个 UTF-16 单元），限句中等长或变短的短词替换。续写、数字或敏感标记、选区覆盖、无法确认范围、部分网页和聊天框可能跳过。可在「个性化」手动添加词对。新词默认只提示来源应用，可单独允许共享。随时可以暂停、撤权、导出或清空。[数据与权限](../docs/privacy.md#中文)
- **测环境噪音。** 打开「设置 → 麦克风与降噪」，点击「测一下环境噪音」，保持安静 3 秒。根据建议调整麦克风，或按需开启「减弱电源嗡声」。滤波默认关闭。检测与听写不会同时录音。

| 个性化 · 模拟词条 | 设置 · 麦克风与降噪 |
| --- | --- |
| [![待确认的词对](../docs/mac-learning.png)](../docs/mac-learning.png) | [![噪音自测入口](../docs/mac-settings.png)](../docs/mac-settings.png) |

## 下载慢或中断了怎么办？

- **暂停和续传**　下载时可查看进度、速度和预计剩余时间。点「暂停」后可随时点「继续下载」。Preview 4.1 在模型目录保留 `.part` 文件，退出后重新打开也能点「继续下载」。服务器不支持续传时，可能从头开始。
- **下载失败**　临时网络故障会自动重试。若仍失败，查看错误提示，处理后点「重试」。下载时应用会请求 macOS 暂缓自动睡眠，合盖或手动睡眠仍可能中断下载。
- **换源或导入**　默认从 Hugging Face 下载。仅 4B 整理模型可在失败后自动切换到 ModelScope，也可在「下载源」手动选择。已有[对应文件](#gguf)可直接点「导入 GGUF…」，如正在下载请先暂停。下载和导入都会核对文件大小和 SHA-256。导入保留原文件，请预留副本空间。

## English

In **Personalize**, opt in before dictating. Edit a short term in the app and save. Review the candidate before it can guide local AI. Raw dictation stays unchanged. To try external learning, enable Accessibility and automatic insertion and approve individual apps. Browser approval covers all sites. Only verified single-line insertions at the end of a field are eligible. Move the caret into the sentence and make a same-length or shorter correction within 20 seconds. Unsupported fields are skipped. The three-second microphone check and optional hum filter are in Settings.

Apple silicon only, macOS 14+. [Verify the ZIP](#verify--校验--検証), quit any previous version with Command + Q, unzip and move FewerKeys.app to Applications. This preview is ad-hoc signed without Apple notarization. If macOS blocks launch, review [Apple's guidance](https://support.apple.com/en-us/102445). Installed models carry over. You can resume partial downloads from Preview 2 or 3. Check Accessibility again if automatic insertion stops working.

Choose English and download or import Qwen3-ASR 0.6B (850 MB). In the dictation pane, click the microphone, grant access and click again to finish. The sidebar also opens history, models and settings. Press **Option + Space** to start, then again to stop. Dictation stays available while the optional Qwen3 4B editor (2.50 GB) downloads. Add Shift for AI editing once installed. Test in TextEdit first. Grant Accessibility for automatic insertion, or copy from FewerKeys. History holds up to ten items in memory until you quit. Mic and cross-app behavior need real-device feedback.

- **Resume** · Preview 4.1 saves progress in a `.part` file. After a pause or restart, click **Resume**. A server without resume support may restart the file. Check progress, speed and time remaining in the app.
- **Retry** · Temporary failures trigger automatic retries. If the transfer stops, check the error and try again. During downloads, FewerKeys asks macOS to delay idle sleep. Closing the lid or putting your Mac to sleep can still interrupt a transfer.
- **Sources and import** · Downloads use Hugging Face. Only 4B can switch to ModelScope automatically on failure or manually under **Source**. To use a [matching file](#gguf), pause any active download and click **Import GGUF…**. Downloads and imports are checked against the expected size and SHA-256. Allow space for a copy of the imported file.

## 日本語

「個人設定」で学習を有効にし、アプリ内で新しく入力した短い語句を修正して保存します。確認した候補だけを端末内の AI が参考にします。原文入力には反映されません。他のアプリではアクセシビリティ、自動入力、アプリ別の許可が必要です。ブラウザの許可は全サイトが対象です。末尾に入力した 1 行の範囲を確認できる場合だけ、20 秒以内の文中の修正（同じ長さか短い語句）を検出します。「設定」で 3 秒間のノイズ測定とハム音軽減ができます。

Apple シリコン搭載 Mac と macOS 14 以降が必要です。[ZIP を照合](#verify--校验--検証)し、旧版を ⌘ Q で終了してから展開し、FewerKeys.app を「アプリケーション」へ移動します。アドホック署名のみで Apple の公証は未取得です。起動が制限される場合は [Apple の安全ガイド](https://support.apple.com/ja-jp/102445) をご確認ください。導入済みのモデルを引き継げます。Preview 2 または 3 の途中のダウンロードも再開できます。自動入力が止まったらアクセシビリティの許可をご確認ください。

日本語を選び、Qwen3-ASR 0.6B（850 MB）をダウンロードするか、手元のファイルを読み込みます。サイドバーの音声入力画面でマイクを押し、使用を許可します。もう一度押すと録音が終了します。他のアプリでは**⌥ スペース**で録音を開始し、もう一度押すと終了します。任意の Qwen3 4B（2.50 GB）を取得中も原文入力が使えます。導入後に ⇧ を加えると AI 編集が使えます。自動入力にはアクセシビリティの許可が必要です。入力先が変わった場合はアプリからコピーできます。履歴はメモリ上の直近 10 件までで、終了時に消去します。マイクと他アプリへの入力は実機検証中です。

- **再開**　進捗、速度、残り時間の目安を表示します。Preview 4.1 は途中まで取得したデータを `.part` に保存します。一時停止後や再起動後に「再開」を押してください。配信元が途中再開に対応していないと、最初から取得する場合があります。
- **再試行**　一時的な通信エラーでは自動で再試行します。取得が止まったらエラー表示を確認し、再試行してください。ダウンロード中は自動スリープの抑制を macOS に要求しますが、ふたを閉じたり手動でスリープにしたりすると中断する場合があります。
- **配信元と読み込み**　通常は Hugging Face を使います。4B に限り、取得失敗時に自動で ModelScope に切り替わります。「配信元」で手動でも選べます。手元のファイルを使う場合は「GGUF を読み込む…」で[該当のファイル](#gguf)を選びます。ダウンロード中は先に一時停止してください。ダウンロード時も読み込み時もサイズと SHA-256 を照合します。コピーを保存する空き容量が必要です。

## GGUF

| 用途 · Use | Hugging Face | ModelScope |
| --- | --- | --- |
| 语音 · Speech · 音声 | [Qwen3-ASR-0.6B-Q8_0.gguf](https://huggingface.co/handy-computer/Qwen3-ASR-0.6B-gguf/resolve/7e7c69a577fa2725dfedbe34b5e999336e30a19b/Qwen3-ASR-0.6B-Q8_0.gguf) | — |
| 整理 · Editing · 編集 | [Qwen3-4B-Instruct-2507-Q4_K_M.gguf](https://huggingface.co/unsloth/Qwen3-4B-Instruct-2507-GGUF/resolve/a06e946bb6b655725eafa393f4a9745d460374c9/Qwen3-4B-Instruct-2507-Q4_K_M.gguf) | [4B](https://modelscope.cn/models/unsloth/Qwen3-4B-Instruct-2507-GGUF/resolve/4fe83b58251456d9551801897e48aa47fe6087ef/Qwen3-4B-Instruct-2507-Q4_K_M.gguf) |

## Verify / 校验 / 検証

把 ZIP 和同一发布页的 `SHA256SUMS.txt` 放在同一目录，在该目录运行下方命令。核对失败请停止安装。

Run in the folder containing both the ZIP and `SHA256SUMS.txt` from the same release. Stop if verification fails.

同じリリースの ZIP と `SHA256SUMS.txt` を同じフォルダに置き、その中で実行します。照合に失敗した場合はインストールを中止してください。

```sh
shasum -a 256 -c SHA256SUMS.txt
```

## Build from source

On Apple silicon with the macOS 14 SDK or newer, run `bash macos/build.sh` from the repository root. The build verifies pinned engine archives, signs the binaries ad hoc, runs a bundle check, then checks a fresh extraction. The ZIP and checksum appear in `dist/mac/`.

GitHub Actions runs `--download-test` against simulated network responses and local GGUF fixtures, then `--ui-test` on the unpacked app. The `mac-preview-4.1` tag also tests synthetic speech and the actual models, with CPU editing on the VM. Physical microphones, native GPU performance, Accessibility, Gatekeeper and third-party applications require separate hardware testing.
