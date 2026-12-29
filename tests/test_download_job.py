import hashlib
from pathlib import Path
from tempfile import TemporaryDirectory
import sys
import unittest
from unittest.mock import Mock, patch


@unittest.skipUnless(sys.platform == 'win32', 'Windows model import')
class ImportTests(unittest.TestCase):
    def setUp(self):
        import download_job as jobs
        self.jobs, self.token = jobs, jobs.Stop('auto')
        self.folder = Path(self.enterContext(TemporaryDirectory()))
        self.source = self.folder / 'user-file.gguf'
        self.target = self.folder / 'models' / 'trusted.gguf'
        self.data = b'GGUF' * 20
        self.source.write_bytes(self.data)
        self.enterContext(patch('download_job.import_catalog', return_value=[
            ('4b', self.target, hashlib.sha256(self.data).hexdigest(), len(self.data))]))

    def test_import_uses_pinned_target_and_keeps_original(self):
        self.jobs.import_weight(self.source, Mock(), self.token)
        self.assertEqual(self.target.read_bytes(), self.data)
        self.assertEqual(self.source.read_bytes(), self.data)
        self.target.write_bytes(b'other model')
        with self.assertRaises(FileExistsError):
            self.jobs.import_weight(self.source, Mock(), self.token)
        self.assertEqual(self.target.read_bytes(), b'other model')

    def test_mismatch_or_cancel_leaves_no_new_model(self):
        with self.assertRaises(ValueError):
            self.jobs.import_weight(self.source, Mock(), self.token, '1.7b')
        self.source.write_bytes(b'x' * len(self.data))
        with self.assertRaises(ValueError):
            self.jobs.import_weight(self.source, Mock(), self.token)
        self.token.set()
        with self.assertRaises(self.jobs.Cancelled):
            self.jobs.import_weight(self.source, Mock(), self.token)
        self.assertFalse(self.target.exists())
        self.assertFalse(list(self.folder.rglob('*.import')))
        self.assertTrue(self.source.exists())
