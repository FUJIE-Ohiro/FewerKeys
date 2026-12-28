import io
from pathlib import Path
from tempfile import TemporaryDirectory
import tarfile
import threading
import unittest
from unittest.mock import Mock, patch

import native_assets as assets


class StandaloneAssetsTests(unittest.TestCase):
    def setUp(self):
        root = self.root = Path(self.enterContext(TemporaryDirectory())) / '用户 1'
        root.mkdir()
        self.enterContext(patch.multiple(assets, MODEL=root / 'model.gguf', RUNTIME=root / 'lib',
                                         CACHE=root, ASR=('https://example.invalid', '', 3),
                                         LARGE=('https://example.invalid/large.gguf', '', 5),
                                         PREFERENCE=root / 'speech.json'))
        self.enterContext(patch.object(assets.sense_voice, 'ready', return_value=False))
        self.archive = root / 'asr.tar.gz'

    def pack(self, name):
        with tarfile.open(self.archive, 'w:gz') as tar:
            item = tarfile.TarInfo(name)
            item.size = 3
            tar.addfile(item, io.BytesIO(b'abc'))

    def test_unpack_and_cached_offline_restart(self):
        self.pack(assets.BUNDLE + '/transcribe.dll')
        alias = self.root / 'alternate'
        alias.mkdir()
        assets.unpack(self.archive, alias / '..' / 'lib')
        assets.MODEL.write_bytes(b'abc')
        with patch.object(assets, 'download') as fetch:
            assets.prepare(Mock(), threading.Event())
        fetch.assert_not_called()

    def test_never_publish_partial_or_traversing_archives(self):
        for name in ('other/transcribe.dll', assets.BUNDLE + '/../test.dll',
                     assets.BUNDLE + '/ggml.dll'):
            self.pack(name)
            with self.assertRaises(RuntimeError):
                assets.unpack(self.archive, assets.RUNTIME)
            self.assertFalse(assets.RUNTIME.exists())
            self.assertFalse((self.root / 'test.dll').exists())

    def test_only_two_pinned_speech_downloads(self):
        self.pack(assets.BUNDLE + '/transcribe.dll')
        with patch.object(assets, 'download', return_value=self.archive) as fetch:
            assets.prepare(Mock(), threading.Event())
        self.assertEqual([c.args[:3] for c in fetch.call_args_list], [assets.NATIVE, assets.ASR])
        self.assertTrue((assets.RUNTIME / 'transcribe.dll').is_file())

    def test_old_offline_install_and_persisted_choices(self):
        assets.RUNTIME.mkdir()
        (assets.RUNTIME / 'transcribe.dll').touch()
        large = assets.weights('1.7b')[0]
        large.write_bytes(b'large')
        with patch.object(assets, 'download') as fetch:
            assets.prepare(Mock(), threading.Event())
            fetch.assert_not_called()
        self.assertEqual(assets.selected(), '1.7b')
        self.assertEqual(set(assets.speech_state('1.7b')['downloads']), {'0.6b', 'sense'})
        assets.MODEL.write_bytes(b'abc')
        self.assertEqual(assets.selected(), '0.6b')
        rec = Mock()
        self.assertFalse(assets.switch_speech(rec, '1.7b'))
        rec.switch.assert_called_once_with(large)
        self.assertEqual(assets.selected(), '1.7b')
        rec.switch.side_effect = RuntimeError('out of memory')
        with self.assertRaises(RuntimeError):
            assets.switch_speech(rec, '0.6b')
        self.assertEqual(assets.selected(), '1.7b')
        large.write_bytes(b'')
        self.assertEqual(assets.selected(), '0.6b')
        assets.PREFERENCE.write_text('broken')
        self.assertEqual(assets.selected(), '0.6b')

    def test_optional_install_is_explicit(self):
        assets.RUNTIME.mkdir()
        (assets.RUNTIME / 'transcribe.dll').touch()
        assets.MODEL.write_bytes(b'abc')
        with patch.object(assets, 'download') as fetch:
            with self.assertRaises(ValueError):
                assets.prepare(Mock(), threading.Event(), 'other')
            fetch.assert_not_called()
            assets.prepare(Mock(), threading.Event(), '1.7b')
            self.assertEqual(fetch.call_args.args[:3], assets.LARGE)
            self.assertEqual(fetch.call_count, 1)

    def test_sense_only_needs_no_qwen_runtime(self):
        with patch.object(assets.sense_voice, 'prepare') as setup, patch.object(assets, 'download') as net:
            cancel, report = threading.Event(), Mock()
            assets.prepare(report, cancel, 'sense')
            setup.assert_called_once_with(report, cancel)
            net.assert_not_called()
        assets.sense_voice.ready.return_value = True
        self.assertTrue(assets.ready())
        self.assertEqual(assets.selected(), 'sense')
        self.assertEqual(assets.speech_bytes('sense'), 0)
        self.assertFalse(assets.RUNTIME.exists())
        rec = Mock()
        assets.switch_speech(rec, 'sense')
        rec.switch.assert_called_once_with(assets.sense_voice.MODEL)
        self.assertEqual(assets.selected(), 'sense')

    def test_qwen_download_includes_shared_runtime_and_resumes_weights(self):
        self.assertEqual(assets.speech_bytes('0.6b'), 3 + assets.NATIVE[2])
        assets.MODEL.with_suffix('.gguf.part').write_bytes(b'ab')
        self.assertEqual(assets.speech_bytes('0.6b'), 1 + assets.NATIVE[2])
        assets.MODEL.write_bytes(b'abc')
        self.assertFalse(assets.installed('0.6b'))
        self.assertEqual(assets.speech_bytes('0.6b'), assets.NATIVE[2])
        assets.RUNTIME.mkdir()
        (assets.RUNTIME / 'transcribe.dll').touch()
        self.assertTrue(assets.installed('0.6b'))
        self.assertEqual(assets.speech_bytes('0.6b'), 0)
