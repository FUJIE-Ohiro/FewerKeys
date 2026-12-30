"""Windows panel and profile transitions, with no hotkeys, GPU, mic or network."""
import json
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import Mock, patch, ANY
from queue import Queue


@unittest.skipUnless(sys.platform == 'win32', 'Windows B')
class PanelTransitions(unittest.TestCase):
    def setUp(self):
        import native_app as native
        self.native = native
        self.folder = Path(self.enterContext(TemporaryDirectory()))
        self.enterContext(patch.object(native, 'DATA', self.folder))
        self.enterContext(patch('native_assets.PREFERENCE', self.folder / 'native-speech.json'))
        self.enterContext(patch('session.PREFERENCES', self.folder / 'previous.json'))
        self.enterContext(patch('session.detect_hardware', return_value=dict(
            ram_gib=32, vram_gib=16, free_vram_gib=15, cuda=True)))
        self.enterContext(patch('session.Editor.available', True))
        self.enterContext(patch('session.offers', return_value={}))
        self.installed = self.enterContext(patch('native_assets.installed', return_value=True))
        def speech_bytes(size):
            return 0 if self.installed(size) else 275_000_000
        self.enterContext(patch('native_assets.speech_bytes', speech_bytes))
        self.enterContext(patch.object(native, 'speech_bytes', speech_bytes))
        self.enterContext(patch.object(native, 'editor_bytes', return_value=3_000_000_000))
        app = self.app = native.Application.__new__(native.Application)
        app.voice, app.panel, app.quit = Mock(recording=None), Mock(), Mock()
        app.activity = Mock()
        app.commands = Queue()
        self.addCleanup(app.close_job)
        app.stopped = Mock(return_value=False)
        app.session = native.NativeSession()

    def finish(self):
        self.app.configure(self.app.commands.get(timeout=5))

    def test_draft_template_local_trial_only(self):
        app = self.app
        frame = dict(op='tryTemplate', ticket='trial', source='合成测试',template='私人模板')
        editor = Mock(size='api')
        app.session.current = editor
        app.configure(frame)
        editor.propose.assert_not_called()
        self.assertNotIn('text', app.panel.send.call_args.args[0])
        editor.size='4b'
        editor.propose.return_value='合成测试。'
        app.configure(frame)
        self.assertEqual(app.panel.send.call_args.args[0],dict(op='templateResult',ticket='trial',text='合成测试。'))
        editor.propose.assert_called_once()
        self.assertEqual(editor.propose.call_args.args[1], '私人模板')

    def test_panel_names_right_modifiers(self):
        state = self.app.session.state()
        self.assertEqual((state['editKey'], state['rawKey']), ('右 Alt', '右 Ctrl'))
        self.assertTrue(state['toggle'])

    def test_setup_modes_wait_for_choice_and_only_fetch_selection(self):
        self.installed.return_value = False
        for speech, choice, saved in [('0.6b', 'raw', 'raw'), ('0.6b', '4b', '4b'),
                                      ('0.6b', 'api', 'raw'), ('1.7b', '7b', '7b'),
                                      ('sense', 'raw', 'raw'), ('sense', '4b', '4b')]:
            with self.subTest(speech=speech, choice=choice), \
                 patch('native_app.prepare') as prepare, patch('native_app.install_model') as fetch, \
                 patch('session.Editor.available', False), \
                 patch('session.offers', return_value={'4b': '3 GB', '7b': '5 GB'}):
                self.app.commands.put(dict(op='delivery', paste=True))
                self.app.commands.put(dict(op='plan', speech='2b', editor='14b'))
                self.app.commands.put(dict(op='plan', speech=speech, editor=choice))
                def check_start(frame):
                    if frame['op'] == 'transfer':
                        return
                    self.assertEqual(frame['op'], 'welcome')
                    prepare.assert_not_called()
                    fetch.assert_not_called()
                self.app.panel.send.side_effect = check_start
                self.assertEqual(self.app.provision(), choice == 'api')
                self.assertTrue(self.app.initial_paste)
                prepare.assert_called_once_with(ANY, ANY, speech)
                if saved == 'raw':
                    fetch.assert_not_called()
                else:
                    fetch.assert_called_once_with(saved, ANY, ANY)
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

    def start_raw(self):
        """Simulate a 6 GiB NVIDIA laptop with one ASR and no editor installed."""
        hw = dict(ram_gib=12, vram_gib=6, free_vram_gib=5.2, disk_free_gib=12, cuda=True)
        self.enterContext(patch('session.detect_hardware', return_value=hw))
        self.speech, self.editors = {'0.6b'}, set()
        self.installed.side_effect = self.speech.__contains__
        self.enterContext(patch('session.Editor.available',
                                property(lambda editor: editor.size in self.editors)))
        self.enterContext(patch('session.offers', side_effect=lambda hw:
                                {} if '4b' in self.editors else {'4b': '3 GB'}))
        self.prepare = self.enterContext(patch('native_app.prepare',
                                               side_effect=lambda report, stop, s: self.speech.add(s)))
        self.fetch = self.enterContext(patch('native_app.install_model',
                                             side_effect=lambda s, report, stop: self.editors.add(s)))
        self.plan = dict(op='plan', speech='sense', editor='4b')
        self.previous = {'native-speech.json': '{"size":"0.6b"}', 'native-editor.json': '{"local":"raw"}'}
        for filename, content in self.previous.items():
            (self.folder / filename).write_text(content)
        self.app.session = self.native.NativeSession()
        self.grant = self.app.session.grant
        return self.app

    def assert_kept_profile(self):
        for filename, content in self.previous.items():
            self.assertEqual((self.folder / filename).read_text(), content)
        self.assertEqual(self.app.session.speech_size, '0.6b')
        self.assertEqual(self.app.session.grant, self.grant)

    def test_setup_failure_does_not_mark_complete_or_replace_previous_preferences(self):
        app = self.start_raw()
        app.commands.put(self.plan)
        self.fetch.side_effect = RuntimeError('download failed')
        def on_frame(frame):
            if frame.get('phase') == 'error':
                app.stopped.return_value = True
        app.panel.send.side_effect = on_frame
        app.provision()
        self.assertEqual(app.panel.send.call_args.args[0]['phase'], 'error')
        self.assertFalse((self.folder / 'onboarded.json').exists())
        self.assert_kept_profile()

    def test_recording_or_invalid_plan_cannot_download_or_change_preferences(self):
        app = self.start_raw()
        app.voice.recording = object()
        app.configure(self.plan)
        app.voice.settle.assert_not_called()
        app.voice.recording = None
        for speech, editor in [('invalid', '4b'), ('sense', None), ('sense', 'api'),
                               ('0.6b', '4b'), ('1.7b', '4b')]:
            with self.subTest(speech=speech, editor=editor):
                app.configure(dict(op='plan', speech=speech, editor=editor))
                self.assertTrue(app.panel.send.call_args.args[0]['note'])
                self.assert_kept_profile()
        self.prepare.assert_not_called()
        self.fetch.assert_not_called()
        app.voice.speech.switch.assert_not_called()
        self.assertEqual(app.session.current.size, 'raw')

    def test_setup_editor_failed_can_skip_and_remember_raw(self):
        app = self.start_raw()
        app.commands.put(self.plan)
        self.fetch.side_effect = RuntimeError('offline')
        def skip(frame):
            if frame.get('phase') == 'error':
                self.assertTrue(frame['canUse'])
                app.commands.put(dict(op='transfer', action='skip'))
        app.panel.send.side_effect = skip
        self.assertFalse(app.provision())
        self.assertIsNone(app.job)
        self.assertTrue((self.folder / 'onboarded.json').is_file())
        self.assertEqual(self.native.NativeSession().current.size, 'raw')
        self.assertEqual(self.native.NativeSession().speech_size, 'sense')

    def test_background_resumes_and_does_not_switch_during_recording(self):
        app = self.start_raw()
        app.commands.put(self.plan)
        def prepare_editor(size, report, stop):
            report.detail(dict(phase='downloading', hasMirror=True, label='Qwen'))
            for _ in range(100):
                if not report.initial:
                    self.editors.add(size)
                    return
                if stop.wait(.02):
                    return
            raise RuntimeError('did not background')
        self.fetch.side_effect = prepare_editor
        def switch(frame):
            if frame.get('phase') == 'downloading':
                app.commands.put(dict(op='transfer', action='background'))
        app.panel.send.side_effect = switch
        self.assertFalse(app.provision())
        app.session = self.native.NativeSession()
        app.voice.recording = object()
        self.finish()
        self.assertTrue(app.session.installed['4b'])
        self.assertEqual(app.session.current.size, 'raw')
        app.voice.settle.assert_not_called()
        app.voice.speech.switch.assert_not_called()

    def test_cancel_setup_reopens_choices_without_onboarding(self):
        app = self.start_raw()
        app.commands.put(self.plan)
        self.prepare.side_effect = RuntimeError('no ASR')
        def cancel(frame):
            if frame.get('phase') == 'error':
                self.assertFalse(frame['canUse'])
                app.commands.put(dict(op='transfer', action='cancel'))
            if frame['op'] == 'welcome' and self.prepare.called:
                app.stopped.return_value = True
        app.panel.send.side_effect = cancel
        app.provision()
        self.assertIsNone(app.job)
        self.assertFalse((self.folder / 'onboarded.json').exists())
        self.assert_kept_profile()

    def test_failed_import_preserves_retry_and_source_change(self):
        app = self.start_raw()
        def failure(size, report, stop):
            report.detail(dict(phase='error', label='Qwen', hasMirror=True, code='CONNECT'))
            raise RuntimeError('offline')
        self.fetch.side_effect = failure
        app.configure(self.plan)
        self.finish()
        app.configure(dict(op='transfer', action='import', path='wrong.bin'))
        self.finish()
        frame = app.panel.send.call_args.args[0]
        self.assertEqual((frame['code'], frame['label'], frame['importing']), ('IMPORT', 'Qwen', False))
        app.configure(dict(op='transfer', action='source', source='alternate'))
        self.finish()
        self.assertEqual(self.fetch.call_args.args[2].source, 'alternate')
        self.assert_kept_profile()
        app.configure(dict(op='transfer', action='cancel'))
        self.assertIsNone(app.job)

    def test_untrusted_done_frame_cannot_switch_active_model(self):
        app = self.start_raw()
        app.configure(self.plan)
        app.configure(dict(op='transferDone', job=True))
        self.assert_kept_profile()
        self.finish()
        self.assertEqual(app.session.current.size, '4b')

    def test_failed_download_keeps_running_api_and_local_profile(self):
        app = self.start_raw()
        app.session.current = api = Mock(size='api', host='example.invalid', process=None)
        self.fetch.side_effect = RuntimeError('download failed')
        app.configure(self.plan)
        self.finish()
        self.assertEqual(app.panel.send.call_args.args[0]['text'], 'download failed')
        self.prepare.assert_called_once()
        self.fetch.assert_called_once()
        app.voice.speech.switch.assert_not_called()
        api.close.assert_not_called()
        self.assertIs(app.session.current, api)
        self.assert_kept_profile()

    def test_missing_custom_editor_falls_back_to_light_before_install(self):
        app = self.start_raw()
        with patch('session.offers', return_value={}):
            catalog = app.session.state()['plans']
            self.assertEqual((catalog['recommended'], catalog['reason']), ('light', 'missing'))
            app.configure(self.plan)
        self.prepare.assert_not_called()
        self.fetch.assert_not_called()
        app.voice.speech.switch.assert_not_called()
        self.assert_kept_profile()

    def test_incomplete_editor_or_failed_asr_load_keeps_old_pair(self):
        app = self.start_raw()
        self.fetch.side_effect = None  # A download returned without installing the editor.
        app.configure(self.plan)
        self.finish()
        app.voice.speech.switch.assert_not_called()
        self.assert_kept_profile()
        self.editors.add('4b')
        app.session.refresh()
        app.voice.speech.switch.side_effect = RuntimeError('ASR load failed')
        with self.assertRaisesRegex(RuntimeError, 'ASR load failed'):
            app.configure(self.plan)
        self.assertEqual(app.session.current.size, 'raw')
        self.assert_kept_profile()

    def test_apply_eco_installs_once_saves_both_and_recovers_under_live_budget(self):
        app = self.start_raw()
        self.assertEqual(app.session.state()['plans']['recommended'], 'eco')
        app.configure(self.plan)
        self.finish()
        self.assertNotEqual(app.session.grant, self.grant)
        state = app.panel.send.call_args.args[0]
        self.assertEqual((state['speech']['size'], state['size']), ('sense', '4b'))
        self.assertEqual(next(p['mb'] for p in state['plans']['items'] if p['id'] == 'eco'), 0)
        self.assertFalse(state['busy'])
        app.configure(self.plan)
        self.prepare.assert_called_once_with(ANY, ANY, 'sense')
        self.fetch.assert_called_once_with('4b', ANY, ANY)
        self.assertEqual(json.loads((self.folder / 'native-speech.json').read_text()), {'size': 'sense'})
        self.assertEqual(json.loads((self.folder / 'native-editor.json').read_text()), {'local': '4b'})
        restart = self.native.NativeSession()
        self.assertEqual((restart.speech_size, restart.current.size), ('sense', '4b'))
        busy = dict(restart.hardware, free_vram_gib=1)
        with patch('session.detect_hardware', return_value=busy):
            self.assertEqual(self.native.NativeSession().current.size, 'raw')
            live = self.native.NativeSession(live_budget=True)
        self.assertEqual((live.speech_size, live.current.size), ('sense', '4b'))
        voice = self.native.Dictation(Mock(), Mock(session=None), live, app.activity, app.panel,
                                      app.stopped, budget=self.native.Budget(Mock(side_effect=[1, 5.2])))
        self.assertFalse(voice._permit_editor(live.current, preload=True))
        self.assertTrue(voice._permit_editor(live.current, preload=True))

    def test_switch_to_transcript_does_not_download_editor(self):
        app = self.start_raw()
        app.configure(dict(self.plan, editor='raw'))
        self.finish()
        self.prepare.assert_called_once_with(ANY, ANY, 'sense')
        self.fetch.assert_not_called()
        restart = self.native.NativeSession()
        self.assertEqual((restart.speech_size, restart.current.size), ('sense', 'raw'))
