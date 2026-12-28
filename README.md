# LocalVoice Beta

在当前输入框里说话，轻按右 Ctrl 输入原话，轻按右 Alt 整理口述。语音在本机识别，装好本地模型后可以离线使用。

**[下载 Windows x64 试用包 · P4 Basic](https://github.com/FUJIE-Ohiro/LocalVoice-Beta/releases/download/p4-basic/LocalVoice-Beta-P4-Basic-Windows-x64.zip)**　[版本说明与 SHA-256](https://github.com/FUJIE-Ohiro/LocalVoice-Beta/releases/tag/p4-basic)　[反馈问题](https://github.com/FUJIE-Ohiro/LocalVoice-Beta/issues)

## 第一次使用

1. 下载上方 ZIP，选择 **全部解压**，保留 `_internal` 文件夹，双击 `LocalVoiceNative.exe`。无需另装 Python、Handy 或 LM Studio。
2. 选择简体中文、English 或日本語。根据硬件推荐选一种模式，确认后才会从 GitHub 和 Hugging Face 下载缺少的组件。
3. 把光标放进试写框，单独轻按右 Ctrl，松开后说话，再按一次结束。右 Alt 的操作相同。录音时按 Esc 取消。

**从 P3 升级** 请先退出旧版，再解压到新目录运行。首次设置时选「沿用已安装模型」。关闭 P4 主窗口会隐藏到托盘，彻底退出请右键托盘图标选「退出」。

| 模式 | 用途 | 首次下载估算 |
| --- | --- | --- |
| 轻量 | 本地语音输入。没有启用文字整理时，右 Alt 也输出原文 | 约 0.87 GB |
| 智能 | 本地语音识别和 4B 文字整理，适合有足够显存的 NVIDIA 显卡 | 约 4.15 GB |
| 云端 | 本地识别，使用自己配置的兼容 API 整理文字 | 约 0.87 GB |
| 自定义 | 选择 0.6B 或 1.7B 识别模型，按硬件情况选装文字模型 | 以界面显示为准 |

## 听写与纠错

录音条会随收到的音量起伏。听写结束后，浮窗从左到右是恢复原文、重新整理、复制结果、复制原文、历史、关闭。

![六个操作图标](docs/toolbar.png)

恢复或重新整理时，程序会先核对输入位置和文字。无法确认时，请手动复制。历史页的重新整理不会自动输入。人名、数字和否定可能被误改，重要内容请对照原文。下图为模拟示例。

![对照识别原文与整理结果](docs/comparison.png)

- 录音最长 90 秒。期间请保持输入焦点，避免在密码框或终端使用。某些聊天或网页输入区共用同一窗口控件，切换会话可能无法识别。程序不会自动按回车发送。
- 在「历史记录 → 输入方式」切换。漏字、重复或标点异常时试试整段粘贴。无法粘贴或没有文字出现时换成逐字输入。部分键盘将右 Alt 当作 AltGr，可能无法单独触发。
- 整段粘贴临时使用系统剪贴板。如果已有图片、文件或复杂格式，程序可能保留结果供手动复制。剪贴板管理器与目标应用可能留存文字。

## 隐私和系统要求

- 默认仅在本机使用 Windows 当前用户的密钥加密保存最近 **20 条文字，保留 24 小时**，不保存录音。可在「历史记录 → 自动清除」关闭、改期限或选择退出时清除。程序关闭期间到期的记录下次启动清理。清空历史不会清除试写框、其他应用或剪贴板。
- 启用自选 API 后，右 Alt 的待整理文本会发送给所选服务，可能产生费用。用 API 重新整理历史内容时会再次确认该条原文。右 Ctrl 只做本地识别。API 配置仅当前会话有效。
- 适用于 Windows 11 x64，需 .NET Framework 4.8。Windows 10 x64 未单独验证。若提示缺少 VCRUNTIME140 或 MSVCP140，请安装[微软 x64 运行库](https://learn.microsoft.com/zh-cn/cpp/windows/latest-supported-vc-redist)。试用包未签名，请核对来源和校验值。请勿在反馈中附带敏感文字、录音或密钥。

[三语使用说明](docs/START.txt) · [源码运行、测试和打包](docs/development.md) · [MIT 许可](LICENSE) · [第三方组件与模型许可](THIRD_PARTY.md)
