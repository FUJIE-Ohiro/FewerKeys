"""Pure plan selection tests. No hardware probes, downloads or profile access."""
import unittest

from plans import blocked, describe


class PlanTests(unittest.TestCase):
    def setUp(self):
        self.hw = dict(ram_gib=32, vram_gib=16, free_vram_gib=14, disk_free_gib=20, cuda=True)
        self.speech = {'sense': 275_000_001, '0.6b': 868_467_964, '1.7b': 2_203_475_132}
        self.edit = {'4b': 3_278_267_957, '7b': 5_464_060_789, '14b': 9_782_740_213}

    def describe(self, **overrides):
        return describe(dict(self.hw, **overrides), self.speech, self.edit)

    def choice(self, **overrides):
        result = self.describe(**overrides)
        return result['recommended'], result['reason']

    def test_initial_choice_and_all_custom_pairs_match_presets(self):
        result = self.describe()
        self.assertEqual(self.choice(), ('standard', 'standard'))
        self.assertEqual([row['id'] for row in result['items']],
                         ['standard', 'eco', 'light', 'enhanced'])
        self.assertEqual([row['mb'] for row in result['items']], [4147, 3554, 276, 5482])
        pairs = {(row['speech'], row['editor']): row for row in result['custom']}
        self.assertEqual(list(pairs), [(s, e) for s in self.speech
                                       for e in ('raw', '4b', '7b', '14b', 'api')])
        self.assertEqual(len(result['custom']), 15)
        for preset in result['items']:
            self.assertEqual(preset, dict(pairs[preset['speech'], preset['editor']], id=preset['id']))
        for (speech, edit), row in pairs.items():
            self.assertTrue(row['allowed'])
            self.assertEqual(row['blocked'], '')
            amount = self.speech[speech] + self.edit.get(edit, 0)
            self.assertEqual(row['mb'], -(-amount // 1_000_000))

    def test_remaining_bytes_round_up_only_once_after_summing(self):
        self.speech.update({'sense': 0, '0.6b': 999_999, '1.7b': 1_000_000})
        self.edit['4b'] = 1
        self.assertEqual([row['mb'] for row in self.describe()['items']], [1, 1, 0, 2])
        self.edit['4b'] = 0
        self.assertEqual([row['mb'] for row in self.describe()['items']], [1, 0, 0, 1])

    def test_cpu_never_selects_api_or_local_editor_even_with_large_shared_memory(self):
        for cuda in (None, False):
            result = self.describe(cuda=cuda, vram_gib=48, unified=True)
            self.assertEqual((result['recommended'], result['reason']), ('light', 'cpu'))
            for row in result['custom']:
                eligible = row['editor'] in ('api', 'raw')
                self.assertEqual(row['allowed'], eligible)
                self.assertEqual(row['blocked'], '' if eligible else 'cuda')

    def test_nominal_and_near_nominal_memory(self):
        self.assertEqual(self.choice(ram_gib=15.5, vram_gib=7.8, free_vram_gib=6.25),
                         ('standard', 'standard'))
        for ram, vram in ((12, 6), (12, 8), (11.5, 5.8), (32, 7.79)):
            self.assertEqual(self.choice(ram_gib=ram, vram_gib=vram, free_vram_gib=5.5),
                             ('eco', 'eco'))
        for ram, vram in ((11.49, 16), (32, 5.79), (None, 16), (32, None)):
            self.assertEqual(self.choice(ram_gib=ram, vram_gib=vram), ('light', 'memory'))

    def test_busy_device_downgrades_recommendation_only(self):
        for free, plan, reason in ((None, 'standard', 'standard'), (6.25, 'standard', 'standard'),
                                   (6.24, 'eco', 'busy'), (5, 'eco', 'busy'),
                                   (4.99, 'light', 'busy'), (0, 'light', 'busy')):
            with self.subTest(free=free):
                self.assertEqual(self.choice(free_vram_gib=free), (plan, reason))
                self.assertTrue(all(x['allowed'] for x in self.describe(free_vram_gib=free)['custom']))
        self.assertEqual(self.choice(), ('standard', 'standard'))

    def test_custom_editor_and_speech_limits(self):
        hw = dict(self.hw, ram_gib=12, vram_gib=6, free_vram_gib=1)
        self.assertEqual(blocked(hw, 'sense', '4b', 0), '')
        self.assertEqual(blocked(hw, '0.6b', '4b', 0), 'memory')
        hw.update(vram_gib=8)
        self.assertEqual(blocked(hw, '0.6b', '4b', 0), '')
        self.assertEqual(blocked(hw, '1.7b', '4b', 0), 'memory')
        self.assertEqual(blocked(hw, 'sense', '7b', 0), 'memory')
        hw.update(ram_gib=16, vram_gib=10)
        self.assertEqual(blocked(hw, '1.7b', '4b', 0), '')
        self.assertEqual(blocked(hw, '0.6b', '7b', 0), '')
        self.assertEqual(blocked(hw, '0.6b', '14b', 0), 'memory')
        hw.update(ram_gib=24, vram_gib=16)
        self.assertEqual(blocked(hw, '0.6b', '14b', 0), '')

    def test_minimum_disk_reserve_and_unknown_reading(self):
        hw = dict(self.hw, disk_free_gib=1.25)
        self.assertEqual(blocked(hw, 'sense', 'raw', 2**30), '')
        self.assertEqual(blocked(hw, 'sense', 'raw', 2**30+1), 'disk')
        hw.update(disk_free_gib=0)
        self.assertEqual(blocked(hw, '0.6b', '4b', 0), '')
        self.assertEqual(blocked(hw, '0.6b', 'api', 1), 'disk')
        self.assertEqual(self.choice(disk_free_gib=None), ('standard', 'standard'))

    def test_disk_recommendation_uses_only_missing_components(self):
        self.assertEqual(self.choice(disk_free_gib=3.8), ('eco', 'disk'))
        self.assertEqual(self.choice(disk_free_gib=1), ('light', 'disk'))
        result = self.describe(disk_free_gib=0)
        self.assertEqual((result['recommended'], result['reason']), ('light', 'disk'))
        self.assertTrue(all(row['blocked'] == 'disk' for row in result['items']))
        self.speech['0.6b'] = self.edit['4b'] = 0
        self.assertEqual(self.choice(disk_free_gib=0), ('standard', 'standard'))
        self.assertEqual(self.choice(disk_free_gib=0, free_vram_gib=1), ('standard', 'busy'))

    def test_missing_custom_weights_disable_only_that_editor(self):
        for editor in self.edit:
            with self.subTest(editor=editor):
                result = describe(self.hw, self.speech, self.edit, unavailable=(editor,))
                choice = ('light', 'missing') if editor == '4b' else ('standard', 'standard')
                self.assertEqual((result['recommended'], result['reason']), choice)
                for row in result['items'] + result['custom']:
                    self.assertEqual(row['allowed'], row['editor'] != editor)
                    self.assertEqual(row['blocked'], 'missing' if row['editor'] == editor else '')

    def test_unknown_keys_and_bad_download_sizes_are_not_free_installations(self):
        for speech, editor, amount in [('other', '4b', 0), ('sense', 'remote', 0),
                                        ('sense', 'raw', -1), ('sense', '4b', 1.25)]:
            with self.assertRaises(ValueError):
                blocked(self.hw, speech, editor, amount)
        self.edit['4b'] = -1
        with self.assertRaises(ValueError):
            self.describe()
