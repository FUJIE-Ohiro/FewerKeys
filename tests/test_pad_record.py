"""Button-initiated dictation. No real windows, input, models or network."""
import sys
import unittest
from unittest.mock import Mock, patch
from uuid import uuid4


@unittest.skipUnless(sys.platform == 'win32', 'Windows desktop')
class PadRecordTests(unittest.TestCase):
    def setUp(self):
        import native_app as native
        with patch.object(native, 'Activity'):
            app = self.app = native.Application()
        app.accept_keys.set()
        app.panel = Mock()
        app.panel.send.return_value = True
        app.io = Mock(target=(7, 8, 9, 10, 11, 12))
        app.io.finish.return_value = bytes(16000)
        app.io.poll_level.return_value = None
        app.io.target_is_panel.return_value = False
        self.editor = Mock(size='4b', available=True)
        self.editor.propose.return_value = '一行\n二行'
        app.session = Mock(current=self.editor, pending=None, process=None,
                           grant='active', speech_size='0.6b')
        self.speech = Mock()
        self.speech.transcribe.return_value = '一行二行'
        app.voice = native.Dictation(app.io, self.speech, app.session,
                                     app.activity, app.panel, app.stopped)
        self.ticket = uuid4().hex

    @property
    def frames(self):
        return [call.args[0] for call in self.app.panel.send.call_args_list]

    def receive(self, action, ticket=None, **fields):
        self.app.receive(dict(op='padRecord', action=action,
                              ticket=self.ticket if ticket is None else ticket, **fields))

    def send(self, *args, **kwargs):
        self.receive(*args, **kwargs)
        if not self.app.commands.empty():
            self.app.configure(self.app.commands.get_nowait())

    def assert_internal(self):
        self.app.io.target_is_panel.assert_not_called()
        self.app.io.insert.assert_not_called()
        for frame in self.frames:
            if frame['op'] == 'voice':
                self.assertEqual(frame['padTicket'], self.ticket)
                self.assertFalse({'hwnd', 'focus', 'paste', 'deliveryStatus'} & frame.keys())

    def test_local_result_and_progress_never_use_foreground_or_paste(self):
        self.speech.session = None
        self.send('start', grant='active', hwnd=99, target='external')
        self.app.io.begin.assert_called_once_with(panel_only=True)
        start = self.frames[-1]
        self.assertEqual(start['learnMode'], 'local')
        self.assertNotEqual(start['learnTicket'], self.ticket)
        self.send('stop')
        self.assertEqual([f['phase'] for f in self.frames],
                         ['recording', 'loadingSpeech', 'recognizing', 'editing', 'done'])
        self.assertTrue(self.frames[-1]['insert'])
        self.assertEqual(self.frames[-1]['text'], '一行\n二行')
        self.assert_internal()

    def test_click_recording_survives_editor_download_finishing(self):
        app = self.app
        app.session.state.return_value = dict(op='state')
        job = app.job = Mock(editor='7b', activate=dict(op='local', size='7b'),
                             standalone=False)
        job.finish.return_value = True
        job.stop.is_set.return_value = False
        self.send('start', grant='active')
        self.assertEqual(self.frames[-1]['phase'], 'recording')
        app.configure(dict(op='transferDone'))
        self.assertIsNone(app.job)
        app.session.refresh.assert_called_once()
        app.session.handle.assert_not_called()
        self.send('stop')
        self.editor.propose.assert_called_once()
        self.assertEqual(self.frames[-1]['phase'], 'done')
        self.assert_internal()

    def test_transcription_only_and_automatic_timeout(self):
        self.editor.size = 'raw'
        self.editor.available = False
        self.ticket = str(uuid4())
        self.send('start')
        self.app.voice.tick(self.app.voice.recording.until)
        self.editor.propose.assert_not_called()
        self.assertTrue(self.frames[-1]['insert'])
        self.assertEqual(self.frames[-1]['text'], '一行二行')
        self.send('stop')
        self.app.io.finish.assert_called_once()
        self.assert_internal()

    def test_api_must_match_confirmed_session_and_never_uses_private_template(self):
        self.editor.size = 'api'
        self.app.voice.custom_prompt = 'local template'
        for grant in (None, 'old'):
            self.send('start', grant=grant)
            self.assertEqual(self.frames[-1], dict(op='padRejected', ticket=self.ticket))
        self.app.io.begin.assert_not_called()
        self.send('start', grant='active')
        self.assertEqual(self.frames[-1]['learnMode'], 'api')
        self.send('stop')
        self.editor.propose.assert_called_once()
        self.assertNotIn('local template', str(self.editor.propose.call_args))
        self.assert_internal()

    def test_cancel_during_transcription_blocks_pending_api_edit(self):
        self.editor.size = 'api'
        self.send('start', grant='active')
        def transcribe(audio):
            self.receive('cancel')
            return 'transcript'
        self.speech.transcribe.side_effect = transcribe
        self.send('stop')
        self.assertEqual(self.frames[-1]['phase'], 'cancelled')
        self.editor.propose.assert_not_called()
        self.assert_internal()

    def test_cancel_after_editor_dispatch_discards_late_result(self):
        self.editor.size = 'api'
        self.send('start', grant='active')
        def propose(*args):
            self.receive('cancel')
            return 'late'
        self.editor.propose.side_effect = propose
        self.send('stop')
        self.editor.propose.assert_called_once()
        self.assertEqual(self.frames[-1]['phase'], 'cancelled')
        self.assertNotIn('text', self.frames[-1])
        self.assert_internal()

    def test_queued_start_is_invalidated_by_busy_or_stale_state(self):
        for field, value in [('expiry', 0), ('speech', 'sense'), ('grant', 'old')]:
            self.receive('start', grant='active')
            command = self.app.commands.get_nowait()
            command[field] = value
            self.app.configure(command)
            self.assertEqual(self.frames[-1], dict(op='padRejected', ticket=self.ticket))
        self.app.picking.set()
        self.send('start')
        self.app.picking.clear()
        self.app.session.pending = Mock()
        self.send('start')
        self.app.session.pending = None
        self.app.accept_keys.clear()
        self.send('start')
        self.assertEqual([f['op'] for f in self.frames], ['padRejected'] * 6)
        self.app.io.begin.assert_not_called()
        self.assertTrue(self.app.commands.empty())

    def test_reject_malformed_or_empty_guid(self):
        for ticket in ('', 'abc', '0' * 32, 'z' * 32, 55, []):
            self.send('start', ticket)
        self.send('toggle')
        self.app.io.begin.assert_not_called()

    def test_wrong_ticket_and_hotkeys_cannot_end_panel_take_but_escape_can(self):
        self.send('start')
        for action in ('start', 'stop', 'cancel'):
            self.send(action, uuid4().hex)
        self.app.voice.press('edit')
        self.app.voice.press('raw')
        self.app.io.finish.assert_not_called()
        self.app.io.cancel.assert_not_called()
        self.app.voice.press('cancel')
        self.assertEqual(self.frames[-1]['phase'], 'cancelled')
        self.assertIsNone(self.app.voice.recording)
        self.assert_internal()

    def test_panel_cancellation_never_leaks_into_next_hotkey_take(self):
        self.send('start')
        self.send('cancel')
        self.assertEqual(self.frames[-1]['phase'], 'cancelled')
        self.speech.transcribe.assert_not_called()
        self.assert_internal()
        self.app.voice.press('raw')
        self.send('start')
        self.assertEqual(self.frames[-1]['op'], 'padRejected')
        self.send('cancel')
        self.send('stop')
        self.app.io.cancel.assert_called_once()
        self.app.io.finish.assert_not_called()
        self.app.voice.press('raw')
        self.app.io.insert.assert_called_once_with('一行二行')
        self.assertNotIn('padTicket', self.frames[-1])

    def test_noise_probe_does_not_interrupt(self):
        self.send('start')
        self.app.receive(dict(op='noiseCheck', ticket='probe'))
        self.app.configure(self.app.commands.get_nowait())
        self.app.io.sample_noise.assert_not_called()
        self.assertEqual(self.frames[-1]['kind'], 'busy')
        self.send('stop')
        self.assert_internal()

    def run_worker(self):
        # Drain a finite set of commands through the real worker error path.
        queued = self.app.commands
        def get(timeout):
            if queued.empty():
                self.app.quit.set()
                return None
            return queued.get_nowait()
        self.app.commands = Mock()
        self.app.commands.get.side_effect = get
        self.app.listen()
        self.assertEqual(self.frames[-1]['phase'], 'error')
        self.assertIsNone(self.app.voice.recording)
        self.assert_internal()

    def test_device_error_is_bound_to_button(self):
        self.app.io.begin.side_effect = RuntimeError('麦克风不可用')
        self.receive('start')
        self.run_worker()

    def test_asr_error_is_bound_to_button(self):
        self.speech.transcribe.side_effect = ValueError('没有识别到文字')
        self.receive('start')
        self.receive('stop')
        self.run_worker()

    def test_win_voice_skips_target_queries_at_both_ends(self):
        import win_voice
        self.enterContext(patch.object(win_voice, '_apis', return_value=(Mock(), Mock())))
        target = self.enterContext(patch.object(win_voice, '_target'))
        escape = self.enterContext(patch.object(win_voice, '_Hotkeys'))
        capture = self.enterContext(patch.object(win_voice, '_Capture')).return_value
        capture.device = None
        self.enterContext(patch.object(win_voice.threading, 'Timer'))
        io = win_voice.VoiceIO(Mock())
        io.target = (7, 8, 9, 10, 11, 12)
        io.begin(panel_only=True)
        escape.return_value.start.assert_called_once()
        self.assertIsNone(io.target)
        io.finish()
        escape.return_value.close.assert_called_once()
        target.assert_not_called()
