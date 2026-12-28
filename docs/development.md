# 从源码运行

Mac 使用 Swift 与 AppKit，请参阅 [macOS 构建说明](../macos/README.md#build-from-source)。以下为 Windows 流程。

使用 Windows x64、Python 3.11 x64 和 .NET Framework 4.8。以下命令都从仓库根目录运行。

```powershell
python -X utf8 src/native_app.py
```

如需独立的配置目录，请在启动前设置环境变量 `LOCALVOICE_NATIVE_HOME`。请勿将模型、API 密钥、私人录音或实际听写内容放入仓库。

## 目录

- [src](../src) 存放程序源码。[native_app.py](../src/native_app.py) 是入口，[dictation.py](../src/dictation.py) 协调录音与输入，[desktop](../src/desktop) 是 Windows 界面。
- [assets](../assets) 包含图标与一份基础整理指令。本地和 API 使用相同的基础指令。
- [tests](../tests) 包含离线测试和界面渲染工具。模拟样本无需麦克风、API 或模型。
- [scripts](../scripts) 构建独立 Windows 应用并验证发行包。[licenses](../licenses) 存放附带声明。

## 离线检查

```powershell
python -X utf8 -m unittest discover -s tests -t . -q
python -X utf8 tests/render_desktop.py
python -X utf8 src/native_app.py --package-check
```

## 打包

建议使用全新的虚拟环境。已有的构建目录需先归档。

```powershell
python -m pip install --only-binary=:all: pyinstaller==6.22.3
python -X utf8 scripts/build_native.py
python -X utf8 scripts/package_beta.py
```

打包脚本检查资源与许可，将 ZIP 解压到临时路径，再运行独立程序自检。ZIP 和 SHA-256 文件输出到 `dist/release`。请只分发验证通过的 ZIP。
