"""One utterance at a time. No microphone data is ever sent to a text provider."""
from dataclasses import dataclass, field
import secrets
import time

from native_speech import LIMIT
from native_edit import refine, valid_prompt
from local_context import STYLES, clean_pairs
from noise_reduction import reduce_noise
from config import MODEL_REPOS
from polish import Editor
from speech_edges import edge_risk


@dataclass
class Recording:
    mode: str
    editor: object
    until: float
    evicted: bool = False
    ticket: str = field(default_factory=lambda: secrets.token_hex(12))
    hints: tuple = field(default=(), repr=False)
    pairs: tuple = field(default=(), repr=False)
    style: str = 'default'
    prompt: str = field(default='', repr=False)
    denoise: bool = False
    pad_ticket: str | None = None
    pad_cancelled: bool = False

    @property
    def local_edit(self):
        return self.mode == 'edit' and self.editor.size in MODEL_REPOS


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
        self.custom_prompt = ''
        self.denoise = False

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
        if self.recording and self.recording.pad_ticket is not None:
            extra['padTicket'] = self.recording.pad_ticket
        return self.panel.send(dict(op='voice', phase=phase, note=note, **extra))

    def press(self, key, *, pad_ticket=None):
        if self.stopped():
            return
        if key == 'cancel':
            if self.recording:
                try:
                    self.io.cancel()
                    self.notify('cancelled', '录音已取消')
                finally:
                    self.recording = None
            return
        if key not in ('edit', 'raw'):
            return
        if self.recording:
            if self.recording.mode == key and self.recording.pad_ticket is None and pad_ticket is None:
                self.finish()
            return
        editor = self.session.current
        if pad_ticket is None:
            self.io.begin()
        else:
            self.io.begin(panel_only=True)
        self.recording = Recording(key, editor, time.monotonic() + LIMIT, pad_ticket=pad_ticket)
        self.recording.denoise = self.denoise
        if self.recording.local_edit:
            self.recording.prompt = self.custom_prompt
        action = '原文' if key == 'raw' else {
            'api': 'API 整理', 'raw': '原文'
        }.get(editor.size, '本地整理')
        label = self.key_names[key] + ' ' + action if pad_ticket is None else action
        anchor = _anchor(getattr(self.io, 'target', None)) if pad_ticket is None else {}
        if not self.notify('recording', label + '  ·  再按结束，Esc 取消', limit=LIMIT,
                           learnTicket=self.recording.ticket,
                           learnMode='local' if self.recording.local_edit else
                           'api' if key == 'edit' and editor.size == 'api' else 'raw', **anchor):
            self.recording = None
            self.io.cancel()
            return
        self._preload(key, editor)

    def writing_options(self, message):
        custom = message.get('template', '')
        self.custom_prompt = custom if valid_prompt(custom) else ''
        self.denoise = message.get('denoise') is True

    def speech_hints(self, message):
        # A reply on the local UI pipe is valid for exactly one local AI take.
        capture = self.recording
        if not capture or message.get('ticket') != capture.ticket or not capture.local_edit:
            return
        words = message.get('words')
        if isinstance(words, list) and len(words) <= 64 and all(
                isinstance(w, str) and 1 <= len(w) <= 40
                and w.isprintable() and w.strip() == w for w in words):
            capture.hints = tuple(words)
            capture.pairs = clean_pairs(message.get('pairs'))
            style = message.get('style')
            capture.style = style if isinstance(style, str) and style in STYLES else 'default'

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
        # Keep the origin attached to every progress and result frame, including
        # a timeout-driven stop. It must never depend on the focused window.
        try:
            self._finish(self.recording)
        finally:
            self.recording = None

    def _finish(self, capture):
        def interrupted():
            if self.stopped():
                return True
            if capture.pad_cancelled:
                self.notify('cancelled', '录音已取消')
                return True
            return False

        audio = self.io.finish()
        if interrupted():
            return
        started = time.monotonic()
        pending = self.loading.get('speech')
        if (pending is not None and not pending.done()) or (pending is None and not self.speech.session):
            if not self.notify('loadingSpeech', '正在加载本地语音模型…'):
                return
            if pending is None:
                self.speech.load()
        self.wait_for('speech')
        if interrupted() or not self.notify('recognizing', '正在本机识别…'):
            return
        used_hints = bool(capture.hints and capture.local_edit and capture.editor is self.session.current)
        filtered = reduce_noise(audio, enabled=capture.denoise)
        noise_used = filtered is not audio
        if used_hints:
            text = self.speech.transcribe(filtered, hints=capture.hints)
        else:
            text = self.speech.transcribe(filtered)
        del filtered
        # Keep the clean-up model and API completely out of this local check.
        edges = edge_risk(audio) if text and text.strip() else ''
        del audio
        self.activity.recognized(time.monotonic())
        if interrupted():
            return
        editor = capture.editor
        note = '原文'
        extra = {'edgeRisk': edges} if edges else {}
        extra['learnTicket'] = capture.ticket
        if noise_used:
            extra['noiseUsed'] = True
        if used_hints:
            extra['personalHintsUsed'] = True
        if capture.mode == 'edit' and editor.size != 'raw':
            extra['aiRequested'] = True
            extra['aiFallback'] = True
        formatted = False
        if capture.mode == 'edit' and editor is self.session.current and editor.available:
            try:
                pending = self.loading.get('text')
                if pending is not None and not pending.done():
                    if not self.notify('loadingText', '正在加载本地整理模型…'):
                        return
                self.wait_for('text')
                if interrupted():
                    return
                if capture.evicted or not self._permit_editor(editor):
                    if self.session.process is not None:
                        self.session.close()
                    raise _BusyGPU
                self.prepare_editor(editor)
                if interrupted() or not self.notify('editing', '正在通过 API 整理…' if editor.size == 'api'
                                                     else '正在本机整理…'):
                    return
                # Sending the phase to the UI can block. Recheck immediately
                # before handing the transcript to the editor.
                if interrupted():
                    return
                result = refine(editor, text, custom=capture.prompt, hints=capture.pairs, style=capture.style)
                if result.selected:
                    extra['softSelected'] = len(result.selected)
                    extra['softHits'] = ','.join(str(i) for i in result.changed)
                if result.styled:
                    extra['styleUsed'] = True
                if result.reason == 'ok':
                    extra['aiFallback'] = False
                    extra['localEdit'] = capture.local_edit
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
        if interrupted():
            return
        elapsed = time.monotonic() - started
        if not text or not text.strip():
            raise ValueError('没有识别到文字，请再试一次。')
        try:
            internal = capture.pad_ticket is not None or self.io.target_is_panel(self.panel.pid)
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
