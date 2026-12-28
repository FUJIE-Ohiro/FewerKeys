"""Local model lookup uses temporary profiles and tiny placeholder files."""
import os
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch

import config


class ModelPaths(unittest.TestCase):
    def setUp(self):
        self.profile = Path(self.enterContext(TemporaryDirectory()))
        self.enterContext(patch.object(Path, 'home', return_value=self.profile))
        self.enterContext(patch.multiple(config, HOME=self.profile / 'app', OPTIONS={}))
        self.enterContext(patch.dict(os.environ, {
            'LOCALVOICE_MODEL_' + size.upper(): '' for size in config.MODEL_REPOS}))

    def test_app_path_preferred_to_optional_model_library(self):
        names = {'4b': 'Qwen3-4B-Instruct-2507', '7b': 'Qwen2.5-7B-Instruct', '14b': 'Qwen3-14B'}
        for size, name in names.items():
            with self.subTest(size=size):
                local = config.HOME / 'models' / (name + '-Q4_K_M.gguf')
                self.assertEqual(config.model_path(size), local)
                owner = 'unsloth' if size == '4b' else 'lmstudio-community'
                library = self.profile / '.lmstudio/models' / owner / (name + '-GGUF') / local.name
                library.parent.mkdir(parents=True)
                library.touch()
                self.assertEqual(config.model_path(size), library)
                local.parent.mkdir(parents=True, exist_ok=True)
                local.touch()
                self.assertEqual(config.model_path(size), local)

    def test_custom_4b_path_and_environment_override(self):
        path = self.profile / 'localvoice.toml'
        path.write_text('model_4b = 123', encoding='utf-8')
        with self.assertRaisesRegex(ValueError, 'model_4b'):
            config.load_options(path)
        path.write_text('model_4b = "custom/model.gguf"', encoding='utf-8')
        with patch.object(config, 'OPTIONS', config.load_options(path)):
            self.assertEqual(config.model_path('4b'), config.HOME / 'custom/model.gguf')
            os.environ['LOCALVOICE_MODEL_4B'] = 'other.gguf'
            self.assertEqual(config.model_path('4b'), config.HOME / 'other.gguf')
