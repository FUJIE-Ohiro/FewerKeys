"""No audio device, user history, GPU, or cloud required."""
from array import array
import unittest
from unittest.mock import Mock

from dictation import Dictation
from polish import Editor
from speech_edges import edge_risk, FRAME


def samples(amp, frames=8):
    return array('h', [amp if i % 10 < 5 else -amp for i in range(FRAME*frames)]).tobytes()


class Hints(unittest.TestCase):
    def setUp(self):
        self.silence = bytes(FRAME * 18)
        self.speech = samples(2100)
        self.io, self.asr, self.session, self.panel = Mock(), Mock(), Mock(), Mock()
        self.io.finish.return_value = self.speech + self.silence
        self.io.target_is_panel.return_value = True
        self.session.current.size = '4b'
        self.session.current.propose.return_value = '核对。'
        self.asr.transcribe.return_value = '核对'
        self.run_voice = Dictation(self.io, self.asr, self.session, Mock(), self.panel, lambda: False)

    def frames(self):
        return [call.args[0] for call in self.panel.send.call_args_list]

    def phases(self):
        return [frame['phase'] for frame in self.frames()]

    def test_edge_labels(self):
        s, q = self.speech, self.silence
        for pcm, label in [(s+q, 'start'), (q+s, 'end'), (s+q+s, 'both'), (q+s+q, '')]:
            self.assertEqual(edge_risk(pcm), label)

    def test_empty_clicks_steady_noise_dc_and_malformed_audio(self):
        for v in (b'', b'x', self.speech[:250], self.silence, samples(990, 24),
                  samples(3000, 1)+self.silence, samples(50, 10)+self.silence,
                  array('h', [1000]*8000).tobytes(), self.speech+b'x'):
            self.assertEqual(edge_risk(v), '')

    def test_no_edit_or_extra_mic_activity_for_hint(self):
        self.run_voice.press('raw')
        self.run_voice.press('raw')
        self.io.begin.assert_called_once()
        self.io.finish.assert_called_once()
        self.asr.transcribe.assert_called_once_with(self.io.finish.return_value)
        self.assertEqual(self.frames()[-1]['edgeRisk'], 'start')
        self.assertEqual(self.frames()[-1]['text'], '核对')
        self.assertEqual(self.phases(), ['recording','recognizing','done'])
        self.session.current.propose.assert_not_called()

    def test_pending_both_show_distinct_load_stages_before_inference(self):
        self.run_voice.press('edit')
        speech, text = Mock(), Mock()
        self.run_voice.loading = dict(speech=speech, text=text)
        speech.done.return_value = text.done.return_value = False
        speech.result.side_effect = lambda: self.assertEqual(self.phases()[-1], 'loadingSpeech')
        text.result.side_effect = lambda: self.assertEqual(self.phases()[-1], 'loadingText')
        self.run_voice.press('edit')
        self.assertEqual(self.phases(), ['recording','loadingSpeech','recognizing','loadingText','editing','done'])

    def test_already_preloaded_is_quiet(self):
        self.run_voice.press('edit')
        job = Mock()
        job.done.return_value = True
        self.run_voice.loading = dict(speech=job, text=job)
        self.run_voice.press('edit')
        self.assertEqual(self.phases(), ['recording','recognizing','editing','done'])

    def test_cold_load_without_background_pool(self):
        self.asr.session = False
        self.session.current = Mock(spec=Editor, size='4b', available=True, process=None)
        self.session.current.propose.return_value = '核对。'
        self.run_voice.press('edit')
        self.run_voice.press('edit')
        self.asr.load.assert_called_once()
        self.session.current.start.assert_called_once()
        self.assertEqual(self.phases(), ['recording','loadingSpeech','recognizing','loadingText','editing','done'])

    def test_cancel_and_api_do_not_load_text(self):
        self.session.current.size = 'api'
        self.run_voice.press('edit')
        self.run_voice.press('cancel')
        self.assertEqual(self.phases(), ['recording','cancelled'])
        self.run_voice.press('edit')
        self.run_voice.press('edit')
        self.assertNotIn('loadingText', self.phases())
        self.assertNotIn('edgeRisk', str(self.session.current.propose.call_args))
