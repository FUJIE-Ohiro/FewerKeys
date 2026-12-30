"""Build the self-contained Windows B client. No user profile or weights in dist."""
import os
from pathlib import Path
import subprocess
import sys
import tempfile

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "src"))

from build_desktop import ensure_built, windows_version


def build():
    if sys.platform != 'win32' or sys.maxsize <= 2**32:
        raise SystemExit('Build the B preview on Windows x64.')
    os.chdir(ROOT)
    assets = []
    for source, dest in [
        (ROOT / 'LICENSE', '.'),
        (ROOT / 'THIRD_PARTY.md', '.'),
        (ROOT / 'docs/sensevoice.md', 'docs'),
        (ROOT / 'assets/basic.txt', 'assets'),
        (Path(sys.base_prefix) / 'LICENSE.txt', 'python-license'),
        (ROOT / 'src/desktop/Window.xaml', 'desktop'),
        (ROOT / 'assets/FewerKeys.ico', 'desktop'),
        (ensure_built(), 'desktop'),
    ]:
        assets.extend(['--add-data', f'{source}:{dest}'])
    destination = ROOT / 'dist'
    destination.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(prefix='native-', dir=destination) as temp:
        work = Path(temp)
        version = windows_version()
        parts = tuple(map(int, version.split('.')))
        info = work / 'version.txt'
        info.write_text(f"""VSVersionInfo(
    ffi=FixedFileInfo(filevers={parts}, prodvers={parts}, OS=0x40004, fileType=1),
    kids=[StringFileInfo([StringTable('040904B0', [
        StringStruct('ProductName', 'FewerKeys'),
        StringStruct('FileDescription', 'FewerKeys'),
        StringStruct('OriginalFilename', 'FewerKeys.exe'),
        StringStruct('FileVersion', '{version}'),
        StringStruct('ProductVersion', '{version}')])]),
        VarFileInfo([VarStruct('Translation', [1033, 1200])])])""", encoding='utf8')
        subprocess.run([sys.executable, '-m', 'PyInstaller', '--windowed', '--onedir',
                        '--noupx', '--name', 'FewerKeys', '--workpath', work / 'work',
                        '--specpath', work, '--distpath', work, '--log-level', 'WARN',
                        '--version-file', info, '--icon', ROOT / 'assets/FewerKeys.ico', *assets, ROOT / 'src/native_app.py'],
                       check=True)
        payload = work / 'FewerKeys'
        env = dict(os.environ, LOCALVOICE_NATIVE_HOME=str(work / '测试目录'))
        subprocess.run([payload / 'FewerKeys.exe', '--package-check'],
                       check=True, env=env, timeout=105)
        target = destination / 'FewerKeys'
        # Never replace an in-use application or an earlier experimental build.
        if target.exists():
            raise FileExistsError(f'Archive the previous build first: {target}')
        payload.rename(target)
        print(target / 'FewerKeys.exe')


if __name__ == '__main__':
    build()
