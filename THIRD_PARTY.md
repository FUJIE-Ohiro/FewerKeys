# 第三方组件

FewerKeys 的项目代码采用 [MIT](https://opensource.org/license/mit) 许可，完整声明见 LICENSE。下列第三方组件保留各自许可。

## Windows 试用包

- [CPython](https://docs.python.org/3.11/license.html) 解释器、标准库和扩展模块。构建时从实际 Python 安装目录复制 LICENSE.txt，详见 `_internal/python-license/`，其中含 OpenSSL、libffi 和 bzip2 等声明。
- [PyInstaller](https://pyinstaller.org/en/stable/license.html) 的启动程序和运行时钩子。完整许可与引导程序例外见 `licenses/PyInstaller.txt`。
- [Expat](https://github.com/python/cpython/blob/v3.11.4/Modules/expat/COPYING)、[libmpdec](https://github.com/python/cpython/blob/v3.11.4/Modules/_decimal/libmpdec/mpdecimal.h) 和 [zlib](https://github.com/madler/zlib/blob/v1.2.13/zlib.h) 的补充声明在 `licenses/` 目录。
- 系统需要 Windows x64、.NET Framework 4.8 及适用的 [Microsoft Visual C++ x64 运行库](https://learn.microsoft.com/zh-cn/cpp/windows/latest-supported-vc-redist)。发布脚本会排除 Microsoft CRT 的单独副本。

## 用户首次运行或手动选装时下载

- [SenseVoice Small 和 sherpa-onnx](docs/sensevoice.md) 为可选 CPU 语音识别组件。该说明列出权重、运行库、ONNX Runtime 的来源与许可。

- 语音引擎为 [transcribe.cpp 0.6.0](https://github.com/handy-computer/transcribe.cpp/releases/tag/v0.6.0)，由 Handy 团队维护，MIT，© 2026 The transcribe.cpp authors。语音识别使用 [Qwen3-ASR 0.6B](https://huggingface.co/handy-computer/Qwen3-ASR-0.6B-gguf) 或 [1.7B](https://huggingface.co/handy-computer/Qwen3-ASR-1.7B-gguf) 社区量化权重。
- 本地文字推理使用 [llama.cpp b13368](https://github.com/ggml-org/llama.cpp/releases/tag/b13368)，MIT，及 [NVIDIA CUDA 12.4 运行库](https://docs.nvidia.com/cuda/archive/12.4.1/eula/index.html)。
- 可选文字模型包括 [Qwen3 4B Instruct 2507](https://huggingface.co/unsloth/Qwen3-4B-Instruct-2507-GGUF)、[Qwen2.5 7B Instruct](https://huggingface.co/lmstudio-community/Qwen2.5-7B-Instruct-GGUF) 与 [Qwen3 14B](https://huggingface.co/lmstudio-community/Qwen3-14B-GGUF)。使用或再次分发权重前，请核对相应模型与量化文件的许可、署名和使用条件。

模型和推理组件通过各自的上游来源获取，不随试用包分发。固定版本与校验值见 src/native_assets.py 和 src/components.py。

## Mac 预览版

Mac ZIP 附带 [transcribe.cpp 0.6.0](https://github.com/handy-computer/transcribe.cpp/releases/tag/v0.6.0) 和 [llama.cpp b13368](https://github.com/ggml-org/llama.cpp/releases/tag/b13368) 的 arm64 推理组件与相应许可文件，见应用内 `Contents/Resources/transcribe-licenses` 和 `llama-license.txt`。两套运行库分开加载。模型不包含在 ZIP 中，选用 Qwen3-ASR 0.6B 和 Qwen3 4B Instruct 2507，固定来源与校验值见 [Engine.swift](macos/Engine.swift)。Mac 包不含 Handy 应用、Python、CUDA 或 Windows 专用组件。
