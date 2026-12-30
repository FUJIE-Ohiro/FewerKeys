"""Exercise the actual Windows panel protocol with a synthetic microphone."""
import sys
from unittest import TestCase, skipUnless
from unittest.mock import Mock, patch


@skipUnless(sys.platform == 'win32', 'Windows Native')
class MeterTests(TestCase):
    def setUp(self):
        import native_app
        self.app = app = native_app.Application()
        app.stopped = Mock(return_value=False)
        app.panel = Mock()
        app.panel.send.return_value = True
        app.session = Mock(pending=False)
        app.voice = Mock(recording=None)
        app.io = Mock()

    def queue(self):
        self.app.receive(dict(op='noiseCheck', ticket='test'))
        return self.app.commands.get_nowait()

    def run_probe(self, frame):
        self.app.configure(frame)
        self.app.voice.press.assert_not_called()
        self.app.io.insert.assert_not_called()
        self.app.session.current.propose.assert_not_called()
        answer = self.app.panel.send.call_args.args[0]
        self.assertEqual(set(answer), {'op','ticket','level','kind','humHz'})
        self.assertEqual(answer['op'], 'noiseResult')
        self.assertEqual(answer['ticket'], 'test')
        return answer['kind']

    def test_meter_uses_only_meter_messages(self):
        def sample(cancelled, started):
            self.app.receive(dict(op='noiseCancel',ticket='different'))
            self.assertFalse(cancelled())
            self.assertTrue(started())
            return bytes(96000)
        self.app.io.sample_noise.side_effect = sample
        self.assertEqual(self.run_probe(self.queue()), 'silent')
        self.assertEqual(self.app.panel.send.call_args_list[0].args[0],
                         dict(op='noiseStarted',ticket='test'))

    def test_busy_expired_and_cancelled_requests_never_open_mic(self):
        for name in ('busy','expired','cancelled','superseded'):
            with self.subTest(name=name):
                msg = self.queue()
                if name == 'cancelled':
                    self.app.receive(dict(op='noiseCancel',ticket='test'))
                if name == 'expired':
                    msg['expiry']=0
                if name == 'superseded':
                    self.queue()
                self.app.voice.recording = name == 'busy'
                self.assertEqual(self.run_probe(msg), 'busy' if name in ('busy','expired') else 'cancelled')
                self.app.io.sample_noise.assert_not_called()

    def test_active_cancel_discards_audio_and_mic_errors_are_generic(self):
        def sample(cancelled, started):
            started()
            self.app.receive(dict(op='noiseCancel',ticket='test'))
            self.assertTrue(cancelled())
            return bytes(96000)
        self.app.io.sample_noise.side_effect = sample
        with patch('native_app.analyze_noise') as analyze:
            self.assertEqual(self.run_probe(self.queue()), 'cancelled')
            analyze.assert_not_called()
        self.app.io.sample_noise.side_effect = RuntimeError('private device name')
        self.assertEqual(self.run_probe(self.queue()), 'error')
        self.assertNotIn('private', str(self.app.panel.send.call_args))

    def test_driver_capture_cleanup_and_no_target_on_all_exits(self):
        from win_voice import VoiceIO
        with patch('win_voice._apis', return_value=(Mock(),Mock())), \
             patch('win_voice._Capture') as capture, patch('win_voice._target') as target:
            io = VoiceIO(Mock())
            for step in ('finish','cancel','device'):
                driver = capture.return_value = Mock(device=True)
                driver.finish.return_value = b'test'
                if step == 'device':
                    driver.poll_level.side_effect = RuntimeError
                with patch('win_voice.time.monotonic',side_effect=(1,1.1,4.0)), patch('win_voice.time.sleep'):
                    if step == 'device':
                        with self.assertRaises(RuntimeError):
                            io.sample_noise(lambda:False, lambda:True)
                    else:
                        got = io.sample_noise(lambda:False, lambda:step!='cancel')
                        self.assertEqual(got, b'test' if step=='finish' else None)
                driver.close.assert_called_once()
                self.assertIsNone(io.capture)
                target.assert_not_called()
