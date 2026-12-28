"""Offline tests for SenseVoice. No official weights or network access required."""
from array import array
import ctypes as c
import hashlib
import io
from pathlib import Path
import tarfile
from tempfile import TemporaryDirectory
import threading
import unittest
from unittest.mock import Mock, patch

import sense_voice as sv


def _spec(data):
    return hashlib.sha256(data).hexdigest(), len(data)


def _tar(members):
    out = io.BytesIO()
    with tarfile.open(mode='w:bz2', fileobj=out) as archive:
        for name, data in members:
            entry = tarfile.TarInfo(name)
            if data is None:
                entry.type, entry.linkname = tarfile.SYMTYPE, '../other'
                archive.addfile(entry)
            else:
                entry.size = len(data)
                archive.addfile(entry, io.BytesIO(data))
    return out.getvalue()


class Install(unittest.TestCase):
    def setUp(self):
        home = Path(self.enterContext(TemporaryDirectory())) / '测试 例'
        self.rt = _tar([('runtime/lib/cpu.dll', b'dll')])
        self.asr = _tar([('model/speech.onnx', b'model'), ('model/../outside', b'ignored')])
        self.cancel = threading.Event()
        self.enterContext(patch.multiple(
            sv, CACHE=home / 'cache', RUNTIME=home / 'rt', MODEL=home / 'asr/speech.onnx',
            _MODEL_FILES={'speech.onnx': _spec(b'model')}, _LIB_FILES={'cpu.dll': _spec(b'dll')},
            _MODEL_DIR='model', _LIB_DIR='runtime',
            NATIVE=('https://example.invalid/rt.tar.bz2', *_spec(self.rt)),
            ASR=('https://example.invalid/asr.tar.bz2', *_spec(self.asr))))
        sv.CACHE.mkdir(parents=True)
        self.proc = self.enterContext(patch('components.subprocess.Popen', side_effect=AssertionError))
        self.rt_file = sv._archive(sv.NATIVE)
        self.model_file = sv._archive(sv.ASR)

    def test_existing_archive_partial_download_and_resume(self):
        self.assertFalse(sv.ready())
        self.assertEqual(sv.missing_bytes(), len(self.asr) + len(self.rt))
        self.rt_file.write_bytes(self.rt)
        part = self.model_file.with_name(self.model_file.name + '.part')
        part.write_bytes(self.asr[:12])
        self.assertEqual(sv.missing_bytes(), len(self.asr) - 12)
        part.write_bytes(self.asr)
        self.assertEqual(sv.missing_bytes(), 0)
        sv.prepare(Mock(), self.cancel)
        self.assertTrue(sv.ready())
        self.assertEqual(sv.MODEL.read_bytes(), b'model')
        self.assertEqual(list(sv.MODEL.parent.iterdir()), [sv.MODEL])
        self.assertFalse((sv.MODEL.parent.parent / 'outside').exists())
        self.rt_file.unlink()
        self.model_file.unlink()
        self.assertEqual(sv.missing_bytes(), 0)
        sv.prepare(Mock(), self.cancel)
        self.proc.assert_not_called()

    def test_archive_corruption_keeps_verified_runtime_for_retry(self):
        self.rt_file.write_bytes(self.rt)
        self.model_file.write_bytes(b'x' * len(self.asr))
        with self.assertRaisesRegex(RuntimeError, '校验'):
            sv.prepare(Mock(), self.cancel)
        self.assertTrue(sv.RUNTIME.is_dir())
        self.assertFalse(sv.MODEL.parent.exists())
        self.rt_file.unlink()
        self.model_file.unlink()
        self.assertEqual(sv.missing_bytes(), len(self.asr))
        self.model_file.write_bytes(self.asr)
        sv.prepare(Mock(), self.cancel)
        self.assertTrue(sv.ready())
        sv.MODEL.write_bytes(b'other')
        with patch.object(sv, '_bind') as bind, self.assertRaisesRegex(RuntimeError, '校验'):
            sv.SenseVoice().load()
        bind.assert_not_called()
        with self.assertRaises(RuntimeError):
            sv.prepare(Mock(), self.cancel)
        self.assertEqual(sv.MODEL.read_bytes(), b'other')

    def test_missing_duplicate_and_unsafe_members_never_install(self):
        member = ('model/speech.onnx', b'model')
        for members in ([], [member, member], [(member[0], None)],
                        [(member[0], b'other')], [(member[0], b'larger')]):
            with self.subTest(members=members), self.assertRaises(RuntimeError):
                self.model_file.write_bytes(_tar(members))
                sv._unpack(self.model_file, 'model', sv.MODEL.parent, sv._MODEL_FILES, self.cancel)
            self.assertFalse(sv.MODEL.parent.exists())

    def test_cancellation_after_staging_model_leaves_no_incomplete_install(self):
        self.model_file.write_bytes(self.asr)
        # Check cancellation while reading an archive entry.
        cancel = Mock()
        cancel.is_set.side_effect = [False, True]
        with self.assertRaises(sv.Cancelled):
            sv._unpack(self.model_file, 'model', sv.MODEL.parent, sv._MODEL_FILES, cancel)
        self.assertEqual(list(sv.CACHE.parent.iterdir()), [sv.CACHE])
        self.cancel.set()
        with self.assertRaises(sv.Cancelled):
            sv.prepare(Mock(), self.cancel)


class Inference(unittest.TestCase):
    def setUp(self):
        self.lib = Mock()
        self.lib.SherpaOnnxCreateOfflineRecognizer.return_value = 101
        self.lib.SherpaOnnxCreateOfflineStream.return_value = 201
        self.lib.SherpaOnnxGetOfflineStreamResult.return_value = c.pointer(sv._Result('  完成 '.encode()))
        self.enterContext(patch.object(sv, '_complete', return_value=True))
        self.enterContext(patch.object(sv, 'MODEL', Path('模型 例/model.int8.onnx')))
        self.asr = sv.SenseVoice()
        self.asr.lib = self.lib
        self.addCleanup(self.asr.close)
        self.pcm = b'\x00\x80\xff\x7f' * 2000

    @unittest.skipUnless(c.sizeof(c.c_void_p) == 8, 'x64 only')
    def test_pinned_c_layout_and_versions(self):
        self.assertEqual(c.sizeof(sv._Config), 640)
        self.assertEqual(sv._Models.sense.offset, 152)
        with patch.object(sv.c, 'CDLL', return_value=self.lib):
            self.lib.SherpaOnnxGetVersionStr.return_value = b'2.0.3'
            with self.assertRaises(RuntimeError):
                sv._bind()
            self.lib.SherpaOnnxGetVersionStr.return_value = b'2.0.4'
            self.lib.SherpaOnnxGetOnnxruntimeVersionStr.return_value = b'1.28.2'
            self.assertIs(sv._bind(), self.lib)

    def test_cpu_paths_config_pcm_and_ownership(self):
        self.assertEqual(self.asr.transcribe(self.pcm), '完成')
        self.assertEqual(self.asr.backend, 'CPU')
        cfg = self.lib.SherpaOnnxCreateOfflineRecognizer.call_args.args[0]._obj
        self.assertEqual((cfg.rate, cfg.dim, cfg.models.provider, cfg.models.threads),
                         (16000, 80, b'cpu', 3))
        self.assertEqual(cfg.models.sense.model.decode(), str(sv.MODEL.resolve()))
        self.assertEqual(cfg.models.tokens.decode(), str(sv.MODEL.with_name('tokens.txt').resolve()))
        self.assertEqual((cfg.models.sense.language, cfg.models.sense.use_itn), (b'auto', 1))
        stream, rate, pcm, count = self.lib.SherpaOnnxAcceptWaveformOffline.call_args.args
        self.assertEqual((stream, rate, count, pcm[0], pcm[1]), (201, 16000, 4000, -1, 32767 / 32768))
        self.lib.SherpaOnnxDestroyOfflineRecognizerResult.assert_called_once()
        self.lib.SherpaOnnxDestroyOfflineStream.assert_called_once_with(201)
        self.asr.release_idle(self.asr.last_use + 29, 30)
        self.assertTrue(self.asr.session)
        self.asr.release_idle(self.asr.last_use + 30, 30)
        self.asr.close()
        self.assertFalse(self.asr.backend)
        self.lib.SherpaOnnxDestroyOfflineRecognizer.assert_called_once_with(101)

    def test_decode_failure_does_not_leak_or_return_previous_text(self):
        with self.assertRaises(ValueError):
            self.asr.transcribe(bytes(32000))
        self.lib.SherpaOnnxCreateOfflineRecognizer.assert_not_called()
        self.lib.SherpaOnnxGetOfflineStreamResult.return_value = None
        with self.assertRaises(RuntimeError):
            self.asr.transcribe(self.pcm)
        self.lib.SherpaOnnxDestroyOfflineStream.assert_called_once_with(201)
        self.lib.SherpaOnnxGetOfflineStreamResult.return_value = c.pointer(sv._Result(b'\xff'))
        with self.assertRaises(UnicodeError):
            self.asr.transcribe(self.pcm)
        self.lib.SherpaOnnxDestroyOfflineRecognizerResult.assert_called_once()
        self.assertEqual(self.lib.SherpaOnnxDestroyOfflineStream.call_count, 2)

    def test_long_recording_uses_gaps_and_covers_all_samples(self):
        audio = array('f', [0.5]) * (sv.RATE * 90)
        audio[23 * sv.RATE:24 * sv.RATE] = array('f', [0]) * sv.RATE
        spans = list(sv._segments(audio))
        self.assertTrue(23 * sv.RATE < spans[0][1] < 24 * sv.RATE)
        cursor = 0
        for start, end in spans:
            self.assertEqual(start, cursor)
            self.assertTrue(2 * sv.RATE <= end - start <= 30 * sv.RATE)
            cursor = end
        self.assertEqual(cursor, len(audio))
        self.assertEqual(sv._join(['one', 'two', '中文', '原文']), 'one two中文原文')
        with patch.object(self.asr, '_decode', side_effect=['keep this', '']):
            with self.assertRaises(ValueError):
                self.asr.transcribe(self.pcm * 125)
