"""Standalone Windows desktop entry. No companion app, HTTP gateway or external profile."""
import contextlib
from concurrent.futures import ThreadPoolExecutor
import ctypes
import json
import os
from pathlib import Path
from queue import Empty, Queue
import subprocess
import sys
import tempfile
import threading
import time

# Select our profile before importing any module that reads preferences. An old
# LOCALVOICE_HOME exported by the preview launcher must not redirect Native.
if __name__ == '__main__':
    os.environ['LOCALVOICE_HOME'] = os.environ.get('LOCALVOICE_NATIVE_HOME') or str(
        Path(os.environ['LOCALAPPDATA']) / 'LocalVoiceNative')

from build_desktop import ensure_built
from components import Cancelled, editor_bytes, install_model
from config import HOME, MEMORY, MODEL_REPOS, ROOT
from desktop_bridge import Desktop
from download_job import Job
from dictation import Dictation
import plans
from native_edit import refine
from native_assets import SIZES, prepare, ready, selected, speech_bytes, speech_state, switch_speech, weights
from native_speech import Recognizer
from session import Session, local_editor, saved_model
from usage import Activity, write_json
import secrets
from vram_budget import Budget, DriverMemory
from win_voice import DEFAULT_SHORTCUTS, SHORTCUTS, VoiceIO


DATA = HOME / 'data'
SETTINGS = dict(bindings={'transcribe': {'current_binding': 'ctrl_right'},
                          'transcribe_with_post_process': {'current_binding': 'alt_right'}},
                shortcut_activation='toggle', post_process_enabled=True)


@contextlib.contextmanager
def single_instance():
    import msvcrt
    DATA.mkdir(parents=True, exist_ok=True)
    with (DATA / 'desktop.lock').open('a+b') as lock:
        try:
            msvcrt.locking(lock.fileno(), msvcrt.LK_NBLCK, 1)
        except OSError:
            raise RuntimeError('随口写已在运行，请从任务栏打开。') from None
        yield


class NativeSession(Session):
    def __init__(self, *, live_budget=False):
        self.live_budget = live_budget
        self.speech_size = selected()
        # Keep the pre-P0 preference intact for users rolling back to the old EXE.
        path = DATA / 'native-editor.json'
        super().__init__(SETTINGS, preferences=path)
        if not path.exists() and (legacy := saved_model()) in self.advice['options']:
            self.preference = legacy
            self.current = local_editor(legacy)
        self.grant = secrets.token_hex(16)
        self.shortcut_ids = DEFAULT_SHORTCUTS

    @property
    def default_local(self):
        # Respect explicit choices on every start, including SenseVoice + 4B
        # on 6 GiB cards. Transient load is reassessed before each utterance.
        if self.preference == 'raw':
            return 'raw'
        if self.installed.get(self.preference):
            if plans.blocked(self.hardware, self.speech_size, self.preference, 0):
                return 'raw'
            free = self.hardware.get('free_vram_gib')
            if (self.live_budget or self.preference in self.advice['options'] or
                    (self.speech_size == 'sense' and free is not None and
                     Budget.permits(free, self.preference))):
                return self.preference
            return 'raw'
        return super().default_local

    def catalog(self, downloads):
        missing = [s for s in MODEL_REPOS if self.hardware.get('cuda') and
                   not self.installed[s] and s not in downloads]
        return plans.describe(self.hardware, {s: speech_bytes(s) for s in SIZES},
                              {s: 0 if self.installed[s] else editor_bytes(s) for s in MODEL_REPOS},
                              unavailable=missing)

    def warm(self, activity):
        # Selecting a model changes a preference. Allocate it only after a tap
        # checks the current budget, not while another app is using the GPU.
        return ''

    def state(self, *args, **kwargs):
        edit, raw = self.shortcut_ids
        state = super().state(*args, **kwargs)
        return dict(state, speech=speech_state(self.speech_size),
                    plans=self.catalog(state['downloads']), grant=self.grant,
                    editBinding=edit, rawBinding=raw, editKey=SHORTCUTS[edit][1], rawKey=SHORTCUTS[raw][1])


def valid_plan(state, speech, editor):
    if speech not in SIZES or editor not in (*MODEL_REPOS, 'raw', 'api'):
        return False
    if editor not in ('api', 'raw') and not (
            state['installed'].get(editor) or editor in state['downloads']):
        return False
    return any(row['speech'] == speech and row['editor'] == editor and row['allowed']
               for row in state['plans']['custom'])


class Application:
    def __init__(self):
        self.commands = Queue()
        self.quit = threading.Event()
        self.panel = Desktop(self.receive)
        self.activity = Activity(DATA, MEMORY)
        self.edit_lock = threading.Lock()
        self.accept_keys = threading.Event()
        self.picking = threading.Event()

    def stopped(self):
        return self.quit.is_set() or not self.panel.ready.is_set()

    def receive(self, message):
        op = message.get('op')
        if op == 'quit':
            self.quit.set()
        elif op == 'retry':
            self.commands.put(dict(op='transfer', action='retry'))
        elif op != 'ready':
            if op == 'shortcutPick':
                self.picking.set()  # gate the handoff to the worker as well
            elif op == 'shortcutCancel':
                self.picking.clear()
            self.commands.put(message)

    def hotkey(self, key):
        if self.accept_keys.is_set() and not self.picking.is_set():
            self.commands.put((time.monotonic(), key))

    job = None

    def close_job(self):
        if self.job:
            self.job.close()

    def install(self, job):
        if job.speech and not job.can_use:
            job.expected = job.speech
            prepare(job, job.stop, job.speech)
            job.checkpoint()
            job.can_use = bool(job.initial and job.editor)
        if job.editor:
            job.expected = job.editor
            install_model(job.editor, job, job.stop)
            job.checkpoint()

    def start_job(self, *, initial=False, speech=None, editor=None, activate=None, filename=None):
        if self.job:
            return self.job.redraw()
        self.job = Job(self, initial, speech, editor, activate)
        self.job.start(self.install, filename=filename)

    def transfer(self, message, initial=False):
        """Serialize completions with dictation. Never switch devices from the download thread."""
        job = self.job
        action = message.get('action')
        if not job:
            filename = message.get('path')
            if (message.get('op') == 'transfer' and action == 'import'
                    and isinstance(filename, str) and filename):
                self.start_job(initial=initial, filename=filename)
            return
        if message.get('op') == 'transferDone':
            if not job.finish(message, self.install):
                return
        else:
            if action in ('skip', 'background'):
                if not (initial and job.can_use and not job.pending):
                    return
                with job.lock:
                    job.initial = False
                job.control(action, message, self.install)
                if action == 'skip' and not job.worker:
                    self.job = None
                    self.panel.send(dict(op='transfer', phase='cancelled', initial=True))
                return (job.speech, 'raw')
            job.control(action, message, self.install)
            if action != 'cancel' or job.worker:
                return
            job.stop.set()
        self.job = None
        cancelled = job.stop.is_set()
        self.panel.send(dict(op='transfer', phase='cancelled' if cancelled else 'completed',
                             initial=initial, importing=job.standalone))
        if initial:
            if cancelled or job.standalone:
                return 'welcome'
            return (job.speech, job.activate['editor'])
        session = self.session
        if cancelled:
            return
        session.refresh()
        if job.activate and not self.voice.recording and not session.pending:
            op = job.activate['op']
            if ((op == 'speech' and not speech_state(session.speech_size)['installed'][job.speech])
                    or (job.editor and not session.installed.get(job.editor))
                    or (op == 'plan' and not speech_state(session.speech_size)['installed'][job.activate['speech']])):
                self.panel.send(session.state('未找到模型或运行库。请检查本地安装。'))
            else:
                self.configure(job.activate)
        else:
            self.panel.send(session.state())

    def provision(self):
        """No network request until the user chooses a setup plan."""
        if ready() and (DATA / 'onboarded.json').exists() and '--wizard' not in sys.argv:
            return False
        state = None
        while not self.stopped():
            if state is None:
                state = dict(NativeSession().state(), op='welcome', cached=ready())
                self.panel.send(state)
            try:
                plan = self.commands.get(timeout=.25)
            except Empty:
                continue
            if not isinstance(plan, dict):
                continue
            if plan.get('op') == 'delivery':
                self.initial_paste = plan.get('paste') is True
            elif plan.get('op') in ('transfer', 'transferDone'):
                result = self.transfer(plan, initial=True)
                if result == 'welcome':
                    state = None
                elif result:
                    speech, editor = result
                    write_json(DATA / 'native-speech.json', {'size': speech})
                    write_json(DATA / 'native-editor.json', {'local': 'raw' if editor == 'api' else editor})
                    write_json(DATA / 'onboarded.json', {'version': 1})
                    return editor == 'api'
            elif plan.get('op') == 'plan' and not self.job:
                if plan.get('keep') and ready():
                    write_json(DATA / 'onboarded.json', {'version': 1})
                    return False
                speech, editor = plan.get('speech'), plan.get('editor')
                if valid_plan(state, speech, editor):
                    missing = editor in MODEL_REPOS and not state['installed'].get(editor)
                    self.start_job(initial=True, speech=speech, editor=editor if missing else None,
                                   activate=dict(op='plan', speech=speech, editor=editor))

    def reedit(self, message):
        # Reuse recognised text only. An explicit API confirmation is bound
        # to the current provider session, never to a saved history entry.
        source = message.get('source')
        editor = self.session.current
        answer = dict(op='rewrite', ticket=message.get('ticket'), reason='unavailable')
        if isinstance(source, str) and editor.available and not self.voice.recording:
            if editor.size == 'api' and message.get('grant') != self.session.grant:
                answer['reason'] = 'confirm'
            elif not self.voice._permit_editor(editor):
                answer['reason'] = 'memory'
            else:
                try:
                    if editor.size in MODEL_REPOS:
                        self.voice.prepare_editor(editor)
                        self.voice.notify('editing', '正在本机整理…')
                    result = refine(editor, source, retry=True)
                    answer.update(reason=result.reason, text=result.suggestion or result.text)
                    if editor.size != 'api':
                        self.activity.edited(time.monotonic())
                except Exception:
                    answer['reason'] = 'failed'
        self.panel.send(answer)

    def bind_shortcuts(self, edit, raw):
        if not self.io.hotkeys.bind(edit, raw):
            return False
        self.session.shortcut_ids = (edit, raw)
        self.voice.key_names = {'edit': SHORTCUTS[edit][1], 'raw': SHORTCUTS[raw][1]}
        return True

    def restore_shortcuts(self):
        # Retain the saved choice if another application owns a key this time.
        try:
            saved = json.loads((DATA / 'native-shortcuts.json').read_text('utf-8'))
            if isinstance(saved, dict) and self.bind_shortcuts(saved.get('edit'), saved.get('raw')):
                return ''
        except FileNotFoundError:
            return ''
        except (OSError, ValueError, RecursionError):
            pass
        return '自定义快捷键不可用，本次已恢复默认键。'

    def configure_shortcuts(self, message):
        edit, raw = message.get('edit'), message.get('raw')
        if self.voice.recording or self.session.pending:
            result = 'busy'
        elif not self.bind_shortcuts(edit, raw):
            result = 'conflict'
        else:
            try:
                write_json(DATA / 'native-shortcuts.json', {'edit': edit, 'raw': raw})
                result = 'saved'
            except OSError:
                result = 'temporary'
        self.panel.send(dict(self.session.state(), shortcutResult=result))

    def pick_shortcut(self, message):
        ticket = message.get('ticket')
        if not isinstance(ticket, str) or len(ticket) > 64:
            return
        def reply(code, label):
            # Hook callbacks must never block on the UI pipe.
            self.commands.put(dict(op='shortcutPicked', ticket=ticket, code=code, label=label))
        if (self.voice.recording or self.session.pending or not message.get('hwnd')
                or not self.io.hotkeys.pick(message['hwnd'], self.panel.pid, reply)):
            reply(None, 'busy')
        else:
            self.panel.send(dict(op='shortcutPicked', ticket=ticket, code=None, label='ready'))

    def apply_plan(self, speech, editor):
        """Only change the active pair once both downloads and checks succeed."""
        session, send = self.session, self.panel.send
        session.cancel()
        state = session.state()
        if editor == 'api' or not valid_plan(state, speech, editor):
            return send(session.state('请重新检测已安装的模型。'))
        need_speech = not state['speech']['installed'][speech]
        need_editor = editor != 'raw' and not state['installed'][editor]
        if need_speech or need_editor:
            return self.start_job(speech=speech if need_speech else None,
                                  editor=editor if need_editor else None,
                                  activate=dict(op='plan', speech=speech, editor=editor))
        send(session.state(busy=True))
        target = local_editor(editor)
        if editor != 'raw' and not target.available:
            return send(session.state('未找到模型或运行库。请检查本地安装。'))
        # The worker already joined all preloads and is the only writer. Free
        # the old GPU editor before opening speech. Keep an API session intact
        # until the local speech model has passed its load check.
        if session.process is not None and speech != session.speech_size:
            session.close()
        warning = switch_speech(self.voice.speech, speech)
        session.speech_size = speech
        session.grant = secrets.token_hex(16)
        note = session.switch(target, self.activity, remember=True)
        session.refresh()
        return send(session.state(note or warning))

    def configure(self, message):
        if message.get('op') in ('transfer', 'transferDone'):
            return self.transfer(message)
        if self.job and message.get('op') in ('speech', 'local', 'plan', 'download', 'downloadSpeech', 'confirm'):
            return self.job.redraw()
        send = self.panel.send
        if message.get('op') == 'shortcutPick':
            return self.pick_shortcut(message)
        if message.get('op') == 'shortcutPicked':
            return send(message)
        if message.get('op') == 'shortcutCancel':
            return self.io.hotkeys.pick()
        if message.get('op') == 'shortcuts':
            return self.configure_shortcuts(message)
        if message.get('op') == 'delivery':
            self.io.paste_all = message.get('paste') is True
            return
        if message.get('op') == 'rewrite':
            self.voice.settle()
            return self.reedit(message)
        if self.voice.recording:
            send(self.session.state('请先结束本次录音，再切换模式。'))
            return
        self.voice.settle()
        if self.stopped():
            return
        if message.get('op') == 'plan':
            return self.apply_plan(message.get('speech'), message.get('editor'))
        if message.get('op') in ('speech', 'downloadSpeech'):
            self.session.cancel()
            size = message.get('size')
            if not valid_plan(self.session.state(), size, self.session.current.size):
                return send(self.session.state('请重新检测已安装的语音模型。'))
            if message['op'] == 'downloadSpeech':
                if size not in speech_state(self.session.speech_size)['downloads']:
                    return send(self.session.state('请重新检测已安装的语音模型。'))
                return self.start_job(speech=size, activate=dict(op='speech', size=size))
            send(self.session.state(busy=True))
            if self.session.process is not None and size != self.session.speech_size:
                self.session.close()
            note = switch_speech(self.voice.speech, size)
            self.session.speech_size = size
            self.session.refresh()
            return send(self.session.state(note))
        if message.get('op') in ('download', 'local'):
            if not valid_plan(self.session.state(), self.session.speech_size, message.get('size')):
                return send(self.session.state('请重新检测已安装的模型。'))
        if message.get('op') == 'download':
            size = message.get('size')
            if size not in self.session.state()['downloads']:
                send(self.session.state('请重新检测已安装的模型。'))
                return
            return self.start_job(editor=size, activate=dict(op='local', size=size))
        if message.get('op') in ('confirm', 'local'):
            self.session.grant = secrets.token_hex(16)
        self.session.handle(message, self, send, lambda: None)

    def listen(self):
        # A single worker serializes settings, recording and both model lifetimes.
        # Keys pressed during recognition must never open the mic afterwards.
        accept_after = time.monotonic()
        while not self.stopped():
            if not self.session.pending:
                self.accept_keys.set()
            try:
                command = self.commands.get(timeout=.025 if self.voice.recording else .25)
            except Empty:
                command = None
            self.accept_keys.clear()
            if self.stopped():
                return
            try:
                if isinstance(command, dict):
                    self.configure(command)
                elif command and command[0] >= accept_after and not self.session.pending:
                    self.voice.press(command[1])
                if self.voice.recording:
                    level = self.io.poll_level()
                    if level is not None:
                        self.panel.send(dict(op='level', value=level))
                self.voice.tick(time.monotonic())
            except Cancelled:
                return
            except Exception as exc:
                self.session.cancel()
                self.io.cancel()
                self.voice.recording = None
                if isinstance(command, dict):
                    note = str(exc) if isinstance(exc, RuntimeError) else '切换失败，请检查本地组件。'
                    self.panel.send(self.session.state(note))
                else:
                    note = str(exc) if type(exc) in (ValueError, RuntimeError) else '听写失败，请重试。'
                    self.voice.notify('error', note)
            finally:
                # Do not keep API input frames alive between commands.
                del command
                if not self.voice.recording:
                    accept_after = time.monotonic()

    def run(self):
        with contextlib.ExitStack() as stack:
            stack.callback(self.panel.close)
            stack.callback(self.close_job)
            self.panel.show()
            if not self.panel.ready.wait(15):
                raise RuntimeError('无法打开随口写窗口。')
            cloud = self.provision()
            if self.stopped():
                return
            driver = DriverMemory()
            stack.callback(driver.close)
            budget = Budget(driver)
            self.session = NativeSession(live_budget=budget.read(time.monotonic()) is not None)
            stack.callback(self.session.close)
            stack.callback(self.session.cancel)
            speech = Recognizer(model=weights(self.session.speech_size)[0])
            stack.callback(speech.close)
            pool = stack.enter_context(ThreadPoolExecutor(max_workers=2))
            self.io = VoiceIO(self.hotkey, enabled=self.accept_keys.is_set)
            self.io.paste_all = getattr(self, 'initial_paste', True)
            stack.callback(self.io.close)
            self.voice = Dictation(self.io, speech, self.session, self.activity, self.panel, self.stopped,
                                   pool, budget=budget)
            self.io.start()
            shortcut_note = self.restore_shortcuts()
            # Avoid allocating another large model just by opening the B window.
            # Only start an editor when the current memory budget allows it.
            if self.panel.send(dict(self.session.state(shortcut_note), cloud=bool(cloud))):
                if self.job:
                    self.job.redraw()
                self.listen()


def startup_error(error):
    try:
        language = json.loads((DATA / 'interface.json').read_text('utf-8')).get('language')
    except (ValueError, AttributeError, OSError):
        language = None
    running = '已在运行' in str(error)
    if language == 'zh':
        return str(error)
    if language == 'ja':
        return ('こえうちは起動済みです。トレイから開いてください。' if running else
                '起動できません。インストールとショートカットを確認してください。')
    text = ('FewerKeys is running. Open it from the tray.' if running else
            'Unable to start. Check the installation and keyboard shortcuts.')
    return text if language == 'en' else text + '\n' + str(error) + '\nこえうちを起動できません。'


def package_check():
    """Test packaging and the private UI protocol, without registering keys or recording."""
    with tempfile.TemporaryDirectory() as tmp:
        frame = NativeSession().state()
        assert (frame['rawKey'], frame['editKey']) == ('右 Ctrl', '右 Alt')
        assert not {'setup_handy', 'preview_components', 'localvoice'} & sys.modules.keys()
        assert not any(name.startswith('labs.p2') for name in sys.modules)
        subprocess.run([ensure_built(), ROOT / 'desktop/Window.xaml', '--render', tmp],
                       input=json.dumps(frame).encode() + b'\n', check=True, timeout=25,
                       creationflags=subprocess.CREATE_NO_WINDOW)
        if not (Path(tmp) / 'result.png').is_file():
            raise RuntimeError('缺少试写结果检查。')


def audio_check(path, size=None):
    """Exercise the frozen local pipeline on an explicit test WAV. No live input or API."""
    import wave
    with wave.open(path, 'rb') as wav:
        if (wav.getframerate(), wav.getnchannels(), wav.getsampwidth()) != (16000, 1, 2):
            raise ValueError('需要 16 kHz、单声道、16 位 PCM WAV。')
        audio = wav.readframes(16000 * 93)
    with contextlib.ExitStack() as stack:
        speech = Recognizer(model=weights(selected())[0])
        stack.callback(speech.close)
        editor = local_editor(size or 'raw')
        stack.callback(editor.close)
        pool = stack.enter_context(ThreadPoolExecutor(max_workers=2))
        load = pool.submit(speech.load)
        warm = pool.submit(editor.start) if size else None
        load.result()
        text = speech.transcribe(audio)
        if warm:
            warm.result()
            result = refine(editor, text)
            text = result.text
            if result.reason != 'ok':
                raise RuntimeError('未取得完整的本地 AI 整理结果。')
        if not text.strip():
            raise RuntimeError('未产生文字。')
        if sys.stdout is not None:
            print(speech.backend, speech.model.name, size or 'raw', len(text))


if __name__ == '__main__':
    try:
        if '--package-check' in sys.argv:
            package_check()
        elif len(sys.argv) in (3, 4) and sys.argv[1] == '--check-audio':
            with single_instance():
                audio_check(sys.argv[2], sys.argv[3] if len(sys.argv) == 4 else None)
        else:
            with single_instance():
                Application().run()
    except Cancelled:
        pass
    except Exception as error:
        if sys.stderr is not None:
            raise
        if '--package-check' not in sys.argv and '--check-audio' not in sys.argv:
            ctypes.windll.user32.MessageBoxW(0, startup_error(error), 'FewerKeys', 48)
        sys.exit(2)
