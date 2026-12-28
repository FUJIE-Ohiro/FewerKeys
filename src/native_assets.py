"""Pin local speech models to their matching Windows inference runtimes."""
import json
from pathlib import Path
import shutil
import tarfile
import tempfile

from components import CACHE, Cancelled, download, remaining
import sense_voice
from native_speech import ASR_NAME, MODEL, RUNTIME
from config import HOME
from usage import write_json

NATIVE = ('https://github.com/handy-computer/transcribe.cpp/releases/download/v0.6.0/'
          'transcribe-native-0.6.0-windows-x86_64-cpu-vulkan.tar.gz',
          'd30604227513b5b6545544940806379b5d4e2349efd47265d4db6611cdab453f', 18044508)
ASR = ('https://huggingface.co/handy-computer/Qwen3-ASR-0.6B-gguf/resolve/'
       '7e7c69a577fa2725dfedbe34b5e999336e30a19b/' + ASR_NAME,
       'f081b2d5e23bd669d92cc331d722a8a0681943b8e6f34b48996fd5c319b5acd8', 850423456)
LARGE = ('https://huggingface.co/handy-computer/Qwen3-ASR-1.7B-gguf/resolve/'
         '92282af1610a2db19d66f2bef1e260f5deca782d/Qwen3-ASR-1.7B-Q8_0.gguf',
         '9a0d81792dfea2d5f278b8a63deb3ea6e02139ce42c2301f32ea19c4f77526b7', 2185030624)
PREFERENCE = HOME / 'data/native-speech.json'
SIZES = ('0.6b', '1.7b', 'sense')
BUNDLE = 'transcribe-native-windows-x86_64-cpu-vulkan'


def weights(size):
    if size == '0.6b':
        return MODEL, ASR
    if size == '1.7b':
        return MODEL.with_name(LARGE[0].split('/')[-1]), LARGE
    if size == 'sense':
        return sense_voice.MODEL, sense_voice.ASR
    raise ValueError('未知语音模型。')


def installed(size):
    if size == 'sense':
        return sense_voice.ready()
    path, spec = weights(size)
    return ((RUNTIME / 'transcribe.dll').is_file() and path.is_file()
            and path.stat().st_size == spec[2])


def speech_bytes(size):
    if installed(size):
        return 0
    if size == 'sense':
        return sense_voice.missing_bytes()
    path, spec = weights(size)
    missing = remaining(path, spec[2])
    if not (RUNTIME / 'transcribe.dll').is_file():
        missing += remaining(CACHE / NATIVE[0].split('/')[-1], NATIVE[2])
    return missing


def selected():
    # Existing offline installs with only the larger model stay offline.
    try:
        data = json.loads(PREFERENCE.read_text('utf-8'))
        if isinstance(data, dict) and data.get('size') in SIZES and installed(data['size']):
            return data['size']
    except (OSError, ValueError):
        pass
    return next((s for s in SIZES if installed(s)), SIZES[0])


def speech_state(size):
    local = {s: installed(s) for s in SIZES}
    return dict(size=size, installed=local, downloads={
        s: round(speech_bytes(s) / 2**20) for s in SIZES if not local[s]})


def switch_speech(recognizer, size):
    if size not in SIZES or not installed(size):
        raise RuntimeError('请先下载语音模型。')
    recognizer.switch(weights(size)[0])
    try:
        write_json(PREFERENCE, {'size': size})
    except OSError:
        return '语音模型已切换，但未能保存偏好。'
    return ''


def ready():
    return any(map(installed, SIZES))


def unpack(archive, target):
    target.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=target.parent) as folder:
        # Windows TEMP can be an 8.3 alias or junction. Compare canonical
        # paths on both sides, including on hosted Windows runners.
        root = Path(folder).resolve()
        with tarfile.open(archive, 'r:gz') as tar:
            for item in tar:
                path = root / item.name
                if (not item.isfile() or '..' in Path(item.name).parts
                        or not path.resolve().is_relative_to(root / BUNDLE)
                        or path.name not in ('contract.json', 'LICENSE') and path.suffix != '.dll'):
                    raise RuntimeError('语音组件目录结构异常。')
                path.parent.mkdir(parents=True, exist_ok=True)
                with tar.extractfile(item) as src, path.open('xb') as dest:
                    shutil.copyfileobj(src, dest)
        if not (root / BUNDLE / 'transcribe.dll').is_file() or target.exists():
            raise RuntimeError('语音组件不完整，请检查独立版的 runtime/transcribe 目录。')
        (root / BUNDLE).rename(target)


def prepare(report, cancel, size=None):
    size = size or selected()
    if size == 'sense':
        return sense_voice.prepare(report, cancel)
    path, spec = weights(size)
    if installed(size):
        return
    if not (RUNTIME / 'transcribe.dll').is_file():
        archive = download(*NATIVE, CACHE / NATIVE[0].split('/')[-1], '独立语音推理库', report, cancel)
        if cancel.is_set():
            raise Cancelled()
        unpack(archive, RUNTIME)
    if not installed(size):
        download(*spec, path, f'语音识别模型 {size.upper()}（{spec[2]/1e9:.2f} GB）', report, cancel)
