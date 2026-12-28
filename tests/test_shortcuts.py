"""Exercise shortcut changes without registering system keys or using a real profile."""
import json
from pathlib import Path
from queue import Queue
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import Mock, patch

import native_app
import win_voice

if __package__:
    from .test_win_voice import FakeUI, FakeAudio
else:
    from test_win_voice import FakeUI, FakeAudio


class ShortcutChanges(unittest.TestCase):
    def setUp(self):
        self.ui, self.calls = FakeUI(), Queue()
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
