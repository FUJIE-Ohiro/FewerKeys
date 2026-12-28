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

    def test_setup_modes_wait_for_choice_and_only_fetch_selection(self):
        import json
        for speech, choice, saved in [('0.6b', 'raw', 'raw'), ('0.6b', '4b', '4b'),
                                      ('0.6b', 'api', 'raw'), ('1.7b', '7b', '7b')]:
            with self.subTest(choice=choice), patch('native_app.ready', return_value=False), \
                 patch('native_app.prepare') as prepare, patch('native_app.install_model') as fetch, \
                 patch('session.Editor.available', False), \
                 patch('session.offers', return_value={'4b': '3 GB', '7b': '5 GB'}):
                self.app.retry = Mock()
                self.app.commands = Mock()
                self.app.commands.get.side_effect = [dict(op='delivery', paste=True),
                    dict(op='plan', speech='2b', editor='14b'),
                    dict(op='plan', speech=speech, editor=choice)]
                def check_start(frame):
                    self.assertEqual(frame['op'], 'welcome')
                    prepare.assert_not_called()
                    fetch.assert_not_called()
                self.app.panel.send.side_effect = check_start
                self.assertEqual(self.app.provision(), choice == 'api')
                self.assertTrue(self.app.initial_paste)
                prepare.assert_called_once_with(self.app.progress, self.app.quit, speech)
                if saved == 'raw':
                    fetch.assert_not_called()
                else:
                    fetch.assert_called_once_with(saved, self.app.progress, self.app.quit)
                self.assertEqual(json.loads((self.folder/'native-editor.json').read_text())['local'], saved)
                self.assertEqual(json.loads((self.folder/'native-speech.json').read_text())['size'], speech)

    def test_upgrade_can_keep_profile_then_skip_wizard(self):
        (self.folder / 'native-editor.json').write_text('{"local":"raw"}')
        self.app.commands = Mock()
        self.app.commands.get.side_effect = [dict(op='plan', keep=True)]
        with patch('native_app.ready', return_value=True), patch('native_app.prepare') as prepare:
            self.assertFalse(self.app.provision())
            self.assertFalse(self.app.provision())
            self.app.panel.send.assert_called_once()
            prepare.assert_not_called()
        self.assertEqual(self.native.NativeSession().current.size, 'raw')

    def test_retry_requires_current_api_grant_does_not_record_or_insert(self):
        self.app.session.current = editor = Mock(available=True, size='api')
        msg = dict(ticket='one', source='Buy milk, no, watermelon.', grant='old')
        self.app.reedit(msg)
        editor.propose.assert_not_called()
        msg.update(grant=self.app.session.grant)
        self.app.voice._permit_editor.return_value = False
        self.app.reedit(msg)
        editor.propose.assert_not_called()
        self.app.voice._permit_editor.return_value = True
        editor.propose.return_value = 'Buy watermelon.'
        self.app.reedit(msg)
        self.assertIn(msg['source'], editor.propose.call_args.args[0])
        self.assertEqual(self.app.panel.send.call_args.args[0],
                         dict(op='rewrite', ticket='one', reason='ok', text='Buy watermelon.'))
        self.app.voice.press.assert_not_called()
        self.app.voice.io.insert.assert_not_called()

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
