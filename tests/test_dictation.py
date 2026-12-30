"""Exercise the actual capture-to-text state machine without any external devices."""
import json
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import Mock, patch

from dictation import Dictation
from native_edit import PROMPT
from usage import Activity
from vram_budget import Budget


class PipelineTests(unittest.TestCase):
    def setUp(self):
        self.audio, self.speech, self.session, self.panel = Mock(), Mock(), Mock(), Mock()
        self.panel.send.return_value = True
        self.audio.target_is_panel.return_value = False
        self.speech.transcribe.return_value = '原文'
        self.editor = self.session.current
        self.editor.size = '14b'
        self.editor.propose.return_value = '原文。'
        self.session.process = None
        folder = self.enterContext(TemporaryDirectory())
        self.history = Activity(Path(folder))
        self.stopped = False
        self.app = Dictation(self.audio, self.speech, self.session, self.history,
                             self.panel, lambda: self.stopped)
        self.press = self.app.press

    @property
    def frames(self):
        return [call.args[0] for call in self.panel.send.call_args_list]

    def configure_budget(self, *samples):
        self.editor.size = '4b'
        self.speech.session = None
        self.session.speech_size = '0.6b'
        self.app.pool = self.enterContext(ThreadPoolExecutor(max_workers=2))
        reader = Mock(side_effect=samples)
        self.app.budget = Budget(reader)
        return reader

    def test_memory_pressure_skips_editor_and_next_utterance_recovers(self):
        self.configure_budget(4, 3, 9, 8)
        self.press('edit')
        self.assertEqual(set(self.app.loading), {'speech'})
        self.press('edit')
        self.editor.start.assert_not_called()
        self.editor.propose.assert_not_called()
        self.audio.insert.assert_called_once_with('原文')
        self.assertIn('显存紧张', self.frames[-1]['note'])
        self.assertIsNone(self.history.editor.last)
        self.press('edit')
        self.press('edit')
        self.editor.start.assert_called_once()
        self.editor.propose.assert_called_once()
        self.audio.insert.assert_called_with('原文。')

    def test_cpu_recognizer_leaves_gpu_budget_for_4b(self):
        self.configure_budget(5.2, 5.1)
        self.session.speech_size = 'sense'
        self.press('edit')
        self.assertEqual(set(self.app.loading), {'speech', 'text'})
        self.press('edit')
        self.editor.start.assert_called_once()
        self.editor.propose.assert_called_once()

    def test_asr_budget_rechecked_before_sequential_edit(self):
        self.configure_budget(6.5, 5.1)
        self.session.speech_size = '1.7b'
        self.press('edit')
        self.assertEqual(set(self.app.loading), {'speech'})
        self.press('edit')
        self.editor.start.assert_not_called()
        self.editor.propose.assert_called_once()

    def test_editor_evicted_when_pressure_rises_during_recording(self):
        self.configure_budget(9, 1.8)
        self.session.process = Mock()
        self.session.process.poll.return_value = None
        self.press('edit')
        self.app.tick(self.app.recording.until - 1)
        self.session.close.assert_not_called()
        self.press('edit')
        self.editor.propose.assert_not_called()
        self.session.close.assert_called_once()
        self.audio.insert.assert_called_once_with('原文')

    def test_eviction_does_not_immediately_reload(self):
        reader = self.configure_budget(1.9, 7)
        self.session.process = Mock()
        self.session.process.poll.return_value = None
        self.session.close.side_effect = lambda: setattr(self.session, 'process', None)
        self.press('edit')
        self.press('edit')
        self.session.close.assert_called_once()
        reader.assert_called_once()
        self.editor.start.assert_not_called()
        self.editor.propose.assert_not_called()

    def test_idle_release_and_no_poll_without_weights(self):
        reader = self.configure_budget(3)
        now = self.history.idle_since + 2
        self.app.tick(now)
        reader.assert_not_called()
        self.session.process = Mock()
        self.speech.session = object()
        self.app.tick(now)
        self.speech.release_idle.assert_called_once_with(now, 0)
        self.session.close.assert_called_once()

    def test_busy_gpu_does_not_flush_cpu_recognizer(self):
        reader = self.configure_budget(2)
        self.session.speech_size = 'sense'
        self.speech.session = object()
        now = self.history.idle_since + 2
        self.app.tick(now)
        reader.assert_not_called()
        self.assertGreater(self.speech.release_idle.call_args.args[1], 0)
        self.session.process = Mock()
        self.app.tick(now + 2)
        self.session.close.assert_called_once()
        self.assertGreater(self.speech.release_idle.call_args.args[1], 0)

    def test_memory_limits_do_not_change_explicit_api_selection(self):
        reader = self.configure_budget(0)
        self.editor.size = 'api'
        self.press('edit')
        self.press('edit')
        self.editor.propose.assert_called_once()
        reader.assert_not_called()
        self.session.close.assert_not_called()

    def test_recording_prompt_names_the_active_right_key(self):
        for mode, size, label in [('edit', '4b', '右 Alt 本地整理'),
                                  ('edit', 'api', '右 Alt API 整理'),
                                  ('edit', 'raw', '右 Alt 原文'),
                                  ('raw', 'api', '右 Ctrl 原文')]:
            self.editor.size = size
            self.press(mode)
            self.assertTrue(self.frames[-1]['note'].startswith(label))
            self.press('cancel')

    def test_recording_note_uses_custom_bindings(self):
        self.app.key_names = {'edit': 'F8', 'raw': '右 Shift'}
        for key, label in [('edit', 'F8 本地整理'), ('raw', '右 Shift 原文')]:
            self.press(key)
            self.assertTrue(self.frames[-1]['note'].startswith(label))
            self.press('cancel')

    def test_context_and_filter_receipts_belong_to_one_capture(self):
        self.editor.size = '4b'
        self.speech.transcribe.return_value = '请打开威信。'
        self.editor.propose.return_value = '请打开微信。'
        self.app.writing_options(dict(template='personal',denoise=True))
        self.press('edit')
        ticket = self.frames[0]['learnTicket']
        self.app.speech_hints(dict(ticket=ticket, words=[], pairs=[['威信','微信']],style='concise'))
        self.app.writing_options(dict(template='',denoise=False))
        with patch('dictation.reduce_noise',return_value=b'filtered') as denoise:
            self.press('edit')
        denoise.assert_called_once_with(self.audio.finish.return_value,enabled=True)
        self.speech.transcribe.assert_called_once_with(b'filtered')
        self.assertTrue(self.editor.propose.call_args.args[1].startswith('personal'))
        last = self.frames[-1]
        self.assertEqual((last['softSelected'],last['softHits']), (1,'0'))
        self.assertTrue(last['styleUsed'] and last['noiseUsed'])
        self.press('edit')
        self.app.speech_hints(dict(ticket=ticket, words=[],pairs=[['威信','微信']],style='formal'))
        self.press('edit')
        self.assertEqual(self.editor.propose.call_args.args[1], PROMPT)
        for key in ('softSelected','softHits','styleUsed','noiseUsed'):
            self.assertNotIn(key, self.frames[-1])

    def test_learning_vocabulary_only_for_one_local_edit(self):
        self.press('edit')
        ticket = self.frames[0]['learnTicket']
        self.assertEqual(self.frames[0]['learnMode'], 'local')
        self.app.speech_hints(dict(ticket=ticket, words=['飞书', 'FewerKeys']))
        self.press('edit')
        self.speech.transcribe.assert_called_once_with(self.audio.finish.return_value, hints=('飞书', 'FewerKeys'))
        self.assertTrue(self.frames[-1]['localEdit'])
        self.assertTrue(self.frames[-1]['personalHintsUsed'])
        self.assertFalse(self.frames[-1]['aiFallback'])
        self.assertEqual(self.frames[-1]['learnTicket'], ticket)
        self.assertNotIn('飞书', str(self.frames))
        self.editor.propose.assert_called_once_with('原话：原文\n成稿：', PROMPT)
        self.press('edit')
        self.app.speech_hints(dict(ticket=ticket, words=['飞书']))
        self.press('edit')
        self.assertFalse(self.frames[-1].get('personalHintsUsed'))
        self.speech.transcribe.assert_called_with(self.audio.finish.return_value)

    def test_learning_does_not_affect_raw_or_api_and_cannot_survive_cancel(self):
        for key, size, mode in [('raw','4b','raw'), ('edit','api','api'), ('edit','raw','raw')]:
            self.editor.size = size
            self.press(key)
            self.assertEqual(self.frames[-1]['learnMode'], mode)
            ticket = self.frames[-1]['learnTicket']
            self.app.speech_hints(dict(ticket=ticket, words=['LocalOnly']))
            self.assertEqual(self.app.recording.hints, ())
            self.press(key)
            self.speech.transcribe.assert_called_with(self.audio.finish.return_value)
            self.assertFalse(self.frames[-1].get('localEdit'))
            self.assertFalse(self.frames[-1].get('personalHintsUsed'))
            self.assertNotIn('LocalOnly', str(self.editor.propose.call_args_list))
        self.editor.size = '4b'
        self.press('edit')
        ticket = self.frames[-1]['learnTicket']
        for words in (None, 'str', [0], ['a']*65, ['a\nb'], ['x'*41]):
            self.app.speech_hints(dict(ticket=ticket, words=words))
            self.assertEqual(self.app.recording.hints, ())
        self.app.speech_hints(dict(ticket=ticket, words=['LocalOnly']))
        self.app.speech_hints(dict(ticket=ticket, words=[]))
        self.assertEqual(self.app.recording.hints, ())
        self.press('cancel')
        self.app.speech_hints(dict(ticket=ticket, words=['LocalOnly']))
        self.assertIsNone(self.app.recording)

    def test_local_failure_leaves_original_and_reports_fallback(self):
        self.editor.propose.side_effect = RuntimeError('private')
        self.press('edit')
        self.press('edit')
        last = self.frames[-1]
        self.assertTrue(last['aiRequested'] and last['aiFallback'])
        self.assertFalse(last.get('localEdit'))
        self.assertEqual(last['text'], '原文')
        self.assertNotIn('private', str(last))

    def test_edit_and_no_saved_content(self):
        self.press('edit')
        self.press('raw')  # Only pressing the same key can finish the recording.
        self.audio.finish.assert_not_called()
        self.press('edit')
        self.editor.propose.assert_called_once_with('原话：原文\n成稿：', PROMPT)
        self.audio.insert.assert_called_once_with('原文。')
        self.assertEqual([f['phase'] for f in self.frames],
                         ['recording', 'recognizing', 'editing', 'done'])
        self.assertIn('已整理', self.frames[-1]['note'])
        self.assertEqual(json.loads(self.history.path.read_text()), {'speech': 0, 'editor': 0})
        self.assertFalse(self.frames[-1]['insert'])

    def test_original_window_and_control_sent_only_to_local_panel(self):
        self.audio.target = (7, 8, 11, 22, 11, 22)
        self.audio.insert.return_value = 'paste'
        self.press('raw')
        self.press('raw')
        for frame in (self.frames[0], self.frames[-1]):
            self.assertEqual((frame['hwnd'], frame['focus']), (7, 8))
            self.assertEqual((frame['windowThread'], frame['windowOwner'],
                              frame['focusThread'], frame['focusOwner']), (11, 22, 11, 22))
        self.assertTrue(self.frames[-1]['paste'])
        self.assertNotIn('text', self.frames[0])
        self.editor.propose.assert_not_called()

    def test_unchanged_text_and_protection_have_distinct_notes(self):
        for raw, note in [('今天休息。', 'AI 未改动原文'), ('请逐字照抄。', 'AI 未改动原文'),
                          ('甲' * 1201, '内容过长'), ('正文\x00内容', '格式受限')]:
            with self.subTest(note=note):
                self.speech.transcribe.return_value = raw
                self.editor.propose.return_value = raw
                self.press('edit')
                self.press('edit')
                done = self.frames[-1]
                self.assertIn(note, done['note'])
                self.assertNotIn('已整理', done['note'])
                self.assertEqual(done['text'], raw)
                self.assertNotIn('original', done)
                self.assertNotIn('suggestion', done)

    def test_missing_editor_explains_why_right_alt_only_transcribed(self):
        self.editor.available = False
        for size, note in [('raw', '未选择文字模型'), ('4b', '文字模型不可用'),
                           ('api', 'API 不可用')]:
            with self.subTest(size=size):
                self.editor.size = size
                self.press('edit')
                self.press('edit')
                self.assertIn(note, self.frames[-1]['note'])
                self.assertIn('仅转写', self.frames[-1]['note'])
                self.audio.insert.assert_called_with('原文')
        self.editor.propose.assert_not_called()
        self.assertIsNone(self.history.editor.last)

    def test_raw_never_contacts_api_or_starts_editor(self):
        self.editor.size = 'api'
        self.press('raw')
        self.press('raw')
        self.editor.propose.assert_not_called()
        self.audio.insert.assert_called_once_with('原文')
        self.assertTrue(self.frames[-1]['note'].startswith('原文  ·  '))
        self.assertIsNone(self.history.editor.last)
        self.assertIsNotNone(self.history.speech.last)

    def test_external_inline_panel_multiline_and_raw_bypass(self):
        raw = '今天有两件事第一检查文件第二别发邮件'
        self.speech.transcribe.return_value = raw
        self.editor.size = 'api'
        self.editor.propose.return_value = '今天有两件事：\n第一，检查文件。\n第二，别发邮件。'
        self.press('edit')
        self.press('edit')
        self.editor.propose.assert_called_once_with('原话：' + raw + '\n成稿：', PROMPT)
        self.audio.insert.assert_called_once_with('今天有两件事： 第一，检查文件。 第二，别发邮件。')
        self.audio.insert.reset_mock()
        listed = self.frames[-1]
        self.assertIn('单行输入', listed['note'])
        self.assertNotIn('previewOnly', listed)
        self.assertFalse(listed['insert'])
        self.assertEqual(listed['original'], raw)
        self.assertEqual(listed['text'], '今天有两件事：\n第一，检查文件。\n第二，别发邮件。')
        self.audio.target_is_panel.return_value = True
        self.press('edit')
        self.press('edit')
        self.assertTrue(self.frames[-1]['insert'])
        self.audio.insert.assert_not_called()
        self.assertNotIn('previewOnly', self.frames[-1])
        self.assertEqual(self.frames[-1]['text'], listed['text'])
        self.audio.target_is_panel.return_value = False
        self.press('raw')
        self.press('raw')
        self.audio.insert.assert_called_once_with(raw)
        self.assertNotIn('suggestion', self.frames[-1])
        self.assertNotIn('original', self.frames[-1])

    def test_free_rewrite_is_inserted_with_recoverable_original_and_not_saved(self):
        raw = '我选草莓味，算了，换成柠檬味。'
        self.speech.transcribe.return_value = raw
        self.editor.propose.return_value = '我选柠檬味。'
        self.press('edit')
        self.press('edit')
        self.audio.insert.assert_called_once_with('我选柠檬味。')
        self.assertEqual(self.frames[-1]['text'], '我选柠檬味。')
        self.assertEqual(self.frames[-1]['original'], raw)
        self.assertNotIn('suggestion', self.frames[-1])
        self.assertNotIn('柠檬', self.history.path.read_text('utf8'))

    def test_narrowed_choice_auto_inserts_with_recoverable_original_and_raw_bypass(self):
        raw = '嗯，提醒我下班带电脑和雨伞。不对，不带电脑，就只带雨伞。'
        self.speech.transcribe.return_value = raw
        self.editor.propose.return_value = '提醒我下班只带雨伞。'
        self.press('edit')
        self.press('edit')
        self.audio.insert.assert_called_once_with('提醒我下班只带雨伞。')
        self.assertEqual(self.frames[-1]['original'], raw)
        self.assertNotIn('suggestion', self.frames[-1])
        self.press('raw')
        self.press('raw')
        self.audio.insert.assert_called_with(raw)
        self.editor.propose.assert_called_once_with('原话：' + raw + '\n成稿：', PROMPT)
        self.editor.polish.assert_not_called()

    def test_confirmed_repair_has_recoverable_original(self):
        raw = '周二，不对，周四开会。'
        self.speech.transcribe.return_value = raw
        self.editor.propose.return_value = '周四开会。'
        self.press('edit')
        self.press('edit')
        self.audio.insert.assert_called_once_with('周四开会。')
        self.assertEqual(self.frames[-1]['original'], raw)
        self.assertIn('AI 已整理', self.frames[-1]['note'])
        self.assertNotIn('suggestion', self.frames[-1])

    def test_no_queued_audio_reaches_new_provider(self):
        self.press('edit')
        self.session.current = Mock(size='api')
        self.press('edit')
        self.session.current.propose.assert_not_called()
        self.editor.propose.assert_not_called()
        self.audio.insert.assert_called_once_with('原文')
        self.assertIn('整理设置已变', self.frames[-1]['note'])

    def test_cancel_discards_recording(self):
        self.press('raw')
        self.press('cancel')
        self.assertIsNone(self.app.recording)
        self.audio.cancel.assert_called_once()
        self.speech.transcribe.assert_not_called()
        self.assertFalse(self.history.path.exists())

    def test_load_during_recording_and_cancel_without_transcription(self):
        with ThreadPoolExecutor(max_workers=2) as pool:
            self.app.pool = pool
            self.press('edit')
            self.assertEqual(set(self.app.loading), {'speech', 'text'})
            self.press('cancel')
            self.app.settle()
            self.editor.start.assert_called_once()
            self.speech.load.assert_called_once()
            self.speech.transcribe.assert_not_called()
            self.editor.propose.assert_not_called()
            self.press('raw')
            self.assertEqual(set(self.app.loading), {'speech'})
            self.press('raw')
            self.assertFalse(self.app.loading)
            self.editor.start.assert_called_once()

    def test_cold_edit_failure_still_returns_recognized_text(self):
        with ThreadPoolExecutor(max_workers=2) as pool:
            self.app.pool = pool
            self.editor.start.side_effect = RuntimeError('private model path')
            self.press('edit')
            self.press('edit')
            self.editor.propose.assert_not_called()
            self.audio.insert.assert_called_once_with('原文')
            self.assertNotIn('private model path', str(self.frames))

    def test_timeout_and_panel_input(self):
        self.audio.target_is_panel.return_value = True
        self.press('edit')
        self.assertEqual(self.frames[-1]['limit'], 90)
        end = self.app.recording.until
        self.app.tick(end - 1)
        self.audio.finish.assert_not_called()
        self.app.tick(end)
        self.audio.finish.assert_called_once()
        self.audio.insert.assert_not_called()
        self.assertTrue(self.frames[-1]['insert'])

    def test_insert_failure_recovers_only_in_panel(self):
        self.audio.insert.side_effect = RuntimeError('private')
        self.press('raw')
        self.press('raw')
        self.assertEqual(self.frames[-1]['text'], '原文')
        self.assertEqual(self.frames[-1]['phase'], 'error')
        self.assertNotIn('private', str(self.frames))

    def test_diagnostic_codes_are_fixed_and_native_success_only_means_dispatched(self):
        self.audio.target = (7, 8, 11, 22, 11, 22)
        self.audio.insert.return_value = None
        self.press('raw')
        self.press('raw')
        self.assertEqual(self.frames[-1]['deliveryStatus'], 'typed')
        self.assertNotIn('paste', self.frames[-1])
        for reason in ('partial', 'stop', 'focus', 'secret-window-title'):
            self.audio.insert.side_effect = RuntimeError('private-target-name')
            self.audio.delivery_problem = reason
            self.press('raw')
            self.press('raw')
            self.assertEqual(self.frames[-1]['deliveryStatus'],
                             'unknown' if reason.startswith('secret') else reason)
            self.assertNotIn('secret-window-title', str(self.frames[-1]))
            self.assertNotIn('private-target-name', str(self.frames[-1]))

    def test_api_failure_keeps_raw_and_does_not_disclose_exception(self):
        self.editor.size = 'api'
        self.editor.propose.side_effect = TimeoutError('secret')
        self.press('edit')
        self.press('edit')
        self.audio.insert.assert_called_once_with('原文')
        self.assertNotIn('secret', str(self.frames))
        self.assertIn('整理失败', self.frames[-1]['note'])

    def test_quitting_during_asr_drops_result(self):
        def close(_):
            self.stopped = True
            return '文字'
        self.speech.transcribe.side_effect = close
        self.press('edit')
        self.press('edit')
        self.audio.insert.assert_not_called()
        self.editor.propose.assert_not_called()

    def test_runtime_release_is_adaptive_but_never_mid_recording(self):
        self.session.process = Mock()
        self.history.speech.score = 4
        self.press('edit')
        self.app.tick(self.app.recording.until - 2)
        self.speech.release_idle.assert_not_called()
        self.press('cancel')
        now = self.history.idle_since + 1900
        self.app.tick(now)
        self.speech.release_idle.assert_called_once_with(now, 1800)
        self.session.close.assert_called_once()
