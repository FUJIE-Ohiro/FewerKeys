"""Exercise shortcut changes without registering system keys or using a real profile."""
import ctypes
import json
from pathlib import Path
from queue import Queue
from tempfile import TemporaryDirectory
from threading import Event
import unittest
from unittest.mock import Mock, patch

import native_app
import win_voice

if __package__:
    from .test_win_voice import FakeUI, FakeAudio
else:
    from test_win_voice import FakeUI, FakeAudio


class ShortcutUI(FakeUI):
    def __init__(self):
        super().__init__()
        self.chords = {}

    def consumed(self, vk, up=False):
        event = win_voice._KeyEvent(vk, 0, 0x80 if up else 0, 50, 0)
        return self.hook(0, 0x101 if up else 0x100, ctypes.addressof(event)) == 1

    @property
    def registrations(self):
        return set(self.chords.values())

    def RegisterHotKey(self, hwnd, key, modifiers, vk):
        if vk == self.conflict or (modifiers & 15, vk) in self.registrations:
            return 0
        if not super().RegisterHotKey(hwnd, key, modifiers & ~15, key):
            return 0
        self.chords[key] = (modifiers & 15, vk)
        return 1

    def UnregisterHotKey(self, hwnd, key):
        super().UnregisterHotKey(hwnd, key)
        del self.chords[key]


class ShortcutChanges(unittest.TestCase):
    def setUp(self):
        self.ui, self.calls = ShortcutUI(), Queue()
        self.enterContext(patch.object(win_voice, '_apis', return_value=(self.ui, FakeAudio())))
        self.folder = Path(self.enterContext(TemporaryDirectory()))
        self.path = self.folder / 'native-shortcuts.json'
        self.enterContext(patch.object(native_app, 'DATA', self.folder))
        self.enterContext(patch('session.detect_hardware', return_value=dict(
            ram_gib=16, vram_gib=8, free_vram_gib=7, cuda=True)))
        self.enterContext(patch('session.Editor.available', False))
        self.enterContext(patch('session.offers', return_value={}))
        self.enterContext(patch('native_assets.installed', return_value=True))
        self.enterContext(patch.object(native_app, 'selected', return_value='0.6b'))
        self.enterContext(patch.object(native_app, 'saved_model', return_value=None))
        self.app = native_app.Application.__new__(native_app.Application)
        self.app.voice = Mock(recording=None)
        self.app.panel = Mock()
        self.app.session = native_app.NativeSession()
        self.io = self.app.io = win_voice.VoiceIO(self.calls.put)
        self.addCleanup(self.io.close)
        self.io.start()

    def configure(self, edit, raw):
        self.app.configure(dict(op='shortcuts', edit=edit, raw=raw))
        return self.app.panel.send.call_args.args[0]

    def tap(self, vk, **kwargs):
        self.ui.key(vk, **kwargs)
        self.ui.key(vk, up=True, **kwargs)

    def test_capture_is_one_shot_and_foreground_scoped(self):
        reply = Mock()
        self.assertFalse(self.io.hotkeys.pick(77, 177, reply))
        self.assertFalse(self.io.hotkeys.pick(self.ui.active, 123, reply))
        self.assertTrue(self.io.hotkeys.pick(self.ui.active, 177, reply))
        self.tap(0xA5, injected=True)
        reply.assert_not_called()
        self.tap(0xA5)
        reply.assert_called_once_with('alt_right', '右 Alt')
        self.assertTrue(self.calls.empty())
        self.tap(0xA5)
        self.assertEqual(self.calls.get_nowait(), 'edit')
        reply.reset_mock()
        self.io.hotkeys.pick(self.ui.active, 177, reply)
        self.ui.active += 1
        self.tap(0xA3)
        reply.assert_called_once_with(None, 'cancel')
        self.assertTrue(self.calls.empty())

    def test_capture_then_bind_combo_on_same_main_key(self):
        answer = Mock()
        self.assertTrue(self.io.hotkeys.pick(7, 177, answer))
        for vk in (0xA2, 0xA0, 0x4A):
            self.ui.key(vk)
        self.ui.key(0x4A, up=True)
        self.ui.key(0xA0, up=True)
        answer.assert_not_called()
        self.ui.key(0xA2, up=True)
        answer.assert_called_once_with('Ctrl+Shift+J', 'Ctrl+Shift+J')
        state = self.configure('Ctrl+Shift+J', 'Alt+J')
        self.assertEqual(state['shortcutResult'], 'saved')
        self.assertEqual(self.ui.registrations, {(6, 0x4A), (1, 0x4A)})
        for mode, keys in [('edit', [0xA3, 0xA1, 0x4A]), ('raw', [0xA4, 0x4A])]:
            for order in [keys, list(reversed(keys))]:
                for vk in keys:
                    self.ui.key(vk)
                for vk in order:
                    self.assertTrue(self.calls.empty())
                    self.ui.key(vk, up=True)
                self.assertEqual(self.calls.get_nowait(), mode)
        self.assertTrue(self.calls.empty())
        self.io.close()
        self.assertFalse(self.ui.registrations)

    def test_capture_never_returns_single_letters_or_reserved_keys(self):
        for vks, reason in [([0x58], 'typing'), ([0xA0, 0x46], 'typing'), ([0x1B], 'cancel'),
                            ([0xA3, 0x56], 'reserved'), ([0x7B], 'reserved'),
                            ([0xA2, 0xA5, 0x4A], 'altgr')]:
            answer = Mock()
            self.io.hotkeys.pick(7, 177, answer)
            for key in vks:
                self.ui.key(key)
            for key in reversed(vks):
                self.ui.key(key, up=True)
            answer.assert_called_once_with(None, reason)
            self.assertTrue(self.calls.empty())

    def test_capture_old_window_or_timeout_does_not_change_settings(self):
        reply = Mock()
        with patch.object(win_voice.time, 'monotonic', side_effect=[0, 18]):
            self.assertTrue(self.io.hotkeys.pick(7, 177, reply))
            self.tap(0xA5)
        reply.assert_called_once_with(None, 'cancel')
        self.assertTrue(self.calls.empty())
        self.assertFalse(self.path.exists())

    def test_combo_chords_do_not_claim_altgr_typing_or_paste(self):
        self.assertEqual(self.configure('Ctrl+Alt+J', 'Ctrl+Space')['shortcutResult'], 'saved')
        for keys in [[0xA2, 0xA5, 0x4A], [0xA2, 0x56], [0xA3, 0x43],
                     [0xA2, 0xA4, 0xA0, 0x4A]]:
            for vk in keys:
                self.ui.key(vk)
            for vk in reversed(keys):
                self.ui.key(vk, up=True)
            self.assertTrue(self.calls.empty())
        self.assertEqual(self.ui.registrations, {(2, 0x20)})
        self.ui.key(0xA2)
        self.ui.key(0xA4)
        self.assertTrue(self.ui.consumed(0x4A))
        self.tap(0x44)
        self.assertTrue(self.ui.consumed(0x4A, up=True))
        self.ui.key(0xA4, up=True)
        self.ui.key(0xA2, up=True)
        self.assertTrue(self.calls.empty())
        self.ui.key(0xA2)
        self.ui.key(0xA4)
        self.assertTrue(self.ui.consumed(0x4A))
        self.assertTrue(self.ui.consumed(0x4A))  # no autorepeat
        self.assertTrue(self.ui.consumed(0x4A, up=True))
        self.ui.key(0xA4, up=True)
        self.assertTrue(self.calls.empty())
        self.ui.key(0xA2, up=True)
        self.assertEqual(self.calls.get_nowait(), 'edit')
        self.ui.key(0xA2)
        self.tap(0x20)
        self.ui.key(0xA2, up=True)
        self.assertEqual(self.calls.get_nowait(), 'raw')

    def test_profile_roundtrip_wide_choices_and_rollback(self):
        for a, b in [('ctrl_left','win_right'), ('Alt+1','Shift+Win+F13'), ('Ctrl+;', 'Ctrl+Alt+Num8'),
                     ('F24', 'Pause'), ('Ctrl+Shift+Win+Space', 'Ctrl+/'), ('Ctrl+S', 'Alt+PageDown')]:
            self.assertEqual(self.configure(a,b)['shortcutResult'], 'saved')
            self.assertTrue(self.app.bind_shortcuts(*win_voice.DEFAULT_SHORTCUTS))
            self.assertEqual(self.app.restore_shortcuts(), '')
            self.assertEqual(self.app.session.shortcut_ids, (a,b))
        previous = self.path.read_bytes()
        self.ui.conflict = 0x4A
        self.assertEqual(self.configure('Ctrl+J','Ctrl+H')['shortcutResult'], 'conflict')
        self.assertEqual(self.path.read_bytes(), previous)
        self.assertEqual(self.ui.registrations, {(2, 0x53), (1, 0x22)})

    def test_ignore_recording_between_capture_request_and_hook_activation(self):
        self.app.commands = Queue()
        self.app.accept_keys, self.app.picking = Event(), Event()
        self.app.accept_keys.set()
        self.app.receive(dict(op='shortcutPick', ticket='start', hwnd=7))
        self.app.hotkey('edit')
        self.app.receive(dict(op='shortcutCancel'))
        self.app.hotkey('raw')
        self.assertEqual(self.app.commands.get_nowait()['op'], 'shortcutPick')
        self.assertEqual(self.app.commands.get_nowait()['op'], 'shortcutCancel')
        self.assertEqual(self.app.commands.get_nowait()[1], 'raw')

    def test_capture_protocol_never_drives_recorder(self):
        self.app.panel.pid = 177
        self.app.commands = Queue()
        self.app.configure(dict(op='shortcutPick', ticket='one', hwnd=7))
        self.assertEqual(self.app.panel.send.call_args.args[0]['label'], 'ready')
        self.tap(0xA3)
        self.app.configure(self.app.commands.get_nowait())
        self.assertEqual(self.app.panel.send.call_args.args[0], dict(
            op='shortcutPicked', ticket='one', code='ctrl_right', label='右 Ctrl'))
        self.app.configure(dict(op='shortcutCancel'))
        self.assertTrue(self.calls.empty())
        self.app.voice.press.assert_not_called()

    def test_change_reset_and_reload(self):
        state = self.configure('F8', 'shift_right')
        self.assertEqual(state['shortcutResult'], 'saved')
        self.assertEqual((state['editKey'], state['rawKey']), ('F8', '右 Shift'))
        self.assertEqual(self.app.voice.key_names, {'edit': 'F8', 'raw': '右 Shift'})
        self.assertEqual(set(self.ui.keys), {0x77})
        self.tap(0xA5)
        self.tap(0xA3)
        self.assertTrue(self.calls.empty())
        self.tap(0x77)
        self.tap(0xA1)
        self.assertEqual([self.calls.get_nowait(), self.calls.get_nowait()], ['edit', 'raw'])
        self.assertTrue(self.app.bind_shortcuts(*win_voice.DEFAULT_SHORTCUTS))
        self.assertFalse(self.ui.keys)
        self.assertEqual(self.app.restore_shortcuts(), '')
        self.assertEqual(self.app.session.shortcut_ids, ('F8', 'shift_right'))
        self.assertEqual(self.configure(*win_voice.DEFAULT_SHORTCUTS)['shortcutResult'], 'saved')
        self.assertFalse(self.ui.keys)
        self.tap(0xA5)
        self.assertEqual(self.calls.get_nowait(), 'edit')

    def test_invalid_or_reserved_key_rejected_without_losing_existing_assignment(self):
        self.configure('F8', 'F9')
        original = self.path.read_bytes()
        self.ui.conflict = 0x7A  # F11. A tentative F10 registration must roll back.
        for a, b in [('F10', 'F11'), ('F9', 'F9'), ('Esc', 'F8'), ('F12', 'F1'),
                     ('A', 'F8'), (None, 'F8'), ('F7', []), ({}, 'F1')]:
            self.assertEqual(self.configure(a, b)['shortcutResult'], 'conflict')
            self.assertEqual(set(self.ui.keys), {0x77, 0x78})
            self.assertEqual(self.path.read_bytes(), original)
        self.tap(0x77)
        self.assertEqual(self.calls.get_nowait(), 'edit')
        self.io.close()
        self.assertFalse(self.ui.keys)

    def test_bind_ignores_pending_release_injections_chords_and_hotkey_message(self):
        self.ui.key(0xA3)
        self.configure('ctrl_right', 'F8')
        self.ui.key(0xA3, up=True)
        self.tap(0x77, injected=True)
        self.ui.key(0xA2)
        self.tap(0x77)
        self.ui.key(0xA2, up=True)
        self.ui.press(0x77)
        self.configure('F8', 'F9')  # Barrier after WM_HOTKEY
        self.assertTrue(self.calls.empty())
        self.ui.key(0x78)
        self.ui.key(0x78, at=1100)
        self.ui.key(0x78, up=True, at=1200)
        self.assertTrue(self.calls.empty())
        self.tap(0x78)
        self.assertEqual(self.calls.get_nowait(), 'raw')

    def test_busy_does_not_change_capture_key(self):
        self.app.voice.recording = object()
        self.assertEqual(self.configure('F8', 'F9')['shortcutResult'], 'busy')
        self.assertFalse(self.path.exists())
        self.assertFalse(self.ui.keys)

    def test_startup_invalid_or_occupied_profile_keeps_defaults(self):
        self.assertEqual(self.app.restore_shortcuts(), '')
        self.assertFalse(self.path.exists())
        self.ui.conflict = 0x78
        for data in ['{', '[]', '{}', json.dumps(dict(edit='F8', raw='F9'))]:
            self.path.write_text(data, encoding='utf-8')
            self.assertTrue(self.app.restore_shortcuts())
            self.assertEqual(self.path.read_text(encoding='utf-8'), data)
            self.assertEqual(self.app.session.shortcut_ids, win_voice.DEFAULT_SHORTCUTS)
            self.assertFalse(self.ui.keys)

    def test_save_error_reports_temporary_change(self):
        with patch.object(native_app, 'write_json', side_effect=OSError):
            state = self.configure('F9', 'F8')
        self.assertEqual(state['shortcutResult'], 'temporary')
        self.assertEqual((state['editKey'], state['rawKey']), ('F9', 'F8'))
        self.assertFalse(self.path.exists())
