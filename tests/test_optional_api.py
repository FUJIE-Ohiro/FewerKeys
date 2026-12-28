"""No network, credentials, model runtime or microphone required."""
import json
import unittest
from unittest.mock import patch

from optional_api import ApiEditor, SYSTEM


class ApiEditorTests(unittest.TestCase):
    def setUp(self):
        self.env = {
            'LOCALVOICE_API_BASE': 'https://api.example.invalid/v1/',
            'LOCALVOICE_API_MODEL': 'test-model',
            'LOCALVOICE_API_KEY': 'dummy-value',
        }
        self.enterContext(patch('optional_api.os.getenv', side_effect=self.env.get))
        self.http = self.enterContext(patch('optional_api.HTTPConnection'))
        self.https = self.enterContext(patch('optional_api.HTTPSConnection'))
        self.conn = self.https.return_value
        self.reply = self.conn.getresponse.return_value
        self.reply.status = 200

    def respond(self, text, reason='stop'):
        self.reply.read.return_value = json.dumps(
            {'choices': [{'finish_reason': reason, 'message': {'content': text}}]}
        ).encode()

    def test_text_only_and_no_startup_request(self):
        editor = ApiEditor.from_env()
        self.assertEqual(editor.host, 'api.example.invalid')
        self.assertFalse(editor.is_local)
        editor.start()
        self.https.assert_not_called()
        self.respond('明天下午四点开会。')
        self.assertEqual(editor.polish('明天下午三点，不对，改成四点开会。'), ('明天下午四点开会。', 'ok'))
        method, path, data, headers = self.conn.request.call_args.args
        self.assertEqual((method, path), ('POST', '/v1/chat/completions'))
        self.assertEqual(headers['Authorization'], 'Bearer dummy-value')
        self.assertEqual(json.loads(data), {
            'model': 'test-model', 'stream': False,
            'messages': [{'role': 'system', 'content': SYSTEM},
                         {'role': 'user', 'content': '明天下午四点开会。'}],
        })
        self.conn.close.assert_called_once()
        self.http.assert_not_called()

    def test_ui_does_not_read_environment_or_send_startup_request(self):
        with patch('optional_api.os.getenv', side_effect=AssertionError):
            editor = ApiEditor.from_values(
                ' https://api.example.invalid:8443/v1/chat/completions/ ',
                ' model-a ', ' example-key ',
            )
            editor.start()
        self.http.assert_not_called()
        self.https.assert_not_called()
        self.respond('测试。')
        self.assertEqual(editor.polish('测试'), ('测试。', 'ok'))
        self.https.assert_called_once_with('api.example.invalid', 8443, timeout=25)
        _, path, data, headers = self.conn.request.call_args.args
        self.assertEqual(path, '/v1/chat/completions')
        self.assertEqual(json.loads(data)['model'], 'model-a')
        self.assertEqual(headers['Authorization'], 'Bearer example-key')

    def test_ui_missing_key_never_reuses_env_key(self):
        with self.assertRaisesRegex(ValueError, '密钥'):
            ApiEditor.from_values('https://api.example.invalid/v1', 'test-model', '')
        for base in ('http://localhost:1234/v1', 'http://[::1]:1234/v1'):
            with self.subTest(base=base):
                editor = ApiEditor.from_values(base, 'test-model', '')
                self.assertTrue(editor.is_local)
                self.http.return_value.getresponse.return_value = self.reply
                self.respond('原文。')
                editor.polish('原文')
                self.assertNotIn('Authorization', self.http.return_value.request.call_args.args[3])
        self.https.assert_not_called()

    def test_ui_error_messages_match_cli_without_input_details(self):
        for base, model, key in (
            ('https://example.invalid/v1;private-input', 'model', 'dummy-value'),
            ('https://[private-input', 'model', 'dummy-value'),
            ('https://host:private-input', 'model', 'dummy-value'),
            ('https://host', 'private-input\nmodel', 'dummy-value'),
            ('https://host', 'private-input', 'dummy-value\r\n'),
            ('https://host', 'private-input', '  '),
        ):
            with patch.dict(self.env, LOCALVOICE_API_BASE=base, LOCALVOICE_API_MODEL=model,
                            LOCALVOICE_API_KEY=key):
                with self.assertRaises(ValueError) as ui:
                    ApiEditor.from_values(base, model, key)
                with self.assertRaises(ValueError) as cli:
                    ApiEditor.from_env()
                self.assertEqual(str(ui.exception), str(cli.exception))
                self.assertNotIn('private-input', str(ui.exception))
                self.assertNotIn('dummy-value', str(ui.exception))
        self.http.assert_not_called()
        self.https.assert_not_called()

    def test_timeout_and_close(self):
        editor = ApiEditor.from_values('https://api.example.invalid', 'model', 'dummy-value')
        self.conn.request.side_effect = TimeoutError('dummy-value 原稿')
        with self.assertRaisesRegex(RuntimeError, '超时') as err:
            editor.polish('原稿')
        self.assertNotIn('dummy-value', str(err.exception))
        self.assertNotIn('原稿', str(err.exception))
        self.conn.close.assert_called_once()
        editor.close()
        self.assertFalse(editor.available)
        self.assertFalse(editor._key)
        with self.assertRaisesRegex(RuntimeError, '关闭'):
            editor.polish('原稿')
        self.conn.request.assert_called_once()

    def test_local_no_key(self):
        self.env['LOCALVOICE_API_BASE'] = 'http://127.0.0.1:12000'
        del self.env['LOCALVOICE_API_KEY']
        self.http.return_value.getresponse.return_value = self.reply
        self.respond('你好。')
        self.assertEqual(ApiEditor.from_env().polish('你好'), ('你好。', 'ok'))
        self.http.assert_called_once_with('127.0.0.1', 12000, timeout=25)
        args = self.http.return_value.request.call_args.args
        self.assertEqual(args[1], '/chat/completions')
        self.assertNotIn('Authorization', args[3])

    def test_invalid_or_missing_configuration(self):
        for base in ('', 'http://api.example.invalid', 'http://localhost.example.invalid',
                     'https://dummy-value@host', 'https://host/?dummy-value', 'https://host/#x',
                     'https://host:99999', 'https://host/\r\n', 'file:///offline'):
            with self.subTest(base=base), patch.dict(self.env, LOCALVOICE_API_BASE=base):
                with self.assertRaises(ValueError) as err:
                    ApiEditor.from_env()
                self.assertNotIn('dummy-value', str(err.exception))
        for name in self.env:
            with patch.dict(self.env, {name: ''}), self.assertRaises(ValueError):
                ApiEditor.from_env()
        self.https.assert_not_called()
        self.http.assert_not_called()

    def test_skip_and_guard(self):
        editor = ApiEditor.from_env()
        for text in ('  ', '字' * 1201):
            self.assertEqual(editor.polish(text), (text, 'length'))
        self.https.assert_not_called()
        self.respond('厚度 20 nm。')
        self.assertEqual(editor.polish('厚度 10 nm。'), ('厚度 10 nm。', 'number'))
        self.respond('残句', 'length')
        self.assertEqual(editor.polish('完整原文'), ('完整原文', 'cutoff'))

    def test_no_redirect_no_retry_no_provider_error_detail(self):
        editor = ApiEditor.from_env()
        self.reply.status = 307
        with self.assertRaises(RuntimeError):
            editor.polish('原稿')
        self.reply.read.assert_not_called()
        self.conn.request.assert_called_once()
        self.http.assert_not_called()
        self.reply.status = 200
        self.reply.read.return_value = b'{"error":"dummy-value"}'
        with self.assertRaises(RuntimeError):
            editor.polish('原稿')
        self.conn.request.side_effect = OSError('dummy-value 原稿')
        with self.assertRaises(RuntimeError) as err:
            editor.polish('原稿')
        self.assertNotIn('dummy-value', str(err.exception))
        self.assertNotIn('原稿', str(err.exception))
        self.assertEqual(self.conn.close.call_count, 3)
