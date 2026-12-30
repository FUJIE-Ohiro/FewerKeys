"""Render offline desktop states from generic inputs for manual review and CI."""
import json
from pathlib import Path
import subprocess
import sys
from unittest.mock import patch

ROOT = Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT / "src"))

import build_desktop
from native_app import NativeSession


def main():
    output = ROOT / 'runtime' / 'preview'
    hw = dict(cpu='Example CPU', ram_gib=32, gpu='NVIDIA GeForce RTX 3080 Laptop GPU',
              vram_gib=16, free_vram_gib=12, disk_free_gib=100, cuda=True)
    with patch('session.detect_hardware', return_value=hw), \
         patch('session.saved_model', return_value=None), \
         patch('session.offers', return_value={}), \
         patch('native_app.saved_model', return_value=None), \
         patch('native_app.selected', return_value='0.6b'), \
         patch('native_assets.installed', return_value=True), \
         patch('session.Editor.available', True):
        state = NativeSession().state()
    subprocess.run([build_desktop.ensure_built(), ROOT / 'src/desktop/Window.xaml', '--render', output],
                   input=json.dumps(state).encode('utf-8') + b'\n', check=True, timeout=85)
    for lang in ('zh', 'en', 'ja'):
        for panel in ('transfer', 'transfer-error', 'transfer-paused', 'main', 'models', 'settings',
                      'learning', 'history', 'library', 'noise', 'prompt'):
            if (output / f'{panel}-{lang}.png').stat().st_size < 500:
                raise ValueError('Missing transfer preview')
        for kind in ('loadingSpeech', 'loadingText', 'start', 'end', 'both'):
            if (output / f'hint-{kind}-{lang}.png').stat().st_size < 500:
                raise ValueError('Missing hint preview')
    for name in ('local.png', 'api.png', 'downloads.png', 'compact.png', 'result.png',
                 'comparison.png', 'suggestion.png', 'list.png', 'inline.png', 'paragraphs.png',
                 'cleared.png', 'feedback.png', 'countdown.png',
                 'settings-zh.png', 'settings-en.png', 'settings-ja.png'):
        path = output / name
        minimum = 500 if name == 'countdown.png' else 10000
        if path.stat().st_size < minimum:
            raise ValueError('Empty preview')
        print(path)


if __name__ == '__main__':
    main()
