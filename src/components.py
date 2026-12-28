"""First-run components for the installed application. HTTPS and pinned digests only."""
import hashlib
import os
from pathlib import Path
import platform
import shutil
import subprocess
import tempfile
import zipfile

from config import HOME, MAC, MODEL_REPOS, model_name
from polish import LLAMA, MODELS

WIN = Path(os.environ.get('SystemRoot', r'C:\Windows')) / 'System32'
CACHE = HOME / 'downloads'
LLAMA_URL = 'https://github.com/ggml-org/llama.cpp/releases/download/b13368/'
CUDA = [
    ('llama-b13368-bin-win-cuda-12.4-x64.zip',
     '3295675782a69300436556f588fc56c3bd09200c6c9a259aca1114c0bcd56654', 389543210),
    ('cudart-llama-bin-win-cuda-12.4-x64.zip',
     '8c79a9b226de4b3cacfd1f83d24f962d0773be79f1e7b75c6af4ded7e32ae1d6', 391443627),
]
METAL = ('llama-b13368-bin-macos-arm64.tar.gz',
         '615d610946ca893197d29d6fe4fced29db4a65aafc06c6883617902cdf8b066c', 0)
WEIGHTS = {
    '4b': (model_name('4b'), 'a06e946bb6b655725eafa393f4a9745d460374c9',
           '3605803b982cb64aead44f6c1b2ae36e3acdb41d8e46c8a94c6533bc4c67e597', 2497281120),
    '7b': (model_name('7b'), 'a8bb3906b78b3009770d7ae7d116be2ea892802d',
           '3e357ab3eda2c442f25c0080bb8998eedc05fd16ce1728eacff9ccc5c3d240c6', 4683073952),
    '14b': (model_name('14b'), '0e50c01ee999871cc2b0021a02bbd9ee3379507a',
            '712c0791d5124d3dd6d1e4968de1201207afeae49c6e10fbeb9c58fe00c58555', 9001753376),
}


class Cancelled(Exception):
    pass


def verified(path, digest, size):
    if not path.is_file() or (size and path.stat().st_size != size):
        return False
    with path.open('rb') as stream:
        return hashlib.file_digest(stream, 'sha256').hexdigest() == digest


def download(url, digest, size, path, label, report, cancel):
    """Keep interrupted .part files for retry. Never publish unverified bytes."""
    path.parent.mkdir(parents=True, exist_ok=True)
    report('正在检查' + label, -1)
    if path.exists():
        if verified(path, digest, size):
            return path
        raise RuntimeError('现有文件校验失败，请移走后重试：' + str(path))
    part = path.with_name(path.name + '.part')
    if cancel.is_set():
        raise Cancelled()
    current = part.stat().st_size if part.exists() else 0
    if shutil.disk_usage(path.parent).free < max(0, size-current) + 256 * 2**20:
        raise RuntimeError('磁盘空间不足，请先腾出空间。')
    if current and (not size or current >= size):
        if verified(part, digest, size):
            part.rename(path)
            return path
        part.unlink()
    curl = '/usr/bin/curl' if MAC else str(WIN / 'curl.exe')
    command = [curl, '-q', '--fail', '--silent', '--location', '--proto', '=https',
               '--proto-redir', '=https', '--connect-timeout', '25', '--speed-limit', '1024',
               '--speed-time', '60', '--retry', '2', '--continue-at', '-', '--output', str(part), url]
    env = {k: v for k, v in os.environ.items() if not k.upper().startswith('LOCALVOICE_API_')}
    with subprocess.Popen(command, env=env, creationflags=getattr(subprocess, 'CREATE_NO_WINDOW', 0),
                          stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL,
                          stderr=subprocess.DEVNULL) as proc:
        try:
            while proc.poll() is None:
                if cancel.wait(.35):
                    raise Cancelled()
                got = part.stat().st_size if part.exists() else 0
                report(f'正在下载{label}  ·  {got / 1e6:.0f} MB',
                       min(99, 100 * got // size) if size else -1)
        finally:
            if proc.poll() is None:
                proc.terminate()
    if proc.returncode:
        if proc.returncode in (33, 36) and part.exists():
            part.unlink()
        raise RuntimeError(label + '下载失败。请检查网络并重试。')
    report('正在校验' + label, -1)
    if not verified(part, digest, size):
        part.unlink(missing_ok=True)
        raise RuntimeError(label + '校验失败。请重试。')
    part.rename(path)
    return path


def remaining(path, size):
    # Estimate without hashing multi-GB files on the UI thread. The actual
    # installer verifies archives and resumed downloads before use.
    try:
        if path.is_file() and path.stat().st_size == size:
            return 0
        offset = path.with_name(path.name + '.part').stat().st_size
        return size - offset if 0 <= offset <= size else size
    except OSError:
        return size


def editor_bytes(size):
    amount = 0 if MODELS[size].is_file() else remaining(MODELS[size], WEIGHTS[size][3])
    if not LLAMA.is_file():
        amount += 30_000_000 if MAC else sum(remaining(CACHE / n, b) for n, _, b in CUDA)
    return amount


def offers(hw):
    if not (hw.get('cuda') or hw.get('unified')):
        return {}
    result = {}
    for size in WEIGHTS:
        if LLAMA.exists() and MODELS[size].is_file():
            continue
        if not MODELS[size].is_file() and MODELS[size].parent != HOME / 'models':
            continue
        amount = editor_bytes(size)
        result[size] = f'约 {amount / 1e9:.2f} GB'
    return result


def runtime_install(report, cancel):
    if LLAMA.is_file():
        return
    root = LLAMA.parent.parent
    root.mkdir(parents=True, exist_ok=True)
    if LLAMA.parent.exists():
        raise RuntimeError('本地推理程序不完整，请先移走目录：' + str(LLAMA.parent))
    if MAC and platform.machine() != 'arm64':
        raise RuntimeError('此 Mac 可用本地原文听写或 API 整理。')
    with tempfile.TemporaryDirectory(dir=root) as tmp:
        staged = Path(tmp) / 'llama'
        for name, digest, length in ([METAL] if MAC else CUDA):
            src = download(LLAMA_URL + name, digest, length, CACHE / name,
                           '文字推理组件', report, cancel)
            report('正在解包文字推理组件', -1)
            if MAC:
                staged.mkdir()
                subprocess.run(['/usr/bin/tar', 'xzf', src, '--strip-components', '1', '-C', staged],
                               timeout=120, check=True)
            else:
                with zipfile.ZipFile(src) as archive:
                    archive.extractall(staged)
            if cancel.is_set():
                raise Cancelled()
        if not (staged / LLAMA.name).is_file():
            raise RuntimeError('推理组件不完整。')
        staged.rename(LLAMA.parent)


def install_model(size, report, cancel):
    name, revision, sha, length = WEIGHTS[size]
    runtime_install(report, cancel)
    if not MODELS[size].is_file():
        if MODELS[size].parent != HOME / 'models':
            raise RuntimeError('请核对自定义文字模型路径。')
        filename = name + '-Q4_K_M.gguf'
        url = f'https://huggingface.co/{MODEL_REPOS[size]}/resolve/{revision}/{filename}'
        download(url, sha, length, MODELS[size], name, report, cancel)
