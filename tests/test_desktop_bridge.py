"""Exercise desktop process lifetime with in-memory messages and mock children."""
import io
import json
import os
import subprocess
import threading
import unittest
from concurrent.futures import ThreadPoolExecutor
from unittest.mock import Mock, patch

import config
from desktop_bridge import Desktop, _messages, _MAX_LINE


class Child:
    def __init__(self, stuck=False):
        read_fd, write_fd = os.pipe()
        self.stdout = os.fdopen(read_fd, 'rb')
        self.output = os.fdopen(write_fd, 'wb', buffering=0)
        self.stdin = io.BytesIO()
        self.status = None
        self.stuck = stuck
        self.terminate = Mock(side_effect=self.exit)

    def exit(self):
        self.status = 0
        self.output.close()

    def poll(self):
        return self.status

    def wait(self, timeout):
        if self.status is None and (self.stuck or not self.stdin.closed):
            raise subprocess.TimeoutExpired('test', timeout)
        self.exit()
        return self.status

    def received(self):
        return [json.loads(line) for line in self.stdin.getvalue().splitlines()]


class DesktopTests(unittest.TestCase):
    def setUp(self):
        self.build = self.enterContext(patch('desktop_bridge.build_desktop.ensure_built',
                                             return_value='test-window.exe'))
        self.launch = self.enterContext(patch('desktop_bridge.subprocess.Popen'))

    def desktop(self, *children, callback=None):
        self.launch.side_effect = children
        app = Desktop(callback or Mock())
        self.addCleanup(app.close)
        return app

    def test_first_launch_no_secrets_and_repeat_show(self):
        child = Child()
        app = self.desktop(child)
        self.assertFalse(app.send({'op': 'state'}))
        env = {'LOCALVOICE_API_KEY': 'dummy', 'LocalVoice_Api_Base': 'dummy',
               'LOCALVOICE_API_MODEL': 'dummy', 'SystemRoot': 'test'}
        with patch.dict(os.environ, env, clear=True):
            app.show()
            app.show()
        self.build.assert_called_once_with()
        self.launch.assert_called_once()
        args, kwargs = self.launch.call_args
        self.assertEqual(args[0], ['test-window.exe'] if config.MAC else ['test-window.exe', str(config.ROOT / 'desktop' / 'Window.xaml')])
        self.assertEqual(kwargs['creationflags'], getattr(subprocess, 'CREATE_NO_WINDOW', 0))
        self.assertEqual(kwargs['stderr'], subprocess.DEVNULL)
        self.assertFalse(any(k.upper().startswith('LOCALVOICE_API_') for k in kwargs['env']))
        self.assertEqual(child.received(), [{'op': 'show'}])
        app.close()
        app.close()
        self.assertFalse(app.send({'op': 'state'}))
        self.assertTrue(child.stdin.closed)
        child.terminate.assert_not_called()

    def test_bad_frames_dropped_and_next_valid_frame_preserved(self):
        malformed = (b'not-json\n[]\nnull\n{"x":NaN}\n{"x":"\xff"}\n'
                     + b'x' * (_MAX_LINE + 1) + b'{"not":"a new frame"}\n')
        stream = io.BytesIO(malformed + b'\xef\xbb\xbf{"op":"ready"}\r\n{"truncated":true}')
        self.assertEqual(list(_messages(stream)), [{'op': 'ready'}])

    def test_reader_allows_callback_send_and_continues_after_error(self):
        child = Child()
        done = threading.Event()
        received = []

        def callback(msg):
            received.append(msg)
            if msg['op'] == 'fail':
                raise ValueError('dummy')
            if app.send({'text': '中文\n📝'}):
                done.set()

        app = self.desktop(child, callback=callback)
        app.show()
        child.output.write('bad\n{"op":"fail"}\n{"op":"ready","text":"中文"}\n'.encode())
        self.assertTrue(done.wait(2))
        self.assertEqual(received, [{'op': 'fail'}, {'op': 'ready', 'text': '中文'}])
        self.assertIn('中文'.encode(), child.stdin.getvalue())
        self.assertEqual(child.received(), [{'text': '中文\n📝'}])

    def test_restart_does_not_forward_late_response(self):
        first, second = Child(), Child()
        started, resume, finished = threading.Event(), threading.Event(), threading.Event()
        results = []

        def callback(msg):
            started.set()
            resume.wait(3)
            results.append(app.send({'op': 'old-response'}))
            finished.set()

        app = self.desktop(first, second, callback=callback)
        app.show()
        first.output.write(b'{"op":"ready"}\n')
        self.assertTrue(started.wait(2))
        try:
            first.exit()
            app.show()
        finally:
            resume.set()
        self.assertTrue(finished.wait(2))
        self.assertEqual(results, [False])
        self.assertTrue(app.send({'op': 'new'}))
        self.assertEqual(second.received(), [{'op': 'new'}])
        second.terminate.assert_not_called()

    def test_parallel_show_and_send_launch_only_once(self):
        child = Child()
        app = self.desktop(child)
        with ThreadPoolExecutor(4) as pool:
            list(pool.map(lambda _: app.show(), range(4)))
            results = list(pool.map(lambda i: app.send({'index': i}), range(40)))
        self.launch.assert_called_once()
        self.assertTrue(all(results))
        self.assertEqual(child.received()[:3], [{'op': 'show'}] * 3)
        self.assertEqual(sorted(m['index'] for m in child.received()[3:]), list(range(40)))

    def test_disconnected_pipe_and_hung_child(self):
        child = Child(stuck=True)
        app = self.desktop(child)
        app.show()
        child.stdin.close()
        self.assertFalse(app.send({'op': 'unavailable'}))
        app.close()
        child.terminate.assert_called_once_with()
