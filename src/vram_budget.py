"""Windows B. Check NVIDIA free memory without launching nvidia-smi on each tick."""
import ctypes as c
import math
import os
from pathlib import Path

# Estimates include a desktop reserve, for the tested Q4_K_M editors at 4K context.
COLD_GIB = {'4b': 5.0, '7b': 7.5, '14b': 12.0}


class _Memory(c.Structure):
    _fields_ = [(field, c.c_ulonglong) for field in ('total', 'free', 'used')]


class DriverMemory:
    """Optional NVML binding. No handles are shared with the inference backends."""
    def __init__(self):
        self.lib = None
        self.device = c.c_void_p()
        if os.name != 'nt':
            return
        try:
            dll = Path(os.environ['SystemRoot']) / 'System32' / 'nvml.dll'
            if not dll.is_file():
                return
            lib = c.WinDLL(str(dll))
            lib.nvmlInit_v2.argtypes = []
            lib.nvmlShutdown.argtypes = []
            lib.nvmlDeviceGetHandleByIndex_v2.argtypes = [c.c_uint, c.POINTER(c.c_void_p)]
            lib.nvmlDeviceGetMemoryInfo.argtypes = [c.c_void_p, c.POINTER(_Memory)]
            if lib.nvmlInit_v2() != 0:
                return
            self.lib = lib
            # Never pool memory across devices. Probe the primary NVIDIA device.
            if lib.nvmlDeviceGetHandleByIndex_v2(0, c.byref(self.device)) or not self.device:
                self.close()
        except (KeyError, AttributeError, OSError):
            self.close()

    def __call__(self):
        if self.lib is None:
            return None
        info = _Memory()
        if self.lib.nvmlDeviceGetMemoryInfo(self.device, c.byref(info)):
            return None
        return info.free / 2**30 if 0 < info.total and info.free <= info.total else None

    def close(self):
        lib, self.lib = self.lib, None
        if lib is not None:
            try:
                lib.nvmlShutdown()
            except OSError:
                pass


class Budget:
    def __init__(self, reader):
        self.reader = reader
        self.value = self.last = None

    def read(self, now, *, fresh=False):
        if fresh or self.last is None or now - self.last >= 2:
            self.last = now
            try:
                value = self.reader()
            except OSError:
                value = None
            self.value = value if value is not None and math.isfinite(value) and value >= 0 else None
        return self.value

    @staticmethod
    def permits(free, size, *, loaded=False, speech_needed=0.0):
        if size not in COLD_GIB or free is None:
            return True
        return free >= (2.0 if loaded else COLD_GIB[size]) + speech_needed

    @staticmethod
    def retention(free, normal, mode):
        if free is not None and free < 4:
            return 0
        if mode == 'low' or free is not None and free < 8:
            return min(normal, 60)
        # Keep the frequency tiers without keeping weights for 30 minutes.
        return min(normal, 300) if mode != 'adaptive' else min(normal // 5, 300)
