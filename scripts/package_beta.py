"""Make a portable Windows ZIP from the standalone PyInstaller build."""
import hashlib
from importlib.metadata import distribution
import os
from pathlib import Path
import subprocess
import tempfile
import zipfile

ROOT = Path(__file__).resolve().parents[1]
APP = ROOT / 'dist/LocalVoiceNative'
NAME = 'LocalVoice-Beta-P6-Basic-Windows-x64'
NOTICE = ('expat.txt', 'libmpdec.txt', 'zlib.txt')
WINDOWS_RUNTIME = ('api-ms-win-', 'ucrtbase', 'vcruntime', 'msvcp', 'concrt')
ALLOWED = {'.dll', '.exe', '.pyd', '.zip', '.txt', '.md', '.xaml', '.ico'}


def app_files():
    for item in sorted(APP.rglob('*')):
        if item.is_symlink() or not item.resolve().is_relative_to(APP.resolve()):
            raise RuntimeError(f'Unexpected link: {item}')
        if not item.is_file():
            continue
        name = item.relative_to(APP).as_posix()
        if item.suffix.lower() == '.dll' and item.name.lower().startswith(WINDOWS_RUNTIME):
            continue
        if not (name == 'LocalVoiceNative.exe' or name.startswith('_internal/')):
            raise RuntimeError(f'Unexpected build output: {name}')
        if (item.suffix.lower() not in ALLOWED and name != '_internal/LICENSE'
                or item.suffix.lower() == '.zip' and name != '_internal/base_library.zip'):
            raise RuntimeError(f'Unexpected file: {name}')
        yield name, item


def main():
    release = ROOT / 'dist/release'
    release.mkdir(exist_ok=True)
    target = release / (NAME + '.zip')
    package = distribution('pyinstaller')
    copyright_file, = [package.locate_file(f) for f in package.files
                       if str(f).lower().endswith('.dist-info/licenses/copying.txt')]
    files = dict(app_files())
    for required in ('LocalVoiceNative.exe', '_internal/LICENSE', '_internal/THIRD_PARTY.md',
                     '_internal/desktop/LocalVoice.Desktop.exe', '_internal/desktop/Window.xaml',
                     '_internal/desktop/LocalVoice.ico',
                     '_internal/assets/basic.txt', '_internal/python-license/LICENSE.txt'):
        if required not in files:
            raise RuntimeError(f'Missing {required}')
    if files['_internal/desktop/LocalVoice.ico'].read_bytes() != (ROOT / 'assets/LocalVoice.ico').read_bytes():
        raise RuntimeError('Wrong desktop icon in public package')
    # Keep both source and packaged editing paths on the same public instructions.
    basic = (ROOT / 'assets/basic.txt').read_bytes()
    if files['_internal/assets/basic.txt'].read_bytes() != basic or not basic.strip():
        raise RuntimeError('Invalid public instruction file')
    if any('/prompts/' in name or name.startswith('_internal/assets/') and
           name != '_internal/assets/basic.txt' for name in files):
        raise RuntimeError('Unexpected resource in public package')
    with tempfile.TemporaryDirectory(dir=release) as tmp:
        tmp = Path(tmp)
        payload = tmp / target.name
        with zipfile.ZipFile(payload, 'x', zipfile.ZIP_DEFLATED, compresslevel=8) as archive:
            guide = (ROOT / 'docs/START.txt').read_text('utf8')
            archive.writestr('LocalVoice-Beta/START.txt', guide.replace('\n', '\r\n').encode('utf-8-sig'))
            for name, src in files.items():
                archive.write(src, 'LocalVoice-Beta/' + name)
            archive.write(copyright_file, 'LocalVoice-Beta/licenses/PyInstaller.txt')
            for name in NOTICE:
                archive.write(ROOT / 'licenses' / name, 'LocalVoice-Beta/licenses/' + name)
        extracted = tmp / '解压 后'
        with zipfile.ZipFile(payload) as archive:
            if archive.testzip() is not None:
                raise RuntimeError('ZIP integrity check failed')
            archive.extractall(extracted)
        folder = extracted / 'LocalVoice-Beta'
        env = {k: v for k, v in os.environ.items() if not k.upper().startswith(('LOCALVOICE_', 'PYTHON'))}
        env['LOCALVOICE_NATIVE_HOME'] = str(tmp / '新配置')
        env['PATH'] = os.environ['SystemRoot'] + r'\System32;' + os.environ['SystemRoot']
        subprocess.run([folder / 'LocalVoiceNative.exe', '--package-check'], cwd=folder,
                       env=env, timeout=60, check=True, creationflags=subprocess.CREATE_NO_WINDOW)
        payload.rename(target)
    digest = hashlib.sha256(target.read_bytes()).hexdigest()
    (release / 'SHA256SUMS.txt').write_text(f'{digest}  {target.name}\n', encoding='ascii', newline='\n')
    print(target, target.stat().st_size, digest)


if __name__ == '__main__':
    main()
