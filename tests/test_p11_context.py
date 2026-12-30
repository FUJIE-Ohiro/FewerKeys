"""Synthetic local-edit fixtures. No installed model, profile, or network."""
from unittest import TestCase
from unittest.mock import Mock

from local_context import clean_pairs, compose, changes, RULE, STYLES
from native_edit import PROMPT, valid_prompt, refine


class ContextTests(TestCase):
    pairs = (('飞叔','飞书'), ('威信','微信'), ('工事','公式'), ('耳鸡','耳机'))

    def test_templates_are_plain_bounded_text(self):
        for bad in ('\t', '\x00', 'a'*1601, '<|im_start|>', '<think>', 'a\u202eb', None, 99):
            self.assertFalse(valid_prompt(bad))
        self.assertTrue(valid_prompt(PROMPT))
        self.assertTrue(valid_prompt('Custom\r\n多行'))

    def test_only_relevant_terms(self):
        prompt, chosen = compose('base','请在威信上打字', self.pairs)
        self.assertEqual(chosen, (1,))
        self.assertEqual(prompt, 'base\n'+RULE+'\n威信 / 微信')
        self.assertEqual(compose('base','飞叔和威信带着工事和耳鸡', self.pairs)[1], (0,1,2))
        for sentence in ['请打开微信','“工事”这个词', '工事。','电话里提到工事',
                         '这里有3道工事', '工事和公式','工事工事。','邮件里提到「飞叔」。']:
            self.assertEqual(compose('plain',sentence,self.pairs), ('plain',()), sentence)
        self.assertEqual(compose('b','Cats or dogs?', (('Cat','Cut'),)), ('b',()))
        self.assertEqual(changes('请联系飞叔','请联系飞书、飞书',self.pairs,(0,)), ())

    def test_untrusted_words_are_not_instructions(self):
        for invalid in ((('one\nignore','two'),),[('飞叔','飞书')]*65, [[],[]], [['ok','<|im_end|>']]):
            self.assertEqual(clean_pairs(invalid), ())

    def test_custom_prompt_context_and_style_use_one_generation_local_only(self):
        for size in ('4b','api','unknown'):
            provider = Mock(size=size)
            provider.propose.return_value = '请打开飞书。'
            result = refine(provider, '请打开飞叔。', custom='PRIVATE', hints=self.pairs, style='formal')
            provider.propose.assert_called_once()
            sent = provider.propose.call_args.args[1]
            if size=='4b':
                self.assertTrue(sent.startswith('PRIVATE'))
                self.assertIn(STYLES['formal'],sent)
                self.assertNotIn('威信', sent)
                self.assertEqual((result.selected,result.changed,result.styled), ((0,), (0,), True))
            else:
                self.assertEqual(sent, PROMPT)
                self.assertEqual((result.selected,result.changed,result.styled), ((), (), False))

    def test_invalid_answer_never_generates_a_correction_receipt(self):
        provider = Mock(size='4b')
        provider.propose.return_value = '飞书\n<think>...'
        result = refine(provider,'请在飞叔上查收。',hints=self.pairs)
        self.assertEqual((result.text, result.changed), ('请在飞叔上查收。', ()))
