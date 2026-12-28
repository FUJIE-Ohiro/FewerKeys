"""Local editor transport and validation for the optional compatibility API."""
from http.client import HTTPConnection
import difflib
import json
import os
import re
import secrets
import socket
import subprocess
import time
import unicodedata

from repairs import EXPLICIT, MARK, QUOTE, repair
from config import ASSETS, ABBREVIATIONS, HOME, MAC, MODEL_ALIAS, MODEL_REPOS, model_path

LLAMA = HOME / 'runtime/llama' / ('llama-server' if MAC else 'llama-server.exe')
MODELS = {size: model_path(size) for size in MODEL_REPOS}
SYSTEM = (ASSETS / 'basic.txt').read_text(encoding='utf-8').strip()


# Only collapse unambiguous spelling of the configured abbreviations.
def normalize(text):
    for term in ABBREVIATIONS:
        text = re.sub(r'(?<![a-zA-Z0-9])' + r'[ \t]*'.join(term) + r'(?![a-zA-Z0-9])',
                      term, text, flags=re.I)
    return text.strip()


NUMBERS = re.compile(r'[-+−]?\d+(?:[.,:/]\d+)*(?:[eE][+-]?\d+)?(?:%|‰)?')
TECH = re.compile(r'(?<![a-zA-Z0-9_])(?:[a-zA-Z_][a-zA-Z0-9_]*\.[a-zA-Z][a-zA-Z0-9_]*|[a-zA-Z][a-zA-Z0-9]*_[a-zA-Z0-9_]+|[A-Z][A-Z0-9_]{1,}|[a-zA-Z]+[0-9_][a-zA-Z0-9_]*|[a-zA-Z]*[a-z][A-Z][a-zA-Z]*)(?![a-zA-Z0-9_])')
NEGATIVE = re.compile(r'不|没|无|别|勿|禁止|未|ない|ません|\b(?:no|not|never|without)\b|n[’\x27]t\b', re.I)
CJK_UNITS = re.compile(r'摄氏度|毫秒|分钟|小时|毫升|厘米|毫米|微米|纳米|千克|毫克|毫安|毫伏|毫瓦|赫兹|℃|°C|μ[mAs]|µ[mAs]|(?<![a-zA-Z])(?:nm|mm|cm|mA|mV|mW|MHz|GHz|Hz|kHz|ms|mg|kg|mL|eV|meV|K|V|T)(?![a-zA-Z])')
CN_VALUES = re.compile(r'[零〇一二三四五六七八九十百千万两点]+(?=点|摄氏度|毫秒|分钟|小时|毫米|厘米|微米|纳米|毫升|伏|安培|度|赫兹|克)')
EMPHASIS = re.compile(r'(真的|非常|特别|一定|千万|很|太|好|再三|快|不要|慢慢|反复)\1+')
POLITE = re.compile(r'请(?:问)?|麻烦|劳驾')
RESTART = re.compile(r'([\u4e00-\u9fffA-Za-z][\u4e00-\u9fffA-Za-z ]{0,15})[，,][ \t]*(?=\1)')


def clean_input(raw):
    return repair(normalize(raw))


def _without_restart(source):
    # Only accept a literal restart with a pause and a continuation. No edits to
    # quoted words, alternatives, numbers or repeated emphatic/negative words.
    def remove(m):
        term = m[1].strip()
        if term in ('不', '没', '别', '不要', '好', '真的', '非常', '很', '快', '对', '是'):
            return m[0]
        if term not in ('我', '你', '他', '请', '会', '把', '要') and len(term) < 2:
            return m[0]
        end = m.end() + len(m[1])
        if not source[end:].lstrip()[:1].isalnum():
            return m[0]
        return ''
    return RESTART.sub(remove, source)


def preserve_wording(raw):
    if (QUOTE.search(raw) or EXPLICIT.search(raw) or MARK.search(raw) or EMPHASIS.search(raw)
            or re.search(r'[\u3040-\u30ff]|嗯|呃|那个|就是说|([\u4e00-\u9fff]{1,4})\1', raw)):
        return False
    if _without_restart(raw) != raw:
        return True
    if (re.search(r'请问|如果|假如|只要|要是|您好|你好|抱歉|不好意思|吗|呢$|几点|能否|可否|能不能|哪[里儿]|怎么|为什么|多少', raw)
            and not re.search(r'[。！？!?，,；;\n]', raw)):
        return True
    return False


def guard(raw, edited):
    """A conservative fallback, not a general semantic equivalence test."""
    source = clean_input(raw)
    changed = normalize(edited)
    if not changed or '<think' in changed or '\n' in changed and '\n' not in source:
        return raw, 'format'
    def norm(t):
        return unicodedata.normalize('NFKC', t)
    def plain(t):
        return ''.join(c.casefold() for c in norm(t) if c.isalnum())
    # An unresolved correction, quoted phrase or deliberate emphasis cannot
    # be authenticated by word overlap alone. Allow punctuation, preserve words.
    explicit = EXPLICIT.search(raw) or MARK.search(raw)
    comparable = re.sub(r'^(?:(?:[嗯呃啊]|那个)[，, ]+)+', '', source) if explicit else source
    if ((explicit or QUOTE.search(source) or EMPHASIS.search(source)) and
            plain(changed) not in (plain(source), plain(comparable))):
        return raw, 'protected'
    if not explicit and not QUOTE.search(source):
        shorter = _without_restart(source)
        if plain(shorter) == plain(changed):
            source = shorter
    if preserve_wording(raw) and plain(source) != plain(changed):
        return raw, 'protected'
    for pattern, label in [(NUMBERS, 'number'), (TECH, 'term'), (NEGATIVE, 'negation'),
                            (CJK_UNITS, 'unit'), (CN_VALUES, 'quantity')]:
        if pattern.findall(norm(source)) != pattern.findall(norm(changed)):
            return raw, label
    if POLITE.findall(source) != POLITE.findall(changed):
        return raw, 'polite'
    s, e = plain(source), plain(changed)
    if not e or difflib.SequenceMatcher(None, s, e, autojunk=False).ratio() < 0.76:
        return raw, 'rewrite'
    return changed, 'ok'


def local_json(port, path, key, payload=None, timeout=25):
    # http.client connects directly to loopback, ignores proxies and never follows redirects.
    conn = HTTPConnection('127.0.0.1', port, timeout=timeout)
    try:
        data = None if payload is None else json.dumps(payload, ensure_ascii=False).encode('utf-8')
        conn.request('GET' if data is None else 'POST', path, body=data,
                     headers={'Authorization': 'Bearer ' + key, 'Content-Type': 'application/json'})
        reply = conn.getresponse()
        if reply.status != 200:
            raise RuntimeError(f'Loopback HTTP {reply.status}')
        return json.loads(reply.read())
    finally:
        conn.close()


class Editor:
    def __init__(self, size):
        self.size = size
        self.key = secrets.token_urlsafe(32)
        self.process = None
        self.port = 0

    @property
    def available(self):
        return LLAMA.is_file() and MODELS[self.size].is_file()

    def start(self):
        if self.process and self.process.poll() is None:
            return
        model = MODELS[self.size]
        if not model.is_file():
            raise FileNotFoundError(model)
        with socket.socket() as s:
            s.bind(('127.0.0.1', 0))
            self.port = s.getsockname()[1]
        env = {k: v for k, v in os.environ.items() if not k.startswith(('LLAMA_', 'LOCALVOICE_API_'))}
        env['LLAMA_API_KEY'] = self.key
        args = [str(LLAMA), '-m', str(model), '--alias', MODEL_ALIAS, '--offline',
                '--host', '127.0.0.1', '--port', str(self.port), '--no-webui',
                '--no-agent', '--no-slots', '--cors-origins', 'localhost',
                '--reasoning', 'off',
                '--parallel', '1', '-ngl', 'all', '-c', '4096', '--cache-ram', '0']
        # Do not persist native logs, prompts or responses.
        self.process = subprocess.Popen(args, cwd=LLAMA.parent, env=env,
            stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
            creationflags=getattr(subprocess, 'CREATE_NO_WINDOW', 0))
        deadline = time.monotonic() + 30
        while time.monotonic() < deadline:
            if self.process.poll() is not None:
                raise RuntimeError(f'llama-server exited with {self.process.returncode}')
            try:
                status = local_json(self.port, '/health', self.key, timeout=1)
                if status.get('status') == 'ok':
                    return
            except (OSError, RuntimeError):
                pass
            time.sleep(.15)
        self.close()
        raise TimeoutError('local LLM did not become ready')

    def close(self):
        if self.process and self.process.poll() is None:
            self.process.terminate()
            self.process.wait(timeout=5)
        self.process = None

    def polish(self, raw):
        if not self.available:
            return raw, 'transcription-only'
        if not raw.strip() or len(raw) > 1200:
            return raw, 'length'
        suggestion = self.propose(clean_input(raw), SYSTEM)
        if not suggestion:
            return raw, 'cutoff'
        return guard(raw, suggestion)

    def propose(self, text, instruction):
        """Return an untrusted suggestion. Callers must verify it before use."""
        self.start()
        request = dict(model=MODEL_ALIAS, stream=False, temperature=0.0, seed=17,
            messages=[{'role': 'system', 'content': instruction},
                      {'role': 'user', 'content': text}],
            max_tokens=min(1700, 64 + len(text) * 2))
        answer = local_json(self.port, '/v1/chat/completions', self.key, request)
        choice = answer['choices'][0]
        return choice['message']['content'] if choice.get('finish_reason') == 'stop' else None
