"""One dictation session. Only local model preferences survive a restart."""
import json
import time

from config import HOME, MEMORY, MODEL_REPOS
from components import offers
from hardware import detect_hardware, recommend
from optional_api import ApiEditor
from polish import Editor
from usage import write_json

PREFERENCES = HOME / 'data' / 'localvoice-desktop.json'
LOCAL = (*MODEL_REPOS, 'raw')


class Transcript:
    size = 'raw'
    available = False
    process = None

    def polish(self, raw):
        return raw, 'transcription-only'

    def close(self):
        pass


def local_editor(size):
    return Transcript() if size == 'raw' else Editor(size)


def saved_model(path=None):
    try:
        data = json.loads((path or PREFERENCES).read_text('utf-8'))
        if isinstance(data, dict) and data.get('local') in LOCAL:
            return data['local']
    except (OSError, ValueError):
        pass
    return None


def shortcut(settings, name):
    binding = settings.get('bindings', {}).get(name, {}).get('current_binding', '')
    return {'alt_right': '右 Alt', 'ctrl_right': '右 Ctrl'}.get(binding, binding or '未绑定')


class Session:
    """The gateway, warmup and idle monitor share one lock across all switches."""

    def __init__(self, settings, editor=None, *, preferences=None):
        self.settings = settings
        self.preferences = preferences or PREFERENCES
        self.preference = saved_model(self.preferences)
        self.warming = False
        self.notice = ''
        self.current = editor or Transcript()
        self.refresh()
        if editor is None:
            self.current = local_editor(self.default_local)
        self.pending = None

    @property
    def default_local(self):
        return self.preference if self.preference in self.advice['options'] else self.advice['selected']

    def refresh(self):
        self.hardware = detect_hardware()
        proc = self.process
        active = self.current.size if proc and proc.poll() is None else None
        available = {size: Editor(size).available for size in MODEL_REPOS}
        self.advice = recommend(dict(self.hardware, active_size=active), available)
        self.advice['options'] = [self.advice['selected'], *self.advice['alternatives']]
        self.installed = available

    @property
    def process(self):
        return self.current.process

    def close(self):
        self.current.close()

    def state(self, note='', busy=False):
        return dict(op='state', size=self.current.size, host=getattr(self.current, 'host', ''),
                    hardware=self.hardware, advice=self.advice, installed=self.installed,
                    defaultLocal=self.default_local, busy=busy, note=note, downloads=offers(self.hardware),
                    rawKey=shortcut(self.settings, 'transcribe'),
                    editKey=shortcut(self.settings, 'transcribe_with_post_process'),
                    toggle=self.settings.get('shortcut_activation') == 'toggle',
                    enabled=self.settings.get('post_process_enabled', False))

    def warm(self, activity):
        if self.current.size in MODEL_REPOS and MEMORY != 'low':
            try:
                if not self.current.available:
                    raise FileNotFoundError()
                self.current.start()
                activity.idle_since = time.monotonic()
            except Exception:
                self.current.close()
                self.current = Transcript()
                return '模型加载失败，已切到本地原文听写。请检查可用显存和模型文件。'
        return ''

    def switch(self, editor, activity, remember=False):
        if editor.size in MODEL_REPOS and not editor.available:
            if self.current.size == 'api':
                self.current.close()
                self.current = Transcript()
            return '未找到模型或运行库。请检查本地安装。'
        self.current.close()
        self.current = editor
        note = self.warm(activity)
        if not note and remember and editor.size in LOCAL:
            self.preference = editor.size
            try:
                write_json(self.preferences, {'local': editor.size})
            except OSError:
                return '切换成功，但没有保存下次启动偏好。'
        return note

    def cancel(self):
        if self.pending is not None:
            self.pending.close()
            self.pending = None

    def handle(self, message, server, send, advanced):
        """Only the private child pipe may request changes to a provider."""
        op = message.get('op')
        if op == 'advanced':
            advanced()
            return
        if op != 'confirm':
            self.cancel()
        if op == 'prepare':
            try:
                self.pending = ApiEditor.from_values(message.get('base'), message.get('model'),
                                                     message.get('key'))
            except ValueError as exc:
                return send(self.state(str(exc)))
            return send(dict(op='confirmApi', host=self.pending.host, local=self.pending.is_local))
        if op == 'ready':
            return send(self.state(self.notice, self.warming))
        self.notice = ''
        if op == 'cancel':
            return send(self.state())
        if op == 'refresh':
            self.refresh()
            return send(self.state())
        if op == 'confirm' and self.pending is not None:
            editor, self.pending = self.pending, None
        elif op == 'local' and message.get('size') in LOCAL:
            editor = local_editor(message['size'])
        else:
            return send(self.state('请选择有效的模型。'))
        send(self.state(busy=True))
        with server.edit_lock:
            note = self.switch(editor, server.activity, remember=op == 'local')
            self.refresh()
        return send(self.state(note))
