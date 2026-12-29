# FewerKeys · Mac Preview 1

[Download on GitHub](https://github.com/FUJIE-Ohiro/FewerKeys/releases/tag/mac-preview-1) · [Windows](https://github.com/FUJIE-Ohiro/FewerKeys/releases/tag/p8.2-basic) · [English](#english) · [日本語](#日本語)

支持 **Apple 芯片（M1 及以后）与 macOS 14 或更新版本**。Intel Mac、iPhone 和 iPad 暂不支持。Mac 版独立运行，无需安装 Python、Handy 或其他模型管理器。麦克风和跨应用输入仍需要真实设备试用反馈。

[首次打开图解与本地 ZIP 核对](https://localvoice.test53578325.chatgpt.site/install.html?lang=zh#mac) · [Code signing policy](../docs/code-signing.md) · [隐私与卸载](../docs/privacy.md)

## 安装与首次听写

1. 在 GitHub 发布页的 Assets 下载 `FewerKeys-Mac-Preview-1-arm64.zip` 和 `SHA256SUMS.txt`，核对下方校验方法。将 ZIP 解压，把 FewerKeys.app 拖到“应用程序”再启动。此预览版只有临时签名，未经 Apple 公证。macOS 可能阻止启动。请核对来源并阅读 [Apple 安全说明](https://support.apple.com/zh-cn/102445)。不要关闭系统安全保护。
2. 选择简体中文、English 或日本語。点下载取得 Qwen3-ASR 0.6B（850 MB）。内存较小可先试原文，16 GB 起推荐额外下载 Qwen3 4B（2.50 GB）。两者合计约 3.35 GB，另需留出下载临时空间。下载来自 Hugging Face，并核对 SHA-256，模型装好即可断网。
3. 在主窗口点“原文”，允许麦克风。看到录音浮窗后说话，点击完成。单次最多 90 秒。浮窗显示音量，× 取消本次录音。
4. 需要直接输入时，请在“系统设置 → 隐私与安全性 → 辅助功能”授权 FewerKeys。打开文本编辑，点击空白输入框，按一次 **⌥ 空格** 开始，再按一次结束。**⌥ ⇧ 空格** 使用本地 AI 整理。与其他软件冲突时，可将空格换成 D 或 J。
5. 只对系统能确认的原窗口、原输入框尝试写入。切换应用、无权限、密码框、部分浏览器或聊天软件可能无法写入。可在应用里复制结果或原文。请核对 AI 改动，尤其是数字、否定、改口和指令。

关闭主窗口后可继续使用快捷键。点菜单栏波形图标重新打开，⌘ Q 退出。历史最多保留最近 10 条，仅存在于本次进程内，退出即清空。麦克风音频在内存中处理，不保存录音。手动复制的文字仍可能留在系统剪贴板中。模型位于 `~/Library/Application Support/FewerKeys/Models/`。本地推理服务只监听回环地址，空闲约 90 秒释放模型。

此版本暂未接入 Windows 版的 SenseVoice、第三方 API 或持久历史。不会上传用户录音和听写结果。下载模型时 Hugging Face 会接收到网络请求。请勿在问题反馈中附加个人录音、敏感内容或密钥。

## English

Apple silicon only, macOS 14+. Check the ZIP against the published checksum, unzip and move FewerKeys.app to Applications. This preview is ad-hoc signed and not Apple notarized. macOS may block launch. Review [Apple's guidance](https://support.apple.com/en-us/102445) before opening.

Choose English and download Qwen3-ASR 0.6B (850 MB). Optionally add the local Qwen3 4B editor (2.50 GB). Press Option + Space twice to start and stop, adding Shift for AI editing. Grant Microphone to record. Accessibility is optional for writing to the original focused field. If focus changes, copy the result from FewerKeys. The app keeps up to ten entries in memory until quit. Test in TextEdit first. Mic and cross-app behavior need real-device feedback.

## 日本語

Apple シリコンと macOS 14 以降が必要です。ZIP のチェックサムを確認し、展開後に FewerKeys.app を「アプリケーション」へ移動します。アドホック署名のみで Apple の公証は未取得です。起動が制限される場合は [Apple の安全ガイド](https://support.apple.com/ja-jp/102445) をご確認ください。

日本語を選び、Qwen3-ASR 0.6B（850 MB）を取得してください。AI 編集には Qwen3 4B（2.50 GB）も必要です。⌥ スペースで録音開始、同じキーでもう一度押すと終了します。AI 編集には ⇧ を加えます。録音にはマイクの許可、自動入力にはアクセシビリティの許可が必要です。入力先が変わった場合はアプリからコピーできます。履歴はメモリ上の直近 10 件までで、終了時に消去します。マイクと他アプリへの入力は実機検証中です。

## Verify / 校验 / 検証

Run in the directory containing both downloaded files.

```sh
shasum -a 256 -c SHA256SUMS.txt
```

## Build from source

On Apple silicon with the macOS 14 SDK or newer, run `bash macos/build.sh` from the repository root. The build verifies pinned engine archives, signs the binaries ad hoc, runs a bundle check, then checks a fresh extraction. The ZIP and checksum appear in `dist/mac/`. The GitHub Actions workflow also uses a clean runner profile, macOS speech synthesis and the actual models. The VM uses CPU editing. Physical microphones, native GPU performance, Accessibility, Gatekeeper and third-party applications require separate hardware testing.
