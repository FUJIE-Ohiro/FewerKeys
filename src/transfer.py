"""Resumable downloads for pinned components. Only status codes leave the transport."""
from contextlib import contextmanager
import ctypes
import errno
import hashlib
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import threading
import time

from download_sources import mirrors

_CURL = (str(Path(os.environ.get('SystemRoot', r'C:\Windows')) / 'System32' / 'curl.exe')
         if os.name == 'nt' else '/usr/bin/curl')
_DELAYS = (2, 5, 15, 30)
_RESERVE = 256 * 2**20
_thread = threading.local()


class Cancelled(Exception):
    pass


def _power(block):
    # Thread-scoped ES_CONTINUOUS and optionally ES_SYSTEM_REQUIRED. Do not
    # keep the display on, change power plans or interfere with manual sleep.
    if os.name == 'nt':
        ctypes.windll.kernel32.SetThreadExecutionState(0x80000001 if block else 0x80000000)


@contextmanager
def awake():
    """Keep this worker awake during downloads, verification and installation."""
    outer = getattr(_thread, 'active', False)
    if not outer:
        _power(True)
        _thread.active = True
    try:
        yield
    finally:
        if not outer:
            _thread.active = False
            _power(False)


def _paused(cancel):
    flag = getattr(cancel, 'paused', None)
    return flag is not None and flag.is_set() is True


def checkpoint(cancel, on_pause=None):
    """Call between chunks on a worker thread; cancellation also ends a pause."""
    if cancel.is_set():
        raise Cancelled()
    if not _paused(cancel):
        return
    active = getattr(_thread, 'active', False)
    if active:
        _power(False)
    try:
        notify = on_pause or getattr(cancel, 'on_pause', None)
        if notify:
            notify()
        while _paused(cancel):
            if cancel.wait(.15):
                raise Cancelled()
        if cancel.is_set():
            raise Cancelled()
    finally:
        if active:
            _power(True)


def verified(path, digest, size, cancel=None, on_pause=None):
    if not path.is_file() or (size and path.stat().st_size != size):
        return False
    actual = hashlib.sha256()
    with path.open('rb') as stream:
        while chunk := stream.read(4 * 2**20):
            if cancel is not None:
                checkpoint(cancel, on_pause)
            actual.update(chunk)
    return actual.hexdigest() == digest


def _length(path):
    try:
        return path.stat().st_size
    except FileNotFoundError:
        return 0


_REASONS = {
    'DNS': '无法解析下载服务器地址，请检查网络。',
    'CONNECT': '无法连接下载服务器，请检查网络。',
    'TIMEOUT': '连接超时或速度过慢，请检查网络后重试。',
    'TLS': '安全连接失败，请检查系统时间和网络。',
    'INTERRUPTED': '传输中断，请重试以继续下载。',
    'RANGE': '服务器不支持断点续传，请换源或重试。',
    'DISK': '磁盘空间不足，请先腾出空间。',
    'WRITE': '无法写入文件，请检查权限和文件占用情况。',
    'VERIFY': '文件校验失败，请重新下载。',
}


def _reason(exit_code, status):
    if exit_code in (33, 36) or status == 416:
        return 'RANGE'
    if status >= 400:
        return f'HTTP {status}'
    if exit_code in (5, 6):
        return 'DNS'
    if exit_code in (18, 52, 55, 56, 92):
        return 'INTERRUPTED'
    if exit_code in (35, 51, 58, 59, 60, 77, 82, 83, 90, 91):
        return 'TLS'
    return {7: 'CONNECT', 23: 'WRITE', 28: 'TIMEOUT', 63: 'VERIFY'}.get(
        exit_code, f'CURL {exit_code}')


class _Progress:
    def __init__(self, label, size, report, has_mirror):
        self.report = report
        self.label = label
        self.total = size
        self.has_mirror = has_mirror
        self.source = 'primary'
        self.retry = 0
        self.done = 0

    def send(self, phase, *, code='', wait=0, speed=0):
        total, done = self.total, self.done
        if hasattr(self.report, 'detail'):
            eta = (max(0, total - done) + speed - 1) // speed if total and speed else -1
            self.report.detail(dict(phase=phase, label=self.label, done=done, total=total,
                                    speed=speed, eta=eta, source=self.source, hasMirror=self.has_mirror,
                                    retry=self.retry, wait=wait, code=code))
            return
        if phase == 'downloading':
            self.report(f'正在下载{self.label}  ·  {done / 1e6:.0f} MB',
                        min(99, 100 * done // total) if total else -1)
        elif phase == 'verifying':
            self.report('正在校验' + self.label, -1)
        elif phase == 'waiting':
            self.report(f'{self.label} [{code}]  ·  {wait} 秒后重试', -1)
        elif phase == 'paused':
            self.report('已暂停下载' + self.label, -1)

    def paused(self):
        self.send('paused')

    def fail(self, code, message=None):
        self.send('error', code=code)
        reason = message or _REASONS.get(code, '请换源或稍后重试。')
        raise RuntimeError(f'{self.label}下载失败 [{code}] {reason}') from None


def _fetch(url, target, progress, cancel):
    """One curl process. Pausing terminates it, resuming starts at the saved byte."""
    offset = _length(target)
    progress.done = offset
    progress.send('downloading')
    if _paused(cancel) or cancel.is_set():
        return None
    command = [_CURL, '-q', '--fail', '--silent', '--location', '--globoff',
               '--proto', '=https', '--proto-redir', '=https', '--connect-timeout', '25',
               '--speed-limit', '256', '--speed-time', '90', '--write-out', '%{http_code}']
    if offset:
        command.extend(['--continue-at', '-'])
    if progress.total:
        command.extend(['--max-filesize', str(progress.total)])
    command.extend(['--output', str(target), '--url', url])
    env = {k: v for k, v in os.environ.items() if not k.upper().startswith('LOCALVOICE_API_')}
    start = time.monotonic()
    with subprocess.Popen(command, env=env, creationflags=getattr(subprocess, 'CREATE_NO_WINDOW', 0),
                          stdin=subprocess.DEVNULL, stdout=subprocess.PIPE,
                          stderr=subprocess.DEVNULL) as proc:
        try:
            while proc.poll() is None:
                if cancel.wait(.25):
                    raise Cancelled()
                if _paused(cancel):
                    return None
                progress.done = _length(target)
                elapsed = max(time.monotonic() - start, .01)
                progress.send('downloading', speed=int(max(0, progress.done - offset) / elapsed))
            raw = proc.stdout.read(3)
            status = int(raw) if len(raw) == 3 and raw.isdigit() else 0
        finally:
            if proc.poll() is None:
                proc.terminate()
    if proc.returncode or status >= 400:
        return _reason(proc.returncode, status)
    return ''


@contextmanager
def _destination(part, fresh, total):
    """Preserve the original prefix on Range refusal, even if the new file is corrupt."""
    if not fresh:
        yield part
        return
    with tempfile.TemporaryDirectory(dir=part.parent) as tmp:
        candidate = Path(tmp) / 'restart.part'
        try:
            yield candidate
        finally:
            # Keep the longer prefix on pause, cancellation or a second outage.
            length = _length(candidate)
            if _length(part) < length and (not total or length < total):
                candidate.replace(part)


def _publish(target, path, digest, progress, cancel, finished=False):
    """Publish a verified file, keep a partial, or discard a known-bad download."""
    progress.done = _length(target)
    if not progress.done or (progress.total and progress.done < progress.total):
        return 'partial'
    progress.send('verifying')
    if verified(target, digest, progress.total, cancel, progress.paused):
        checkpoint(cancel, progress.paused)
        target.rename(path)
        return 'ready'
    # For an archive without a known size, curl signals completion.
    if not progress.total and not finished:
        return 'partial'
    target.unlink()
    return 'corrupt'


def _run(sources, path, digest, progress, cancel):
    path.parent.mkdir(parents=True, exist_ok=True)
    part = path.with_name(path.name + '.part')
    total = progress.total
    checkpoint(cancel, progress.paused)
    if path.exists():
        progress.done = _length(path)
        progress.send('verifying')
        if not verified(path, digest, total, cancel, progress.paused):
            progress.fail('VERIFY', '现有文件校验失败，请移走后重试。')
        return
    # curl must never append through an alias to another local file.
    if part.is_symlink() or (part.exists() and (not part.is_file() or part.stat().st_nlink > 1)):
        progress.fail('WRITE')
    if _publish(part, path, digest, progress, cancel) == 'ready':
        return
    rejected = set()
    while True:
        checkpoint(cancel, progress.paused)
        progress.source, url = sources[progress.retry % len(sources)]
        progress.done = _length(part)
        fresh = progress.done and url in rejected
        needed = total if fresh else max(0, total - progress.done)
        if shutil.disk_usage(path.parent).free < needed + _RESERVE:
            progress.fail('DISK')
        with _destination(part, fresh, total) as target:
            code = _fetch(url, target, progress, cancel)
            result = _publish(target, path, digest, progress, cancel, finished=code == '')
            if result == 'ready':
                if fresh:
                    part.unlink(missing_ok=True)
                return
        progress.done = _length(part)
        if code is None:  # pause: retry with the same source, without spending a retry
            continue
        if result == 'corrupt':
            code = 'VERIFY'
        if code == 'WRITE' and shutil.disk_usage(path.parent).free < _RESERVE:
            code = 'DISK'
        if code == 'RANGE' and progress.done:
            rejected.add(url)
        code = code or 'INTERRUPTED'
        if code in ('WRITE', 'DISK') or progress.retry >= len(_DELAYS):
            progress.fail(code)
        if code in ('VERIFY', 'HTTP 401', 'HTTP 403', 'HTTP 404', 'HTTP 410', 'TLS'):
            if progress.retry >= len(sources) - 1:
                progress.fail(code)
        delay = _DELAYS[progress.retry]
        progress.retry += 1
        for left in range(delay, 0, -1):
            checkpoint(cancel, progress.paused)
            progress.send('waiting', code=code, wait=left)
            if cancel.wait(1):
                raise Cancelled()


def download(url, digest, size, path, label, report, cancel):
    """Retry transient failures and publish only size- and SHA-256-verified bytes."""
    alternatives = [('alternate', u) for u in mirrors(url, digest, size)
                    if u.startswith('https://') and u != url]
    primary = [('primary', url)]
    choice = getattr(cancel, 'source', 'auto')
    sources = {'primary': primary, 'alternate': alternatives or primary}.get(
        choice, primary + alternatives)
    progress = _Progress(label, size, report, bool(alternatives))
    progress.source = sources[0][0]
    with awake():
        try:
            _run(sources, path, digest, progress, cancel)
        except OSError as exc:
            progress.fail('DISK' if exc.errno == errno.ENOSPC else 'WRITE')
    progress.send('completed')
    return path
