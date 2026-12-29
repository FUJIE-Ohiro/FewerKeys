import unittest

from components import CUDA, LLAMA_URL, WEIGHTS
from config import MODEL_REPOS
from download_sources import mirrors
from native_assets import ASR, LARGE, NATIVE


class SourceTests(unittest.TestCase):
    def test_current_editors_have_pinned_modelscope_weights(self):
        for key, (name, rev, sha, length) in WEIGHTS.items():
            with self.subTest(model=key):
                repo = MODEL_REPOS[key]
                filename = name + '-Q4_K_M.gguf'
                url = f'https://huggingface.co/{repo}/resolve/{rev}/{filename}'
                [alternate] = mirrors(url, sha, length)
                self.assertTrue(alternate.startswith(f'https://modelscope.cn/models/{repo}/resolve/'))
                self.assertRegex(alternate.split('/')[-2], '^[0-9a-f]{40}$')
                self.assertTrue(alternate.endswith('/' + filename))
                self.assertEqual([], mirrors(url, '0' * 64, length))
                self.assertEqual([], mirrors(url, sha, length - 1))
                self.assertEqual([], mirrors(url.replace(rev, 'main'), sha, length))
                self.assertEqual([], mirrors(url.replace('https:', 'http:'), sha, length))
                self.assertEqual([], mirrors(url + '?private=value', sha, length))
                self.assertEqual([], mirrors(url.replace('huggingface.co', 'example.com'), sha, length))

    def test_unverified_assets_do_not_switch_hosts(self):
        for source in (ASR, LARGE, NATIVE):
            self.assertEqual([], mirrors(*source))
        for name, sha, length in CUDA:
            self.assertEqual([], mirrors(LLAMA_URL + name, sha, length))
