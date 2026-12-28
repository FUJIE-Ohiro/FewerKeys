"""Optional Windows x64 SenseVoice Small INT8 via sherpa-onnx 2.0.4 CPU C API.

Only prepare() can use the network. No Python sherpa, NumPy or Torch dependency.
See docs/sensevoice.md for download sources and licenses.
"""
import ctypes as c
import hashlib
from pathlib import Path
import tarfile
import tempfile
import time

from components import CACHE, Cancelled, download, remaining, verified
from config import HOME

RATE = 16000
MODEL = HOME / 'models' / 'sensevoice-small' / 'model.int8.onnx'
RUNTIME = HOME / 'runtime' / 'sherpa-onnx-2.0.4-cpu'
_BASE = 'https://github.com/k2-fsa/sherpa-onnx/releases/download/'
_MODEL_DIR = 'sherpa-onnx-sense-voice-zh-en-ja-ko-yue-int8-2024-07-17'
_LIB_DIR = 'sherpa-onnx-v2.0.4-win-x64-shared-MT-Release-no-tts-lib'
ASR = (_BASE + 'asr-models/' + _MODEL_DIR + '.tar.bz2',
       '7d1efa2138a65b0b488df37f8b89e3d91a60676e416f515b952358d83dfd347e', 163002883)
NATIVE = (_BASE + 'v2.0.4/' + _LIB_DIR + '.tar.bz2',
          'cb82aa455d4058ab68b64ba0db79f35aabc407c93b679608116555ea1b6a18ae', 8477986)
DOWNLOAD_BYTES = ASR[2] + NATIVE[2]
_MODEL_FILES = {
    'model.int8.onnx': ('c71f0ce00bec95b07744e116345e33d8cbbe08cef896382cf907bf4b51a2cd51', 239233841),
    'tokens.txt': ('f449eb28dc567533d7fa59be34e2abca8784f771850c78a47fb731a31429a1dc', 315894),
    'LICENSE': ('221c6df10b0931a5629adad671ea48fb7747e034c414b6d2bfa275bc3dd4ea17', 71),
    'README.md': ('763991a00edaea534ab36bf1b7cf89e61e911666dcfabbba71f91f9f7c593a63', 104),
}
_LIB_FILES = {
    'sherpa-onnx-c-api.dll': ('7040c4df0b2ef8aceed05e63e5ed97fc23377122b84a6b86798695f879dac57e', 5258240),
    'onnxruntime.dll': ('7f66f939a881baf4f46a2216496798edf4a1429878b646d12674aa62f27d8a25', 17799168),
    'onnxruntime_providers_shared.dll': ('551d0e1fe4c227d8542314ba718d52f4379e0c7bfe729a37c59833a884e27b4d', 104960),
}


def _complete(root, files, deep=False):
    try:
        for leaf, (digest, size) in files.items():
            path = root / leaf
            if path.is_symlink() or not path.is_file() or path.stat().st_size != size:
                return False
            if deep and not verified(path, digest, size):
                return False
        return True
    except OSError:
        return False


def ready():
    """Quick inventory for UI polling. Verify every file again before loading."""
    return _complete(MODEL.parent, _MODEL_FILES) and _complete(RUNTIME, _LIB_FILES)


def _packages():
    return (
        (NATIVE, RUNTIME, _LIB_DIR + '/lib', _LIB_FILES, 'SenseVoice CPU'),
        (ASR, MODEL.parent, _MODEL_DIR, _MODEL_FILES, 'SenseVoice Small'),
    )


def _archive(spec):
    return CACHE / spec[0].rsplit('/', 1)[1]


def missing_bytes():
    """Estimate remaining transfer, including a resumable .part file."""
    return sum(remaining(_archive(spec), spec[2])
               for spec, root, _, files, _ in _packages() if not _complete(root, files))


def _check_cancel(cancel):
    if cancel.is_set():
        raise Cancelled()


def _unpack(archive, prefix, root, files, cancel):
    # Only exact member names can supply bytes. Output paths always come from
    # our constants, never from the archive. Read the bzip2 stream only once.
    wanted = {prefix + '/' + name: name for name in files}
    root.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=root.parent) as tmp:
        target = Path(tmp) / 'verified'
        target.mkdir()
        with tarfile.open(archive, 'r|bz2', bufsize=256 * 1024) as tar:
            for item in tar:
                _check_cancel(cancel)
                leaf = wanted.get(item.name)
                if not leaf:
                    continue
                digest, size = files[leaf]
                dest = target / leaf
                if not item.isfile() or item.size != size or dest.exists():
                    raise RuntimeError('SenseVoice 组件目录结构异常。')
                seen = hashlib.sha256()
                with tar.extractfile(item) as src, dest.open('xb') as sink:
                    while chunk := src.read(1 << 20):
                        _check_cancel(cancel)
                        sink.write(chunk)
                        seen.update(chunk)
                if dest.stat().st_size != size or seen.hexdigest() != digest:
                    raise RuntimeError('SenseVoice 文件校验失败。')
        _check_cancel(cancel)
        if not _complete(target, files):
            raise RuntimeError('SenseVoice 组件不完整。')
        if root.exists():
            raise RuntimeError('SenseVoice 安装目录已存在。')
        target.rename(root)


def prepare(report, cancel):
    for spec, root, prefix, files, label in _packages():
        _check_cancel(cancel)
        if _complete(root, files, deep=True):
            continue
        if root.exists():
            raise RuntimeError('SenseVoice 组件不完整，请先移走目录再重试。' + str(root))
        archive = download(*spec, _archive(spec), label, report, cancel)
        _check_cancel(cancel)
        report('正在解包 ' + label, -1)
        _unpack(archive, prefix, root, files, cancel)


# sherpa-onnx/c-api/c-api.h, v2.0.4, Windows x64. Inactive models stay
# zero-initialized. Arrays below group contiguous fields of the same C type.
_Str, _Int, _Float = c.c_char_p, c.c_int32, c.c_float


class _Whisper(c.Structure):
    _fields_ = [('paths', _Str * 4), ('options', _Int * 3)]


class _Sense(c.Structure):
    _fields_ = [('model', _Str), ('language', _Str), ('use_itn', _Int)]


class _Canary(c.Structure):
    _fields_ = [('paths', _Str * 4), ('use_pnc', _Int)]


class _Nano(c.Structure):
    _fields_ = [('strings', _Str * 6), ('max_tokens', _Int),
                ('temperature', _Float), ('top_p', _Float), ('seed', _Int),
                ('language', _Str), ('itn', _Int), ('hotwords', _Str)]


class _Qwen(c.Structure):
    _fields_ = [('paths', _Str * 4), ('limits', _Int * 2), ('temperature', _Float),
                ('top_p', _Float), ('seed', _Int), ('hotwords', _Str)]


class _Models(c.Structure):
    _fields_ = [('transducer', _Str * 3), ('paraformer', _Str), ('nemo', _Str),
                ('whisper', _Whisper), ('tdnn', _Str), ('tokens', _Str),
                ('threads', _Int), ('debug', _Int), ('provider', _Str),
                ('model_type', _Str), ('modeling_unit', _Str), ('bpe_vocab', _Str),
                ('telespeech', _Str), ('sense', _Sense), ('moonshine', _Str * 5),
                ('fire_red', _Str * 2), ('dolphin', _Str), ('zipformer', _Str),
                ('canary', _Canary), ('wenet', _Str), ('omnilingual', _Str),
                ('medasr', _Str), ('nano', _Nano), ('fire_red_ctc', _Str),
                ('qwen', _Qwen), ('cohere', _Str * 3), ('cohere_flags', _Int * 2),
                ('w2v_bert', _Str), ('kaldi', _Str)]


class _Config(c.Structure):
    _fields_ = [('rate', _Int), ('dim', _Int), ('models', _Models),
                ('lm', _Str), ('lm_scale', _Float), ('method', _Str),
                ('active_paths', _Int), ('hotwords_file', _Str), ('hotwords_score', _Float),
                ('rule_fsts', _Str), ('rule_fars', _Str), ('blank_penalty', _Float),
                ('homophone', _Str * 3), ('ctc_graph', _Str), ('ctc_max_active', _Int)]


class _Result(c.Structure):
    # The result is owned and allocated by sherpa. Only read its first member.
    _fields_ = [('text', _Str)]


def _bind():
    if c.sizeof(c.c_void_p) != 8:
        raise RuntimeError('SenseVoice 需要 64 位 Windows。')
    # Search only the verified DLL's directory and System32.
    lib = c.CDLL(str(RUNTIME.resolve() / 'sherpa-onnx-c-api.dll'), winmode=0x900)
    ptr = c.c_void_p

    def bind(name, restype, *params):
        fn = getattr(lib, 'SherpaOnnx' + name)
        fn.argtypes, fn.restype = params, restype
        return fn

    if (bind('GetVersionStr', _Str)() != b'2.0.4'
            or bind('GetOnnxruntimeVersionStr', _Str)() != b'1.28.2'):
        raise RuntimeError('SenseVoice 语音推理库版本不匹配。')
    bind('FileExists', _Int, _Str)
    bind('CreateOfflineRecognizer', ptr, c.POINTER(_Config))
    bind('DestroyOfflineRecognizer', None, ptr)
    bind('CreateOfflineStream', ptr, ptr)
    bind('DestroyOfflineStream', None, ptr)
    bind('AcceptWaveformOffline', None, ptr, _Int, c.POINTER(_Float), _Int)
    bind('DecodeOfflineStream', None, ptr, ptr)
    bind('GetOfflineStreamResult', c.POINTER(_Result), ptr)
    bind('DestroyOfflineRecognizerResult', None, c.POINTER(_Result))
    return lib


def _segments(audio):
    """Bound non-streaming attention memory. Split near pauses, with no gaps."""
    pos = 0
    frame = RATE // 10
    while len(audio) - pos > 30 * RATE:
        # Search the last few seconds of the window. The tail is always
        # at least two seconds and every sample belongs to exactly one span.
        gap = min(range(pos + 20 * RATE, pos + 28 * RATE, frame),
                  key=lambda i: sum(abs(x) for x in audio[i:i + frame]))
        cut = gap + frame // 2
        yield pos, cut
        pos = cut
    yield pos, len(audio)


def _join(parts):
    text = ''
    for part in parts:
        # Avoid fusing words where a cut falls between two Latin tokens.
        if (text and text[-1].isascii() and text[-1].isalnum()
                and part[0].isascii() and part[0].isalnum()):
            text += ' '
        text += part
    return text


class SenseVoice:
    """Single-owner CPU recognizer. Construction and idle release never install files."""

    def __init__(self):
        self.model = MODEL
        self.lib = None
        self.session = None
        self.last_use = None

    @property
    def backend(self):
        return 'CPU' if self.session else ''

    def load(self):
        if self.session:
            return
        if not _complete(self.model.parent, _MODEL_FILES, deep=True) or not _complete(
                RUNTIME, _LIB_FILES, deep=True):
            raise RuntimeError('SenseVoice 文件不完整或校验失败。')
        if self.lib is None:
            self.lib = _bind()
        cfg = _Config()
        cfg.rate, cfg.dim = RATE, 80
        cfg.models.threads, cfg.models.provider = 3, b'cpu'
        cfg.models.tokens = str(self.model.with_name('tokens.txt').resolve()).encode('utf8')
        cfg.models.sense = _Sense(str(self.model.resolve()).encode('utf8'), b'auto', 1)
        cfg.method = b'greedy_search'
        if not all(self.lib.SherpaOnnxFileExists(path)
                   for path in (cfg.models.sense.model, cfg.models.tokens)):
            raise RuntimeError('SenseVoice 无法读取模型文件。')
        self.session = self.lib.SherpaOnnxCreateOfflineRecognizer(c.byref(cfg))
        if not self.session:
            raise RuntimeError('SenseVoice 加载失败，请检查模型和可用内存。')
        self.last_use = time.monotonic()

    def _decode(self, audio, start, end):
        stream = self.lib.SherpaOnnxCreateOfflineStream(self.session)
        if not stream:
            raise RuntimeError('SenseVoice 创建语音流失败。')
        try:
            buf = (_Float * (end - start)).from_buffer(audio, start * c.sizeof(_Float))
            self.lib.SherpaOnnxAcceptWaveformOffline(stream, RATE, buf, end - start)
            self.lib.SherpaOnnxDecodeOfflineStream(self.session, stream)
            result = self.lib.SherpaOnnxGetOfflineStreamResult(stream)
            if not result:
                raise RuntimeError('SenseVoice 未返回完整的识别结果。')
            try:
                return (result.contents.text or b'').decode('utf8').strip()
            finally:
                self.lib.SherpaOnnxDestroyOfflineRecognizerResult(result)
        finally:
            self.lib.SherpaOnnxDestroyOfflineStream(stream)

    def transcribe(self, pcm):
        from native_speech import samples
        audio = samples(pcm)
        self.load()
        parts = []
        try:
            for start, end in _segments(audio):
                if not any(abs(x) > 64 / 32768 for x in memoryview(audio)[start:end]):
                    continue
                text = self._decode(audio, start, end)
                if not text:
                    raise ValueError('没有识别到语音，请再试一次。')
                parts.append(text)
        finally:
            self.last_use = time.monotonic()
        if not parts:
            raise ValueError('没有识别到语音，请再试一次。')
        return _join(parts)

    def release_idle(self, now, seconds):
        if self.last_use is not None and now - self.last_use >= seconds:
            self.close()

    def close(self):
        if self.session:
            self.lib.SherpaOnnxDestroyOfflineRecognizer(self.session)
            self.session = None
        self.last_use = None
