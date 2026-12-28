"""Lightweight idle policy. Persist a tier score only, never dictation content."""
from dataclasses import dataclass
import json
import os
from pathlib import Path
import tempfile
import time


def write_json(path, value):
    path = Path(path)
    with tempfile.NamedTemporaryFile('w', encoding='utf-8', dir=path.parent,
                                     delete=False, suffix='.tmp') as tmp:
        try:
            json.dump(value, tmp, ensure_ascii=False, indent=2)
            tmp.flush()
            os.fsync(tmp.fileno())
        except Exception:
            tmp.close()
            Path(tmp.name).unlink(missing_ok=True)
            raise
    try:
        os.replace(tmp.name, path)
    finally:
        Path(tmp.name).unlink(missing_ok=True)


@dataclass
class Rhythm:
    score: int = 0
    last: float | None = None

    def touch(self, now):
        if self.last is not None:
            gap = now - self.last
            if gap < 0 or gap >= 1800:
                self.score = -2
            elif gap <= 180:
                self.score = min(4, max(0, self.score) + 1)
            elif gap > 900:
                self.score = max(-2, min(0, self.score) - 1)
            else:
                self.score += (self.score < 0) - (self.score > 0)
        self.last = now

    def minutes(self, mode):
        if mode == 'low':
            return 5
        if mode == 'balanced':
            return 15
        if self.score < 0:
            return 5
        if self.score >= 3:
            return 30
        return 15


class Activity:
    def __init__(self, directory, mode='adaptive'):
        self.mode = mode
        self.path = Path(directory) / 'localvoice-usage.json'
        self.recordings = Path(directory) / 'recordings'
        self.marker = self._stamp() if mode == 'adaptive' else None
        saved = {}
        if mode == 'adaptive':
            try:
                if 0 <= time.time() - self.path.stat().st_mtime < 86400:
                    saved = json.loads(self.path.read_text(encoding='utf-8'))
                    if not isinstance(saved, dict):
                        saved = {}
            except (OSError, ValueError):
                pass

        def restore(key):
            score = saved.get(key)
            return Rhythm(score if type(score) is int and -2 <= score <= 4 else 0)

        self.speech = restore('speech')
        self.editor = restore('editor')
        self.idle_since = time.monotonic()

    @property
    def speech_timeout(self):
        # Stock Handy has no 30-minute tier. It reads these settings at startup.
        return {5: 'min5', 15: 'min15', 30: 'hour1'}[self.speech.minutes(self.mode)]

    @property
    def editor_seconds(self):
        return self.editor.minutes(self.mode) * 60

    def _stamp(self):
        # Handy updates the directory even if it immediately cleans up the WAV.
        # No listing, no file names, no audio, no clipboard and no global key hooks.
        try:
            return self.recordings.stat().st_mtime_ns
        except OSError:
            return None

    def _save(self):
        if self.mode == 'adaptive':
            try:
                write_json(self.path, {'speech': self.speech.score, 'editor': self.editor.score})
            except OSError:
                pass  # A read-only profile must not interrupt dictation.

    def poll_speech(self, now):
        if self.mode != 'adaptive':
            return
        stamp = self._stamp()
        if stamp is not None and self.marker != stamp:
            self.marker = stamp
            # Coalesce the create/delete pair for a single utterance.
            if self.speech.last is None or now - self.speech.last >= 10:
                self.speech.touch(now)
                self._save()

    def edited(self, now):
        self.editor.touch(now)
        self.idle_since = now
        self._save()

    def recognized(self, now):
        """Native ASR provides an exact completion event with no audio file."""
        self.speech.touch(now)
        self._save()

    def expired(self, now):
        return now - self.idle_since >= self.editor_seconds

    def watch(self, lock, editor, stopped, interval=5):
        while not stopped.wait(interval):
            # Never release the model mid-request, including cold load and warm-up.
            if not lock.acquire(blocking=False):
                continue
            try:
                now = time.monotonic()
                self.poll_speech(now)
                if editor.process is not None and self.expired(now):
                    editor.close()
            finally:
                lock.release()
