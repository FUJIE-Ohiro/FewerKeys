"""B dictation: one full-utterance edit by the selected provider.

The model owns wording, corrections and layout. This module only enforces
the text transport contract.
"""
from dataclasses import dataclass
import re

from config import MODEL_REPOS
from local_context import MAX_BASE, STYLES, clean_pairs, compose, changes
from polish import SYSTEM, normalize


PROMPT = SYSTEM
MAX_INPUT = 1200
MAX_OUTPUT = 4096
# LF is allowed in the panel. Never feed control keys or hidden direction
# changes to another application, or show a model's unfinished reasoning.
INVALID = re.compile(r'[\x00-\x09\x0b-\x1f\x7f-\x9f\u200b\u200e\u200f\u202a-\u202e'
                     r'\u2066-\u2069\ufeff\ud800-\udfff]|</?think(?:\s|>)', re.I)


@dataclass(frozen=True)
class Result:
    text: str
    reason: str
    suggestion: str | None = None
    selected: tuple = ()
    changed: tuple = ()
    styled: bool = False


def _lines(text):
    return text.replace('\r\n', '\n').replace('\r', '\n').replace('\u2028', '\n').replace('\u2029', '\n')


def valid_prompt(value):
    return isinstance(value, str) and len(value) <= MAX_BASE and not INVALID.search(_lines(value)) and not re.search(r'<\|.*?\|>', value)


def refine(editor, raw, *, retry=False, custom='', hints=(), style='default'):
    if not editor.available:
        return Result(raw, 'transcription-only')
    if not raw.strip() or len(raw) > MAX_INPUT:
        return Result(raw, 'length')
    source = _lines(raw)
    if INVALID.search(source):
        return Result(raw, 'format')

    # Only apply user-configured abbreviation spellings. Never substitute a
    # rule's interpretation of the utterance or send an earlier candidate.
    message = '原话：' + normalize(source) + '\n成稿：'
    instruction = PROMPT
    pairs = selected = ()
    styled = False
    # Never send a local template, style or vocabulary to an API editor.
    if getattr(editor, 'size', None) in MODEL_REPOS:
        if valid_prompt(custom) and custom.strip():
            instruction = _lines(custom).strip()
        pairs = clean_pairs(hints)
        styled = isinstance(style,str) and style in STYLES and style != "default"
        instruction, selected = compose(instruction, source, pairs, style if styled else 'default')
    if retry:
        instruction += ' 请换一种简洁的表达。'
    proposed = editor.propose(message, instruction)
    if not isinstance(proposed, str) or not proposed.strip():
        return Result(raw, 'incomplete')
    proposed = _lines(proposed)
    if len(proposed) > MAX_OUTPUT or INVALID.search(proposed):
        return Result(raw, 'format')
    text = '\n'.join(line.rstrip() for line in proposed.strip().split('\n'))
    # A runaway completion can be an answer instead of an edit. Still make
    # it available for inspection. There is no word or similarity threshold.
    if len(text) > max(96, 3 * len(source)):
        return Result(raw, 'review', text)
    return Result(text, 'ok', None, selected, changes(source, text, pairs, selected), styled)
