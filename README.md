# <img src="assets/fewerkeys.svg" width="42" alt="" align="absmiddle"> FewerKeys

FewerKeys 原名 LocalVoice。当前公开的 P6 Basic 仍使用 LocalVoice 的安装包和程序名。

在微信、邮件或文档里直接说话。Windows 版在本机识别语音，选装文字模型后还能离线整理重复和改口。

**[前往 GitHub 下载 P6 Basic · Windows x64](https://github.com/FUJIE-Ohiro/FewerKeys/releases/tag/p6-basic)**　[打开网页试用](https://localvoice.test53578325.chatgpt.site/)　[反馈问题](https://github.com/FUJIE-Ohiro/FewerKeys/issues)

[English](#english) · [日本語](#日本語) · [三语快速入门](docs/START.txt)

## 先选声音和文字在哪里处理

| 使用方式 | 谁听到录音 | 谁处理文字 |
| --- | --- | --- |
| 桌面版 · 本地模型 | 本机语音模型 | 本机文字模型，或只输出原文 |
| 桌面版 · 自带 API | 本机语音模型 | 仅待整理文字发给你选的 API 服务商，可能收费 |
| 网页试用 | 录音经 FewerKeys 服务器转发给阿里云百炼 | 原文经本站发送给百炼整理，两份结果经本站返回浏览器 |

**网页使用云服务，请勿口述敏感信息。** 结束录音或到达时限会上传整段录音，结束前可点「取消，不上传」。本站不保存听写历史，百炼通过北京接入点接收请求，并[依法留存调用数据](https://help.aliyun.com/zh/model-studio/privacy-notice)。希望录音和文字都留在电脑上，请选择桌面版的本地模式。

网页游客按 Cookie 计次，每天 5 次，每次最长 30 秒。用 ChatGPT 账号登录后每天 30 次，每次最长 60 秒。按 UTC 日期重置。登录后可选用个人词典，只有主动上传的词条才会存到账户，可取回或删除。桌面版无需登录，离线听写不受网页次数限制。

## 下载与升级

1. 在[发布页](https://github.com/FUJIE-Ohiro/FewerKeys/releases/tag/p6-basic)的 **Assets** 中选择 `LocalVoice-Beta-P6-Basic-Windows-x64.zip`。试用包未签名，请对照同页的 `SHA256SUMS.txt` 核验。也可以[直接下载 ZIP](https://github.com/FUJIE-Ohiro/FewerKeys/releases/download/p6-basic/LocalVoice-Beta-P6-Basic-Windows-x64.zip)。
2. 完整解压，保留 `_internal` 文件夹，双击 `LocalVoiceNative.exe`。无需另外安装 Python、Handy 或 LM Studio。
3. 选择简体中文、English 或日本語，按硬件推荐选择模式。确认后才会从 GitHub 和 Hugging Face 下载缺少的组件。ZIP 不含模型。

**从旧版升级**　右键系统托盘图标选「退出」，再将新包解压到单独目录。可沿用已有模型，建议先保留旧版目录以便回退。只点主窗口的 × 会让程序在托盘继续运行。

| 桌面模式 | 用途 | 首次下载估算 |
| --- | --- | --- |
| 轻量 | 仅在本机转写，未启用文字整理时整理键也输出原文 | 约 0.87 GB |
| 智能 | 本机识别和 4B 文字整理，适合有足够显存的 NVIDIA 显卡 | 共约 4.15 GB |
| 云端 | 本机识别，使用自己配置的兼容 API 整理文字 | 约 0.87 GB |
| 自定义 | 选择 0.6B 或 1.7B 语音模型，按硬件情况选装文字模型 | 以界面显示为准 |

## 快捷键与自动输入

把光标放进输入框。默认轻按 **右 Alt** 开始智能整理，或按 **右 Ctrl** 输入原文。松开后说话，再按同一个键结束。**Esc** 取消录音。

- 在「设置 → 听写快捷键」为两种操作分别选择右 Alt、右 Ctrl、右 Shift 或 F1 至 F11，选两个不同的键后点「应用」。若右 Alt 被键盘当作 AltGr，可换其他键。选用的功能键会占用原来的单键操作。点「恢复默认」可还原。
- 每段最长 90 秒，最后 15 秒变色提醒，到时自动转写。音量条随声音起伏，圆环转动表示识别，星光闪动表示整理。等候期间请保持光标在原输入框。程序不会替你按回车发送。
- 「设置 → 输入方式」默认优先粘贴。遇到剪贴板暂时占用或按键还未松开时，程序会短暂等待。图片、文件或富文本会保留在剪贴板里，可确认原输入框时会尝试逐字输入。
- 不想自动切换到逐字输入时，选「仅整段粘贴」。应用禁止粘贴时，可选「逐字输入」。焦点改变或无法确认目标时，请先检查已输入的内容，再从浮窗复制需要的文字。部分聊天和网页共用一个输入控件，切换会话可能无法识别。请避免在密码框或终端使用。

## 找回原文

浮窗从左到右是**恢复原文、重新整理、复制结果、复制原文、历史、关闭**。点击回箭头可尝试把刚才插入的整理结果换回原文。

![浮窗的六个操作图标](docs/toolbar.png)

程序会先核对输入位置和文字。无法确认时，请手动复制。历史页的重新整理不会自动输入。人名、数字和否定可能被误改，重要内容请对照原文。下图为模拟示例。

![对照识别原文与整理结果](docs/comparison.png)

## 桌面隐私和系统要求

- 默认使用 Windows 当前用户的密钥在本机加密保存最近 **20 条文字，保留 24 小时**，不保存录音。可在设置中关闭、调整保留时间或选择退出时清除。关闭期间到期的记录下次启动清理。清空历史不会清除试写框、其他应用或剪贴板。剪贴板管理器与目标应用可能留存文字。
- 自选 API 配置仅当前会话有效。用 API 重新整理历史时会再次确认该条原文。原文输入只做本机识别。
- 支持 Windows 11 x64 和 .NET Framework 4.8。Windows 10 x64 未单独验证。若提示缺少 VCRUNTIME140 或 MSVCP140，请安装[微软 x64 运行库](https://learn.microsoft.com/zh-cn/cpp/windows/latest-supported-vc-redist)。请勿在反馈中附带敏感文字、录音或密钥。

## English

FewerKeys was previously called LocalVoice. The P6 Basic download and app still use the original name.

[Download P6 Basic for Windows x64](https://github.com/FUJIE-Ohiro/FewerKeys/releases/tag/p6-basic) · [Try in your browser](https://localvoice.test53578325.chatgpt.site/)

Under **Assets**, choose the Windows ZIP. Quit any previous version from the system tray, extract the entire archive to a new folder and start `LocalVoiceNative.exe`. Choose English, then select your models. Python is included. Both transcription and editing can run offline. If you use your own API, only the text to edit goes to your provider.

Tap Right Alt for editing or Right Ctrl for verbatim input. Tap the same key to finish, or Esc to cancel. Change keys in **Settings → Dictation shortcuts**. Keep focus in the original field. If insertion fails, copy the result or transcript from the toolbar.

**The web trial uses cloud services.** On stop or timeout, FewerKeys forwards audio and the transcript to Alibaba Cloud Model Studio via its Beijing endpoint. Cancel before stopping to discard the recording. The site keeps no dictation history. [Alibaba Cloud retains request data as required by law](https://help.aliyun.com/zh/model-studio/privacy-notice). Avoid sensitive material. Guests get 5 clips of up to 30 seconds per day. Sign in with ChatGPT for 30 clips of up to 60 seconds per day. Limits reset at midnight UTC.

## 日本語

LocalVoice は FewerKeys に名称を変更しました。公開中の P6 Basic の配布ファイルとアプリには旧名称が使われています。

[Windows x64 版 P6 Basic を入手](https://github.com/FUJIE-Ohiro/FewerKeys/releases/tag/p6-basic) · [ブラウザで試す](https://localvoice.test53578325.chatgpt.site/)

**Assets** の Windows 版 ZIP を選びます。旧版はタスクトレイから終了し、新しいフォルダーにすべて展開して `LocalVoiceNative.exe` を起動してください。日本語を選んでモデルを取得すると、音声認識と文章整理をオフラインで使えます。Python の追加インストールは不要です。自分の API を使う場合、指定した事業者に送るのは整理する文章だけです。

右 Alt で文章整理、右 Ctrl で原文入力を開始します。同じキーで終了、Esc でキャンセルできます。キーは **設定 → 音声入力キー** で変更できます。処理中は元の入力欄から移動しないでください。自動入力できない場合は、ツールバーから結果または原文をコピーできます。

**Web 版はクラウドを利用します。** 停止時または制限時間に達したとき、音声と原文を当サイト経由で Alibaba Cloud 百錬の北京エンドポイントに送信します。停止前にキャンセルすれば送信されません。当サイトは口述履歴を保存しませんが、[百錬は法令に基づき呼び出しデータを保存します](https://help.aliyun.com/zh/model-studio/privacy-notice)。機密情報は話さないでください。ゲストは 1 日 5 回、各 30 秒まで。ChatGPT でログインすると 1 日 30 回、各 60 秒まで利用できます。毎日 UTC 0 時にリセットされます。

---

[源码运行、测试和打包](docs/development.md) · [MIT 许可](LICENSE) · [第三方组件与模型许可](THIRD_PARTY.md)

如果这个工具帮到了你，欢迎在 [GitHub](https://github.com/FUJIE-Ohiro/FewerKeys) 点 **Star**。
