"""Keep the native settings window attached to one private pair of pipes."""
import json
import os
import subprocess
import threading

import build_desktop
import config


_MAX_LINE = 1_048_576


def _invalid_constant(_):
    raise ValueError('Invalid JSON constant')


def _messages(pipe):
    """Ignore incomplete or malformed frames without logging their contents."""
    while line := pipe.readline(_MAX_LINE + 1):
        if not line.endswith(b'\n'):
            # Discard the rest of an oversized frame, not just its first chunk.
            while line and not line.endswith(b'\n'):
                line = pipe.readline(_MAX_LINE + 1)
            continue
        if len(line) > _MAX_LINE:
            continue
        try:
            message = json.loads(line.decode('utf-8-sig'), parse_constant=_invalid_constant)
        except (ValueError, RecursionError):
            continue
        finally:
            del line
        if isinstance(message, dict):
            yield message
        del message


class Desktop:
    def __init__(self, on_message):
        self._on_message = on_message
        self._process = None
        self._lock = threading.Lock()
        self._reader = threading.local()
        self.ready = threading.Event()

    def _current(self):
        # A slow callback may finish after the user has closed and reopened
        # the window. Never send that callback's response to the new process.
        return getattr(self._reader, 'source', self._process) is self._process

    def show(self):
        with self._lock:
            if not self._current():
                return
            if self._process is not None:
                if self._write({'op': 'show'}):
                    return
                self._stop()
            executable = build_desktop.ensure_built()
            env = {k: v for k, v in os.environ.items()
                   if not k.upper().startswith('LOCALVOICE_API_')}
            command = [str(executable)]
            if not config.MAC:
                command.append(str(config.ROOT / 'desktop' / 'Window.xaml'))
            child = subprocess.Popen(
                command,
                stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL,
                creationflags=getattr(subprocess, 'CREATE_NO_WINDOW', 0), env=env,
            )
            self._process = child
            threading.Thread(target=self._read, args=(child,), name='LocalVoice UI',
                             daemon=True).start()

    def _read(self, child):
        self._reader.source = child
        try:
            with child.stdout:
                for message in _messages(child.stdout):
                    with self._lock:
                        if child is not self._process:
                            return
                        if message.get('op') == 'ready':
                            self.ready.set()
                    # The callback can take time, send a response, or close the UI.
                    try:
                        self._on_message(message)
                    except Exception:
                        # Exceptions may include the user's input or API key.
                        continue
                    finally:
                        del message
        except (OSError, ValueError):
            pass
        finally:
            with self._lock:
                if child is self._process:
                    self._stop()

    def _write(self, message):
        child = self._process
        if child is None or child.poll() is not None or not isinstance(message, dict):
            return False
        try:
            data = json.dumps(message, ensure_ascii=False, allow_nan=False,
                              separators=(',', ':')).encode('utf-8') + b'\n'
            child.stdin.write(data)
            child.stdin.flush()
            return True
        except (OSError, TypeError, ValueError, RecursionError):
            return False

    def send(self, message):
        with self._lock:
            return self._current() and self._write(message)

    @property
    def pid(self):
        with self._lock:
            return self._process.pid if self._process else None

    def _stop(self):
        self.ready.clear()
        child, self._process = self._process, None
        if child is None:
            return
        try:
            child.stdin.close()  # The window shuts down on EOF.
        except (OSError, ValueError):
            pass
        try:
            child.wait(timeout=2)
        except subprocess.TimeoutExpired:
            if child.poll() is None:
                child.terminate()
            child.wait(timeout=2)

    def close(self):
        with self._lock:
            if self._current():
                self._stop()
