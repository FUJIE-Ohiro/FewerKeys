"""Synthetic local snapshots. No model, network, NVIDIA driver or microphone needed."""
import subprocess
import unittest
from unittest.mock import patch

import hardware


class HardwareTests(unittest.TestCase):
    def test_multiple_cards_are_not_summed(self):
        output = ('Tiny GPU, 4096, 3000\n'
                  'A name with commas, not a card\n'
                  'Larger GPU, 16384, 14080\n')
        self.assertEqual(hardware._parse_smi(output), ('Larger GPU', 16, 13.75))

    def test_malformed_or_unavailable_readings(self):
        self.assertIsNone(hardware._parse_smi('No GPU found\nA, 0, 1\nB, [N/A], 100'))
        self.assertEqual(hardware._parse_smi('GPU, 10240, [N/A]'), ('GPU', 10, None))
        self.assertEqual(hardware._parse_smi('GPU, 10240, 12000'), ('GPU', 10, None))

    def test_offline_fallback_when_driver_times_out(self):
        with patch.object(hardware, 'MAC', False), \
             patch.object(hardware.Path, 'is_file', return_value=True), \
             patch.object(subprocess, 'run', side_effect=subprocess.TimeoutExpired('smi', 3)), \
             patch.object(hardware, '_display', return_value=('AMD Radeon', 16, None)), \
             patch.object(hardware, '_cpu', return_value='CPU'), \
             patch.object(hardware, '_ram_gib', return_value=32), \
             patch.object(hardware.shutil, 'disk_usage', side_effect=OSError):
            snapshot = hardware.detect_hardware()
        self.assertEqual(snapshot, {'cpu':'CPU', 'gpu':'AMD Radeon', 'ram_gib':32,
                                    'vram_gib':16, 'free_vram_gib':None,
                                    'disk_free_gib':None, 'cuda':False})


class Recommendations(unittest.TestCase):
    hw = dict(ram_gib=31.6, vram_gib=16, free_vram_gib=14, cuda=True)
    installed = {'4b': True, '7b': True, '14b': True}

    def suggest(self, **changes):
        return hardware.recommend({**self.hw, **changes}, self.installed)

    def test_typical_16g_gpu(self):
        result = self.suggest()
        self.assertEqual(result['suitable'], '4b')
        self.assertEqual(result['selected'], '4b')
        self.assertEqual(result['alternatives'], ['7b', '14b', 'raw'])

    def test_typical_8g_gpu(self):
        result = self.suggest(vram_gib=8, free_vram_gib=6, ram_gib=12)
        self.assertEqual(result['selected'], '4b')
        self.assertEqual(result['alternatives'], ['raw'])

    def test_larger_card_and_memory(self):
        self.assertEqual(self.suggest(vram_gib=24)['selected'], '4b')
        self.assertEqual(self.suggest(vram_gib=24, free_vram_gib=10)['selected'], '4b')
        self.assertEqual(self.suggest(vram_gib=24, ram_gib=16)['alternatives'], ['7b', 'raw'])

    def test_boundaries_and_unavailable_memory(self):
        for free, result in ((None, 'raw'), (3, 'raw'), (5.99, 'raw'), (6, '4b')):
            with self.subTest(free=free):
                self.assertEqual(self.suggest(free_vram_gib=free)['selected'], result)
        self.assertEqual(self.suggest(free_vram_gib=13)['alternatives'], ['7b', '14b', 'raw'])
        self.assertEqual(self.suggest(free_vram_gib=12.99)['alternatives'], ['7b', 'raw'])
        self.assertEqual(self.suggest(free_vram_gib=7.99)['alternatives'], ['raw'])

    def test_account_for_an_already_loaded_model(self):
        res = self.suggest(free_vram_gib=3, active_size='7b')
        self.assertEqual(res['selected'], '7b')
        self.assertEqual(res['alternatives'], ['raw'])

    def test_no_cuda_or_insufficient_memory(self):
        for options in (dict(cuda=False), dict(ram_gib=8), dict(vram_gib=6), dict(vram_gib=None)):
            with self.subTest(options=options):
                self.assertEqual(self.suggest(**options)['selected'], 'raw')
        self.assertEqual(hardware.recommend({}, {})['selected'], 'raw')

    def test_required_weights_must_be_available(self):
        result = hardware.recommend(self.hw, {})
        self.assertEqual((result['suitable'], result['selected']), ('4b', 'raw'))
        self.assertIn('4B', result['reason'])
        self.assertEqual(hardware.recommend(self.hw, {'7b':True, '14b':True})['selected'], '7b')
        self.assertEqual(hardware.recommend(self.hw, {'14b':True})['selected'], '14b')


class AppleMemory(unittest.TestCase):
    def test_unified_and_intel_paths(self):
        for ram, silicon, expected in [(8, True, 'raw'), (12, True, '4b'), (16, True, '4b'),
                                       (32, True, '4b'), (64, False, 'raw')]:
            result = hardware.recommend(dict(mac=True, unified=silicon, ram_gib=ram),
                                        {'4b': True, '7b': True, '14b': True})
            self.assertEqual(result['selected'], expected)
        result = hardware.recommend(dict(mac=True, unified=True, ram_gib=32), {})
        self.assertEqual((result['suitable'], result['selected']), ('4b', 'raw'))
