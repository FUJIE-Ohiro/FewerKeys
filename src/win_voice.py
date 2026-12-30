"""Windows dictation I/O. Only explicit recording uses the microphone.

The hotkey callback must enqueue its argument and return immediately. Call the
remaining methods from the application worker. The single-key shortcut filter
emits actions only. No typed text, key history or clipboard access.
"""
import ctypes as c
from ctypes import wintypes as w
import re
import math
import sys
import time
import threading


class _Format(c.Structure):
    _pack_ = 1
    _fields_ = [('tag', w.WORD), ('channels', w.WORD), ('rate', w.DWORD),
                ('bytes_per_sec', w.DWORD), ('align', w.WORD), ('bits', w.WORD),
                ('extra', w.WORD)]


class _Header(c.Structure):
    _fields_ = [('data', c.c_void_p), ('length', w.DWORD), ('recorded', w.DWORD),
                ('user', c.c_size_t), ('flags', w.DWORD), ('loops', w.DWORD),
                ('next', c.c_void_p), ('reserved', c.c_size_t)]


class _Gui(c.Structure):
    _fields_ = [('size', w.DWORD), ('flags', w.DWORD), ('active', w.HWND),
                ('focus', w.HWND), ('capture', w.HWND), ('menu', w.HWND),
                ('move', w.HWND), ('caret', w.HWND), ('rect', w.RECT)]


class _Keyboard(c.Structure):
    _fields_ = [('vk', w.WORD), ('code', w.WORD), ('flags', w.DWORD),
                ('time', w.DWORD), ('extra', c.c_size_t)]


class _Event(c.Union):
    # MOUSEINPUT is the largest member of the Windows INPUT union.
    _fields_ = [('key', _Keyboard), ('mouse', c.c_byte * (32 if c.sizeof(c.c_void_p) == 8 else 24))]


class _Input(c.Structure):
    _fields_ = [('kind', w.DWORD), ('event', _Event)]


class _KeyEvent(c.Structure):
    _fields_ = [('vk', w.DWORD), ('scan', w.DWORD), ('flags', w.DWORD),
                ('time', w.DWORD), ('extra', c.c_size_t)]


_ShortcutProc = getattr(c, 'WINFUNCTYPE', c.CFUNCTYPE)(c.c_ssize_t, c.c_int, w.WPARAM, w.LPARAM)


def _apis():
    if sys.platform != 'win32':
        raise RuntimeError('此听写模块需要 Windows。')
    ui = c.WinDLL('user32')
    mm = c.WinDLL('winmm')

    def bind(fn, result, *args):
        fn.argtypes, fn.restype = args, result

    bind(ui.RegisterHotKey, w.BOOL, w.HWND, c.c_int, w.UINT, w.UINT)
    bind(ui.UnregisterHotKey, w.BOOL, w.HWND, c.c_int)
    bind(ui.GetMessageW, w.BOOL, c.POINTER(w.MSG), w.HWND, w.UINT, w.UINT)
    bind(ui.PeekMessageW, w.BOOL, c.POINTER(w.MSG), w.HWND, w.UINT, w.UINT, w.UINT)
    bind(ui.GetAsyncKeyState, c.c_short, c.c_int)
    bind(ui.SetWindowsHookExW, w.HANDLE, c.c_int, _ShortcutProc, w.HINSTANCE, w.DWORD)
    bind(ui.CallNextHookEx, c.c_ssize_t, w.HANDLE, c.c_int, w.WPARAM, w.LPARAM)
    bind(ui.UnhookWindowsHookEx, w.BOOL, w.HANDLE)
    bind(ui.PostThreadMessageW, w.BOOL, w.DWORD, w.UINT, w.WPARAM, w.LPARAM)
    bind(ui.GetGUIThreadInfo, w.BOOL, w.DWORD, c.POINTER(_Gui))
    bind(ui.GetForegroundWindow, w.HWND)
    bind(ui.GetWindowThreadProcessId, w.DWORD, w.HWND, c.POINTER(w.DWORD))
    bind(ui.GetClassNameW, c.c_int, w.HWND, w.LPWSTR, c.c_int)
    bind(ui.GetWindowLongW, w.LONG, w.HWND, c.c_int)
    bind(ui.SendInput, w.UINT, w.UINT, c.POINTER(_Input), c.c_int)
    bind(mm.waveInOpen, w.UINT, c.POINTER(w.HANDLE), w.UINT, c.POINTER(_Format),
         c.c_size_t, c.c_size_t, w.DWORD)
    for fn in (mm.waveInPrepareHeader, mm.waveInAddBuffer, mm.waveInUnprepareHeader):
        bind(fn, w.UINT, w.HANDLE, c.POINTER(_Header), w.UINT)
    for fn in (mm.waveInStart, mm.waveInStop, mm.waveInReset, mm.waveInClose):
        bind(fn, w.UINT, w.HANDLE)
    return ui, mm


_RIGHT_ALT, _RIGHT_CTRL = 0xA5, 0xA3
_TAPS = {_RIGHT_ALT: 'edit', _RIGHT_CTRL: 'raw'}
DEFAULT_SHORTCUTS = ('alt_right', 'ctrl_right')
# Pack the Win32 modifiers above the VK byte for a unique registration ID.
# Modifier-only and function-key IDs keep the P6 profile format.
_CTRL, _ALT, _SHIFT, _WIN = 2, 1, 4, 8
_FLAGS = {_CTRL: 'Ctrl', _ALT: 'Alt', _SHIFT: 'Shift', _WIN: 'Win'}
_MOD_BITS = {0xA0: _SHIFT, 0xA1: _SHIFT, 0xA2: _CTRL, 0xA3: _CTRL,
             0xA4: _ALT, 0xA5: _ALT, 0x5B: _WIN, 0x5C: _WIN}
_MODIFIERS = tuple(_MOD_BITS)
_MENU_KEYS = (0xA4, 0xA5, 0x5B, 0x5C)
_NAMES = {0x08: 'Backspace', 9: 'Tab', 0x0D: 'Enter', 0x13: 'Pause', 0x20: 'Space',
          0x21: 'PageUp', 0x22: 'PageDown', 0x23: 'End', 0x24: 'Home',
          0x25: 'Left', 0x26: 'Up', 0x27: 'Right', 0x28: 'Down', 0x2D: 'Insert',
          0x2E: 'Delete', 0x5D: 'Menu', 0x91: 'ScrollLock',
          0x6A: 'Num*', 0x6B: 'NumPlus', 0x6C: 'NumSep', 0x6D: 'Num-', 0x6E: 'Num.', 0x6F: 'Num/',
          0xBA: ';', 0xBB: '=', 0xBC: ',', 0xBD: '-', 0xBE: '.', 0xBF: '/', 0xC0: chr(96),
          0xDB: '[', 0xDC: '\\', 0xDD: ']', 0xDE: "'", 0xE2: 'OEM102',
          **{i: chr(i) for i in (*range(48, 58), *range(65, 91))},
          **{0x60+i: f'Num{i}' for i in range(10)},
          **{0x6F+i: f'F{i}' for i in range(1, 25) if i != 12}}
_SINGLE = {0x13, 0x21, 0x22, 0x23, 0x24, 0x2D, 0x5D, 0x91,
           *(vk for vk in _NAMES if 0x70 <= vk <= 0x87)}
# Protect essential editing and desktop controls even if Windows would
# allow registering them. Esc remains dedicated to cancellation.
_PROTECTED = {
    'Ctrl+C', 'Ctrl+V', 'Ctrl+X', 'Ctrl+Insert', 'Ctrl+Shift+V', 'Shift+Insert',
    'Shift+Delete', 'Win+V', 'Alt+Tab', 'Alt+Shift+Tab', 'Ctrl+Alt+Delete', 'Win+L',
}


def _shortcut_spec(vk, mask):
    """A stable storage ID and label, or a generic reason for rejection."""
    if vk in _MOD_BITS:
        if mask:
            return None, 'unsupported'
        name = _FLAGS[_MOD_BITS[vk]]
        right = vk in (0xA1, 0xA3, 0xA5, 0x5C)
        return name.lower() + ('_right' if right else '_left'), ('右 ' if right else '左 ') + name
    if vk not in _NAMES:
        return None, 'reserved' if vk in (0x1B, 0x7B, 0x2C) else 'unsupported'
    if mask in (0, _SHIFT) and vk not in _SINGLE:
        return None, 'typing'
    name = '+'.join([label for flag, label in _FLAGS.items() if mask & flag] + [_NAMES[vk]])
    return (None, 'reserved') if name in _PROTECTED else (name, name)


SHORTCUTS = {code: ((mask << 8) | vk, label)
             for vk in (*_NAMES, *_MODIFIERS) for mask in range(16)
             for code, label in [_shortcut_spec(vk, mask)] if code}
_MENU_MASK = 0xE8  # Unassigned VK. Keep solo Alt from focusing the menu.
_MASK_MESSAGE = 0x8001
_BIND_MESSAGE = 0x8002
_INJECTED = 0x10
_KEY_UP = 0x80
_TAP_MS = 650
_ESCAPE = {0x1b: ('Esc', 'cancel')}
_MOD_NOREPEAT = 0x4000
_WM_HOTKEY = 0x0312
_WM_QUIT = 0x0012
_LIMIT_SECONDS = 300


class _Hotkeys:
    """Each registration lives on the thread that owns its message queue."""

    def __init__(self, ui, keys, callback):
        self.ui, self.keys, self.callback = ui, keys, callback
        self.ready = threading.Event()
        self.error = None
        self.thread = threading.Thread(target=self._listen, daemon=True)

    def start(self):
        self.thread.start()
        self.ready.wait()
        if self.error:
            self.thread.join()
            raise self.error

    def _listen(self):
        registered = []
        try:
            for vk, (name, _) in self.keys.items():
                if not self.ui.RegisterHotKey(None, vk, _MOD_NOREPEAT, vk):
                    raise RuntimeError(f'无法注册 {name}，请检查其他程序的快捷键。')
                registered.append(vk)
            self.ready.set()
            msg = w.MSG()
            while self.ui.GetMessageW(c.byref(msg), None, 0, 0) > 0:
                if msg.message == _WM_HOTKEY and msg.wParam in self.keys:
                    self.callback(self.keys[msg.wParam][1])
        except Exception as exc:
            self.error = exc
        finally:
            for vk in registered:
                self.ui.UnregisterHotKey(None, vk)
            self.ready.set()

    def close(self):
        if self.thread.is_alive():
            self.ui.PostThreadMessageW(self.thread.native_id, _WM_QUIT, 0, 0)
            self.thread.join(timeout=2)
            if self.thread.is_alive():
                raise RuntimeError('快捷键未能释放，请退出并重新打开。')


class _RightTaps(_Hotkeys):
    """Reserve shortcuts on one message thread. Only physical releases trigger
    dictation. Ignore duplicate WM_HOTKEY notifications and simulated inputs.
    """

    def __init__(self, ui, callback, enabled):
        super().__init__(ui, _TAPS, callback)
        self.enabled = enabled
        self.pending = self.picker = self.request = None
        self.reserved = set()
        self.altgr_sensitive = set()
        self.consumed_vk = None
        self.main_keys = set(_TAPS)

    def bind(self, edit, raw):
        if not (isinstance(edit, str) and isinstance(raw, str) and edit != raw
                and edit in SHORTCUTS and raw in SHORTCUTS):
            return False
        keys = {SHORTCUTS[edit][0]: 'edit', SHORTCUTS[raw][0]: 'raw'}
        return self._change(keys, None) and self.keys == keys

    def pick(self, hwnd=None, pid=None, callback=None):
        # Only arm a single explicit choice for the dedicated, foreground
        # settings dialog. Switching windows or timing out cancels it.
        if hwnd is None:
            return self._change(None, None)
        owner = w.DWORD()
        if (not isinstance(hwnd, int) or not hwnd or not pid
                or self.ui.GetForegroundWindow() != hwnd
                or not self.ui.GetWindowThreadProcessId(hwnd, c.byref(owner)) or owner.value != pid):
            return False
        return self._change(None, (hwnd, time.monotonic()+15, callback))

    def _change(self, keys, picker):
        # The worker serializes requests. The hook thread owns all changes.
        done = threading.Event()
        self.request = keys, picker, done
        if not self.thread.is_alive() or not self.ui.PostThreadMessageW(
                self.thread.native_id, _BIND_MESSAGE, 0, 0):
            self.request = None
            return False
        while not done.wait(.1):
            if not self.thread.is_alive():
                return False
        return True

    def _apply(self, keys, picker):
        self.pending, self.picker = None, picker
        if keys is None:
            return
        needed = keys.keys() - set(_MODIFIERS)
        added = []
        for code in sorted(needed - self.reserved):
            if not self.ui.RegisterHotKey(None, code, _MOD_NOREPEAT | (code >> 8), code & 255):
                for new in added:
                    self.ui.UnregisterHotKey(None, new)
                return
            added.append(code)
        # RegisterHotKey treats AltGr as Ctrl+Alt and would eat ordinary
        # typing even when the hook declines it. Only probe those chords for
        # conflicts. Handle their physical Ctrl+Left Alt variant in _filter.
        sensitive = {code for code in needed
                     if code >> 8 in (_CTRL | _ALT, _CTRL | _ALT | _SHIFT)
                     and (code & 255) not in _SINGLE}
        for code in (self.reserved - needed) | sensitive:
            self.ui.UnregisterHotKey(None, code)
        self.reserved = needed - sensitive
        self.altgr_sensitive = sensitive
        self.main_keys = {code & 255 for code in keys}
        self.keys = keys

    def _pressed(self, vk):
        return bool(self.ui.GetAsyncKeyState(vk) & 0x8000)

    def _tap(self, event):
        vk = event.vk
        if event.flags & _INJECTED:
            if vk != _MENU_MASK:
                self.pending = None
            return
        picker = self.picker
        if picker and (time.monotonic() >= picker[1] or self.ui.GetForegroundWindow() != picker[0]):
            self.pending = self.picker = None
            picker[2](None, 'cancel')
            return
        if event.flags & _KEY_UP:
            pending = self.pending
            if not pending:
                return
            main, started, remaining, action, label, chord = pending
            self.pending = None
            if vk not in remaining:
                return
            remaining.remove(vk)
            if remaining:
                self.pending = pending
                return
            if any(self._pressed(k) for k in (*_MODIFIERS, 1, 2, 4, 5, 6) if k != vk):
                return
            if picker:
                self.picker = None
                picker[2](action, label)
            elif ((event.time-started) % 2**32 <= (1600 if chord else _TAP_MS)
                  and self.enabled()):
                self.callback(action)
            return
        if not picker and vk not in self.main_keys:
            self.pending = None
            return
        # Async key state is still the state before this event. Do not re-arm
        # from repeats, or when an earlier keydown was ignored.
        if self._pressed(vk):
            return
        if self.pending and self.pending[0] not in _MODIFIERS:
            self.pending = None
            return
        self.pending = None
        if (not picker and not self.enabled()) or any(self._pressed(k) for k in (1, 2, 4, 5, 6)):
            return
        held = {k for k in _MODIFIERS if self._pressed(k)}
        if vk in _MODIFIERS and held:
            return  # Second modifier cancels a solo tap. Wait for the main key.
        # Windows synthesizes Left Ctrl before Right Alt for AltGr. Do not
        # treat AltGr typing as a dictation shortcut.
        if _RIGHT_ALT in held and ({0xA2, _RIGHT_CTRL} & held):
            if picker:
                self.picker = None
                picker[2](None, 'altgr')
            return
        mask = 0
        for key in held:
            mask |= _MOD_BITS[key]
        if picker:
            action, label = (None, 'cancel') if vk == 0x1B else _shortcut_spec(vk, mask)
            if action is None:
                # Never send printable typing, just the generic validation code.
                self.picker = None
                picker[2](None, label)
                return
        else:
            action, label = self.keys.get((mask << 8) | vk), None
            if not action:
                return
        self.pending = (vk, event.time, held | {vk}, action, label, bool(mask))
        if vk in _MENU_KEYS:
            self.ui.PostThreadMessageW(self.thread.native_id, _MASK_MESSAGE, event.time, vk)
        if not picker and ((mask << 8) | vk) in self.altgr_sensitive:
            self.consumed_vk = vk

    def _filter(self, code, message, data):
        if code == 0:
            try:
                event = _KeyEvent.from_address(data)
                # Suppress only the user-assigned main key of a physical
                # Ctrl+Left Alt chord. Preserve AltGr typing and injections.
                physical = not event.flags & _INJECTED
                if physical and self.consumed_vk == event.vk:
                    if event.flags & _KEY_UP:
                        self.consumed_vk = None
                        self._tap(event)
                    return 1
                self._tap(event)
                if physical and self.consumed_vk == event.vk:
                    return 1
            except Exception:
                self.pending = None
        return self.ui.CallNextHookEx(None, code, message, data)

    def _listen(self):
        ui = self.ui
        hook = None
        procedure = _ShortcutProc(self._filter)
        try:
            msg = w.MSG()
            ui.PeekMessageW(c.byref(msg), None, 0, 0, 0)  # establish queue before ready
            hook = ui.SetWindowsHookExW(13, procedure, None, 0)  # WH_KEYBOARD_LL
            if not hook:
                raise RuntimeError('无法启用右 Alt 和右 Ctrl，请重新打开独立版。')
            self.ready.set()
            while ui.GetMessageW(c.byref(msg), None, 0, 0) > 0:
                if msg.message == _BIND_MESSAGE and self.request is not None:
                    keys, picker, result = self.request
                    self.request = None
                    self._apply(keys, picker)
                    result.set()
                if (msg.message == _MASK_MESSAGE and self.pending
                        and self.pending[:2] == (msg.lParam or _RIGHT_ALT, msg.wParam)
                        and self._pressed(msg.lParam or _RIGHT_ALT)):
                    # Prevent opening the system menu on a solo Alt/Win tap.
                    mask = (_Input * 2)()
                    for i in (0, 1):
                        mask[i].kind = 1
                        mask[i].event.key = _Keyboard(_MENU_MASK, 0, 2 * i)
                    ui.SendInput(2, mask, c.sizeof(_Input))
        except Exception as exc:
            self.error = exc
        finally:
            for vk in self.reserved:
                ui.UnregisterHotKey(None, vk)
            if hook:
                ui.UnhookWindowsHookEx(hook)
            self.ready.set()


def _amplitude(pcm):
    """16 kHz mono PCM16 to a display-only level. Never change ASR samples."""
    values = memoryview(pcm).cast('h')
    if not values:
        return 0
    mean = sum(values) / len(values)
    power = max(0.0, sum(v * v for v in values) / len(values) - mean * mean)
    db = 10 * math.log10(max(power, 1.0) / 32768**2)
    return round(min(1.0, max(0.0, (db + 58) / 48)) * 100)


class _Capture:
    """One waveIn stream, a queue of 40 ms blocks and a bounded PCM transcript."""

    BLOCK = 1280
    COUNT = 48
    DONE = 1  # WHDR_DONE: WinMM has handed the buffer back to us.

    def __init__(self, mm):
        self.mm = mm
        self.device = w.HANDLE()
        self.storage = c.create_string_buffer(self.BLOCK * self.COUNT)
        self.blocks = [_Header(c.addressof(self.storage) + self.BLOCK*i, self.BLOCK)
                       for i in range(self.COUNT)]
        self.prepared = []
        self.cursor = 0
        self.audio = bytearray()

    def _header(self, fn, header):
        return fn(self.device, c.byref(header), c.sizeof(header))

    def start(self):
        pcm = _Format(1, 1, 16000, 32000, 2, 16, 0)
        if self.mm.waveInOpen(c.byref(self.device), 0xffffffff, c.byref(pcm), 0, 0, 0):
            raise RuntimeError('无法打开默认麦克风，请检查设备及 Windows 麦克风权限。')
        try:
            for block in self.blocks:
                if self._header(self.mm.waveInPrepareHeader, block):
                    raise RuntimeError('无法准备录音缓冲区。')
                self.prepared.append(block)
                if self._header(self.mm.waveInAddBuffer, block):
                    raise RuntimeError('录音启动失败，请检查默认麦克风。')
            if self.mm.waveInStart(self.device):
                raise RuntimeError('录音启动失败，请检查默认麦克风。')
        except Exception:
            self.close()
            raise

    def _take(self, block):
        n = block.recorded
        if n > self.BLOCK or n % 2:
            raise RuntimeError('没有收到有效音频，请检查麦克风后重试。')
        if len(self.audio) + n >= 32000 * _LIMIT_SECONDS:
            raise RuntimeError('录音超时，请分段听写。')
        pcm = c.string_at(block.data, n)
        self.audio.extend(pcm)
        return pcm

    def poll_level(self):
        peak = None
        for _ in range(self.COUNT):
            block = self.blocks[self.cursor]
            if not block.flags & self.DONE:
                break
            pcm = self._take(block)
            block.recorded = 0
            block.flags &= ~self.DONE
            if self._header(self.mm.waveInAddBuffer, block):
                raise RuntimeError('录音被中断，请检查默认麦克风。')
            self.cursor = (self.cursor + 1) % self.COUNT
            peak = max(peak or 0, _amplitude(pcm))
        return peak

    def close(self):
        if self.device:
            self.mm.waveInReset(self.device)
            for block in self.prepared[:]:
                if self._header(self.mm.waveInUnprepareHeader, block):
                    raise RuntimeError('无法释放录音缓冲区，请重新打开程序。')
                self.prepared.remove(block)
            if self.mm.waveInClose(self.device):
                raise RuntimeError('无法释放默认麦克风，请重新打开程序。')
            self.device = w.HANDLE()
            self.audio.clear()

    def finish(self):
        try:
            if self.mm.waveInStop(self.device) or self.mm.waveInReset(self.device):
                raise RuntimeError('录音被中断，请检查默认麦克风。')
            # Drain returned buffers in queue order, including the last partial block.
            for i in range(self.COUNT):
                block = self.blocks[(self.cursor+i) % self.COUNT]
                if block.recorded:
                    self._take(block)
            if not self.audio:
                raise RuntimeError('没有收到有效音频，请检查麦克风后重试。')
            return bytes(self.audio)
        finally:
            self.close()


def _target(ui, expected=None):
    # At start never guess a missing target. A known control can momentarily
    # have no focus during key-up. Retry *only* that case in the same window.
    for attempt in range(7):
        gui = _Gui(c.sizeof(_Gui))
        if (not ui.GetGUIThreadInfo(0, c.byref(gui)) or not gui.active or
                gui.flags & 0x1e or gui.active != ui.GetForegroundWindow()):
            return None
        if expected and gui.active != expected[0]:
            return None
        if gui.focus:
            break
        if not expected or attempt == 6:
            return None
        time.sleep(.015)
    name = c.create_unicode_buffer(256)
    identity = [gui.active, gui.focus]
    for hwnd in (gui.active, gui.focus):
        # Windows can reuse HWNDs. Reject a different owning process/thread.
        owner = w.DWORD()
        thread = ui.GetWindowThreadProcessId(hwnd, c.byref(owner))
        if not thread or not owner.value:
            return None
        identity.extend((thread, owner.value))
        if not ui.GetClassNameW(hwnd, name, len(name)):
            return None
        cls = name.value.lower()
        if cls in ('consolewindowclass', 'cascadia_hosting_window_class'):
            return None
        if cls.startswith(('edit', 'richedit')) and ui.GetWindowLongW(hwnd, -16) & 0x820:
            return None  # ES_PASSWORD or ES_READONLY
    return tuple(identity)


def _events(text):
    # Never synthesize Enter, Tab, Backspace or other command characters.
    text = re.sub(r'[\x00-\x1f\x7f-\x9f\u2028\u2029]+', ' ', text).strip()
    if not text or len(text) > 4096:
        raise RuntimeError('文本为空或过长，未自动输入。')
    units = memoryview(text.encode('utf-16-le')).cast('H')
    events = (_Input * (len(units) * 2))()
    for index, code in enumerate(units):
        for up in (0, 1):
            event = events[index * 2 + up]
            event.kind = 1  # INPUT_KEYBOARD
            event.event.key = _Keyboard(0, code, 4 | (up * 2))  # UNICODE | KEYUP
    return events


class VoiceIO:
    def __init__(self, callback, *, enabled=lambda: True):
        self.paste_all = False
        self.ui, self.mm = _apis()
        self.callback = callback
        self.hotkeys = _RightTaps(self.ui, callback, enabled)
        self.escape = self.capture = self.target = self.watchdog = None
        self.delivery_problem = 'start'
        self.lock = threading.RLock()

    def start(self):
        self.hotkeys.start()

    def sample_noise(self, cancelled, started):
        """One short local meter run. No destination, hotkey capture or ASR."""
        with self.lock:
            if self.capture is not None or cancelled():
                return None
            probe = _Capture(self.mm)
            try:
                probe.start()
                until = time.monotonic() + 3.0
                if cancelled() or not started():
                    return None
                while not cancelled():
                    left = until - time.monotonic()
                    if left <= 0:
                        return probe.finish()
                    probe.poll_level()
                    time.sleep(min(left, .04))
                return None
            finally:
                if probe.device:
                    probe.close()

    def begin(self, *, panel_only=False):
        with self.lock:
            if self.capture is not None:
                raise RuntimeError('已经在录音。')
            self.target = None
            # A button-initiated take never owns a foreground destination.
            target = None if panel_only else _target(self.ui)
            self.delivery_problem = None if target else 'start'
            self.escape = _Hotkeys(self.ui, _ESCAPE, self.callback)
            try:
                self.escape.start()
                self.capture = _Capture(self.mm)
                self.capture.start()
                self.target = target
                self.watchdog = threading.Timer(_LIMIT_SECONDS, self._expire, (self.capture,))
                self.watchdog.daemon = True
                self.watchdog.start()
            except Exception:
                self.cancel()
                raise

    def finish(self):
        with self.lock:
            if self.capture is None:
                raise RuntimeError('没有正在进行的录音。')
            try:
                audio = self.capture.finish()
                if self.target and self.target != _target(self.ui, self.target):
                    self.delivery_problem = 'stop'
                    self.target = None
                return audio
            except Exception:
                self.target = None
                raise
            finally:
                if not self.capture.device:
                    self.capture = None
                self._disarm()

    def _expire(self, recording):
        # Release the device even if the application's normal timeout stalls.
        with self.lock:
            if self.capture is recording:
                self.cancel()
                self.callback('cancel')

    def _disarm(self):
        if self.watchdog:
            self.watchdog.cancel()
            self.watchdog = None
        if self.escape:
            self.escape.close()
            self.escape = None

    def cancel(self):
        with self.lock:
            self.target = None
            try:
                if self.capture:
                    self.capture.close()
                    self.capture = None
            finally:
                self._disarm()

    def poll_level(self):
        with self.lock:
            return self.capture.poll_level() if self.capture else None

    def insert(self, text):
        with self.lock:
            target, self.target = self.target, None
            # Pass only a fixed reason to the UI, never exception details.
            if target:
                self.delivery_problem = 'unsafe'
            events = _events(text)
            if target:
                self.delivery_problem = 'focus'
            if self.capture or not target or target != _target(self.ui, target):
                raise RuntimeError('输入焦点已变化或无法确认，未自动输入。')
            if self.paste_all:
                return 'paste'  # the STA panel revalidates focus before a single paste
            # Let a just-released right-hand trigger settle before sending any
            # input. Never wait through a selection or a different shortcut.
            for attempt in range(5):
                held = {k for k in (*_MODIFIERS, 1, 2, 4, 5, 6)
                        if self.ui.GetAsyncKeyState(k) & 0x8000}
                if target != _target(self.ui):
                    raise RuntimeError('输入焦点已变化或无法确认，未自动输入。')
                if not held:
                    break
                if attempt == 4 or held not in ({_RIGHT_CTRL}, {_RIGHT_ALT}, {0xA1}):
                    self.delivery_problem = 'held'
                    raise RuntimeError('按键或鼠标未松开，未自动输入。')
                time.sleep(.012)
            self.delivery_problem = 'dispatch'
            sent = self.ui.SendInput(len(events), events, c.sizeof(_Input))
            if sent != len(events):
                if sent:
                    self.delivery_problem = 'partial'
                raise RuntimeError('未能完整输入，请检查目标窗口及权限。')
            self.delivery_problem = None

    def target_is_panel(self, pid):
        """WPF shares native handles between the test pad and API inputs.
        Only the panel can tell which field was actually selected.
        """
        if not self.target:
            return False
        owner = w.DWORD()
        if not pid or not self.ui.GetWindowThreadProcessId(self.target[0], c.byref(owner)):
            self.delivery_problem = 'focus'
            raise RuntimeError('无法确认目标窗口，请复制听写结果。')
        return owner.value == pid

    def close(self):
        with self.lock:
            try:
                self.cancel()
            finally:
                self.hotkeys.close()
