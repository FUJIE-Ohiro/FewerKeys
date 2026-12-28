"""Conservative, local timing hint for 16 kHz mono PCM16. Never edits audio or text."""

FRAME = 320  # 20 ms


def edge_risk(pcm):
    """Look for sustained sound right at an edge, not proof of missing words.

    Compare to quieter frames in this utterance. Reject isolated clicks, DC,
    low-level noise and stationary sound. No clipboard or follow-up audio.
    """
    if not isinstance(pcm, (bytes, bytearray)) or len(pcm) % 2 or len(pcm) < 20 * FRAME:
        return ''
    samples = memoryview(pcm).cast('h')

    def power(pos):
        frame = samples[pos:pos + FRAME:4]
        avg = sum(frame) / len(frame)
        return max(0., sum(x*x for x in frame) / len(frame) - avg*avg)

    # Sample up to 80 reference frames so cost stays bounded on long clips.
    count = len(samples) // FRAME
    ref = sorted(power(i * FRAME) for i in range(0, count, (count + 79) // 80))
    noise = ref[len(ref) // 10]
    high = ref[int(.85 * len(ref))]
    threshold = max(125**2, noise * 6, high * .025)

    def touching(pos, step):
        # Allow one quiet frame inside a syllable, but ignore isolated clicks.
        active = [power(pos + i * step) > threshold for i in range(4)]
        return sum(active) >= 3

    start = touching(0, FRAME)
    end = touching(len(samples) - FRAME, -FRAME)
    return 'both' if start and end else 'start' if start else 'end' if end else ''
