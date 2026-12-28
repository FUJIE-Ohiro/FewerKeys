"""Opt-in text cleanup. Importing this module never loads API credentials."""
import json
import os
import re
from http.client import HTTPConnection, HTTPSConnection
from urllib.parse import urlsplit

from config import FROZEN, MAC
from polish import SYSTEM, clean_input, guard

TIMEOUT_SECONDS = 25
LOCAL_HOSTS = ('localhost', '127.0.0.1', '::1')
COMPLETIONS = '/chat/completions'


class ApiEditor:
    size = 'api'
    available = True
    process = None

    @classmethod
    def from_env(cls):
        return cls.from_values(
            os.getenv('LOCALVOICE_API_BASE', ''),
            os.getenv('LOCALVOICE_API_MODEL', ''),
            os.getenv('LOCALVOICE_API_KEY', ''),
        )

    @classmethod
    def from_values(cls, base: str, model: str, key: str):
        """Validate an explicit session without looking up credentials or contacting the host."""
        if not isinstance(base, str) or not base.strip():
            raise ValueError('请填写 API 地址。')
        base = base.strip(' ')
        if not re.fullmatch(r'[!-~]+', base) or '\\' in base:
            raise ValueError('API 地址无效，请检查空格或特殊字符。')
        if any(c in base for c in '?#;'):
            raise ValueError('请移除 API 地址中的参数和片段。')
        try:
            url = urlsplit(base)
            host = url.hostname
            port = url.port
        except ValueError:
            raise ValueError('请检查 API 主机名和端口。') from None
        if url.username is not None:
            raise ValueError('请移除地址中的账号信息，将密钥填入密钥栏。')
        if (not host or not re.fullmatch(r'[a-z0-9.:-]+', host) or port == 0
                or url.netloc.endswith(':')):
            raise ValueError('请填写完整的 API 地址，检查主机名和端口。')
        local = host in LOCAL_HOSTS
        if url.scheme != 'https' and not (local and url.scheme == 'http'):
            raise ValueError('远程 API 需要 HTTPS 地址，只有本机服务可以使用 HTTP。')
        if not isinstance(model, str) or not model.strip() or not model.isprintable():
            raise ValueError('请填写有效的 API 模型名称。')
        if not isinstance(key, str):
            raise ValueError('请检查 API 密钥。')
        key = key.strip(' ')
        if not local and not key:
            raise ValueError('请填写远程服务的 API 密钥。')
        if key and not re.fullmatch(r'[!-~]+', key):
            raise ValueError('请检查 API 密钥中是否包含空格或换行。')

        editor = cls()
        editor.host = host
        editor.is_local = local
        editor._port = port
        path = url.path.rstrip('/')
        editor._path = path if path.endswith(COMPLETIONS) else path + COMPLETIONS
        editor._secure = url.scheme == 'https'
        editor._model = model.strip()
        editor._key = key
        return editor

    def start(self):
        pass

    def close(self):
        self.available = False
        self._key = ''

    def _completion(self, raw, instruction=None):
        payload = {
            'model': self._model,
            'stream': False,
            'messages': [{'role': 'system', 'content': instruction or SYSTEM},
                         {'role': 'user', 'content': raw if instruction else clean_input(raw)}],
        }
        headers = {'Content-Type': 'application/json'}
        if self._key:
            headers['Authorization'] = 'Bearer ' + self._key
        # http.client performs one direct request, without redirects or proxy discovery.
        transport = HTTPSConnection if self._secure else HTTPConnection
        options = {}
        if self._secure and MAC and FROZEN:
            import ssl
            import certifi
            options['context'] = ssl.create_default_context(cafile=certifi.where())
        conn = transport(self.host, self._port, timeout=TIMEOUT_SECONDS, **options)
        try:
            conn.request('POST', self._path, json.dumps(payload).encode('utf-8'), headers)
            reply = conn.getresponse()
            if reply.status != 200:
                raise RuntimeError
            return json.loads(reply.read(1_048_576))['choices'][0]
        finally:
            conn.close()

    def polish(self, raw):
        text = self.propose(raw)
        if text is None:
            return raw, 'length' if not raw.strip() or len(raw) > 1200 else 'cutoff'
        return guard(raw, text)

    def propose(self, raw, instruction=None):
        """As with the local model, this is never ready to insert directly."""
        if not self.available:
            raise RuntimeError('API 会话已关闭。')
        # B checks the 1200-character transcript before adding prompt labels.
        limit = 1200 + (len('原话：\n成稿：') if instruction else 0)
        if not raw.strip() or len(raw) > limit:
            return None
        try:
            choice = self._completion(raw, instruction) if instruction else self._completion(raw)
            if choice['finish_reason'] == 'length':
                return None
            text = choice['message']['content']
            if choice['finish_reason'] != 'stop' or not isinstance(text, str) or not text.strip():
                raise ValueError
            return text
        except TimeoutError:
            raise RuntimeError('API 响应超时，请稍后重试。') from None
        except Exception:
            # Never surface provider bodies, URLs or transport exceptions.
            raise RuntimeError('API 润色失败，请检查服务配置或网络连接。') from None
