"""One utterance at a time. No microphone data is ever sent to a text provider."""
from dataclasses import dataclass
import time

from native_speech import LIMIT
from native_edit import refine
from config import MODEL_REPOS
from polish import Editor
from speech_edges import edge_risk


@dataclass
class Recording:
    mode: str
    editor: object
    until: float
    evicted: bool = False


def _anchor(target):
    # This identity travels only on the local UI pipe, never in a diagnostic.
    if not isinstance(target, tuple) or len(target) < 2:
        return {}
    return dict(zip(('hwnd', 'focus', 'windowThread', 'windowOwner', 'focusThread', 'focusOwner'), target))


def _edit_note(result, original):
    if result.suggestion:
        return '回复过长，已保留原文，请核对建议'
    if result.reason == 'ok':
        return 'AI 未改动原文' if result.text == original else 'AI 已整理'
    return {'length': '内容过长，已保留原文',
            'format': '格式受限，已保留原文',
            'incomplete': '回复不完整，已保留原文',
            'transcription-only': '整理服务不可用，仅转写'}.get(result.reason, '已保留原文')


class Dictation:
    def __init__(self, io, speech, session, activity, panel, stopped, pool=None, budget=None):
        self.io, self.speech, self.session = io, speech, session
        self.activity, self.panel, self.stopped = activity, panel, stopped
        self.recording = None
        self.key_names = {'edit': '右 Alt', 'raw': '右 Ctrl'}
        self.pool = pool
        self.budget = budget
        self.loading = {}

    def _permit_editor(self, editor, *, preload=False):
        if self.budget is None or editor.size not in MODEL_REPOS:
            return True
        free = self.budget.read(time.monotonic(), fresh=True)
        reserve = 0
        if preload and not self.speech.session:
            reserve = {'sense': 0, '1.7b': 2.5}.get(self.session.speech_size, 1.25)
        proc = self.session.process
        return self.budget.permits(free, editor.size, loaded=proc is not None and proc.poll() is None,
                                   speech_needed=reserve)

    def _preload(self, key, editor):
        # A pending load from a cancelled capture still owns its model.
        allow = key == 'edit' and editor.size in MODEL_REPOS and 'text' not in self.loading
        if self.budget and not self.loading and editor.size in MODEL_REPOS:
            if not self._permit_editor(editor, preload=True):
                allow = False
                if self.session.process is not None:
                    self.session.close()
                    self.recording.evicted = True
        elif self.budget and self.loading:
            allow = False
        if self.pool is None or self.activity.mode == 'low':
            return
        if 'speech' not in self.loading:
            self.loading['speech'] = self.pool.submit(self.speech.load)
        if allow:
            self.loading['text'] = self.pool.submit(editor.start)

    def wait_for(self, kind):
        future = self.loading.pop(kind, None)
        if future is not None:
            try:
                future.result()
                if kind == 'text':
                    self.activity.idle_since = time.monotonic()
            except Exception:
                if kind == 'text':
                    self.session.current.close()
                raise

    def settle(self):
        # A cancelled recording can leave a model load in progress. Always join
        # before switching providers or freeing the models on the idle timer.
        for kind in list(self.loading):
            try:
                self.wait_for(kind)
            except Exception:
                pass  # Best effort only. A new utterance can retry.

    def notify(self, phase, note, **extra):
        return self.panel.send(dict(op='voice', phase=phase, note=note, **extra))

    def press(self, key):
        if self.stopped():
            return
        if key == 'cancel':
            if self.recording:
                self.recording = None
                self.io.cancel()
                self.notify('cancelled', '录音已取消')
            return
        if key not in ('edit', 'raw'):
            return
        if self.recording:
            if self.recording.mode == key:
                self.finish()
            return
        editor = self.session.current
        self.io.begin()
        self.recording = Recording(key, editor, time.monotonic() + LIMIT)
        action = '原文' if key == 'raw' else {
            'api': 'API 整理', 'raw': '原文'
        }.get(editor.size, '本地整理')
        label = self.key_names[key] + ' ' + action
        target = getattr(self.io, 'target', None)
        anchor = _anchor(target)
        if not self.notify('recording', label + '  ·  再按结束，Esc 取消', limit=LIMIT, **anchor):
            self.recording = None
            self.io.cancel()
            return
        self._preload(key, editor)

    def tick(self, now):
        if self.recording:
            if now >= self.recording.until:
                self.finish()
            return
        if any(not job.done() for job in self.loading.values()):
            return
        self.settle()
        seconds = self.activity.speech.minutes(self.activity.mode) * 60
        editor_seconds = self.activity.editor_seconds
        if self.budget:
            if self.session.process is None and not self.speech.session:
                return
            # CPU recognition occupies no VRAM. A busy GPU should not force
            # SenseVoice through a cold start on every utterance.
            cpu_speech = self.session.speech_size == 'sense'
            free = None if cpu_speech and self.session.process is None else self.budget.read(now)
            seconds = self.budget.retention(None if cpu_speech else free, seconds, self.activity.mode)
            editor_seconds = self.budget.retention(free, editor_seconds, self.activity.mode)
        self.speech.release_idle(now, seconds)
        if self.session.process is not None and (not editor_seconds or
                                                 now - self.activity.idle_since >= editor_seconds):
            self.session.close()

    def prepare_editor(self, editor):
        if editor.size not in MODEL_REPOS:
            return
        # A running server can still be starting up. Join preloads first.
        if isinstance(editor, Editor) and (editor.process is None or editor.process.poll() is not None):
            self.notify('loadingText', '正在加载本地整理模型…')
            editor.start()

    def finish(self):
        capture, self.recording = self.recording, None
        audio = self.io.finish()
        if self.stopped():
            return
        started = time.monotonic()
        pending = self.loading.get('speech')
        if (pending is not None and not pending.done()) or (pending is None and not self.speech.session):
            if not self.notify('loadingSpeech', '正在加载本地语音模型…'):
                return
            if pending is None:
                self.speech.load()
        self.wait_for('speech')
        if self.stopped() or not self.notify('recognizing', '正在本机识别…'):
            return
        text = self.speech.transcribe(audio)
        # Keep the clean-up model and API completely out of this local check.
        edges = edge_risk(audio) if text and text.strip() else ''
        del audio
        self.activity.recognized(time.monotonic())
        if self.stopped():
            return
        editor = capture.editor
        note = '原文'
        extra = {'edgeRisk': edges} if edges else {}
        formatted = False
        if capture.mode == 'edit' and editor is self.session.current and editor.available:
            try:
                pending = self.loading.get('text')
                if pending is not None and not pending.done():
                    if not self.notify('loadingText', '正在加载本地整理模型…'):
                        return
                self.wait_for('text')
                if self.stopped():
                    return
                if capture.evicted or not self._permit_editor(editor):
                    if self.session.process is not None:
                        self.session.close()
                    raise _BusyGPU
                self.prepare_editor(editor)
                if self.stopped() or not self.notify('editing', '正在通过 API 整理…' if editor.size == 'api'
                                                     else '正在本机整理…'):
                    return
                result = refine(editor, text)
                if result.suggestion:
                    extra['suggestion'] = result.suggestion
                if result.text != text:
                    extra['original'] = text
                note = _edit_note(result, text)
                text = result.text
                formatted = result.reason == 'ok' and '\n' in text
                if editor.size != 'api':
                    self.activity.edited(time.monotonic())
            except _BusyGPU:
                note = '显存紧张，本次仅转写'
            except Exception:
                # Keep the original. Never display a provider's response or key.
                note = '整理失败，已保留原文'
                if editor.size != 'api':
                    editor.close()
        elif capture.mode == 'edit':
            if editor is not self.session.current:
                note = '整理设置已变，本次仅转写'
            else:
                note = {'raw': '未选择文字模型，仅转写',
                        'api': 'API 不可用，仅转写'}.get(editor.size, '文字模型不可用，仅转写')
        if self.stopped():
            return
        elapsed = time.monotonic() - started
        if not text or not text.strip():
            raise ValueError('没有识别到文字，请再试一次。')
        try:
            internal = self.io.target_is_panel(self.panel.pid)
            if not internal:
                target = getattr(self.io, 'target', None)
                extra.update(_anchor(target))
                # Never send a line break to a chat box. Keep the formatted
                # version in the panel for explicit copying and comparison.
                if formatted:
                    inline = ' '.join(line.strip() for line in text.splitlines() if line.strip())
                    delivery = self.io.insert(inline)
                    note = '已单行输入，分行版可复制'
                else:
                    delivery = self.io.insert(text)
                if delivery == 'paste':
                    extra['paste'] = True
                elif isinstance(target, tuple):
                    extra['deliveryStatus'] = 'typed'
        except (RuntimeError, OSError):
            reason = getattr(self.io, 'delivery_problem', None)
            allowed = ('start', 'stop', 'focus', 'unsafe', 'held', 'dispatch', 'partial')
            extra['deliveryStatus'] = reason if isinstance(reason, str) and reason in allowed else 'unknown'
            self.notify('error', '未能确认输入，请在独立版窗口复制结果。', text=text, **extra)
            return
        self.notify('done', f'{note}  ·  {elapsed:.2f} 秒', text=text, insert=internal, **extra)


class _BusyGPU(Exception):
    """The user still gets the local transcript, without invoking another provider."""
