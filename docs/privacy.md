# FewerKeys desktop privacy and removal

2026-12-30 · Windows P12 Basic / Mac Preview 4.1 · [中文](#中文) · [日本語](#日本語)

This notice covers the desktop downloads. The [web demo](https://localvoice.test53578325.chatgpt.site/) uses cloud processing and has a separate notice next to the microphone. It sends recordings and transcripts via the trial server to Alibaba Cloud Model Studio. Do not dictate sensitive material there.

## On your computer

- The microphone records when you start dictation or run the optional noise check on either platform. The three-second check runs in memory without transcription. The optional 50/60 Hz hum filter processes recorded audio locally. Local mode processes audio and text on your device. The desktop client does not save audio recordings or send local dictation to the project for analytics or training.
- Hardware and local usage information support model selection and memory management. Settings and downloaded models stay on the computer. During dictation the app checks shortcuts and the focused application or control to place text. Windows may use the clipboard and inspect the relevant edited text for input and restoration. Mac automatic insertion requires Accessibility permission. You may use the app window and manually copy instead. Other apps, OS clipboard history and clipboard managers can retain the text.
- Windows stores up to 20 recent transcripts and edits by default for 24 hours under the current Windows user's data protection. You can change retention, turn history off, or clear it. Expired records are cleaned up when the app next runs. Mac keeps up to 10 entries in process memory until you clear them or quit. Closing a window may leave the app running.
- Model downloads use [Hugging Face](https://huggingface.co/privacy). Windows also uses [GitHub](https://docs.github.com/en/site-policy/privacy-policies/github-general-privacy-statement) for runtimes and SenseVoice. Only the 4B editor on Mac and the 4B, 7B and 14B editors on Windows can switch to ModelScope, automatically on failure or by your selection. These providers and their file delivery services receive connection information such as your IP address and the requested file. Downloads send no recordings or transcripts.
- Both apps check the size and SHA-256 of imported GGUF files locally and keep a copy in the model folder. A paused or interrupted download can leave a partial file on disk for resuming. On Mac, these `.part` files share the model folder listed below.
- If you enable a text API on Windows, the app sends the text to edit, the basic instruction, model name and API authentication to the endpoint you choose. Speech recognition remains local. API credentials are session-only in the desktop UI. Check your provider's retention policy and pricing. Switch to local editing or raw dictation to avoid sending new text to that service. Removing local history does not delete a provider's records.

## Mac · Personalize

- Learning starts off. Turn it on before you dictate and save a short edit in the built-in pad. To try external corrections, also grant Accessibility, enable insertion and approve individual apps by bundle identifier. Opening the app picker lists running apps locally. Browser approval covers all sites in that browser.
- After a verified insertion at the end of a supported text field, FewerKeys can check the inserted range for up to 20 seconds, looking for a short mid-sentence edit. It reads selection and length data and asks for that range only. Appending, switching apps, secure fields, unsupported controls and uncertain edits can be missed or skipped. No general keystroke recorder is used.
- Candidates need approval to guide local AI editing. No forced replacements. Sharing is optional and applies within authorized scopes. Pause to stop learning and hints. A saved custom prompt still applies. Revoke an app to delete its pairs, or clear personalization to remove the profile, grants, counters and custom prompt. History and exports are separate.
- App names and IDs, word pairs, review state, counters and the optional prompt are encrypted locally in `~/Library/Application Support/FewerKeys/Personal/learning.sealed` using a key in the login keychain. Clearing removes the data file. The key may remain. The profile contains no full example sentences or audio. JSON vocabulary exports are unencrypted and include app identifiers. Nothing is reported to the project.

## Windows · Personalize

- **Scope.** Local learning is off on a new profile. If you enable it, FewerKeys checks changes to the text it just inserted in the built-in pad or an app you authorize, for up to 20 seconds after local dictation. For other apps it uses Windows UI Automation. **Approving a browser covers all sites in that browser.** Detected password fields, uncertain ranges and API edits are skipped. If the field does not expose a reliable text range, an edit may go undetected.
- **Stored data.** FewerKeys encrypts app paths, original and corrected terms, context fingerprints, style preferences and rules for the current Windows account. It also keeps up to 30 days of encrypted counts. With learning on, overall counts include skipped cases such as API edits and apps without permission. The learning profile keeps no full example sentences. History is separate. After review, words become hints for local AI. Cross-app hints and fixed replacements each require a separate choice. A shared hint grants no permission to observe another app.
- **Control.** On the floating toolbar, click the flag to mark a problem locally and click again to undo. When active, the dot lets you cancel this sample or undo a priority change. The eraser undoes a specific personal correction. In Personalize you can pause learning or revoke an app. Revocation removes its rules, including shared words, style and individual statistics. Overall counts expire on the rolling schedule. Resuming learning reuses existing permissions.
- **My prompt.** You can edit the basic prompt with learning off. Changes, including restoring the default, apply to local AI editing after you save. Prompt tests stay out of history. Pausing learning keeps the saved prompt active. API editing uses the basic prompt without adding your custom template, app style or word list.
- **Export and deletion.** Feedback contains aggregate counts. It is never sent automatically. A separate word-list backup is **unencrypted** and contains app paths and corrections. Keep it private. Under Personalize → Backup, deletion and access, clearing learning data removes the local profile, app permissions and custom prompt. Clear history and delete exported files separately.

## Removal

Quit from the system tray (Windows) or use Command-Q (Mac). Remove the extracted Windows application folder or move FewerKeys.app to the Trash. To remove settings and models too, check for shared data used by other versions and back up anything you need before removing the relevant user folder.

- Windows default folder · `%LOCALAPPDATA%\LocalVoiceNative`. Encrypted files include `data/recent.dpapi` for history, `data/personal-v1/learning.dpapi` for learning and `data/writing.dpapi` for a custom prompt. Deleting this folder affects all versions using it.
- Mac models · `~/Library/Application Support/FewerKeys/Models/`. Preferences use the domain `io.github.fujie-ohiro.FewerKeys`. You can revoke Microphone and Accessibility permissions in System Settings.

Questions and corrections can be submitted through [the project's public issue tracker](https://github.com/FUJIE-Ohiro/FewerKeys/issues). Never post personal recordings, text, API keys or account details.

## 中文

本地模式在电脑上识别和整理，应用不保存录音。软硬件配置和使用频率用于推荐模型与管理内存。快捷键和输入焦点用于把结果放回原应用。Windows 可能使用剪贴板并核对相关文本，其他应用和剪贴板历史可能保留文字。Mac 自动输入需要辅助功能权限，也可手动复制。Windows 默认保留最近 20 条原文和结果，用当前用户密钥加密，保存 24 小时。关闭期间到期的记录在下次启动时清理。可在「设置」调整期限或关闭，在「历史记录」清空。Mac 仅在内存里保留最近 10 条，清空或退出后移除。

模型下载使用 Hugging Face。Windows 还从 GitHub 获取运行库和 SenseVoice。仅 Mac 的 4B 和 Windows 的 4B、7B、14B 文字模型可在下载失败时自动切换至 ModelScope，也可手动选择来源。这些平台及其文件分发服务会收到 IP 地址和文件请求。下载不会发送录音或原文。两端都在本地核对导入的 GGUF 的大小和 SHA-256，并保存副本。暂停或中断时可能保留未下载完的文件用于续传，Mac 的 `.part` 文件保存在上方列出的模型目录。

Windows 和 Mac 的环境噪音自测由你启动，约 3 秒，只在内存中分析声音，不转写。可选的 50/60 Hz 嗡声过滤在录音后于本机处理。

Windows 自选 API 会将待整理文字、基础指令、模型名与认证信息发往所选服务商，界面填写的密钥只在本次会话使用。API 整理不附加自定义提示词、应用风格或个人词表。切换回本地模式可停止新请求，清空本地历史无法撤回已发出的数据。云端网页试用会经本站把录音和原文交给阿里云百炼，详见网页录音区说明。

### Mac 个性化

学习默认关闭。开启后，只对新听写结果保存的修改提取短词。外部学习还需开启自动输入、允许辅助功能，并逐个授权应用。选择应用时会在本机列出正在运行的应用，按应用标识授权。浏览器授权涵盖其中所有网站。

仅在支持的输入框末尾插入后，最多 20 秒内检查光标、文本长度及本次插入的范围，尝试识别句中短词修改。不会记录全局按键。续写、切换应用、密码框、范围不明和接口不支持等情形会跳过或漏检。

词对经确认才会提示本地 AI，不强制替换。跨应用共享需另选，仅作用于已授权范围。暂停后停止学习和词对提示，之前保存的自定义提示词仍生效。撤权删除对应词对。应用名称及标识、词对、确认和共享状态、统计与模板在上方列出的本机文件内加密保存，密钥放在登录钥匙串。学习档案不存完整例句或音频，不向项目上传。清空个性化会移除数据文件，密钥可能保留。历史记录与明文 JSON 词库备份需另行清除。

### Windows 个性化

- **学习范围**　新用户默认关闭本机学习。开启后，软件在本地听写结束后最多用 20 秒核对你对刚输入片段的修改，范围限试写框和你授权的应用。外部应用通过 Windows UI 自动化接口核对。**授权浏览器会涵盖该浏览器中的所有网站。** 检测到密码框、范围不明或使用 API 整理时跳过。输入框不支持时可能无法学习。
- **本机保存**　应用路径、修改前后的短词、语境标识、应用风格、规则和近 30 天统计由当前 Windows 账户加密保存。开启学习后，合计次数也包含因 API 整理或未授权而跳过的次数。学习档案不保存整句例文。听写历史独立管理。词条确认后默认供本地 AI 按语境判断。跨应用建议和固定替换均需另选，跨应用建议不会扩大观察范围。
- **取消与撤权**　浮窗小旗可标记问题，再点撤销。圆点可用时，可取消本次学习或撤销降权。橡皮可撤销能定位的个人纠正。在「个性化」可暂停学习或撤销某个应用的授权。暂停后再开启会恢复已有授权。撤权会删除该应用的候选、规则（含共享词条）、风格和分项统计，合计次数按原期限清理。
- **我的提示词**　不开启学习也能试写、修改或还原基础模板。保存后用于本地 AI 整理。试跑内容不进历史。暂停学习后，自定义模板仍会生效。
- **导出与删除**　反馈只含汇总统计，不自动上传。另行备份的词表含应用路径、修改前后的短词，**文件未加密，请勿公开**。在「个性化 → 备份、清空与撤销授权」清空学习数据会删除学习档案、授权和自定义提示词。历史记录与已导出文件请另行删除。

### 卸载

卸载前请从托盘退出或按 ⌘ Q。移除解压目录或 Mac 应用。如需删除本地数据，请先确认其他版本是否共用上方列出的目录，备份需要的文件后再处理。系统设置中可撤销权限。反馈问题请勿在公开页面上传隐私信息。

## 日本語

ローカルモードでは音声と文章を端末内で処理し、録音を保存しません。端末情報と利用頻度はモデルの推薦とメモリ管理に使用します。入力先の確認や貼り付けにはフォーカス情報やクリップボードを使用することがあります。Windows の履歴は既定で直近 20 件をユーザー単位で暗号化し、24 時間保存します。無効化や消去も可能です。Mac の履歴は最大 10 件で、消去または終了までメモリ内に保持されます。

モデルの取得には Hugging Face を使います。Windows のランタイムと SenseVoice は GitHub から取得します。Mac の 4B と Windows の 4B・7B・14B の編集モデルに限り、取得失敗時の自動切り替えや手動選択で ModelScope を利用できます。これらの配信元には IP アドレスとファイルのリクエストが送られます。録音や原文は送られません。両アプリとも読み込んだ GGUF のサイズと SHA-256 を端末内で照合し、コピーを保存します。中断したファイルが再開用に残る場合があります。Mac では上記のモデルフォルダに `.part` ファイルを保存します。

Windows と Mac の環境音測定は利用者が開始します。約 3 秒間の音声をメモリ内で解析し、文字起こしは行いません。任意の 50/60 Hz ハム音軽減は録音後に端末内で処理します。

Windows で外部 API を有効にすると、編集する文章、初期の指示、モデル名と認証情報が指定先に送信されます。カスタムプロンプト、アプリ別の文体、個人の語彙リストは添付しません。画面で入力した鍵は今回の起動中のみ使用します。端末内の履歴を消しても送信済みのデータは削除されません。Web 体験版では録音と原文が体験用サーバーを経由して Alibaba Cloud に送信されます。

### Mac の個人設定

学習は初期状態でオフです。有効化後の新しい音声入力で保存した語句の修正が対象です。他のアプリでは自動入力、アクセシビリティ、アプリごとの許可が必要です。選択画面では起動中のアプリを端末内で表示します。ブラウザの許可は全サイトが対象です。

対応入力欄の末尾に挿入した範囲に限り、最長 20 秒間、選択位置・文字数と今回の範囲を確認します。追記やアプリの切り替え、パスワード欄、範囲が不確かな場合は検出できないことがあります。確認した語句だけを AI に提案し、一律に置き換えません。共有は任意です。

アプリ名と識別子、語句と承認状態、統計、独自のプロンプトを上記のファイルに暗号化して保存し、鍵はログインキーチェーンに保管します。学習用に例文全体や録音は保存せず、開発者にも送りません。停止後も独自のプロンプトは有効です。許可の取り消しで該当語句を、全消去でデータファイルを削除します。鍵は残る場合があります。履歴と平文の JSON バックアップは別に削除してください。

### Windows の個人設定

- **学習範囲**　初期設定はオフです。オンにすると、端末内での音声入力直後に、試し入力欄と許可したアプリで挿入部分の修正を最長 20 秒間確認します。外部アプリでは Windows UI Automation を使います。**ブラウザの許可はそのブラウザの全サイトが対象です。** パスワード欄と判定した場合、範囲が不明な場合、API 整理の場合はスキップします。入力欄によっては修正を検出できません。
- **保存内容**　許可したアプリのパス、修正前後の語句、文脈の識別情報、文体、ルール、直近 30 日分の集計を Windows アカウントごとに暗号化して保存します。学習時の合計には API 整理や未許可のアプリでスキップした回数も含みます。学習用に例文全体は保存しません。履歴は別管理です。承認した語句は端末の AI が文脈に応じて使います。アプリ共通の候補と固定置換は別途選択します。共通の候補を有効にしても学習範囲は広がりません。
- **取り消し**　旗で問題を記録し、再度押すと取り消せます。丸印が使えるときは今回の学習や優先度の変更を取り消せます。消しゴムで特定の個人修正を取り消せます。「個人設定」で学習を一時停止し、再開すると既存の許可が復元されます。許可を取り消すと、そのアプリの候補、共通語を含むルール、文体、個別集計が削除されます。合計値は保存期間が過ぎると消去されます。
- **マイプロンプト**　学習をオフにしたまま初期版を試用・編集・復元できます。保存すると端末内の AI 整理に適用されます。試用した例文は履歴に残りません。学習を一時停止しても保存したプロンプトは有効です。
- **書き出しと削除**　フィードバックは集計のみで自動送信されません。語彙を含むバックアップはアプリのパスと修正前後の語句を含む**暗号化されていないファイル**です。公開しないでください。「個人設定 → バックアップ・削除・許可の取り消し」で学習データを消去すると、許可とカスタムプロンプトも消えます。履歴と書き出したファイルは別途削除してください。

### アンインストール

終了後、展開したフォルダまたはアプリを削除できます。上記のデータ保存先を削除する前に、他のバージョンで使用されていないか確認してください。公開の問い合わせには個人情報を記載しないでください。
