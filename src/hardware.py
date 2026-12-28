"""Local Windows hardware snapshot and conservative editing-model suggestions."""
import csv
import ctypes
import os
from pathlib import Path
import shutil
import subprocess

from config import HOME, MAC
import platform

try:
    import winreg
except ImportError:  # Allow testing the policy outside Windows.
    winreg = None

_UNKNOWN = '未识别'


def _cpu():
    if winreg is not None:
        try:
            with winreg.OpenKey(winreg.HKEY_LOCAL_MACHINE,
                                r'HARDWARE\DESCRIPTION\System\CentralProcessor\0') as key:
                name = winreg.QueryValueEx(key, 'ProcessorNameString')[0]
                return ' '.join(name.split()) or _UNKNOWN
        except OSError:
            pass
    return _UNKNOWN


def _ram_gib():
    if os.name != 'nt':
        return None
    # SMBIOS reports physically installed RAM in KiB. Firmware / sandbox
    # restrictions can prevent this query. In that case use OS-visible RAM.
    try:
        kernel = ctypes.windll.kernel32
        kib = ctypes.c_uint64()
        if kernel.GetPhysicallyInstalledSystemMemory(ctypes.byref(kib)) and kib.value:
            return round(kib.value / 2**20, 1)
    except (AttributeError, OSError):
        pass

    class MemoryStatus(ctypes.Structure):
        _fields_ = [('length', ctypes.c_uint32), ('load', ctypes.c_uint32),
                    ('total_phys', ctypes.c_uint64), ('remaining', ctypes.c_uint64 * 6)]

    status = MemoryStatus()
    status.length = ctypes.sizeof(status)
    try:
        if ctypes.windll.kernel32.GlobalMemoryStatusEx(ctypes.byref(status)):
            return round(status.total_phys / 2**30, 1)
    except (AttributeError, OSError):
        pass
    return None


def _parse_smi(output):
    """Use one actual GPU, never add VRAM across different adapters."""
    cards = []
    for row in csv.reader(output.splitlines(), skipinitialspace=True):
        if len(row) != 3 or not row[0].strip() or not row[1].strip().isdigit():
            continue
        total = int(row[1])
        if total <= 0:
            continue
        free = int(row[2]) if row[2].strip().isdigit() else None
        free_gib = round(free / 1024, 2) if free is not None and free <= total else None
        cards.append((row[0].strip(), round(total / 1024, 2), free_gib))
    return max(cards, key=lambda card: (card[1], card[2] or 0), default=None)


def _nvidia():
    # Use the installed driver utility, not an executable in the project folder.
    system = Path(os.environ.get('SystemRoot', r'C:\Windows')) / 'System32'
    legacy = Path(os.environ.get('ProgramFiles', r'C:\Program Files')) / 'NVIDIA Corporation/NVSMI'
    for folder in (system, legacy):
        exe = folder / 'nvidia-smi.exe'
        if not exe.is_file():
            continue
        try:
            result = subprocess.run(
                [str(exe), '--query-gpu=name,memory.total,memory.free',
                 '--format=csv,noheader,nounits'],
                stdin=subprocess.DEVNULL, capture_output=True, text=True, encoding='utf-8',
                errors='replace', timeout=3, check=True,
                creationflags=getattr(subprocess, 'CREATE_NO_WINDOW', 0),
                env={k: v for k, v in os.environ.items() if not k.startswith('LOCALVOICE_API_')})
            return _parse_smi(result.stdout)
        except (OSError, subprocess.SubprocessError):
            return None
    return None


def _display():
    """Best effort when there is no NVIDIA utility. Never treat shared RAM as VRAM."""
    if winreg is None:
        return _UNKNOWN, None, None
    cards = []
    prefix = '\\registry\\machine\\'
    try:
        with winreg.OpenKey(winreg.HKEY_LOCAL_MACHINE, r'HARDWARE\DEVICEMAP\VIDEO') as devices:
            for i in range(winreg.QueryInfoKey(devices)[1]):
                _, path, _ = winreg.EnumValue(devices, i)
                if not isinstance(path, str) or not path.lower().startswith(prefix):
                    continue
                try:
                    with winreg.OpenKey(winreg.HKEY_LOCAL_MACHINE, path[len(prefix):]) as adapter:
                        name = winreg.QueryValueEx(adapter, 'DriverDesc')[0]
                        try:
                            size = winreg.QueryValueEx(adapter, 'HardwareInformation.qwMemorySize')[0]
                        except OSError:
                            size = None
                        gib = round(size / 2**30, 2) if isinstance(size, int) and size > 0 else None
                        if isinstance(name, str) and name:
                            cards.append((name, gib, None))
                except OSError:
                    continue
    except OSError:
        pass
    return max(cards, key=lambda card: card[1] or 0, default=(_UNKNOWN, None, None))


def _mac_hardware():
    def sysctl(key):
        try:
            return subprocess.check_output(['/usr/sbin/sysctl', '-n', key], timeout=3,
                                           stderr=subprocess.DEVNULL, text=True).strip()
        except (OSError, subprocess.SubprocessError):
            return ''

    cpu = sysctl('machdep.cpu.brand_string') or platform.machine()
    ram = sysctl('hw.memsize')
    silicon = platform.machine() == 'arm64'
    return dict(cpu=cpu, ram_gib=round(int(ram) / 2**30, 1) if ram.isdigit() else None,
                gpu=cpu if silicon else 'Intel Mac', vram_gib=None, free_vram_gib=None,
                disk_free_gib=round(shutil.disk_usage(Path.home()).free / 2**30, 1),
                cuda=False, unified=silicon, mac=True)


def detect_hardware():
    """Run once off the UI thread. No files are written, and no device IDs are queried."""
    if MAC:
        return _mac_hardware()
    card = _nvidia()
    gpu, vram, free = card or _display()
    try:
        disk = round(shutil.disk_usage(HOME).free / 2**30, 1)
    except OSError:
        disk = None
    return dict(cpu=_cpu(), ram_gib=_ram_gib(), gpu=gpu, vram_gib=vram,
                free_vram_gib=free, disk_free_gib=disk, cuda=card is not None)


def recommend(hw, available):
    """Suggest a starting point, never initiate downloads or switch to a remote model.

    The estimates target the bundled CUDA build, 4K context and Q4_K_M weights,
    allowing headroom for Qwen3-ASR. Thresholds are not compatibility checks.
    """
    ram = hw.get('ram_gib') or 0
    vram = hw.get('vram_gib') or 0
    free = hw.get('free_vram_gib')
    active = hw.get('active_size')
    # Near-nominal physical memory is common on Windows and some GPUs.
    # Prefer the smallest ready editor. Extra memory alone does not improve editing.
    # RAM, total VRAM, free VRAM in GiB, including room for the optional 1.7B ASR.
    capacities = {'4b': (11.5, 7.8, 6), '7b': (11.5, 9.8, 8), '14b': (23.5, 14.8, 13)}
    fits = [size for size in capacities if hw.get('cuda') and
            ram >= capacities[size][0] and vram >= capacities[size][1]]
    if hw.get('mac'):
        # Unified RAM is shared with the OS, ASR and foreground applications.
        fits = [s for s, minimum in (('4b', 12), ('7b', 16), ('14b', 32))
                if hw.get('unified') and ram >= minimum]
        ready = [s for s in fits if available.get(s)]
        suitable = fits[0] if fits else 'raw'
        selected = ready[0] if ready else 'raw'
        if ready:
            reason = f'根据统一内存容量，推荐使用 {selected.upper()}。'
        elif fits:
            reason = f'可选装 {suitable.upper()}，安装前提供本地原文听写。'
        else:
            reason = '建议使用本地原文听写，也可以手动配置 API。'
        return dict(suitable=suitable, selected=selected, reason=reason,
                    alternatives=(ready + ['raw'])[1:])
    suitable = fits[0] if fits else 'raw'
    ready = [size for size in fits if available.get(size) and
             (size == active or (free is not None and free >= capacities[size][2]))]
    ready.append('raw')
    selected = ready[0]
    if selected == '4b':
        reason = '日常听写推荐 4B，响应快、显存占用较低。'
    elif selected != 'raw':
        reason = f'可直接使用已安装的 {selected.upper()}。日常听写也可考虑 4B 节省显存。'
    elif not hw.get('cuda'):
        reason = '未检测到可用的 NVIDIA 驱动，建议先用本地原文听写。'
    elif not fits:
        reason = '本地润色需要更多内存或显存，建议先用原文听写。'
    elif not any(available.get(size) for size in fits):
        reason = f'本机适合 {suitable.upper()}，点击模型卡片下载安装，也可以先用原文听写。'
    elif free is None:
        reason = '暂时无法确认空闲显存，建议先用原文听写。'
    else:
        reason = '当前空闲显存较少，建议暂用原文听写。'
    return dict(suitable=suitable, selected=selected, reason=reason, alternatives=ready[1:])
