"""Build the desktop UI offline with Windows' .NET Framework compiler."""
import hashlib
import os
from pathlib import Path
import re
import subprocess
import tempfile

from config import HOME, ROOT, MAC, FROZEN, VERSION


def windows_version():
    """Map the preview tag to the same numeric PE version in both entry points."""
    match = re.fullmatch(r'p([0-9]+)(?:\.([0-9]+)(?:\.([0-9]+))?)?-basic', VERSION)
    if not match:
        raise ValueError('Set a numeric Windows product version for this release')
    numbers = tuple(int(part or 0) for part in match.groups()) + (0,)
    if max(numbers) > 65534:
        raise ValueError('Invalid Windows version')
    return '.'.join(map(str, numbers))


def ensure_built() -> Path:
    """Return the cached x64 console executable used for the UI's stdio bridge."""
    if FROZEN or MAC:
        name = 'LocalVoicePanel' if MAC else 'FewerKeys.Desktop.exe'
        binary = ROOT / 'desktop' / name
        if not binary.is_file():
            raise FileNotFoundError(binary)
        return binary
    sources = sorted((ROOT / 'desktop').glob('*.cs'))
    if not sources:
        raise FileNotFoundError(f'No desktop C# sources in {ROOT / "desktop"}')

    runtime = HOME / 'runtime'
    executable = runtime / 'FewerKeys.Desktop.exe'
    stamp = executable.with_suffix('.sha256')
    # Include this build recipe so changing compiler flags also invalidates the cache.
    digest = hashlib.sha256(Path(__file__).read_bytes())
    version = windows_version()
    digest.update(version.encode("ascii"))
    icon = ROOT.parent / 'assets/FewerKeys.ico'
    digest.update(icon.read_bytes())
    for source in sources:
        digest.update(source.name.encode('utf-8'))
        digest.update(hashlib.sha256(source.read_bytes()).digest())
    signature = digest.hexdigest().encode('ascii')
    if executable.is_file() and stamp.is_file() and stamp.read_bytes() == signature:
        return executable

    framework = Path(os.environ.get('SystemRoot', r'C:\Windows')) / 'Microsoft.NET/Framework64/v4.0.30319'
    compiler = framework / 'csc.exe'
    if not compiler.is_file():
        raise FileNotFoundError(f'Windows .NET Framework 4.x compiler missing: {compiler}')
    references = (
        'System', 'System.Core', 'System.Xaml', 'System.Xml', 'System.Web.Extensions',
        'System.Windows.Forms', 'System.Drawing', 'System.Security',
        'WPF/UIAutomationClient', 'WPF/UIAutomationTypes',
        'WPF/WindowsBase', 'WPF/PresentationCore', 'WPF/PresentationFramework',
    )
    runtime.mkdir(parents=True, exist_ok=True)
    # Keep a working binary intact on compiler failures or interrupted installs.
    with tempfile.TemporaryDirectory(dir=runtime) as tmp:
        output = Path(tmp) / executable.name
        metadata = Path(tmp) / "Version.cs"
        metadata.write_text(
            'using System.Reflection;\n'
            '[assembly: AssemblyTitle("FewerKeys Desktop")]\n'
            '[assembly: AssemblyProduct("FewerKeys")]\n'
            f'[assembly: AssemblyVersion("{version}")]\n'
            f'[assembly: AssemblyFileVersion("{version}")]\n'
            f'[assembly: AssemblyInformationalVersion("{version}")]\n', encoding='utf8')
        result = subprocess.run(
            [compiler, '/noconfig', '/nologo', '/target:exe', '/platform:x64',
             '/langversion:5', '/codepage:65001', '/utf8output', '/optimize+',
             f'/win32icon:{icon}', f'/out:{output}', *(f'/reference:{framework / name}.dll' for name in references),
             metadata, *sources],
            env={k: v for k, v in os.environ.items() if not k.upper().startswith('LOCALVOICE_API_')},
            cwd=tmp, creationflags=subprocess.CREATE_NO_WINDOW,
            stdout=subprocess.PIPE, stderr=subprocess.STDOUT, encoding='utf-8', errors='replace',
        )
        if result.returncode:
            raise RuntimeError(f'Desktop compilation failed:\n{result.stdout.strip()}')
        output.replace(executable)
        stamp.write_bytes(signature)
    return executable


if __name__ == '__main__':
    print(ensure_built())
