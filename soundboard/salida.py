"""Salida de audio WASAPI que no aparece al compartir pantalla.

PortAudio no permite pedir AUDCLNT_STREAMFLAGS_PREVENT_LOOPBACK_CAPTURE. Sin esa marca, compartir
pantalla con sonido en Discord recoge también lo que reproduce la app y tus amigos lo oyen doble.
"""
import ctypes
import queue
import threading
from ctypes import byref, c_int64, c_uint16, c_uint32, c_void_p

import numpy as np
import sounddevice as sd

SHARED = 0
FLAGS = 0x80000000 | 0x08000000 | 0x00040000  # convertir formato, con calidad, y avisar por evento
PREVENT_LOOPBACK = 0x01000000                 # Windows 10 1809 o posterior
BUFFER_100NS = 300000                         # 30 ms


class WaveFormat(ctypes.Structure):
    _pack_ = 1
    _fields_ = [("tag", c_uint16), ("channels", c_uint16), ("rate", c_uint32), ("bytes_sec", c_uint32),
                ("align", c_uint16), ("bits", c_uint16), ("extra", c_uint16)]


def _guid(text):
    guid = (ctypes.c_byte * 16)()
    ctypes.oledll.ole32.CLSIDFromString(ctypes.c_wchar_p(text), byref(guid))
    return guid


def _call(pointer, index, *args):
    """Llama al método número index de un objeto COM; lanza OSError si falla."""
    table = ctypes.cast(pointer, ctypes.POINTER(ctypes.POINTER(c_void_p))).contents
    types = [c_void_p if isinstance(a, (type(byref(c_uint32())), type(None))) else type(a) for a in args]
    return ctypes.WINFUNCTYPE(ctypes.HRESULT, c_void_p, *types)(table[index])(pointer, *args)


def _release(pointer):
    if pointer:
        table = ctypes.cast(pointer, ctypes.POINTER(ctypes.POINTER(c_void_p))).contents
        ctypes.WINFUNCTYPE(c_uint32, c_void_p)(table[2])(pointer)


class PrivateOutput:
    """Como sd.OutputStream (start y close), en estéreo float32."""

    def __init__(self, device, rate, block, callback, private=True):
        portaudio = ctypes.CDLL(sd._libname)
        self.device = c_void_p()
        if portaudio.PaWasapi_GetIMMDevice(ctypes.c_int(device), byref(self.device)) != 0 or not self.device:
            raise RuntimeError("no se encuentra el dispositivo")
        self.rate, self.block, self.callback = rate, block, callback
        self.flags = FLAGS | (PREVENT_LOOPBACK if private else 0)
        self.stopping = threading.Event()
        self.ready = queue.Queue()
        self.thread = threading.Thread(target=self._run, daemon=True)

    def start(self):
        self.thread.start()
        error = self.ready.get(timeout=5)
        if error:
            raise error

    def close(self):
        self.stopping.set()
        if self.thread.is_alive():
            self.thread.join(2)

    def _run(self):
        kernel32 = ctypes.WinDLL("kernel32")
        kernel32.CreateEventW.restype = c_void_p
        ctypes.windll.ole32.CoInitializeEx(None, 0)
        client, render, event = c_void_p(), c_void_p(), None
        started = False
        try:
            _call(self.device, 3, byref(_guid("{1CB9AD4C-DBFA-4C32-B178-C2F568A703B2}")), c_uint32(23), None,
                  byref(client))
            wave = WaveFormat(3, 2, self.rate, self.rate * 8, 8, 32, 0)
            _call(client, 3, c_uint32(SHARED), c_uint32(self.flags), c_int64(BUFFER_100NS), c_int64(0),
                  byref(wave), None)
            size = c_uint32()
            _call(client, 4, byref(size))
            event = c_void_p(kernel32.CreateEventW(None, 0, 0, None))
            _call(client, 13, event)
            _call(client, 14, byref(_guid("{F294ACFC-3146-4483-A7BF-ADDCA7C260E2}")), byref(render))
            ctypes.WinDLL("avrt").AvSetMmThreadCharacteristicsW(ctypes.c_wchar_p("Pro Audio"), byref(c_uint32()))
            self._fill(client, render, size.value)
            _call(client, 10)
            started = True
            self.ready.put(None)
            while not self.stopping.is_set():
                kernel32.WaitForSingleObject(event, c_uint32(200))
                self._fill(client, render, size.value)
            _call(client, 11)
        except Exception as exc:  # al desconectar el dispositivo también se llega aquí
            if not started:
                self.ready.put(exc)
        finally:
            _release(render)
            _release(client)
            if event:
                kernel32.CloseHandle(event)
            ctypes.windll.ole32.CoUninitialize()

    def _fill(self, client, render, size):
        padding = c_uint32()
        _call(client, 6, byref(padding))
        for _ in range((size - padding.value) // self.block):
            data = c_void_p()
            _call(render, 3, c_uint32(self.block), byref(data))
            out = np.ctypeslib.as_array(ctypes.cast(data, ctypes.POINTER(ctypes.c_float)), (self.block, 2))
            try:
                self.callback(out, self.block, None, None)
            except Exception:
                out[:] = 0
            _call(render, 4, c_uint32(self.block), c_uint32(0))
