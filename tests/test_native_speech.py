import ctypes as c
from pathlib import Path
import unittest
from unittest.mock import Mock, patch

import native_speech as ns

PCM = b'\x00\x80\xff\x7f' * 2000


class SpeechTests(unittest.TestCase):
    def setUp(self):
        lib = self.lib = Mock()

        def load(path, load_params, session_params, handle):
            handle._obj.value = 2026
            return 0

        lib.transcribe_open.side_effect = load
        lib.transcribe_run.return_value = 0
        lib.transcribe_full_text.return_value = '  明日  '.encode()
        lib.transcribe_was_truncated.return_value = False
        self.asr = ns.Recognizer(lib, Path('试验.gguf'), ['术语', 'XRD'])
        self.addCleanup(self.asr.close)

    def test_defaults_pcm_terms_and_ownership(self):
        def capture(session, audio, count, run):
            self.assertEqual((session.value, count), (2026, 4000))
            self.assertEqual((audio[0], audio[1]), (-1, 32767 / 32768))
            self.assertEqual(run._obj.vocabulary[:run._obj.count], ['术语'.encode(), b'XRD'])
            return 0
        self.lib.transcribe_run.side_effect = capture
        self.assertEqual(self.asr.transcribe(PCM), '明日')
        self.asr.transcribe(PCM)
        self.lib.transcribe_open.assert_called_once()
        self.asr.release_idle(self.asr.last_use + 299, 300)
        self.lib.transcribe_session_free.assert_not_called()
        self.asr.release_idle(self.asr.last_use + 300, 300)
        self.asr.close()
        self.lib.transcribe_session_free.assert_called_once()
        self.asr.transcribe(PCM)
        self.assertEqual(self.lib.transcribe_open.call_count, 2)

    def test_personal_words_live_only_for_this_call(self):
        vocabularies = []

        def capture(session, audio, count, params):
            vocabularies.append(params._obj.vocabulary[:params._obj.count])
            return 0

        self.lib.transcribe_run.side_effect = capture
        self.asr.transcribe(PCM, hints=('飞书',))
        self.asr.transcribe(PCM)
        base = ['术语'.encode(), b'XRD']
        self.assertEqual(vocabularies, [['飞书'.encode(), *base], base])
        self.assertEqual(self.asr._qwen.words, ['术语', 'XRD'])
        other = Mock()
        with patch.object(self.asr, '_engine', other):
            self.asr.transcribe(PCM, hints=('飞书',))
            other.transcribe.assert_called_once_with(PCM)

    def test_no_sound_invalid_or_too_short(self):
        for data in (bytes(32000), bytes(10001), b'', PCM[:512]):
            with self.assertRaises(ValueError):
                self.asr.transcribe(data)
        self.lib.transcribe_open.assert_not_called()

    def test_switch_releases_previous_and_rolls_back_on_load_failure(self):
        self.asr.load()
        self.asr.switch(Path('新模型.gguf'))
        self.lib.transcribe_session_free.assert_called_once()
        self.assertEqual(self.lib.transcribe_open.call_count, 2)
        self.lib.transcribe_open.side_effect = lambda *args: 3
        with self.assertRaises(RuntimeError):
            self.asr.switch(Path('不能加载.gguf'))
        self.assertEqual(self.asr.model, Path('新模型.gguf'))
        self.assertFalse(self.asr.session)

    def test_never_reuse_stale_transcript(self):
        self.lib.transcribe_run.return_value = 8
        with self.assertRaises(RuntimeError):
            self.asr.transcribe(PCM)
        self.assertFalse(self.asr.session)
        self.lib.transcribe_run.return_value = 0
        self.lib.transcribe_was_truncated.return_value = True
        with self.assertRaises(RuntimeError):
            self.asr.transcribe(PCM)
        self.lib.transcribe_full_text.assert_not_called()
        self.lib.transcribe_was_truncated.return_value = False
        self.lib.transcribe_full_text.return_value = b''
        with self.assertRaises(ValueError):
            self.asr.transcribe(PCM)

    @unittest.skipUnless(c.sizeof(c.c_void_p) == 8, 'x64 only')
    def test_v060_run_layout(self):
        self.assertEqual(c.sizeof(ns._Run), 112)
        self.assertEqual(ns._Run.vocabulary.offset, 72)

    def test_cpu_only_start_switch_both_directions_and_failed_load(self):
        import sense_voice
        with patch.object(sense_voice, 'SenseVoice') as factory, patch.object(ns, '_bind') as bind:
            cpu = ns.Recognizer(model=sense_voice.MODEL)
            self.addCleanup(cpu.close)
            cpu.load()
            bind.assert_not_called()
            self.asr.load()
            previous = self.asr.model
            factory.return_value.model = sense_voice.MODEL
            self.asr.switch(sense_voice.MODEL)
            self.lib.transcribe_session_free.assert_called_once()
            self.assertEqual(self.asr.model, sense_voice.MODEL)
            self.asr.switch(previous)
            factory.return_value.close.assert_called_once()
            self.assertEqual(self.asr.transcribe(PCM), '明日')
            factory.return_value.load.side_effect = RuntimeError('incomplete model')
            with self.assertRaises(RuntimeError):
                self.asr.switch(sense_voice.MODEL)
            self.assertEqual(self.asr.model, previous)
            self.assertEqual(self.asr.transcribe(PCM), '明日')
