"""Synthetic-only regression tests for optional offline microphone hum filtering."""
from array import array
import math
import random
import unittest
from unittest.mock import patch

import noise_reduction as nr


def signal(hz=60, amplitude=3000, onset=0, end=2, voice=True):
    return array('h', (
        int((amplitude * math.sin(math.tau*hz*t) if onset <= t < end else 0) +
            (4500 * math.sin(math.tau*441*t) if voice and i//4800 % 2 else 0))
        for i in range(32000) for t in [i/16000]
    )).tobytes()


def tone_level(pcm, hz):
    data = memoryview(pcm).cast('h')
    step = math.tau*hz / 16000
    return 2 * math.hypot(sum(x*math.sin(i*step) for i, x in enumerate(data)),
                          sum(x*math.cos(i*step) for i, x in enumerate(data))) / len(data)


class HumTests(unittest.TestCase):
    def test_default_off_strict_opt_in(self):
        raw = signal()
        self.assertIs(nr.reduce_noise(raw), raw)
        with patch.object(nr, '_hum') as detect:
            for setting in (False, None, 'false', 'on', 1, []):
                self.assertIs(nr.reduce_noise(raw, enabled=setting), raw)
            detect.assert_not_called()

    def test_untouched_formats_and_short_clips(self):
        with patch.object(nr, '_hum') as detect:
            for raw in (None, b'', b'abc', bytes(31998), bytes(33001), bytes(32000*93), 'invalid'):
                self.assertIs(nr.reduce_noise(raw, True), raw)
            detect.assert_not_called()

    def test_bypass_uncertain_takes(self):
        rnd = random.Random(123)
        hiss = array('h', (rnd.randint(-2100, 2100) for _ in range(32000))).tobytes()
        speech = memoryview(signal(amplitude=0)).cast('h')
        broadband = array('h', (x+y for x, y in zip(memoryview(hiss).cast('h'), speech))).tobytes()
        for raw in (bytes(64000), array('h', [800])*32000, signal(amplitude=0), signal(amplitude=85),
                    signal(voice=False), signal(hz=100, onset=.9, end=1.1),
                    signal(hz=137.3), signal(hz=80), signal(hz=55), broadband):
            if isinstance(raw, array):
                raw = raw.tobytes()
            self.assertIs(nr.reduce_noise(raw, True), raw)

    def test_reduces_stable_tone_without_removing_other_frequency(self):
        for hz in (50, 60, 59.7):
            with self.subTest(hz=hz):
                raw = signal(hz)
                out = nr.reduce_noise(raw, enabled=True)
                self.assertEqual(len(out), len(raw))
                self.assertLess(tone_level(out, hz), tone_level(raw, hz)*.2)
                self.assertAlmostEqual(tone_level(out, 441), tone_level(raw, 441), delta=15)

    def test_preserves_original_and_never_wraps(self):
        raw = bytearray(signal(50, amplitude=1500))
        original = bytes(raw)
        out = nr.reduce_noise(raw, True)
        self.assertIsInstance(out, bytes)
        self.assertNotEqual(raw, out)
        self.assertEqual(bytes(raw), original)
        extreme = array('h', ([32767]*80+[-32768]*80)*200)
        result = memoryview(nr._notch(extreme, 100)).cast('h')
        self.assertEqual(len(result), len(extreme))
        self.assertLessEqual(max(result), 32767)
        self.assertGreaterEqual(min(result), -32768)

    def test_filter_failure_reuses_original(self):
        raw = signal()
        for method in ('_hum', '_notch'):
            with patch.object(nr, method, side_effect=ArithmeticError) as call:
                self.assertIs(nr.reduce_noise(raw, True), raw)
                call.assert_called_once()

    def test_state_is_not_shared_between_takes(self):
        raw = signal(60)
        first = nr.reduce_noise(raw, True)
        nr.reduce_noise(signal(50), True)
        self.assertEqual(first, nr.reduce_noise(raw, True))
        clean = signal(amplitude=0)
        self.assertIs(nr.reduce_noise(clean, True), clean)


if __name__ == '__main__':
    unittest.main()
