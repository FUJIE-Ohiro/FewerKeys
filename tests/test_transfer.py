"""Exercise the downloader with tiny, deterministic offline curl fixtures."""
import hashlib
import io
import os
from pathlib import Path
from tempfile import TemporaryDirectory
import threading
import unittest
from unittest.mock import call, Mock, patch

import transfer as tr

PRIMARY = 'https://example.invalid/path?private=token'
ALTERNATE = 'https://example.invalid/mirror'
DATA = bytes(range(256)) * 64
DIGEST = hashlib.sha256(DATA).hexdigest()


class _Curl:
    def __init__(self, code, status, running):
        self.returncode = code
        self.stdout = io.BytesIO(str(status).encode())
        self.running = running
        self.terminated = False

    def __enter__(self):
        return self

    def __exit__(self, *_):
        self.stdout.close()

    def poll(self):
        return None if self.running else self.returncode

    def terminate(self):
        self.terminated = True
        self.running = False


class Transfers(unittest.TestCase):
    def setUp(self):
        root = Path(self.enterContext(TemporaryDirectory()))
        self.path = root / '测试 model.gguf'
        self.part = self.path.with_name(self.path.name + '.part')
        self.sources = self.enterContext(patch.object(tr, 'mirrors', return_value=[]))
        self.power = self.enterContext(patch.object(tr, '_power'))
        self.proc = self.enterContext(patch.object(tr.subprocess, 'Popen', side_effect=self.fetch))
        self.enterContext(patch.object(tr, '_DELAYS', (1, 2)))
        self.enterContext(patch.dict(os.environ, LocalVoice_Api_Key='private-value'))
        self.steps, self.requests, self.frames = [], [], []
        self.stop = threading.Event()
        self.stop.paused = threading.Event()
        self.stop.wait = Mock(side_effect=lambda _: self.stop.is_set())
        self.report = Mock()
        self.report.detail.side_effect = self.frames.append

    def fetch(self, command, **kwargs):
        self.assertEqual(command[1], '-q')
        for flag in ('--proto', '--proto-redir'):
            self.assertEqual(command[command.index(flag) + 1], '=https')
        self.assertNotIn('LocalVoice_Api_Key', kwargs['env'])
        self.assertEqual(kwargs['stderr'], tr.subprocess.DEVNULL)
        target = Path(command[command.index('--output') + 1])
        offset = tr._length(target)
        self.assertEqual('--continue-at' in command, offset > 0)
        payload, code, status, *running = self.steps.pop(0)
        with target.open('ab') as stream:
            stream.write(payload)
        proc = _Curl(code, status, bool(running))
        self.requests.append((command[-1], offset, proc))
        return proc

    def download(self, size=len(DATA), report=None):
        return tr.download(PRIMARY, DIGEST, size, self.path, 'Model',
                           report or self.report, self.stop)

    def test_completed_part_installs_offline_and_existing_file_is_checked(self):
        self.part.write_bytes(DATA)
        self.download()
        self.assertEqual(self.path.read_bytes(), DATA)
        self.assertFalse(self.part.exists())
        self.download()
        self.path.write_bytes(b'local')
        with self.assertRaisesRegex(RuntimeError, '现有文件校验失败'):
            self.download()
        self.assertEqual(self.path.read_bytes(), b'local')
        self.proc.assert_not_called()

    def test_automatic_fallback_resumes_at_exact_offset(self):
        self.sources.return_value = ['http://unsafe.invalid/', ALTERNATE]
        self.steps = [(DATA[:913], 18, 200), (DATA[913:], 0, 206)]
        self.download()
        self.assertEqual(self.path.read_bytes(), DATA)
        self.assertEqual([(u, n) for u, n, _ in self.requests], [(PRIMARY, 0), (ALTERNATE, 913)])
        self.assertTrue(all(f['hasMirror'] for f in self.frames))
        wait = next(f for f in self.frames if f['phase'] == 'waiting')
        self.assertEqual((wait['done'], wait['code'], wait['wait']), (913, 'INTERRUPTED', 1))
        self.assertEqual(self.frames[-1]['source'], 'alternate')
        self.assertEqual(self.frames[-1]['phase'], 'completed')
        self.report.assert_not_called()
        self.assertEqual(self.power.call_args_list, [call(True), call(False)])

    def test_manual_selection_and_unavailable_alternate(self):
        self.stop.source = 'alternate'
        self.sources.return_value = [ALTERNATE]
        self.steps = [(b'', 22, 403), (DATA, 0, 200)]
        with self.assertRaisesRegex(RuntimeError, 'HTTP 403') as raised:
            self.download()
        self.assertNotIn('private', str(raised.exception) + repr(self.frames))
        self.assertEqual(self.frames[-1]['code'], 'HTTP 403')
        self.sources.return_value = []
        self.download()
        self.assertEqual([u for u, _, _ in self.requests], [ALTERNATE, PRIMARY])
        self.assertFalse(self.frames[-1]['hasMirror'])

    def test_transient_errors_back_off_and_stop(self):
        self.stop.source = 'primary'
        self.sources.return_value = [ALTERNATE]
        self.steps = [(DATA[:14], 28, 200), (b'', 6, '000'), (b'', 7, '000')]
        with self.assertRaisesRegex(RuntimeError, 'CONNECT'):
            self.download()
        self.assertEqual([u for u, _, _ in self.requests], [PRIMARY] * 3)
        self.assertEqual(self.part.read_bytes(), DATA[:14])
        self.assertEqual([(f['code'], f['wait']) for f in self.frames if f['phase'] == 'waiting'],
                         [('TIMEOUT', 1), ('DNS', 2), ('DNS', 1)])
        self.assertEqual(self.power.call_args_list, [call(True), call(False)])

    def test_range_rejection_falls_back_to_safe_full_download(self):
        self.part.write_bytes(DATA[:512])
        self.steps = [(b'', 33, 200), (DATA, 0, 200)]
        self.download()
        self.assertEqual(self.path.read_bytes(), DATA)
        self.assertFalse(self.part.exists())
        self.assertEqual([n for _, n, _ in self.requests], [512, 0])

    def test_range_refused_then_error_or_bad_digest_preserves_saved_prefix(self):
        for response in ((b'', 22, 403), (b'x' * len(DATA), 0, 200)):
            with self.subTest(code=response[1]):
                self.part.write_bytes(DATA[:512])
                self.steps = [(b'', 22, 416), response]
                with self.assertRaises(RuntimeError):
                    self.download()
                self.assertFalse(self.path.exists())
                self.assertEqual(self.part.read_bytes(), DATA[:512])
                self.assertEqual(list(self.part.parent.iterdir()), [self.part])

    def test_full_length_does_not_skip_digest(self):
        self.steps = [(b'x' * len(DATA), 0, 200)]
        with self.assertRaisesRegex(RuntimeError, 'VERIFY'):
            self.download()
        self.assertFalse(self.path.exists())
        self.assertFalse(self.part.exists())

    def test_short_success_and_unknown_length_are_both_resumable(self):
        self.steps = [(DATA[:570], 0, 200), (DATA[570:], 0, 206)]
        self.download()
        self.path.rename(self.part)
        self.part.write_bytes(DATA[:2048])
        self.steps = [(DATA[2048:], 0, 206)]
        legacy = []
        self.download(size=0, report=lambda message, percent: legacy.append((message, percent)))
        self.assertEqual([n for _, n, _ in self.requests], [0, 570, 2048])
        self.assertEqual(self.path.read_bytes(), DATA)
        self.assertTrue(any('下载' in text and pct == -1 for text, pct in legacy))

    def test_pause_releases_sleep_request_and_resumes_without_spending_retry(self):
        self.steps = [(DATA[:2048], 0, 200, 'running'), (DATA[2048:], 0, 206)]

        def pause_then_resume(frame):
            self.frames.append(frame)
            if frame['speed']:
                self.stop.paused.set()
            if frame['phase'] == 'paused':
                self.assertEqual(self.power.call_args, call(False))
                self.assertTrue(self.requests[0][2].terminated)
                self.stop.paused.clear()

        self.report.detail.side_effect = pause_then_resume
        self.download()
        self.assertEqual(self.power.call_args_list, [call(True), call(False), call(True), call(False)])
        measured = next(f for f in self.frames if f['speed'])
        self.assertEqual((measured['done'], measured['total']), (2048, len(DATA)))
        self.assertGreater(measured['eta'], 0)
        self.assertEqual(self.frames[-1]['retry'], 0)
        self.assertEqual([n for _, n, _ in self.requests], [0, 2048])
        self.assertEqual(self.path.read_bytes(), DATA)

    def test_cancel_terminates_only_this_child_and_keeps_partial(self):
        self.steps = [(DATA[:333], 0, 200, 'running')]
        self.report.detail.side_effect = lambda f: self.stop.set() if f['speed'] else None
        with self.assertRaises(tr.Cancelled):
            self.download()
        self.assertEqual(self.part.read_bytes(), DATA[:333])
        self.assertTrue(self.requests[0][2].terminated)
        self.assertEqual(self.power.call_args_list, [call(True), call(False)])

    def test_cancel_in_backoff_does_not_relaunch(self):
        self.steps = [(DATA[:16], 28, 200)]
        self.report.detail.side_effect = lambda f: self.stop.set() if f['wait'] else None
        with self.assertRaises(tr.Cancelled):
            self.download()
        self.assertEqual(self.proc.call_count, 1)
        self.assertEqual(self.part.read_bytes(), DATA[:16])

    def test_insufficient_space_preserves_part_without_request(self):
        self.part.write_bytes(DATA[:211])
        with patch.object(tr.shutil, 'disk_usage', return_value=Mock(free=0)):
            with self.assertRaisesRegex(RuntimeError, '磁盘空间不足'):
                self.download()
        self.proc.assert_not_called()
        self.assertEqual(self.part.read_bytes(), DATA[:211])

    def test_disk_full_and_network_errors_are_distinct(self):
        self.assertEqual(tr._reason(23, 200), 'WRITE')
        self.assertEqual(tr._reason(60, 0), 'TLS')
        self.assertEqual(tr._reason(22, 503), 'HTTP 503')
        self.assertEqual(tr._reason(99, 0), 'CURL 99')

    def test_cancel_during_verification_keeps_entire_part(self):
        self.part.write_bytes(DATA)
        self.report.detail.side_effect = lambda f: self.stop.set() if f['phase'] == 'verifying' else None
        with self.assertRaises(tr.Cancelled):
            self.download()
        self.assertEqual(self.part.read_bytes(), DATA)
        self.assertFalse(self.path.exists())
        self.proc.assert_not_called()
