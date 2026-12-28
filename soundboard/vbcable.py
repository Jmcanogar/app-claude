"""Instala VB-CABLE desde la web de su autor y deja los altavoces y el micro de Windows como estaban.

No va dentro de nuestro instalador porque su autor pide licencia para repartirlo.
"""
import ctypes
import hashlib
import subprocess
import sys
import winreg
import zipfile
from ctypes import byref, c_uint32, c_void_p, wintypes
from pathlib import Path
from time import time

from salida import _call, _guid, _release

WEB = "https://vb-audio.com/Cable/"
URL = "https://download.vb-audio.com/Download_CABLE/VBCABLE_Driver_Pack46.zip"
# solo se ejecuta este paquete exacto; si la web da otra cosa, se manda al usuario a la página
SHA256 = "bc44e8974191a5a2427d6c979e2dab08dbb09925f3f435dfa2f0ba3e45b6eb90"
RUN_ONCE = r"Software\Microsoft\Windows\CurrentVersion\RunOnce"
DEVICES = r"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio"
OWNER = "{b3f8fa53-0004-438e-9003-51a46e139bfc},6"  # nombre del aparato al que pertenece cada entrada o salida


class ExecuteInfo(ctypes.Structure):  # SHELLEXECUTEINFOW
    _fields_ = [("size", wintypes.DWORD), ("mask", wintypes.ULONG), ("hwnd", wintypes.HWND),
                ("verb", wintypes.LPCWSTR), ("file", wintypes.LPCWSTR), ("parameters", wintypes.LPCWSTR),
                ("directory", wintypes.LPCWSTR), ("show", ctypes.c_int), ("instance", wintypes.HINSTANCE),
                ("id_list", c_void_p), ("class_name", wintypes.LPCWSTR), ("class_key", wintypes.HKEY),
                ("hotkey", wintypes.DWORD), ("icon", wintypes.HANDLE), ("process", wintypes.HANDLE)]


def download(folder):
    """Descarga y descomprime el paquete oficial. Devuelve el programa que lo instala."""
    folder = Path(folder) / "VB-CABLE"
    folder.mkdir(parents=True, exist_ok=True)
    pack = folder / "paquete.zip"
    # lo descarga Windows, que ya trae las conexiones seguras
    if ctypes.windll.urlmon.URLDownloadToFileW(None, URL, str(pack), 0, None) != 0:
        raise RuntimeError("No se ha podido descargar. Revisa tu conexión a internet.")
    if hashlib.sha256(pack.read_bytes()).hexdigest() != SHA256:
        pack.unlink()
        raise RuntimeError("La descarga no es la que esperaba. Instálalo desde su web.")
    with zipfile.ZipFile(pack) as content:
        content.extractall(folder)
    pack.unlink()
    return folder / "VBCABLE_Setup_x64.exe"


def run_setup(program):
    """Abre el instalador como administrador y espera a que se cierre. False si no se da permiso."""
    info = ExecuteInfo(verb="runas", file=str(program), directory=str(program.parent), show=1, mask=0x40)
    info.size = ctypes.sizeof(info)
    shell32 = ctypes.WinDLL("shell32", use_last_error=True)
    if not shell32.ShellExecuteExW(byref(info)):
        if ctypes.get_last_error() == 1223:  # ha pulsado No
            return False
        raise RuntimeError("Windows no ha dejado abrir el instalador.")
    kernel32 = ctypes.windll.kernel32
    kernel32.WaitForSingleObject(info.process, c_uint32(0xFFFFFFFF))
    kernel32.CloseHandle(info.process)
    return True


def _is_cable(endpoint):
    """Si una entrada o salida de Windows, por su identificador, es de VB-CABLE."""
    side = "Render" if endpoint.startswith("{0.0.0.") else "Capture"
    try:
        with winreg.OpenKey(winreg.HKEY_LOCAL_MACHINE, rf"{DEVICES}\{side}\{endpoint.split('.')[-1]}\Properties") as key:
            return "vb-audio" in str(winreg.QueryValueEx(key, OWNER)[0]).lower()
    except OSError:
        return False


def installed():
    """Si el controlador está puesto, aunque falte reiniciar para que aparezca."""
    for side, prefix in (("Render", "{0.0.0.00000000}."), ("Capture", "{0.0.1.00000000}.")):
        try:
            with winreg.OpenKey(winreg.HKEY_LOCAL_MACHINE, rf"{DEVICES}\{side}") as key:
                names = [winreg.EnumKey(key, i) for i in range(winreg.QueryInfoKey(key)[0])]
        except OSError:
            continue
        if any(_is_cable(prefix + name) for name in names):
            return True
    return Path(r"C:\Program Files\VB\CABLE\VBCABLE_Setup_x64.exe").exists()


def _with_com(work):
    ole32 = ctypes.windll.ole32
    ready = ole32.CoInitializeEx(None, 0)
    try:
        return work()
    finally:
        if ready >= 0:
            ole32.CoUninitialize()


def _create(class_id, interface_id):
    pointer = c_void_p()
    ctypes.oledll.ole32.CoCreateInstance(byref(_guid(class_id)), None, 23, byref(_guid(interface_id)), byref(pointer))
    return pointer


def _defaults():
    enumerator = _create("{BCDE0395-E52F-467C-8E3D-C4579291692E}", "{A95664D2-9614-4F35-A746-DE8DB63617E6}")
    found = []
    try:
        for flow in (0, 1):          # salida, entrada
            for role in (0, 1, 2):   # general, multimedia, llamadas
                device, text = c_void_p(), c_void_p()
                try:
                    _call(enumerator, 4, c_uint32(flow), c_uint32(role), byref(device))
                    _call(device, 5, byref(text))
                    found.append([flow, role, ctypes.wstring_at(text.value)])
                    ctypes.windll.ole32.CoTaskMemFree(text)
                except OSError:  # no hay ninguno
                    pass
                finally:
                    _release(device)
    finally:
        _release(enumerator)
    return found


def defaults():
    """Los altavoces y el micro que usa Windows ahora mismo."""
    return _with_com(_defaults)


def restore(saved):
    """Vuelve a poner los de antes, solo donde se haya puesto VB-CABLE. Devuelve cuántos cambia."""
    def work():
        now = {(flow, role): name for flow, role, name in _defaults()}
        wrong = [(role, name) for flow, role, name in saved if _is_cable(now.get((flow, role), ""))
                 and not _is_cable(name)]
        if not wrong:
            return 0
        policy = _create("{870AF99C-171D-4F9E-AF0D-E63DF40C2BC9}", "{F8679F50-850A-41CF-9C72-430F290290C8}")
        try:
            for role, name in wrong:
                _call(policy, 13, ctypes.c_wchar_p(name), c_uint32(role))
        finally:
            _release(policy)
        return len(wrong)
    return _with_com(work)


def boot_time():
    ticks = ctypes.windll.kernel32.GetTickCount64
    ticks.restype = ctypes.c_uint64
    return time() - ticks() / 1000


def open_after_restart(script):
    """Windows abrirá la app una sola vez al volver a entrar, para seguir con la guía."""
    command = f'"{sys.executable}"' if getattr(sys, "frozen", False) else f'"{sys.executable}" "{script}"'
    with winreg.CreateKey(winreg.HKEY_CURRENT_USER, RUN_ONCE) as key:
        winreg.SetValueEx(key, "Soundboard", 0, winreg.REG_SZ, command)


def restart():
    # con /t 0 y sin /f, los programas con cosas sin guardar pueden avisar
    subprocess.Popen(["shutdown", "/r", "/t", "0"], creationflags=0x08000000)
