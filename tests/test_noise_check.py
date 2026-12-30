"""Deterministic, offline background check. Never opens a microphone."""
from array import array
import json
import math
import random
import unittest

from noise_check import analyze_noise


def tone(hz, peak, length=48000):
    return array('h', (round(peak*math.sin(math.tau*hz*i/16000))
                       for i in range(length))).tobytes()


def noise(peak):
    rng = random.Random(453)
    return array('h', (rng.randint(-peak, peak) for _ in range(48000))).tobytes()


class NoiseCheckTests(unittest.TestCase):
    def check(self, raw, kind, hz=0):
        result = analyze_noise(raw)
        self.assertEqual(set(result), {'kind', 'level', 'humHz'})
        self.assertEqual(result['kind'], kind)
        self.assertEqual(result['humHz'], hz)
        self.assertIs(type(result['level']), int)
        self.assertTrue(-96 <= result['level'] <= 0)
        self.assertEqual(json.loads(json.dumps(result)), result)
        return result['level']

    def test_dc_and_digital_silence_are_not_a_quiet_room(self):
        self.assertEqual(self.check(bytes(96000), 'silent'), -96)
        self.assertEqual(self.check((array('h', [1700])*48000).tobytes(), 'silent'), -96)
        self.check(noise(1), 'silent')
        self.check(noise(60), 'quiet')

    def test_nominal_tone_and_calibrated_levels(self):
        for hz in (49.5, 50, 51, 58, 60, 61):
            with self.subTest(hz=hz):
                level = self.check(tone(hz, 2000), 'hum', 50 if hz < 55 else 60)
                self.assertAlmostEqual(level, -27, delta=1)
        self.check(tone(100, 2000), 'loud')
        self.check(tone(137.3, 2000), 'loud')
        self.check(tone(55, 2000), 'loud')

    def test_weak_hum_does_not_recommend_filter(self):
        self.check(tone(50, 110), 'quiet')
        self.check(tone(60, 185), 'moderate')
        mixed = array('h', (a+b for a, b in zip(memoryview(tone(50, 200)).cast('h'),
                                                 memoryview(noise(1600)).cast('h'))))
        self.check(mixed.tobytes(), 'loud')

    def test_steady_hiss(self):
        self.check(noise(500), 'moderate')
        self.check(noise(2200), 'loud')

    def test_bursts_and_dynamic_input_request_retest(self):
        self.check(tone(50, 2000, 16000)+bytes(64000), 'unstable')
        self.check(tone(60, 1500, 32000)+tone(60, 250, 16000), 'unstable')
        raw = bytearray(noise(40))
        raw[32000:35200] = tone(580, 1800, 1600)
        self.check(raw, 'unstable')

    def test_clipping_overrides_hum(self):
        self.check(tone(50, 32767), 'clipping')
        raw = bytearray(noise(10))
        raw[:6] = array('h', [-32768, 32760, -32760]).tobytes()
        self.check(raw, 'clipping')

    def test_invalid_and_short_takes(self):
        for bad in (b'', bytes(79000), bytes(96001), bytes(113000), None, 96000):
            self.check(bad, 'unstable')
        for n in (40000, 56000):
            self.check(tone(60, 900, n), 'hum', 60)

    def test_takes_are_independent_and_read_only(self):
        pcm = bytearray(tone(50, 1100))
        original = bytes(pcm)
        self.check(pcm, 'hum', 50)
        self.check(noise(90), 'quiet')
        self.assertEqual(analyze_noise(original), analyze_noise(pcm))
        self.assertEqual(original, pcm)


if __name__ == '__main__':
    unittest.main()
