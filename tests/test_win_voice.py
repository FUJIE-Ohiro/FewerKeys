"""Simulate Win32 message queues, audio buffers and focus without device I/O."""
import ctypes as c
from queue import Queue
import sys
import threading
import unittest
from unittest.mock import Mock, patch

import win_voice as voice


class FakeUI:
    def __init__(self):
        self.queues = {}
        self.keys = {}
        self.hook = None
        self.disabled = False
        self.held = set()
        self.conflict = None
        self.active, self.focus = 7, 8
        self.control = 'Edit'
        self.style = 0
        self.SendInput = Mock(side_effect=lambda n, events, size: n)

    def PeekMessageW(self, *args):
        self.queues.setdefault(threading.get_native_id(), Queue())
        return 0

    def SetWindowsHookExW(self, kind, fn, module, thread):
        if self.disabled or kind != 13 or thread:
            return None
        self.hook = fn
        return 42

    def UnhookWindowsHookEx(self, hook):
        if hook == 42:
            self.hook = None
        return 1

    def CallNextHookEx(self, *args):
        return 17

    def GetAsyncKeyState(self, key):
        return -32768 if key in self.held else 0

    def key(self, vk, up=False, at=50, injected=False):
        flags = (0x80 if up else 0) | (0x10 if injected else 0)
        event = voice._KeyEvent(vk, 0, flags, at, 0)
        result = self.hook(0, 0x101 if up else 0x100, c.addressof(event))
        if result != 17:
            raise AssertionError('Physical key was not passed through')
        (self.held.discard if up else self.held.add)(vk)

    def RegisterHotKey(self, hwnd, key, modifiers, vk):
        if vk == self.conflict or vk in self.keys or modifiers != 0x4000:
            return 0
        thread = threading.get_native_id()
        self.queues.setdefault(thread, Queue())
        self.keys[vk] = thread
        return 1

    def UnregisterHotKey(self, hwnd, key):
        if self.keys[key] == threading.get_native_id():
            del self.keys[key]

    def GetMessageW(self, msg, *args):
        command, key = self.queues[threading.get_native_id()].get(timeout=5)
        msg._obj.message = command
        msg._obj.wParam = key
        return int(command != 0x12)

    def PostThreadMessageW(self, thread, command, key, _):
        self.queues[thread].put((command, key))
        return 1

    def press(self, key):
        self.PostThreadMessageW(self.keys[key], 0x312, key, 0)

    def GetGUIThreadInfo(self, thread, gui):
        gui._obj.active = self.active
        gui._obj.focus = self.focus
        return 1

    def GetForegroundWindow(self):
        return self.active

    def GetWindowThreadProcessId(self, window, result):
        result._obj.value = 177
        return 1

    def GetClassNameW(self, hwnd, name, size):
        name.value = self.control if hwnd == self.focus else 'Window'
        return len(name.value)

    def GetWindowLongW(self, hwnd, index):
        return self.style


class FakeAudio:
    pcm = b'\x10\x00\x20\x00'

    def __init__(self):
        self.opened = False
        self.waveInPrepareHeader = Mock(return_value=0)
        self.waveInUnprepareHeader = Mock(return_value=0)
        self.waveInStart = Mock(return_value=0)
        self.waveInReset = Mock(return_value=0)

    def waveInOpen(self, device, mapper, fmt, *args):
        self.opened = True
        self.format = fmt._obj
        device._obj.value = 42
        return 0

    def waveInAddBuffer(self, device, hdr, size):
        self.hdr = hdr._obj
        return 0

    def waveInStop(self, device):
        c.memmove(self.hdr.data, self.pcm, len(self.pcm))
        self.hdr.recorded = len(self.pcm)
        return 0

    def waveInClose(self, device):
        self.opened = False
        return 0


class WindowsAudioTests(unittest.TestCase):
    def setUp(self):
        self.ui, self.mm = FakeUI(), FakeAudio()
        self.calls = Queue()
        self.enterContext(patch.object(voice, '_apis', return_value=(self.ui, self.mm)))
        self.io = voice.VoiceIO(self.calls.put)
        self.addCleanup(self.io.close)

    @unittest.skipUnless(sys.platform == 'win32' and c.sizeof(c.c_void_p) == 8, 'Win64 ABI')
    def test_struct_layouts(self):
        types = (voice._Format, voice._Header, voice._Gui, voice._Input, voice._KeyEvent)
        self.assertEqual([c.sizeof(t) for t in types], [18, 48, 72, 40, 24])

    def test_live_level_and_lossless_tail_across_buffer_wrap(self):
        self.assertIsNone(self.io.poll_level())
        self.io.begin()
        session = self.io.capture
        expected = bytearray()
        for i in range(session.COUNT * 2 + 3):
            self.assertIsNone(self.io.poll_level())
            buf = session.blocks[session.cursor]
            value = (i % 3) * 4200
            pcm = (value.to_bytes(2, 'little', signed=True) +
                   (-value).to_bytes(2, 'little', signed=True)) * (session.BLOCK // 4)
            c.memmove(buf.data, pcm, len(pcm))
            buf.recorded = len(pcm)
            buf.flags |= session.DONE
            expected.extend(pcm)
            level = self.io.poll_level()
            self.assertEqual(level == 0, value == 0)
            if i % 3 == 2:
                self.assertGreater(level, previous)
            previous = level
        self.assertEqual(self.io.finish(), bytes(expected) + self.mm.pcm)
        self.assertIsNone(self.io.poll_level())
        self.assertFalse(session.audio)

    def test_level_ignores_dc_and_tracks_real_signal(self):
        self.assertEqual(voice._amplitude(bytes(1280)), 0)
        self.assertEqual(voice._amplitude(bytes([0, 42])*640), 0)
        self.assertEqual(voice._amplitude(bytes([255,127,0,128])*320), 100)

    def test_registration_and_recording_lifecycle(self):
        self.io.start()
        self.assertFalse(self.mm.opened)
        self.assertFalse(self.ui.keys)
        for key, command in [(0xA5, 'edit'), (0xA3, 'raw')]:
            self.ui.key(key)
            self.assertTrue(self.calls.empty())
            self.ui.key(key, up=True, at=140)
            self.assertEqual(self.calls.get(timeout=1), command)
            self.io.begin()
            self.assertIn(0x1b, self.ui.keys)
            fmt = self.mm.format
            self.assertEqual((fmt.tag, fmt.channels, fmt.rate, fmt.bits), (1, 1, 16000, 16))
            self.assertEqual(self.io.finish(), self.mm.pcm)
            self.assertFalse(self.mm.opened)
            self.assertNotIn(0x1b, self.ui.keys)
        self.io.close()
        self.assertFalse(self.ui.keys)
        self.assertIsNone(self.ui.hook)

    def test_left_keys_holds_or_software_events_do_not_record(self):
        self.io.start()
        key = self.ui.key
        for vk in (0xA2, 0xA4, 0x77, 0x78):
            key(vk)
            key(vk, up=True)
        for vk in (0xA5, 0xA3):
            key(vk, up=True)
            key(vk, injected=True)
            key(vk, injected=True, up=True)
            key(vk)
            key(vk, at=690)
            key(vk, up=True, at=850)
            self.ui.held.add(vk)  # down before B started
            key(vk)
            key(vk, up=True)
        self.assertTrue(self.calls.empty())
        self.assertFalse(self.mm.opened)

    def test_chords_never_record_even_with_repeat_or_reversed_release(self):
        self.io.start()
        key = self.ui.key
        for a, b in ((0xA3, 0x43), (0xA3, 0x56), (0xA5, 9), (0xA3, 0xA5),
                     (0xA2, 0xA5), (0xA0, 0xA3), (0x5B, 0xA5), (0xA5, 0x1B)):
            for first, last in ((a, b), (b, a)):
                key(a)
                key(b)
                key(first, up=True)
                key(last)
                key(last, up=True)
                self.assertTrue(self.calls.empty(), (a, b, first))
        key(0xA3, at=0xFFFFFFF0)
        key(0xA3, up=True, at=25)
        self.assertEqual(self.calls.get_nowait(), 'raw')

    def test_tap_must_begin_and_end_while_enabled(self):
        self.io.hotkeys.enabled = Mock(side_effect=[False, True, False])
        self.io.start()
        for _ in range(2):
            self.ui.key(0xA3)
            self.ui.key(0xA3, up=True)
        self.assertTrue(self.calls.empty())

    def test_menu_mask_never_becomes_a_dictation_action(self):
        self.io.start()
        key = self.ui.key
        key(0xA5)
        key(0xE8, injected=True)
        key(0xE8, injected=True, up=True)
        key(0xA5, up=True)
        self.assertEqual(self.calls.get_nowait(), 'edit')
        self.assertTrue(self.calls.empty())

    def test_esc_discards_recording_and_insertion_target(self):
        self.io.start()
        self.io.begin()
        self.ui.press(0x1b)
        self.assertEqual(self.calls.get(timeout=1), 'cancel')
        self.io.cancel()
        self.assertNotIn(0x1b, self.ui.keys)
        self.assertFalse(self.mm.opened)
        self.assertEqual(self.mm.waveInUnprepareHeader.call_count, voice._Capture.COUNT)
        with self.assertRaises(RuntimeError):
            self.io.insert('取消')
        self.ui.SendInput.assert_not_called()

    def test_failed_shortcut_setup_releases_thread(self):
        self.ui.disabled = True
        with self.assertRaisesRegex(RuntimeError, '右 Alt'):
            self.io.start()
        self.assertFalse(self.ui.keys)
        self.assertIsNone(self.ui.hook)
        self.assertFalse(self.io.hotkeys.thread.is_alive())

    def test_expiry_releases_device_and_ignores_stale_timer(self):
        self.io.begin()
        first = self.io.capture
        self.io.finish()
        self.io.begin()
        self.io._expire(first)
        self.assertTrue(self.mm.opened)
        self.assertTrue(self.calls.empty())
        self.io._expire(self.io.capture)
        self.assertFalse(self.mm.opened)
        self.assertFalse(self.ui.keys)
        self.assertEqual(self.calls.get_nowait(), 'cancel')

    def test_cancel_conflict_prevents_recording(self):
        self.ui.conflict = 0x1b
        with self.assertRaisesRegex(RuntimeError, 'Esc'):
            self.io.begin()
        self.assertFalse(self.mm.opened)

    def test_start_failure_closes_device_and_allows_retry(self):
        self.mm.waveInStart.return_value = 1
        with self.assertRaisesRegex(RuntimeError, '麦克风'):
            self.io.begin()
        self.assertFalse(self.mm.opened)
        self.assertFalse(self.ui.keys)
        self.mm.waveInStart.return_value = 0
        self.io.begin()
        self.io.close()
        self.assertFalse(self.mm.opened)
        self.assertFalse(self.ui.keys)

    def test_empty_capture_is_not_insertable(self):
        self.mm.pcm = b''
        self.io.begin()
        with self.assertRaisesRegex(RuntimeError, '音频'):
            self.io.finish()
        self.assertFalse(self.mm.opened)
        self.assertFalse(self.ui.keys)
        with self.assertRaises(RuntimeError):
            self.io.insert('无音频')

    def test_focus_change_at_stop_or_insert_and_sensitive_controls(self):
        for changed in ('during', 'window', 'control', 'missing', 'password', 'readonly', 'terminal'):
            with self.subTest(changed=changed):
                self.ui.active, self.ui.focus = 7, 8
                self.ui.style = {'password': 0x20, 'readonly': 0x800}.get(changed, 0)
                self.ui.control = 'ConsoleWindowClass' if changed == 'terminal' else 'Edit'
                self.io.begin()
                if changed == 'during':
                    self.ui.focus = 99
                self.io.finish()
                if changed == 'window':
                    self.ui.active = 9
                self.ui.focus = {'missing': None, 'control': 9}.get(changed, 8)
                with self.assertRaisesRegex(RuntimeError, '焦点'):
                    self.io.insert('保护原窗口')
                self.ui.SendInput.assert_not_called()

    def test_short_focus_gap_recovers_only_the_same_original_control(self):
        self.io.paste_all = True
        self.io.begin()
        self.ui.focus = None
        def recover(_):
            self.ui.focus = 8
        with patch.object(voice.time, 'sleep', side_effect=recover) as nap:
            self.io.finish()
            self.ui.focus = None
            self.assertEqual(self.io.insert('保持原焦点'), 'paste')
            self.assertEqual(nap.call_count, 2)
        self.ui.SendInput.assert_not_called()

    def test_no_retry_for_unknown_start_or_a_different_target(self):
        for stage in ('start', 'switch', 'control', 'lost', 'reuse'):
            with self.subTest(stage=stage), patch.object(voice.time, 'sleep') as nap:
                self.ui.active, self.ui.focus = 7, None if stage == 'start' else 8
                self.io.begin()
                self.ui.active = 9 if stage == 'switch' else 7
                self.ui.focus = {'switch': None, 'control': 99, 'lost': None}.get(stage, 8)
                with patch.object(self.ui, 'GetWindowThreadProcessId',
                                  wraps=self.ui.GetWindowThreadProcessId) as owner:
                    if stage == 'reuse':
                        owner.return_value = 0
                    self.io.finish()
                self.ui.active, self.ui.focus = 7, 8
                with self.assertRaises(RuntimeError):
                    self.io.insert('不可转移到新位置')
                self.assertEqual(nap.call_count, 6 if stage == 'lost' else 0)
                self.ui.SendInput.assert_not_called()

    def test_focus_gap_allows_six_short_polls_only_for_original_handles(self):
        self.io.paste_all = True
        self.io.begin()
        self.ui.focus = None
        def recover(_):
            if nap.call_count == 6:
                self.ui.focus = 8
        with patch.object(voice.time, 'sleep', side_effect=recover) as nap:
            self.io.finish()
            self.assertEqual(nap.call_count, 6)
            self.assertEqual(self.io.insert('等待焦点恢复'), 'paste')
        self.ui.SendInput.assert_not_called()

    def test_failure_reason_tracks_stage_and_never_contains_text_or_handles(self):
        for stage in ('start', 'stop', 'focus', 'held', 'dispatch', 'partial', 'unsafe'):
            with self.subTest(stage=stage):
                self.ui.SendInput.reset_mock()
                self.ui.held.clear()
                self.ui.focus = None if stage == 'start' else 8
                self.io.begin()
                self.ui.focus = 9 if stage == 'stop' else 8
                self.io.finish()
                self.ui.focus = 9 if stage == 'focus' else 8
                if stage == 'held':
                    self.ui.held.add(1)
                self.ui.SendInput.side_effect = lambda *_: 1 if stage == 'partial' else 0
                with self.assertRaises(RuntimeError):
                    self.io.insert('   ' if stage == 'unsafe' else 'secret-123')
                self.assertEqual(self.io.delivery_problem, stage)
                self.assertEqual(self.ui.SendInput.call_count, int(stage in ('dispatch','partial')))

    def test_different_control_during_retry_is_a_permanent_veto(self):
        self.io.begin()
        self.ui.focus = None
        with patch.object(voice.time, 'sleep', side_effect=lambda _: setattr(self.ui, 'focus', 9)):
            self.io.finish()
        self.ui.focus = 8
        with self.assertRaises(RuntimeError):
            self.io.insert('不要重试')
        self.ui.SendInput.assert_not_called()

    def test_held_modifier_does_not_receive_typed_events(self):
        self.io.begin()
        self.io.finish()
        self.ui.held.add(voice._RIGHT_CTRL)
        with self.assertRaises(RuntimeError):
            self.io.insert('安静退出')
        self.ui.SendInput.assert_not_called()

    def test_typing_after_trigger_release_rechecks_the_same_control(self):
        for trigger in (voice._RIGHT_ALT, voice._RIGHT_CTRL, 0xA1):
            with self.subTest(key=trigger):
                self.io.begin()
                self.io.finish()
                self.ui.held.add(trigger)
                with patch.object(voice.time, 'sleep', side_effect=lambda _: self.ui.held.clear()) as nap:
                    self.io.insert('仅一次')
                nap.assert_called_once()
                self.ui.SendInput.assert_called_once()
                self.ui.SendInput.reset_mock()
        self.io.begin()
        self.io.finish()
        self.ui.held.add(voice._RIGHT_CTRL)
        def change(_):
            self.ui.held.clear()
            self.ui.focus = 123
        with patch.object(voice.time, 'sleep', side_effect=change):
            with self.assertRaisesRegex(RuntimeError, '焦点'):
                self.io.insert('不要转移')
        self.ui.SendInput.assert_not_called()

    def test_typing_rejects_mouse_selection_and_other_shortcuts_without_wait(self):
        for held in ({1}, {0x5b}, {0xA0}, {voice._RIGHT_CTRL, voice._RIGHT_ALT}):
            with self.subTest(held=held), patch.object(voice.time, 'sleep') as nap:
                self.io.begin()
                self.io.finish()
                self.ui.held = held
                with self.assertRaisesRegex(RuntimeError, '按键'):
                    self.io.insert('不要发出')
                nap.assert_not_called()
                self.ui.SendInput.assert_not_called()

    def test_bulk_delivery_across_apps_is_single_use(self):
        self.io.paste_all = True
        self.io.begin()
        self.io.finish()
        self.assertEqual(self.io.insert('中文 English 123。'), 'paste')
        self.ui.SendInput.assert_not_called()
        with self.assertRaises(RuntimeError):
            self.io.insert('duplicate')
        self.io.paste_all = False
        self.io.begin()
        self.io.finish()
        self.io.insert('fallback')
        self.ui.SendInput.assert_called_once()

    def test_wechat_delivers_once_by_paste_and_requires_stable_target(self):
        self.io.paste_all = True
        self.io.begin()
        self.io.finish()
        self.assertEqual(self.io.insert('一个 GitHub 的链接。'), 'paste')
        with self.assertRaises(RuntimeError):
            self.io.insert('重复')
        self.io.begin()
        self.io.finish()
        self.ui.focus = 99
        with self.assertRaises(RuntimeError):
            self.io.insert('不同窗口')
        self.ui.SendInput.assert_not_called()

    def test_unicode_pairs_without_control_keys_or_repeat(self):
        self.io.begin()
        self.io.finish()
        self.io.insert('A\r\n\t你\x1b好🎤\r\n')
        n, events, size = self.ui.SendInput.call_args.args
        self.assertEqual((n, size), (len(events), c.sizeof(voice._Input)))
        self.assertTrue(all(x.kind == 1 and x.event.key.vk == 0 for x in events))
        self.assertEqual([x.event.key.flags for x in events], [4, 6] * (n // 2))
        codes = [x.event.key.code for x in events]
        self.assertEqual(codes[::2], codes[1::2])
        self.assertEqual(codes[::2], list(memoryview('A 你 好🎤'.encode('utf-16-le')).cast('H')))
        with self.assertRaises(RuntimeError):
            self.io.insert('重复')
        self.ui.SendInput.assert_called_once()

    def test_partial_send_fails_without_retry(self):
        self.io.begin()
        self.io.finish()
        self.ui.SendInput.side_effect = lambda *args: 1
        with self.assertRaisesRegex(RuntimeError, '权限'):
            self.io.insert('输入')
        self.ui.SendInput.assert_called_once()

    def test_panel_target_is_distinguished_from_external_apps(self):
        self.io.begin()
        self.io.finish()
        self.assertTrue(self.io.target_is_panel(177))
        self.assertFalse(self.io.target_is_panel(178))
        with self.assertRaises(RuntimeError):
            self.io.target_is_panel(None)
        self.ui.SendInput.assert_not_called()
