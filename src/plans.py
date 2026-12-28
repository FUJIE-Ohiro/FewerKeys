"""Windows first-run choices. No probes, downloads or persistent preferences."""

from vram_budget import Budget


_SPEECH = ('sense', '0.6b', '1.7b')
_EDITORS = ('raw', '4b', '7b', '14b', 'api')
_PRESETS = (
    ('standard', '0.6b', '4b'),
    ('eco', 'sense', '4b'),
    ('light', 'sense', 'raw'),
    ('enhanced', '1.7b', '4b'),
)
# Allow near-nominal memory readings on Windows. These are setup gates for
# the bundled CUDA engine, not measured peaks or guarantees of free memory.
_CAPACITY = {'4b': (11.5, 7.8), '7b': (11.5, 9.8), '14b': (23.5, 14.8)}
_STANDARD_RAM = 15.5
_DISK_RESERVE = 256 * 2**20  # same minimum slack as components.download
_MB = 1_000_000


def _bytes(n):
    if type(n) is not int or n < 0:
        raise ValueError('Expected a nonnegative integer download size')
    return n


def blocked(hw, speech, editor, download_bytes):
    """Return a stable UI reason or ''. GPU load never disables a choice."""
    if speech not in _SPEECH or editor not in _EDITORS:
        raise ValueError('Unknown LocalVoice model selection')
    _bytes(download_bytes)
    if editor in _CAPACITY:
        if not hw.get('cuda'):
            return 'cuda'
        ram, vram = _CAPACITY[editor]
        if speech == 'sense' and editor == '4b':
            vram = 5.8  # SenseVoice runs on the CPU
        elif speech == '1.7b':
            ram = max(ram, _STANDARD_RAM)
        if (hw.get('ram_gib') or 0) < ram or (hw.get('vram_gib') or 0) < vram:
            return 'memory'

    # Compare unrounded bytes. Cached assets require no new download space.
    # Unknown disk readings defer to the installer's live free-space check.
    free = hw.get('disk_free_gib')
    if download_bytes and free is not None and free * 2**30 < download_bytes + _DISK_RESERVE:
        return 'disk'
    return ''


def _recommend(hw, options):
    """Prefer Qwen 0.6B for conversation, then the CPU speech model.

    Never opt into a remote API or choose a
    larger model automatically simply because memory is available.
    """
    order = ('standard', 'eco') if (hw.get('ram_gib') or 0) >= _STANDARD_RAM else ('eco', 'standard')
    available = [plan for plan in order if options[plan]['allowed']]
    if not available:
        if options['light']['allowed']:
            if options['eco']['blocked'] == 'missing':
                return 'light', 'missing'
            if not hw.get('cuda'):
                return 'light', 'cpu'
            if options['eco']['blocked'] == 'memory':
                return 'light', 'memory'
        return 'light', 'disk'

    # Assume a cold editor and recognizer during setup. The runtime will
    # reassess free memory at dictation time.
    for plan in available:
        reserve = 1.25 if plan == 'standard' else 0
        if Budget.permits(hw.get('free_vram_gib'), '4b', speech_needed=reserve):
            if plan != available[0]:
                return plan, 'busy'
            return plan, 'disk' if options[order[0]]['blocked'] == 'disk' else plan
    # If even the CPU-only download cannot fit, retain a cached smart
    # combination that can run after competing GPU workloads exit.
    return ('light' if options['light']['allowed'] else available[0]), 'busy'


def describe(hw, speech_bytes, editor_bytes, unavailable=()):
    """Count each runtime once. A missing custom path cannot be auto-installed."""
    unavailable = frozenset(unavailable).intersection(_CAPACITY)
    pairs = {}
    for speech in _SPEECH:
        base = _bytes(speech_bytes[speech])
        for editor in _EDITORS:
            total = base + (_bytes(editor_bytes[editor]) if editor in _CAPACITY else 0)
            status = 'missing' if editor in unavailable else blocked(hw, speech, editor, total)
            pairs[speech, editor] = dict(speech=speech, editor=editor, mb=(total + _MB - 1) // _MB,
                                         allowed=not status, blocked=status)
    options = {key: dict(id=key, **pairs[speech, editor]) for key, speech, editor in _PRESETS}
    recommended, reason = _recommend(hw, options)
    return dict(recommended=recommended, reason=reason, items=list(options.values()),
                custom=list(pairs.values()))
