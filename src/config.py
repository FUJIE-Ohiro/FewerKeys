"""Read only explicit local preferences. API keys are never required."""
import os
import sys
import tomllib
from pathlib import Path

VERSION = 'p8.3-basic'
MODEL_ALIAS = 'localvoice-edit'
MODEL_REPOS = {
    '4b': 'unsloth/Qwen3-4B-Instruct-2507-GGUF',
    '7b': 'lmstudio-community/Qwen2.5-7B-Instruct-GGUF',
    '14b': 'lmstudio-community/Qwen3-14B-GGUF',
}
MAC = sys.platform == 'darwin'
FROZEN = getattr(sys, 'frozen', False)
ROOT = Path(__file__).resolve().parent
ASSETS = (ROOT if FROZEN else ROOT.parent) / 'assets'


def storage():
    if os.environ.get('LOCALVOICE_HOME'):
        return Path(os.environ['LOCALVOICE_HOME']).resolve()
    if MAC:
        return Path.home() / 'Library/Application Support/LocalVoice'
    if FROZEN:
        return Path(os.environ['LOCALAPPDATA']) / 'LocalVoice'
    return ROOT.parent


HOME = storage()
CONFIG = HOME / 'localvoice.toml'


def load_options(path=CONFIG):
    if not path.is_file():
        return {}
    data = tomllib.loads(path.read_text(encoding='utf-8-sig'))
    for name in ('words', 'abbreviations'):
        terms = data.get(name, [])
        if not isinstance(terms, list) or not all(isinstance(x, str) and x.strip() for x in terms):
            raise ValueError(f'{name} must be an array of non-empty strings')
    if not all(s.isascii() and s.isalpha() and 2 <= len(s) <= 16
               for s in data.get('abbreviations', [])):
        raise ValueError('abbreviations must be 2–16 ASCII letters')
    if data.get('memory', 'adaptive') not in ('adaptive', 'balanced', 'low'):
        raise ValueError('memory must be adaptive, balanced or low')
    for size in MODEL_REPOS:
        key = 'model_' + size
        if key in data and not isinstance(data[key], str):
            raise ValueError(f'{key} must be a GGUF path')
    return data


OPTIONS = load_options()
MEMORY = OPTIONS.get('memory', 'adaptive')
ABBREVIATIONS = tuple(OPTIONS.get('abbreviations', ()))
WORDS = list(dict.fromkeys(OPTIONS.get('words', []) + list(ABBREVIATIONS)))


def model_name(size):
    return MODEL_REPOS[size].rsplit('/', 1)[-1].removesuffix('-GGUF')


def model_path(size):
    custom = os.environ.get(f'LOCALVOICE_MODEL_{size.upper()}') or OPTIONS.get('model_' + size)
    if custom:
        return HOME / Path(custom).expanduser()
    filename = model_name(size) + '-Q4_K_M.gguf'
    existing = Path.home() / '.lmstudio/models' / MODEL_REPOS[size] / filename
    local = HOME / 'models' / filename
    return existing if existing.is_file() and not local.is_file() else local
