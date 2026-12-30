"""In-memory background check for a deliberate three-second quiet-room sample.

Levels are device-relative RMS dBFS. They cannot measure room SPL, identify a
speaker or predict recognition accuracy. No file I/O, microphone or ASR calls.
"""
from math import log10
from statistics import median
import sys

from noise_reduction import _FRAME, _RATE, _downsample, _tone_power


def _level(power):
    if power <= 0:
        return -96
    return max(-96, min(0, round(10*log10(power / 32768**2))))


def _power(frame):
    # Remove DC offset (including a stuck capture device) from the meter.
    return max(0., sum(x*x for x in frame) / len(frame) - (sum(frame) / len(frame))**2)


def _stable_hum(frames, background):
    # A half-second probe distinguishes mains noise from nearby non-mains tones.
    # The individual 100 ms blocks cover whole cycles at 50 and 60 Hz.
    blocks = [_downsample(frame) for frame in frames]
    groups = [sum(blocks[i:i+5], []) for i in range(0, len(blocks)-4, 5)]
    signals = []
    for target in (50, 60):
        for hz in range(target-2, target+3):
            powers = [_tone_power(samples, hz) for samples in groups]
            signals.append((median(powers), target, powers))
    power, target, powers = max(signals, key=lambda x: x[0])
    if power < .22*background or _level(power) < -46:
        return 0
    if sum(p >= .2*power for p in powers) < len(groups)-1:
        return 0
    return target


def analyze_noise(pcm: bytes) -> dict:
    """Return only level, kind and nominal humHz. Incomplete takes need a retest."""
    def result(kind, level=-96, hz=0):
        return {'kind': kind, 'level': level, 'humHz': hz}

    if (not isinstance(pcm, (bytes, bytearray)) or sys.byteorder != 'little'
            or len(pcm) % 2 or not 5*_RATE <= len(pcm) <= 7*_RATE):
        return result('unstable')
    samples = memoryview(pcm).cast('h')
    power = _power(samples)
    level = _level(power)
    if sum(abs(x) >= 32760 for x in samples) >= 3:
        return result('clipping', level)
    if power < 2**2:
        return result('silent', level)

    frames = [samples[i:i+_FRAME] for i in range(0, len(samples)-_FRAME+1, _FRAME)]
    energy = sorted(map(_power, frames))
    low, high = energy[len(energy)//10], energy[9*len(energy)//10]
    floor = median(energy)
    # A moving talker, keyboard burst, mic change or auto-gain step is not
    # a stable noise floor. Do not turn it into a filter recommendation.
    if high > 4*max(low, 4) or energy[-1] > 16*max(floor, 4):
        return result('unstable', level)
    if level <= -50:
        return result('quiet', level)
    hz = _stable_hum(frames, floor)
    if hz:
        return result('hum', level, hz)
    return result('moderate' if level <= -35 else 'loud', level)
