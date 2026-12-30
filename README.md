# <img src="assets/fewerkeys.svg" width="42" alt="" align="absmiddle"> FewerKeys

**随口写**（原 LocalVoice） · **FewerKeys** · **こえうち**。

在微信、邮件或文档里直接说话。Windows 和 Mac 版在本机识别语音，选装文字模型后还能离线整理重复和改口。

**[下载 Mac Preview 4.1 · Apple 芯片](https://github.com/FUJIE-Ohiro/FewerKeys/releases/tag/mac-preview-4.1)**　**[下载 Windows x64 · P12 Basic](https://github.com/FUJIE-Ohiro/FewerKeys/releases/tag/p12-basic)**　[打开网页试用](https://localvoice.test53578325.chatgpt.site/)　[反馈问题](https://github.com/FUJIE-Ohiro/FewerKeys/issues)

[English](#english) · [日本語](#日本語) · [三语快速入门](docs/START.txt)

**下载后打不开？** [Windows 安装图解](https://localvoice.test53578325.chatgpt.site/install.html?lang=zh#windows) · [Mac 安装图解](https://localvoice.test53578325.chatgpt.site/install.html?lang=zh#mac) · [Code signing policy](docs/code-signing.md) · [隐私与卸载](docs/privacy.md)

图解页可在浏览器内核对 ZIP，无需上传。Windows P12 Basic 尚未签名，Mac Preview 4.1 只有临时签名，未经 Apple 公证。校验值不匹配、文件损坏、恶意软件告警或设备管理策略阻止时请停止安装。

## 先试一句

装好语音模型后，打开「听写」，点击麦克风说一句话，再点一次结束。结果留在窗口中，确认后可以复制。要直接写进其他应用，请先把光标放到输入框。

| 默认快捷键 | 原文输入 | AI 整理（需配置文字模型或服务） |
| --- | --- | --- |
| Windows | 右 Ctrl | 右 Alt |
| Mac | ⌥ 空格 | ⌥ ⇧ 空格 |

| Windows · P12 Basic | Mac · Preview 4.1 |
| --- | --- |
| [![Windows 听写页](docs/dictation.png)](docs/dictation.png) | [![Mac 听写页](docs/mac-dictation.png)](docs/mac-dictation.png) |

## 先选声音和文字在哪里处理

| 使用方式 | 谁听到录音 | 谁处理文字 |
| --- | --- | --- |
| 桌面版 · 本地模型 | 本机语音模型 | 本机文字模型，或只输出原文 |
| Windows 版 · 自带 API | 本机语音模型 | 仅待整理文字发给你选的 API 服务商，可能收费 |
| 网页试用 | 录音经 FewerKeys 服务器转发给阿里云百炼 | 原文经本站发送给百炼整理，两份结果经本站返回浏览器 |

**网页使用云服务，请勿口述敏感信息。** 结束录音或到达时限会上传整段录音，结束前可点「取消，不上传」。本站不保存听写历史，百炼通过北京接入点接收请求，并[依法留存调用数据](https://help.aliyun.com/zh/model-studio/privacy-notice)。希望录音和文字都留在电脑上，请选择桌面版的本地模式。

网页游客按 Cookie 计次，每天 5 次，每次最长 30 秒。用 ChatGPT 账号登录后每天 30 次，每次最长 60 秒。按 UTC 日期重置。登录后可选用个人词典，只有主动上传的词条才会存到账户，可取回或删除。桌面版无需登录，离线听写不受网页次数限制。

## Mac 预览版

支持 **Apple 芯片（M1 及以后）· macOS 14+**。在 [Mac 发布页](https://github.com/FUJIE-Ohiro/FewerKeys/releases/tag/mac-preview-4.1)下载 `FewerKeys-Mac-Preview-4.1-arm64.zip` 和 `SHA256SUMS.txt`。核对后解压，将 FewerKeys.app 拖入“应用程序”。系统可能拦截启动，请先阅读[安装和权限说明](macos/README.md)。无需 Python。

先下载语音模型（850 MB），按 **⌥ 空格** 输入原文。可选的 4B 整理模型（2.50 GB）下载期间也能听写，装好后按 **⌥ ⇧ 空格** 整理。下载可暂停、续传和重试，也可[导入指定的两款 GGUF](macos/README.md#gguf)。仅 4B 支持从 Hugging Face 自动或手动切换到 ModelScope。

在「个性化」可选择授权应用、确认修改词对或编辑本地提示词。在「设置 → 麦克风与降噪」可测 3 秒环境噪音。跨应用学习仅适用于能核验本次写入范围的输入框。[适用条件与测试方法](macos/README.md#learn)

升级前用 ⌘ Q 退出旧版。已安装的模型可以沿用，Preview 2 的部分下载可尝试续传。没有辅助功能权限也可在主窗口听写和复制。麦克风和跨应用写入仍需实机试用反馈。以下下载、模型与设置说明适用于 Windows。

## Windows 下载与升级

1. 在[发布页](https://github.com/FUJIE-Ohiro/FewerKeys/releases/tag/p12-basic)的 **Assets** 中选择 `FewerKeys-P12-Basic-Windows-x64.zip`。试用包未签名，请对照同页的 `SHA256SUMS.txt` 核验。也可以[直接下载 ZIP](https://github.com/FUJIE-Ohiro/FewerKeys/releases/download/p12-basic/FewerKeys-P12-Basic-Windows-x64.zip)。
2. 完整解压，保留 `_internal` 文件夹，双击 `FewerKeys.exe`。无需另外安装 Python、Handy 或 LM Studio。
3. 选择简体中文、English 或日本語，按硬件推荐选择模式。ZIP 不含模型。确认后才会从 GitHub、Hugging Face 或 ModelScope 下载缺少的组件。

**从旧版升级**　右键系统托盘图标选「退出」，再将新包解压到单独目录。可沿用已有模型，建议先保留旧版目录以便回退。只点主窗口的 × 会让程序在托盘继续运行。

### 下载慢或中断了怎么办？

- **先开始听写**　首次安装时，语音识别就绪后可点「先用原文，后台继续」，用右 Ctrl 输入。想以后再装 AI 整理，可点「暂不下载」。
- **暂停和续传**　下载时可查看速度和剩余时间。程序会对临时网络故障自动重试。也可点「暂停」，再点「继续下载」。服务器不支持续传或文件校验失败时，可能需要重新下载该文件。
- **换源**　4B、7B、14B 文字模型默认先用 Hugging Face，失败时可自动切到 ModelScope，也可在「下载源」手动选择。Qwen3-ASR 只从 Hugging Face 下载，SenseVoice 和运行库只从 GitHub 下载。
- **避免中断**　下载时可最小化窗口。程序会请求 Windows 暂缓自动睡眠，合盖、手动休眠或系统电源策略仍可能中断下载。唤醒后若未恢复，请点「重试」。

<details>
<summary>已有模型文件？查看「导入本地模型」支持的 5 个 GGUF</summary>

从另一台电脑复制模型时，请选用下列版本。暂停下载或下载失败时，选择与当前任务匹配的文件。程序会核对文件大小和 SHA-256。导入会保留原文件，请预留副本空间。缺少的运行库仍需联网下载。

| 用途 | 支持的文件（点击从 Hugging Face 下载） |
| --- | --- |
| 语音识别 | [Qwen3-ASR-0.6B-Q8_0.gguf](https://huggingface.co/handy-computer/Qwen3-ASR-0.6B-gguf/resolve/7e7c69a577fa2725dfedbe34b5e999336e30a19b/Qwen3-ASR-0.6B-Q8_0.gguf) |
| 语音识别 | [Qwen3-ASR-1.7B-Q8_0.gguf](https://huggingface.co/handy-computer/Qwen3-ASR-1.7B-gguf/resolve/92282af1610a2db19d66f2bef1e260f5deca782d/Qwen3-ASR-1.7B-Q8_0.gguf) |
| 文字整理 | [Qwen3-4B-Instruct-2507-Q4_K_M.gguf](https://huggingface.co/unsloth/Qwen3-4B-Instruct-2507-GGUF/resolve/a06e946bb6b655725eafa393f4a9745d460374c9/Qwen3-4B-Instruct-2507-Q4_K_M.gguf) |
| 文字整理 | [Qwen2.5-7B-Instruct-Q4_K_M.gguf](https://huggingface.co/lmstudio-community/Qwen2.5-7B-Instruct-GGUF/resolve/a8bb3906b78b3009770d7ae7d116be2ea892802d/Qwen2.5-7B-Instruct-Q4_K_M.gguf) |
| 文字整理 | [Qwen3-14B-Q4_K_M.gguf](https://huggingface.co/lmstudio-community/Qwen3-14B-GGUF/resolve/0e50c01ee999871cc2b0021a02bbd9ee3379507a/Qwen3-14B-Q4_K_M.gguf) |

</details>

### 选择模式

| 桌面模式 | 用途 | 首次下载估算 |
| --- | --- | --- |
| 标准智能 | Qwen3-ASR 0.6B + 本地 Qwen3 4B 整理 | 约 4.15 GB |
| 省显存智能 | [SenseVoice Small](docs/sensevoice.md) 用 CPU 识别，4B 仍需适配的 NVIDIA 显卡 | 约 3.45 GB |
| 轻量听写 | 仅 SenseVoice Small 本机转写，适合普通电脑 | 约 172 MB |
| 自定义 | 选择 SenseVoice、Qwen3-ASR 0.6B 或 1.7B，搭配本地整理、仅转写或个人 API | 按选择和已有组件计算 |

首次启动会根据内存、显存和磁盘空间给出推荐。打开「模型与服务 → 其他组合」可更换方案，也可从「模型库与个人 API」单独选择。Basic 默认使用[公开的基础整理指令](assets/basic.txt)。在「个性化」可编辑自己的本地提示词，也能恢复默认。

## 个性化与麦克风

- 需要学习常用词时，进入「个性化」选择应用并开启学习。此功能默认关闭。授权后仅尝试识别本次听写范围内的修正，部分应用不支持。可查看、撤销或清除学习数据。[数据范围与保存位置](docs/privacy.md)
- 在「设置」可主动测试麦克风底噪。保持安静几秒，按结果决定是否调整麦克风位置或启用滤波。

## 快捷键与自动输入

把光标放进输入框。默认轻按 **右 Alt** 开始智能整理，或按 **右 Ctrl** 输入原文。松开后说话，再按同一个键结束。**Esc** 取消录音。

- 在「设置 → 听写快捷键」点键帽，按下单键或组合键并松开，再点「应用」。若右 Alt 被当作 AltGr，建议换键。请避开其他软件常用快捷键。
- 金色叠层表示正在加载本地模型。若检测到录音首尾可能没录全，浮窗偶尔会提醒你核对。检测只分析本次录音的声音强弱，可能误判，不会自动补字。两类提示可在设置中分别关闭。
- 「设置 → 输入诊断」显示最近五次输入状态，仅保留在内存中。系统接收输入请求后，请确认目标应用实际出现文字再决定是否重试。
- 每段最长 90 秒，最后 15 秒变色提醒，到时自动转写。音量条随声音起伏，圆环转动表示识别，星光闪动表示整理。等候期间请保持光标在原输入框。程序不会替你按回车发送。
- 「设置 → 输入方式」默认优先粘贴。遇到剪贴板暂时占用或按键还未松开时，程序会短暂等待。图片、文件或富文本会保留在剪贴板里，可确认原输入框时会尝试逐字输入。
- 不想自动切换到逐字输入时，选「仅整段粘贴」。应用禁止粘贴时，可选「逐字输入」。焦点改变或无法确认目标时，请先检查已输入的内容，再从浮窗复制需要的文字。部分聊天和网页共用一个输入控件，切换会话可能无法识别。请避免在密码框或终端使用。

## 找回原文

浮窗可**恢复原文、重新整理、复制结果、复制原文、打开历史或关闭**。开启个性化后还可查看本次学习状态。点击回箭头可尝试把刚才插入的整理结果换回原文。

![浮窗的六个操作图标](docs/toolbar.png)

程序会先核对输入位置和文字。无法确认时，请手动复制。历史页的重新整理不会自动输入。人名、数字和否定可能被误改，重要内容请对照原文。下图为模拟示例。

![对照识别原文与整理结果](docs/comparison.png)

## 桌面隐私和系统要求

- 默认使用 Windows 当前用户的密钥在本机加密保存最近 **20 条文字，保留 24 小时**，不保存录音。可在设置中关闭、调整保留时间或选择退出时清除。关闭期间到期的记录下次启动清理。清空历史不会清除试写框、其他应用或剪贴板。剪贴板管理器与目标应用可能留存文字。
- 自选 API 配置仅当前会话有效。用 API 重新整理历史时会再次确认该条原文。原文输入只做本机识别。
- 支持 Windows 11 x64 和 .NET Framework 4.8。Windows 10 x64 未单独验证。若提示缺少 VCRUNTIME140 或 MSVCP140，请安装[微软 x64 运行库](https://learn.microsoft.com/zh-cn/cpp/windows/latest-supported-vc-redist)。请勿在反馈中附带敏感文字、录音或密钥。

## English

[Opening a blocked download and checking its SHA-256](https://localvoice.test53578325.chatgpt.site/install.html?lang=en) · [Desktop privacy and removal](docs/privacy.md)

FewerKeys is an offline dictation app for Windows and Apple silicon Macs. Click the microphone to start a test in the app, then click again to finish. Open the sidebar for history, models or settings. Both platforms offer opt-in local personalization and a three-second microphone noise test. Mac learning needs a supported field and explicit permission to observe edits in another app.

[Mac Preview 4.1 · Apple silicon, macOS 14+](https://github.com/FUJIE-Ohiro/FewerKeys/releases/tag/mac-preview-4.1) · [Setup and limitations](macos/README.md#english) · [Download P12 Basic for Windows x64](https://github.com/FUJIE-Ohiro/FewerKeys/releases/tag/p12-basic) · [Try in your browser](https://localvoice.test53578325.chatgpt.site/)

**Mac Preview 4.1** · Verify the ZIP against `SHA256SUMS.txt`, unzip and drag FewerKeys.app to Applications. This build is ad-hoc signed without Apple notarization. Use Option + Space to dictate while the optional 4B editor downloads. Add Shift for AI editing once installed. Pause, resume or retry downloads, or [import either supported GGUF](macos/README.md#gguf). Only 4B can switch from Hugging Face to ModelScope.

**Windows P12 Basic** · This preview is unsigned. Check the ZIP against `SHA256SUMS.txt`. Once speech recognition is ready, choose **Dictate now, download in background** or **Skip for now** to start without the AI editor.

Downloads can pause, resume and retry. Windows may still sleep if you close the lid, request sleep or have a managed power policy. Only the 4B, 7B and 14B editors can switch between Hugging Face and ModelScope. Qwen3-ASR uses Hugging Face. SenseVoice and runtimes use GitHub. **Import model** accepts only the five matching GGUF files listed above. Missing runtimes still need an internet connection.

Under **Assets**, choose the Windows ZIP. Quit any previous version from the system tray, extract the entire archive to a new folder and start `FewerKeys.exe`. Choose English, then select your models. Python is included. Both transcription and editing can run offline. If you use your own API, only the text to edit goes to your provider.

Tap Right Alt for editing or Right Ctrl for verbatim input. Tap the same key to finish, or Esc to cancel. Change keys in **Settings → Dictation shortcuts**. Keep focus in the original field. If insertion fails, copy the result or transcript from the toolbar.

**The web trial uses cloud services.** On stop or timeout, FewerKeys forwards audio and the transcript to Alibaba Cloud Model Studio via its Beijing endpoint. Cancel before stopping to discard the recording. The site keeps no dictation history. [Alibaba Cloud retains request data as required by law](https://help.aliyun.com/zh/model-studio/privacy-notice). Avoid sensitive material. Guests get 5 clips of up to 30 seconds per day. Sign in with ChatGPT for 30 clips of up to 60 seconds per day. Limits reset at midnight UTC.

## 日本語

[起動時の警告と ZIP の照合](https://localvoice.test53578325.chatgpt.site/install.html?lang=ja) · [プライバシーと削除](docs/privacy.md#日本語)

FewerKeys（こえうち）は、Windows と Apple シリコン搭載 Mac に対応したオフライン音声入力アプリです。

[Mac Preview 4.1 · Apple シリコン、macOS 14 以降](https://github.com/FUJIE-Ohiro/FewerKeys/releases/tag/mac-preview-4.1) · [使い方と制限](macos/README.md#日本語) · [Windows x64 版 P12 Basic を入手](https://github.com/FUJIE-Ohiro/FewerKeys/releases/tag/p12-basic) · [ブラウザで試す](https://localvoice.test53578325.chatgpt.site/)

サイドバーで音声入力、履歴、モデル、設定を切り替えられます。マイクを押して話し、もう一度押すと結果が表示されます。両 OS とも任意の端末内学習と 3 秒間のマイクノイズ測定に対応します。他のアプリでの学習は許可した対応入力欄に限られます。

**Mac Preview 4.1** · ZIP を `SHA256SUMS.txt` と照合し、展開後に FewerKeys.app を「アプリケーション」に移動します。アドホック署名のみで Apple の公証は未取得です。4B 編集モデルの取得中も ⌥ スペースで原文を入力できます。導入後は ⇧ を加えると AI 編集が使えます。ダウンロードの一時停止・再開・再試行や、[指定の 2 種類の GGUF の読み込み](macos/README.md#gguf)に対応します。Hugging Face から ModelScope へ切り替えられるのは 4B のみです。

**Windows 版 P12 Basic** · 未署名のため、ZIP を `SHA256SUMS.txt` と照合してください。音声認識の準備ができたら「原文入力を始め、取得を続ける」または「今はスキップ」で、AI 編集の準備を待たずに使えます。

ダウンロードは一時停止、再開、再試行ができます。自動スリープの抑制中も、ふたを閉じたり手動でスリープにしたりすると中断することがあります。4B・7B・14B の編集モデルのみ Hugging Face と ModelScope を切り替えられます。Qwen3-ASR は Hugging Face、SenseVoice とランタイムは GitHub から取得します。「モデルを読み込む」は上記の 5 種類と完全に一致する GGUF のみに対応します。不足するランタイムの取得にはネット接続が必要です。

**Assets** の Windows 版 ZIP を選びます。旧版はタスクトレイから終了し、新しいフォルダーにすべて展開して `FewerKeys.exe` を起動してください。日本語を選んでモデルを取得すると、音声認識と文章整理をオフラインで使えます。Python の追加インストールは不要です。自分の API を使う場合、指定した事業者に送るのは整理する文章だけです。

右 Alt で文章整理、右 Ctrl で原文入力を開始します。同じキーで終了、Esc でキャンセルできます。キーは **設定 → 音声入力キー** で変更できます。処理中は元の入力欄から移動しないでください。自動入力できない場合は、ツールバーから結果または原文をコピーできます。

**Web 版はクラウドを利用します。** 停止時または制限時間に達したとき、音声と原文を当サイト経由で Alibaba Cloud 百錬の北京エンドポイントに送信します。停止前にキャンセルすれば送信されません。当サイトは口述履歴を保存しませんが、[百錬は法令に基づき呼び出しデータを保存します](https://help.aliyun.com/zh/model-studio/privacy-notice)。機密情報は話さないでください。ゲストは 1 日 5 回、各 30 秒まで。ChatGPT でログインすると 1 日 30 回、各 60 秒まで利用できます。毎日 UTC 0 時にリセットされます。

---

[源码运行、测试和打包](docs/development.md) · [MIT 许可](LICENSE) · [第三方组件与模型许可](THIRD_PARTY.md)

如果这个工具帮到了你，欢迎在 [GitHub](https://github.com/FUJIE-Ohiro/FewerKeys) 点 **Star**。
