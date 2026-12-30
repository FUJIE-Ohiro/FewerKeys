# SenseVoiceSmall 离线识别（可选）

Windows x64 用户可在应用里选择 SenseVoice Small。首次安装会从 GitHub 下载模型及 CPU 运行库，合计约 171.5 MB（164 MiB）。安装后可断网转写，无需用户安装 Python、CUDA 或单独下载权重。语音识别在本机执行。如果另外选择 API 整理，识别出的文字会交给所选服务处理。

适合希望减少语音识别显存占用、以短句听写为主的用户。切换语音模型不改变文字整理模型。若同时加载本地 4B 等文字模型，该部分仍会占用相应的内存或显存。

## 来源与许可

- **SenseVoiceSmall** 由阿里巴巴集团 FunAudioLLM / FunASR 团队开发。参见[原始模型](https://huggingface.co/FunAudioLLM/SenseVoiceSmall)及 [FunASR 模型开源协议 v1.1 和 SenseVoiceSmall 商用说明](https://github.com/QwenAudio/SenseVoice/blob/995f3f014d60436dd3f0272b1cad4daa6a46d35c/MODEL_LICENSE.md)。此处使用 [k2-fsa 发布的 INT8 ONNX 转换包](https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/sherpa-onnx-sense-voice-zh-en-ja-ko-yue-int8-2024-07-17.tar.bz2)，保留包内的 README.md、LICENSE 和词表。
- [sherpa-onnx 2.0.4](https://github.com/k2-fsa/sherpa-onnx/releases/tag/v2.0.4) 使用 [Apache-2.0](https://github.com/k2-fsa/sherpa-onnx/blob/v2.0.4/LICENSE)。采用其 [Windows x64 CPU 动态库](https://github.com/k2-fsa/sherpa-onnx/releases/download/v2.0.4/sherpa-onnx-v2.0.4-win-x64-shared-MT-Release-no-tts-lib.tar.bz2)，通过 [C API](https://github.com/k2-fsa/sherpa-onnx/blob/v2.0.4/sherpa-onnx/c-api/c-api.h) 调用。
- 该运行库内的 Microsoft ONNX Runtime 1.28.2 使用 [MIT](https://github.com/microsoft/onnxruntime/blob/main/LICENSE)，另见[第三方声明](https://github.com/microsoft/onnxruntime/blob/main/ThirdPartyNotices.txt)。

以上权重、词表和动态库由用户选择后从上游获取。若改为随包重新分发，需要分别核对转换包、词表、运行库及其依赖的条款和随附材料。

## 安装与验证

| 文件 | 下载字节数 | SHA-256 |
| --- | ---: | --- |
| SenseVoiceSmall INT8，2024-07-17 | 163,002,883 | `7d1efa2138a65b0b488df37f8b89e3d91a60676e416f515b952358d83dfd347e` |
| sherpa-onnx 2.0.4，CPU，MT，no-tts | 8,477,986 | `cb82aa455d4058ab68b64ba0db79f35aabc407c93b679608116555ea1b6a18ae` |

模型包校验值与 GitHub 发行资产摘要一致，运行库校验值与[上游清单](https://github.com/k2-fsa/sherpa-onnx/releases/download/v2.0.4/checksum.txt)一致。下载可以续传。安装时先检查压缩包，再将指定文件写入临时目录并逐一核对摘要。已存在但校验失败的文件不会被覆盖。解压后约占 263 MB，保留下载缓存时合计约 434 MB。以下路径均相对于本版数据目录（默认为 `%LOCALAPPDATA%\LocalVoiceNative`）。

- `downloads/` 存放压缩包和未完成下载。
- `models/sensevoice-small/` 存放权重、词表和上游说明。
- `runtime/sherpa-onnx-2.0.4-cpu/` 存放三个 DLL。

[识别模块](../src/sense_voice.py)在加载前再次校验文件。自动识别语种，启用数字等文本规范化，CPU 使用三个推理线程。超过 30 秒的录音会分段处理，优先在每段第 20 至 28 秒之间较安静的地方切开。持续说话时分界处仍有切词风险。此路径不传入 Qwen 的识别词汇提示。

开发者可在项目根目录运行 `python -B -X utf8 -m unittest discover -s tests -t . -p test_sense_voice.py -v`。这些单元测试不访问网络和个人录音。换版本时还需重新核实 C 结构布局、压缩包、解压后文件及 DLL 依赖，并在打包环境中用合成样音复验。
