"""Exercise the desktop protocol without starting a model, UI or network client."""
import json
from pathlib import Path
from tempfile import TemporaryDirectory
from threading import Lock
from types import SimpleNamespace
import unittest
from unittest.mock import Mock, patch

import session


class SessionTests(unittest.TestCase):
    api = dict(base='https://api.example.invalid/private-path', model='dummy-model',
               key='dummy-session-key')
    raw = '这是一段私人听写'

    def setUp(self):
        directory = self.enterContext(TemporaryDirectory())
        self.prefs = Path(directory) / 'desktop.json'
        self.enterContext(patch.object(session, 'PREFERENCES', self.prefs))
        self.enterContext(patch.object(session, 'MEMORY', 'adaptive'))
        self.hw = dict(ram_gib=32, vram_gib=16, free_vram_gib=14, cuda=True)
        self.enterContext(patch.object(session, 'detect_hardware', side_effect=self.hw.copy))
        self.models = {size: Mock(size=size, available=True, process=None, host='')
                       for size in ('4b', '7b', '14b')}
        self.enterContext(patch.object(session, 'Editor', side_effect=self.models.__getitem__))
        for transport in ('HTTPConnection', 'HTTPSConnection'):
            client = self.enterContext(patch('optional_api.' + transport))
            self.addCleanup(client.assert_not_called)
        self.server = SimpleNamespace(edit_lock=Lock(), activity=SimpleNamespace())
        self.frames = []
        self.settings = {
            'bindings': {'transcribe': {'current_binding': 'ctrl_right'},
                         'transcribe_with_post_process': {'current_binding': 'alt_right'}},
            'shortcut_activation': 'toggle', 'post_process_enabled': True,
        }
        self.app = session.Session(self.settings)

    def send(self, op, **fields):
        count = len(self.frames)
        self.app.handle(dict(op=op, **fields), self.server, self.frames.append, Mock())
        self.assertGreater(len(self.frames), count)
        return self.frames[-1]

    def test_first_launch_uses_recommendation_without_writing_preferences(self):
        state = self.send('ready')
        self.assertEqual(state['size'], '4b')
        self.assertEqual(state['defaultLocal'], state['advice']['selected'])
        self.assertEqual((state['rawKey'], state['editKey']), ('右 Ctrl', '右 Alt'))
        self.assertTrue(state['toggle'] and state['enabled'])
        self.hw['vram_gib'] = 24
        self.assertEqual(session.Session({}).current.size, '4b')
        self.assertFalse(self.prefs.exists())

    def test_local_choice_survives_restart_but_missing_weights_fall_back(self):
        state = self.send('local', size='14b')
        self.assertTrue(self.frames[-2]['busy'])
        self.assertFalse(state['busy'])
        self.assertEqual(state['size'], '14b')
        self.models['4b'].close.assert_called_once()
        self.models['14b'].start.assert_called_once()
        self.assertEqual(session.Session({}).current.size, '14b')
        self.models['14b'].available = False
        self.assertEqual(session.Session({}).current.size, '4b')
        self.models['4b'].available = False
        self.assertEqual(session.Session({}).current.size, '7b')
        self.models['7b'].available = False
        self.assertEqual(session.Session({}).current.size, 'raw')
        self.assertEqual(json.loads(self.prefs.read_text('utf-8')), {'local': '14b'})

    def test_raw_choice_preserves_text_and_never_warms_an_editor(self):
        self.send('local', size='raw')
        self.assertEqual(self.app.current.polish(self.raw), (self.raw, 'transcription-only'))
        self.assertEqual(session.Session({}).current.size, 'raw')
        for model in self.models.values():
            model.start.assert_not_called()
        self.assertEqual(json.loads(self.prefs.read_text('utf-8')), {'local': 'raw'})

    def test_corrupt_or_remote_preference_never_enables_api(self):
        for data in ('{', 'null', '[]', '{"local":"api"}', '{"local":"unknown"}'):
            with self.subTest(data=data):
                self.prefs.write_text(data, 'utf-8')
                self.assertEqual(session.Session({}).current.size, '4b')

    def test_prepare_and_cancel_never_switch_or_keep_a_key(self):
        prompt = self.send('prepare', **self.api)
        self.assertEqual(prompt, dict(op='confirmApi', host='api.example.invalid', local=False))
        pending = self.app.pending
        self.assertEqual(self.app.current.size, '4b')
        self.models['4b'].close.assert_not_called()
        self.assertEqual(self.send('cancel')['size'], '4b')
        self.assertIsNone(self.app.pending)
        self.assertFalse(pending._key)
        self.assertEqual(self.send('confirm')['size'], '4b')
        self.assertFalse(self.prefs.exists())

    def test_new_invalid_request_discards_previous_confirmation(self):
        self.send('prepare', **self.api)
        pending = self.app.pending
        state = self.send('prepare', **dict(self.api, base='http://api.example.invalid'))
        self.assertTrue(state['note'])
        self.assertNotIn(self.api['key'], state['note'])
        self.assertFalse(pending._key)
        self.assertEqual(self.send('confirm')['size'], '4b')

    def test_confirm_is_session_only_and_local_switch_clears_key(self):
        self.send('local', size='14b')
        self.send('prepare', **self.api)
        state = self.send('confirm')
        self.assertEqual((state['size'], state['host']), ('api', 'api.example.invalid'))
        self.assertIsNone(self.app.pending)
        self.assertEqual(session.Session({}).current.size, '14b')
        api = self.app.current
        reply = {'finish_reason': 'stop', 'message': {'content': self.raw + '。'}}
        with patch.object(api, '_completion', return_value=reply) as complete:
            self.assertEqual(api.polish(self.raw), (self.raw + '。', 'ok'))
            complete.assert_called_once_with(self.raw)
        self.send('ready')
        self.assertEqual(json.loads(self.prefs.read_text('utf-8')), {'local': '14b'})
        state = self.send('local', size='7b')
        self.assertEqual((state['size'], state['host']), ('7b', ''))
        self.assertFalse(api._key)
        self.assertFalse(api.available)
        self.assertEqual(json.loads(self.prefs.read_text('utf-8')), {'local': '7b'})
        frames = json.dumps(self.frames, ensure_ascii=False)
        for private in (self.api['key'], 'private-path', self.raw):
            self.assertNotIn(private, frames)

    def test_missing_local_model_fails_closed_when_leaving_api(self):
        self.send('prepare', **self.api)
        self.send('confirm')
        api = self.app.current
        self.models['7b'].available = False
        state = self.send('local', size='7b')
        self.assertEqual(state['size'], 'raw')
        self.assertTrue(state['note'])
        self.assertFalse(api._key)
        self.assertFalse(self.prefs.exists())

    def test_failed_warmup_does_not_save_broken_selection(self):
        self.send('local', size='raw')
        self.models['14b'].start.side_effect = RuntimeError('private-path')
        state = self.send('local', size='14b')
        self.assertEqual(state['size'], 'raw')
        self.assertTrue(state['note'])
        self.assertNotIn('private-path', state['note'])
        self.models['14b'].close.assert_called_once()
        self.assertEqual(json.loads(self.prefs.read_text('utf-8')), {'local': 'raw'})

    def test_read_only_profile_still_allows_switching(self):
        with patch.object(session, 'write_json', side_effect=PermissionError):
            state = self.send('local', size='14b')
        self.assertEqual(state['size'], '14b')
        self.assertTrue(state['note'])
        self.assertFalse(self.prefs.exists())

    def test_low_memory_mode_defers_startup(self):
        with patch.object(session, 'MEMORY', 'low'):
            self.assertEqual(self.send('local', size='14b')['size'], '14b')
        self.models['14b'].start.assert_not_called()

    def test_refresh_retains_loaded_model_when_its_own_vram_is_in_use(self):
        self.hw['free_vram_gib'] = 3
        self.app.current.process = Mock()
        self.app.current.process.poll.return_value = None
        self.assertEqual(self.send('refresh')['advice']['selected'], '4b')
        self.app.current.process.poll.return_value = 1
        self.assertEqual(self.send('refresh')['advice']['selected'], 'raw')
