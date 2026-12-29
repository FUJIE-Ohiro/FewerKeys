# FewerKeys desktop privacy and removal

2026-12-29 · Windows P8.3 Basic / Mac Preview 2 · [中文](#中文) · [日本語](#日本語)

This notice covers the desktop downloads. The [web demo](https://localvoice.test53578325.chatgpt.site/) uses cloud processing and has a separate notice next to the microphone. It sends recordings and transcripts via the trial server to Alibaba Cloud Model Studio. Do not dictate sensitive material there.

## On your computer

- The microphone records when you start dictation. Local mode processes audio and text on your device. The desktop client does not save audio recordings or send local dictation to the project for analytics or training.
- Hardware and local usage information support model selection and memory management. Settings and downloaded models stay on the computer. During dictation the app checks shortcuts and the focused application or control to place text. Windows may use the clipboard and inspect the relevant edited text for input and restoration. Mac automatic insertion requires Accessibility permission. You may use the app window and manually copy instead. Other apps, OS clipboard history and clipboard managers can retain the text.
- Windows stores up to 20 recent transcripts and edits by default for 24 hours under the current Windows user's data protection. You can change retention, turn history off, or clear it. Expired records are cleaned up when the app next runs. Mac keeps up to 10 entries in process memory until you clear them or quit. Closing a window may leave the app running.
- Model downloads use [Hugging Face](https://huggingface.co/privacy). Windows also uses [GitHub](https://docs.github.com/en/site-policy/privacy-policies/github-general-privacy-statement) for runtimes and SenseVoice. Only the 4B editor on Mac and the 4B, 7B and 14B editors on Windows can switch to ModelScope, automatically on failure or by your selection. These providers and their file delivery services receive connection information such as your IP address and the requested file. Downloads send no recordings or transcripts.
- Both apps check the size and SHA-256 of imported GGUF files locally and keep a copy in the model folder. A paused or interrupted download can leave a partial file on disk for resuming. On Mac, these `.part` files share the model folder listed below.
- If you enable a text API on Windows, the app sends the text to edit, the basic instruction, model name and API authentication to the endpoint you choose. Speech recognition remains local. API credentials are session-only in the desktop UI. Check your provider's retention policy and pricing. Switch to local editing or raw dictation to avoid sending new text to that service. Removing local history does not delete a provider's records.

## Removal

Quit from the system tray (Windows) or use Command-Q (Mac). Remove the extracted Windows application folder or move FewerKeys.app to the Trash. To remove settings and models too, check for shared data used by other versions and back up anything you need before removing the relevant user folder.

- Windows default folder · `%LOCALAPPDATA%\LocalVoiceNative`. Deleting it affects other installations using this folder.
- Mac models · `~/Library/Application Support/FewerKeys/Models/`. Preferences use the domain `io.github.fujie-ohiro.FewerKeys`. You can revoke Microphone and Accessibility permissions in System Settings.

Questions and corrections can be submitted through [the project's public issue tracker](https://github.com/FUJIE-Ohiro/FewerKeys/issues). Never post personal recordings, text, API keys or account details.

## 中文

本地模式在电脑上识别和整理，应用不保存录音。软硬件配置和使用频率用于推荐模型与管理内存。快捷键和输入焦点用于把结果放回原应用。Windows 可能使用剪贴板并核对相关文本，其他应用和剪贴板历史可能保留文字。Mac 自动输入需要辅助功能权限，也可手动复制。Windows 默认保留最近 20 条原文和结果，用当前用户密钥加密，24 小时后清理，关闭期间到期的记录下次启动清理。设置里可调整期限、关闭或清空。Mac 仅在内存里保留最近 10 条，清空或退出后移除。

模型下载使用 Hugging Face。Windows 还从 GitHub 获取运行库和 SenseVoice。仅 Mac 的 4B 和 Windows 的 4B、7B、14B 文字模型可在下载失败时自动切换至 ModelScope，也可手动选择来源。这些平台及其文件分发服务会收到 IP 地址和文件请求。下载不会发送录音或原文。两端都在本地核对导入的 GGUF 的大小和 SHA-256，并保存副本。暂停或中断时可能保留未下载完的文件用于续传，Mac 的 `.part` 文件保存在上方列出的模型目录。

Windows 自选 API 会将待整理文字、基础指令、模型名与认证信息发往所选服务商，界面填写的密钥只在本次会话使用。切换回本地模式可停止新请求，清空本地历史无法撤回已发出的数据。云端网页试用会经本站把录音和原文交给阿里云百炼，详见网页录音区说明。

卸载前请从托盘退出或按 ⌘ Q。移除解压目录或 Mac 应用。如需删除本地数据，请先确认其他版本是否共用上方列出的目录，备份需要的文件后再处理。系统设置中可撤销权限。反馈问题请勿在公开页面上传隐私信息。

## 日本語

ローカルモードでは音声と文章を端末内で処理し、録音を保存しません。端末情報と利用頻度はモデルの推薦とメモリ管理に使用します。入力先の確認や貼り付けにはフォーカス情報やクリップボードを使用することがあります。Windows の履歴は既定で直近 20 件をユーザー単位で暗号化し、24 時間保存します。無効化や消去も可能です。Mac の履歴は最大 10 件で、消去または終了までメモリ内に保持されます。

モデルの取得には Hugging Face を使います。Windows のランタイムと SenseVoice は GitHub から取得します。Mac の 4B と Windows の 4B・7B・14B の編集モデルに限り、取得失敗時の自動切り替えや手動選択で ModelScope を利用できます。これらの配信元には IP アドレスとファイルのリクエストが送られます。録音や原文は送られません。両アプリとも読み込んだ GGUF のサイズと SHA-256 を端末内で照合し、コピーを保存します。中断したファイルが再開用に残る場合があります。Mac では上記のモデルフォルダに `.part` ファイルを保存します。

Windows で任意の API を有効にした場合は、編集する文章、指示、モデル名と認証情報が指定先に送信されます。Web 体験版はクラウド処理です。終了後、展開したフォルダまたはアプリを削除できます。上記のデータ保存先を削除する前に、他のバージョンで使用されていないか確認してください。公開の問い合わせには個人情報を記載しないでください。
