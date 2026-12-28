"""P4 contract tests. Editorial choices belong to the selected model."""
import unittest
from unittest.mock import Mock, patch

from native_edit import PROMPT, Result, refine
from optional_api import ApiEditor


class AiEditTests(unittest.TestCase):
    def test_public_retry_reuses_original_and_basic_instructions(self):
        from config import ASSETS
        self.assertEqual(PROMPT, (ASSETS / 'basic.txt').read_text(encoding='utf-8').strip())
        editor = Mock(available=True)
        editor.propose.return_value = 'See you tomorrow.'
        refine(editor, 'See you tomorrow', retry=True)
        message, instruction = editor.propose.call_args.args
        self.assertEqual(message, '原话：See you tomorrow\n成稿：')
        self.assertTrue(instruction.startswith(PROMPT))
        self.assertNotEqual(instruction, PROMPT)

    def test_one_pass_for_every_kind_of_speech(self):
        for raw, edited in [
                ('我本来以为是早上八点出门，我说错了，我现在看了一下是明天晚上七点。', '明晚七点出门。'),
                ('两件事第一预约第二取票', '1. 预约\n2. 取票'),
                ('对方说“不要改”', '对方说：“不要改。”'),
                ('把 30 改为 13，不动 20。', '把 30 改成 13，20 保持不变。'),
                ('Can you send it?', 'Can you send it?')]:
            with self.subTest(raw=raw):
                editor = Mock(available=True)
                editor.propose.return_value = edited
                self.assertEqual(refine(editor, raw), Result(edited, 'ok'))
                editor.propose.assert_called_once_with('原话：' + raw + '\n成稿：', PROMPT)
                editor.polish.assert_not_called()

    @patch('polish.ABBREVIATIONS', ('CPU',))
    def test_normalize_only_explicit_spelling_and_newlines(self):
        editor = Mock(available=True)
        editor.propose.return_value = '  换 CPU。  \r\n\r然后重启。\u2028再检查。\n'
        self.assertEqual(refine(editor, '嗯换 c p u\r\n再重启检查').text,
                         '换 CPU。\n\n然后重启。\n再检查。')
        editor.propose.assert_called_once_with('原话：嗯换 CPU\n再重启检查\n成稿：', PROMPT)

    def test_input_limits_precede_requests(self):
        editor = Mock(available=True)
        for raw in [' ', '文' * 1201, '你\x00好', '\u202e危险']:
            self.assertEqual(refine(editor, raw).text, raw)
        editor.available = False
        self.assertEqual(refine(editor, '测试').reason, 'transcription-only')
        editor.propose.assert_not_called()

    def test_malformed_or_unfinished_output_preserves_original(self):
        editor = Mock(available=True)
        for output in (None, ' \n', [], '好\x01', '\t字段', 'x' * 4097, '<think>片段',
                       '正文</think>', '\u202e隐藏', '正文\ud800'):
            with self.subTest(output=repr(output)[:12]):
                editor.propose.return_value = output
                result = refine(editor, '原话')
                self.assertEqual(result.text, '原话')
                self.assertIn(result.reason, ('format', 'incomplete'))
                self.assertIsNone(result.suggestion)

    def test_runaway_completion_is_only_a_suggestion(self):
        editor = Mock(available=True)
        editor.propose.return_value = '正文' * 100
        self.assertEqual(refine(editor, '请写封信。'), Result('请写封信。', 'review', '正文' * 100))

    def test_api_uses_same_prompt_and_supports_full_transcript(self):
        editor = ApiEditor.from_values('https://test.invalid/v1', 'model', 'dummy')
        source = '字' * 1200
        with patch.object(editor, '_completion') as completion:
            completion.return_value = {'finish_reason': 'stop', 'message': {'content': '改写。'}}
            self.assertEqual(refine(editor, source), Result('改写。', 'ok'))
            completion.assert_called_once_with('原话：' + source + '\n成稿：', PROMPT)
            self.assertEqual(refine(editor, source + '字').reason, 'length')
            completion.assert_called_once()
            completion.return_value = {'finish_reason': 'length'}
            self.assertEqual(refine(editor, '原文'), Result('原文', 'incomplete'))
