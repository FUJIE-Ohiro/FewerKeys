# LocalVoice Beta

在 Windows 上用语音打字。轻按右 Ctrl 输入原话，轻按右 Alt 让 AI 整理口述。语音在本机识别，装好本地模型后可离线使用。

**[下载 Windows x64 试用包](https://github.com/FUJIE-Ohiro/LocalVoice-Beta/releases/download/p3-basic/LocalVoice-Beta-P3-Basic-Windows-x64.zip)**　[版本说明和 SHA-256](https://github.com/FUJIE-Ohiro/LocalVoice-Beta/releases/tag/p3-basic)　[反馈问题](https://github.com/FUJIE-Ohiro/LocalVoice-Beta/issues)

## 第一次使用

1. 将 ZIP **全部解压**，保留 `_internal` 文件夹，双击 `LocalVoiceNative.exe`。无需另装 Python、Handy 或 LM Studio。
2. 首次启动会从 GitHub 和 Hugging Face 下载约 0.87 GB 的语音组件。把光标放在试写框，轻按右 Ctrl 开始说话，再按一次结束。录音时按 Esc 取消。
3. 想让 AI 整理文字，在「文字整理」中选 4B 并确认下载，或手动配置 API。之后用右 Alt 开始和结束。未启用整理服务或显存不足时，右 Alt 会保留原文。

![在试写框内对比识别原文和整理结果，使用模拟内容](docs/comparison.png)

AI 可能改错人名、数字或否定。点击「对照原文」核实，必要时用「复制原文」取回刚才的内容。输入到其他应用时会合并换行，避免误发消息。需要保留段落时请点「复制分行版」。

## 怎么选模型

| 用途 | 下载与配置 |
| --- | --- |
| 本地语音输入 | 默认 Qwen3-ASR 0.6B，支持 CPU 或 Vulkan，建议预留 2 GB 磁盘。可选 1.7B。 |
| 本地 AI 整理 | 建议先试 Qwen3 4B，另下载约 3.28 GB，含 CUDA 组件。推荐 16 GB 内存、8 GB 显存的 NVIDIA 显卡和 8 GB 可用磁盘。也可选 7B、14B。 |
| 自选 API | 支持兼容 Chat Completions 的服务。确认后，右 Alt 会将待整理文字发送给所选服务，可能产生费用。右 Ctrl 只做本地识别。 |

## 系统与隐私

- 适用于 Windows 11 x64，需 .NET Framework 4.8。Windows 10 x64 未单独验证。若提示缺少 VCRUNTIME140 或 MSVCP140，请安装[微软 x64 运行库](https://learn.microsoft.com/zh-cn/cpp/windows/latest-supported-vc-redist)。试用包未签名，请核对来源和校验值。
- 录音最长 90 秒。最小化后仍可使用，关闭窗口会退出。部分键盘布局将右 Alt 当作 AltGr。听写期间请保持输入焦点，避免在终端或密码框使用。
- 这个版本不持久保存按键内容、录音或听写历史。最近一次结果可在窗口查看，退出前请保存试写内容。API 配置仅当前会话有效。模型、偏好和使用频率分数在 `%LOCALAPPDATA%\LocalVoiceNative`。

[使用说明](docs/start-zh.txt) · [源码运行、测试和打包](docs/development.md) · [MIT 许可](LICENSE) · [第三方组件与模型许可](THIRD_PARTY.md)
