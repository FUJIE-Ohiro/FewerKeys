"""Direct offline ASR using the transcribe.cpp 0.6 C ABI. One worker owns the session."""
from array import array
import ctypes as c
from pathlib import Path
import time

from config import HOME, WORDS

ASR_NAME = 'Qwen3-ASR-0.6B-Q8_0.gguf'
MODEL = HOME / 'models' / ASR_NAME
RUNTIME = HOME / 'runtime' / 'transcribe'
RATE = 16000
LIMIT = 90


class _Run(c.Structure):
    _fields_ = [('size', c.c_uint64), ('task', c.c_int), ('timestamps', c.c_int),
                ('pnc', c.c_int), ('itn', c.c_int), ('diarize', c.c_int),
                ('language', c.c_char_p), ('target', c.c_char_p), ('tags', c.c_bool),
                ('family', c.c_void_p), ('drafts', c.c_int32),
                ('vocabulary', c.POINTER(c.c_char_p)), ('count', c.c_int32),
                ('prompt', c.c_char_p), ('prefix', c.c_char_p), ('style', c.c_int)]


def _bind(root):
    lib = c.CDLL(str(Path(root).resolve() / 'transcribe.dll'))
    ptr, string, status = c.c_void_p, c.c_char_p, c.c_int

    def bind(name, result, *args):
        fn = getattr(lib, 'transcribe_' + name)
        fn.argtypes, fn.restype = args, result
        return fn

    if bind('version', string)() != b'0.6.0':
        raise RuntimeError('语音推理库版本不匹配。')
    if bind('abi_struct_size', c.c_size_t, status)(2) != c.sizeof(_Run):
        raise RuntimeError('语音推理库接口不匹配。')
    bind('open', status, string, ptr, ptr, c.POINTER(ptr))
    bind('session_free', None, ptr)
    bind('get_model', ptr, ptr)
    bind('model_backend', string, ptr)
    bind('run_params_init', None, c.POINTER(_Run))
    bind('run', status, ptr, c.POINTER(c.c_float), c.c_int, c.POINTER(_Run))
    bind('full_text', string, ptr)
    bind('was_truncated', c.c_bool, ptr)
    if bind('init_backends_default', status)():
        raise RuntimeError('无法初始化语音推理设备。')
    return lib


def samples(pcm):
    """Reject incomplete audio and digital silence before model loading."""
    if len(pcm) % 2 or not RATE // 5 <= len(pcm) // 2 <= RATE * (LIMIT + 2):
        raise ValueError('录音太短或长度异常，请重新录音。')
    data = memoryview(pcm).cast('h')
    if not any(abs(x) > 64 for x in data):
        raise ValueError('未检测到声音，请检查默认麦克风。')
    return array('f', (x / 32768 for x in data))


class Recognizer:
    def __init__(self, library=None, model=MODEL, words=WORDS):
        self.lib = library if library is not None else _bind(RUNTIME)
        self.model, self.words = model, words
        self.session = c.c_void_p()
        self.last_use = None

    @property
    def backend(self):
        if not self.session:
            return ''
        model = self.lib.transcribe_get_model(self.session)
        return self.lib.transcribe_model_backend(model).decode('utf-8')

    def load(self):
        if self.session:
            return
        status = self.lib.transcribe_open(str(self.model).encode('utf-8'), None, None,
                                          c.byref(self.session))
        if status or not self.session:
            raise RuntimeError(f'语音模型加载失败（{status}），请检查文件和可用显存。')
        self.last_use = time.monotonic()

    def transcribe(self, pcm):
        audio = samples(pcm)
        self.load()
        run = _Run()
        self.lib.transcribe_run_params_init(c.byref(run))
        if self.words:
            terms = [word.encode('utf-8') for word in self.words[:128] if '\x00' not in word]
            run.vocabulary = (c.c_char_p * len(terms))(*terms)
            run.count = len(terms)
        ptr = (c.c_float * len(audio)).from_buffer(audio)
        status = self.lib.transcribe_run(self.session, ptr, len(audio), c.byref(run))
        self.last_use = time.monotonic()
        if status:
            self.close()
            raise RuntimeError(f'语音识别失败（{status}），请尝试分段录音。')
        if self.lib.transcribe_was_truncated(self.session):
            raise RuntimeError('本次识别未完成，请分段重试。')
        result = (self.lib.transcribe_full_text(self.session) or b'').decode('utf-8').strip()
        if not result:
            raise ValueError('没有识别到语音，请再试一次。')
        return result

    def switch(self, model):
        """Called only after the recording and any background load have settled."""
        if self.model == model:
            return
        previous = self.model
        self.close()
        self.model = model
        try:
            self.load()
        except Exception:
            self.close()
            self.model = previous  # lazy reload on the next utterance
            raise

    def release_idle(self, now, seconds):
        if self.last_use is not None and now - self.last_use >= seconds:
            self.close()

    def close(self):
        if self.session:
            self.lib.transcribe_session_free(self.session)
            self.session = c.c_void_p()
        self.last_use = None
