"""Optional narrow-band hum filter for completed 16 kHz mono PCM16 takes.

Runs once before local recognition, never on a microphone callback. No model,
external library, cross-take state or audio storage. This is deliberately not
a general speech enhancer. Only consider low-frequency mains hum near 50/60 Hz.
"""
from array import array
from math import cos, exp, pi
from statistics import median
import sys

_RATE = 16_000
_FRAME = 1_600  # 100 ms, 10 Hz spacing for the initial scan.
_MAX_FRAMES = 80
_MAINS = (50, 60)
_TOLERANCE_HZ = 2


def _power(frame):
    # Estimate level on every fourth sample. A DC offset is not evidence of hum.
    probe = frame[::4]
    return max(0., sum(x*x for x in probe) / len(probe) - (sum(probe) / len(probe))**2)


def _downsample(frame):
    # Average every eight samples before scanning the low band at 2 kHz.
    reduced = [sum(frame[i:i+8]) / 8 for i in range(0, _FRAME, 8)]
    dc = sum(reduced) / len(reduced)
    return [x - dc for x in reduced]


def _tone_power(block, hz):
    """Goertzel estimate of power in a single tone, in squared PCM units."""
    coeff = 2 * cos(2*pi*hz / (_RATE / 8))
    a = b = 0.
    for x in block:
        a, b = x + coeff*a - b, a
    return 2 * (a*a + b*b - coeff*a*b) / len(block)**2


def _hum(samples):
    count = len(samples) // _FRAME
    # Keep detection bounded on long recordings and include both endpoints.
    n = min(count, _MAX_FRAMES)
    starts = [(count-1)*i//(n-1)*_FRAME for i in range(n)]
    powers = sorted((_power(samples[i:i+_FRAME]), i) for i in starts)
    floor = powers[n//20][0]
    if floor < 110**2 or powers[17*n//20][0] < floor * 1.4:
        return None

    # Speech can create a narrow peak in one block. Require the same peak
    # across the quieter frames and also across the length of the take.
    count = max(3, min(6, n//8))
    quiet = [_downsample(samples[i:i+_FRAME]) for _, i in powers[:count]]

    def score(hz):
        return median(_tone_power(block, hz) for block in quiet)

    peak = max(_MAINS, key=score)
    if score(peak) < floor*.10:
        return None
    hz = max(range(peak-5, peak+6), key=score)
    # Broader filtering harmed speech recognition on the fan-noise control.
    if min(abs(hz-target) for target in _MAINS) > _TOLERANCE_HZ:
        return None
    power = score(hz)
    if power < floor*.22:
        return None
    probes = [starts[(n-1)*i//7] for i in range(8)]
    stable = sum(_tone_power(_downsample(samples[i:i+_FRAME]), hz) >= power*.20
                 for i in probes)
    return hz if stable >= 7 else None


def _notch(samples, hz):
    """One biquad notch, ~5 Hz bandwidth, preserving sample count and timing."""
    r = exp(-pi*5 / _RATE)
    pole = 2*r*cos(2*pi*hz / _RATE)
    rr = r*r
    z1 = z2 = 0.
    out = array('h', [0]) * len(samples)
    for i, x in enumerate(samples):
        scaled = r*x
        y = scaled + z1
        z1, z2 = z2 + pole*(y-x), scaled - rr*y
        out[i] = 32767 if y > 32767 else -32768 if y < -32768 else int(y)
    return out.tobytes()


def reduce_noise(pcm, enabled=False):
    """Return the original object when disabled, unsupported, uncertain or on error."""
    if (enabled is not True or sys.byteorder != 'little' or
            not isinstance(pcm, (bytes, bytearray)) or len(pcm) % 2 or
            not 2*_RATE <= len(pcm) <= 2*_RATE*92):
        return pcm
    try:
        samples = memoryview(pcm).cast('h')
        hz = _hum(samples)
        return pcm if hz is None else _notch(samples, hz)
    except Exception:
        # Failed enhancement must never make a usable take disappear.
        return pcm
