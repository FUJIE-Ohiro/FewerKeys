"""One cancellable installer per desktop. Only the command loop changes preferences."""
import hashlib
from pathlib import Path
import shutil
import tempfile
import threading
import time

from components import WEIGHTS, MODELS
from config import HOME
from native_assets import weights
from transfer import Cancelled, awake, checkpoint


def import_catalog():
    for size in ('0.6b', '1.7b'):
        path, (_, digest, length) = weights(size)
        yield size, path, digest, length
    for size, (_, _, digest, length) in WEIGHTS.items():
        if MODELS[size].parent == HOME / 'models':
            yield size, MODELS[size], digest, length


def import_weight(filename, report, stop, expected=None):
    """Stage only a pinned GGUF at its catalog location. Never move the selected file."""
    source = Path(filename)
    if source.suffix.lower() != '.gguf' or not source.is_file():
        raise ValueError()
    length = source.stat().st_size
    match = next(((path, sha) for size, path, sha, count in import_catalog()
                  if count == length and (not expected or size == expected)), None)
    if not match:
        raise ValueError()
    path, sha = match
    path.parent.mkdir(parents=True, exist_ok=True)
    # Never replace an existing (possibly user-managed or in-use) model.
    existing = path.exists()
    if existing and not source.samefile(path):
        raise FileExistsError()
    if not existing and shutil.disk_usage(path.parent).free < length:
        raise OSError(28, 'disk')
    staging = None
    try:
        with awake(), source.open('rb') as stream:
            if not existing:
                staging = tempfile.NamedTemporaryFile(dir=path.parent, suffix='.import', delete=False)
            digest = hashlib.sha256()
            last, done = -1., 0
            while True:
                checkpoint(stop)
                block = stream.read(2 ** 20)
                if not block:
                    break
                done += len(block)
                if done > length:
                    raise ValueError()
                digest.update(block)
                if staging:
                    staging.write(block)
                now = time.monotonic()
                if now - last >= .25 or done == length:
                    report.detail(dict(phase='verifying', label=path.stem, done=done, total=length))
                    last = now
            if done != length or digest.hexdigest() != sha:
                raise ValueError()
            checkpoint(stop)
            if staging:
                staging.close()
                Path(staging.name).rename(path)  # Windows rename fails if target exists
    finally:
        if staging:
            staging.close()
            Path(staging.name).unlink(missing_ok=True)


class Stop(threading.Event):
    def __init__(self, source):
        super().__init__()
        self.paused = threading.Event()
        self.source = source
        self.on_pause = None


class Job:
    def __init__(self, app, initial, speech=None, editor=None, activate=None):
        self.app, self.initial = app, initial
        self.speech, self.editor, self.activate = speech, editor, activate
        self.standalone = not (speech or editor)
        self.can_use = False
        self.expected = self.filename = None
        self.pending = None
        self.lock = threading.Lock()
        self.frame = {}
        self.worker = self.stop = None
        self.importing = False

    def _send(self):
        self.app.panel.send(dict(self.frame, op='transfer', initial=self.initial,
                                 canUse=self.can_use, mode=self.stop.source, importing=self.importing))

    def redraw(self):
        with self.lock:
            self._send()

    def __call__(self, text, percent):
        self.detail(dict(phase='working', text=text))

    def detail(self, data):
        with self.lock:
            if self.stop.is_set() or data.get('phase') == 'completed':
                return
            self.frame = data
            if data.get('phase') != 'error':  # errors are actionable only after worker exit
                self._send()

    def start(self, work, mode='auto', filename=None):
        self.pending = None
        self.stop = Stop(mode)
        self.stop.on_pause = lambda: self.detail(dict(self.frame, phase='paused'))
        if filename:
            self.before_import = self.frame
        self.filename, self.importing = filename, bool(filename)
        self.detail(dict(phase='working'))
        self.worker = threading.Thread(target=self._run, args=(work,), name='Model installer')
        self.worker.start()

    def _run(self, work):
        error = None
        try:
            if self.filename:
                import_weight(self.filename, self, self.stop, self.expected)
                self.filename = None
                self.importing = False
            self.checkpoint()
            if not self.standalone:
                work(self)
        except Cancelled:
            self.stop.set()
        except Exception as exc:
            error = dict(self.frame, phase='error')
            if self.importing:
                if not self.standalone:
                    error = dict(self.before_import, phase='error')
                    self.filename, self.importing = None, False
                error.update(code='IMPORT', text='请选择匹配的完整 GGUF 模型文件。')
                if isinstance(exc, FileExistsError):
                    error.update(code='EXISTS', text='模型目录已存在同名文件，未覆盖。')
            elif isinstance(exc, RuntimeError):
                error.update(text=str(exc))
            else:
                error.update(text='组件准备失败，请检查网络和可用空间。')
            if isinstance(exc, OSError):
                error.update(code='DISK' if exc.errno == 28 else 'WRITE')
        finally:
            self.app.commands.put(dict(op='transferDone', job=self, token=self.stop, error=error))

    def checkpoint(self):
        checkpoint(self.stop)

    def close(self):
        self.stop.set()
        if self.worker:
            self.worker.join()

    def control(self, action, command, work):
        mode, filename = self.stop.source, self.filename
        if self.pending:
            return
        if action == 'pause':
            if self.frame.get('phase') not in ('downloading', 'waiting'):
                return
            self.stop.paused.set()
            return
        if action in ('resume', 'background') and self.frame.get('phase') != 'error':
            self.stop.paused.clear()
            return
        if action == 'source':
            mode = command.get('source')
            if mode not in ('auto', 'primary', 'alternate') or not self.frame.get('hasMirror'):
                return
        elif action == 'import':
            filename = command.get('path')
            if not isinstance(filename, str) or not filename or self.frame.get('phase') not in ('paused', 'error'):
                return
        elif action not in ('cancel', 'skip', 'retry', 'background'):
            return
        if self.worker:
            self.pending = (action, mode, filename)
            self.stop.set()
        elif action not in ('cancel', 'skip'):
            self.start(work, mode, filename)

    def finish(self, command, work):
        """Return True when a final result can be applied by the owner."""
        if (command.get('job') is not self or command.get('token') is not self.stop
                or not self.worker):
            return False
        self.worker.join()
        self.worker = None
        if self.pending:
            action, mode, filename = self.pending
            if action not in ('cancel', 'skip'):
                self.start(work, mode, filename)
                return False
        elif command['error'] and not self.stop.is_set():
            self.detail(command['error'])
            self.redraw()
            return False
        return True
