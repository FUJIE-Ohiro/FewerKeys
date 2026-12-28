"""Windows panel and profile transitions, with no hotkeys, GPU, mic or network."""
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import Mock, patch


@unittest.skipUnless(sys.platform == 'win32', 'Windows B')
class PanelTransitions(unittest.TestCase):
    def setUp(self):
        import native_app as native
        self.native = native
        self.folder = Path(self.enterContext(TemporaryDirectory()))
        self.enterContext(patch.object(native, 'DATA', self.folder))
        self.enterContext(patch('session.PREFERENCES', self.folder / 'previous.json'))
        self.enterContext(patch('session.detect_hardware', return_value=dict(
            ram_gib=32, vram_gib=16, free_vram_gib=15, cuda=True)))
        self.enterContext(patch('session.Editor.available', True))
        self.enterContext(patch('session.offers', return_value={}))
        self.enterContext(patch('native_assets.installed', return_value=True))
        self.enterContext(patch.object(native, 'selected', return_value='0.6b'))
        app = self.app = native.Application.__new__(native.Application)
        app.voice, app.panel, app.quit = Mock(recording=None), Mock(), Mock()
        app.stopped = Mock(return_value=False)
        app.session = native.NativeSession()

    def test_panel_names_right_modifiers(self):
        state = self.app.session.state()
        self.assertEqual((state['editKey'], state['rawKey']), ('右 Alt', '右 Ctrl'))
        self.assertTrue(state['toggle'])

    def test_card_does_not_allocate_text_weights(self):
        with patch('session.Editor.start') as start:
            self.assertEqual(self.app.session.warm(Mock()), '')
            start.assert_not_called()

    def test_busy_startup_keeps_preference_only_with_live_budget_and_capacity(self):
        (self.folder / 'native-editor.json').write_text('{"local":"4b"}')
        hw = dict(ram_gib=32, vram_gib=16, free_vram_gib=1, cuda=True)
        with patch('session.detect_hardware', return_value=hw):
            self.assertEqual(self.native.NativeSession().current.size, 'raw')
            self.assertEqual(self.native.NativeSession(live_budget=True).current.size, '4b')
            hw['vram_gib'] = 4
            self.assertEqual(self.native.NativeSession(live_budget=True).current.size, 'raw')

    def test_rollback_profile_separate_from_new_preference(self):
        prev = self.folder / 'previous.json'
        prev.write_text('{"local":"14b"}')
        self.assertEqual(self.native.NativeSession().current.size, '14b')
        (self.folder / 'native-editor.json').write_text('{"local":"4b"}')
        self.assertEqual(self.native.NativeSession().current.size, '4b')
        self.assertEqual(prev.read_text(), '{"local":"14b"}')

    def test_speech_switch_independent_and_blocked_while_recording(self):
        app = self.app
        msg = dict(op='speech', size='1.7b')
        with patch.object(self.native, 'switch_speech', return_value='') as change:
            app.voice.recording = object()
            app.configure(msg)
            app.voice.settle.assert_not_called()
            change.assert_not_called()
            app.voice.recording = None
            app.configure(msg)
            app.voice.settle.assert_called_once()
            change.assert_called_once_with(app.voice.speech, '1.7b')
        state = app.panel.send.call_args.args[0]
        self.assertEqual((state['size'], state['speech']['size']), ('4b', '1.7b'))
        self.assertFalse(state['busy'])

    def test_download_not_started_for_cached_or_unrecognized_size(self):
        with patch.object(self.native, 'prepare') as fetch:
            for size in ('0.6b', '1.7b', 'unknown'):
                self.app.configure(dict(op='downloadSpeech', size=size))
            fetch.assert_not_called()
