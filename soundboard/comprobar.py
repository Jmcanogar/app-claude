"""Averigua por qué no se oyen los sonidos: mira el cable, los cascos y qué micro está usando Discord."""
import ctypes
import winreg
from ctypes import byref, c_float, c_int, c_uint32, c_void_p, wintypes
from pathlib import Path
from time import sleep

import numpy as np
import sounddevice as sd

import vbcable
from salida import _call, _guid, _release

NAME = "{a45c254e-df1c-4efd-8020-67d146a850e0},2"
TONE, QUIET, RATE = 17000, 0.004, 48000  # un pitido tan agudo y flojo que nadie lo oye, pero se puede medir


def _name(endpoint):
    side = "Render" if endpoint.startswith("{0.0.0.") else "Capture"
    try:
        with winreg.OpenKey(winreg.HKEY_LOCAL_MACHINE, rf"{vbcable.DEVICES}\{side}\{endpoint.split('.')[-1]}\Properties") as key:
            return str(winreg.QueryValueEx(key, NAME)[0])
    except OSError:
        return ""


def _program(pid):
    kernel32 = ctypes.WinDLL("kernel32")
    kernel32.OpenProcess.restype = wintypes.HANDLE
    handle = kernel32.OpenProcess(0x1000, False, pid)
    if not handle:
        return ""
    try:
        text, size = ctypes.create_unicode_buffer(1024), wintypes.DWORD(1024)
        kernel32.QueryFullProcessImageNameW(wintypes.HANDLE(handle), 0, text, byref(size))
        return Path(text.value).stem.lower()
    finally:
        kernel32.CloseHandle(wintypes.HANDLE(handle))


def _id(device):
    text = c_void_p()
    _call(device, 5, byref(text))
    try:
        return ctypes.wstring_at(text.value)
    finally:
        ctypes.windll.ole32.CoTaskMemFree(text)


def _endpoints(flow):
    """[(identificador, aparato)] conectados. Quien llama los suelta."""
    enumerator, group, found = vbcable._create("{BCDE0395-E52F-467C-8E3D-C4579291692E}",
                                               "{A95664D2-9614-4F35-A746-DE8DB63617E6}"), c_void_p(), []
    try:
        _call(enumerator, 3, c_uint32(flow), c_uint32(1), byref(group))
        count = c_uint32()
        _call(group, 3, byref(count))
        for i in range(count.value):
            device = c_void_p()
            _call(group, 4, c_uint32(i), byref(device))
            found.append((_id(device), device))
    finally:
        _release(group)
        _release(enumerator)
    return found


def _users(device):
    """Programas que están usando ahora mismo ese aparato."""
    manager, sessions, names = c_void_p(), c_void_p(), set()
    try:
        _call(device, 3, byref(_guid("{77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F}")), c_uint32(23), None, byref(manager))
        _call(manager, 5, byref(sessions))
        count = c_int()
        _call(sessions, 3, byref(count))
        for i in range(count.value):
            control, more, state, pid = c_void_p(), c_void_p(), c_int(), c_uint32()
            try:
                _call(sessions, 4, c_int(i), byref(control))
                _call(control, 3, byref(state))
                if state.value == 1:
                    _call(control, 0, byref(_guid("{BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D}")), byref(more))
                    _call(more, 14, byref(pid))
                    names.add(_program(pid.value))
            except OSError:
                pass
            finally:
                _release(more)
                _release(control)
    finally:
        _release(sessions)
        _release(manager)
    return names


def discord_mics():
    """Micros que usa Discord ahora: [(nombre, si es el cable)]. Vacío si no está en una llamada."""
    def work():
        found, devices = [], _endpoints(1)
        try:
            for name, device in devices:
                try:
                    if any(user.startswith("discord") for user in _users(device)):
                        found.append((_name(name), vbcable._is_cable(name)))
                except OSError:
                    pass
        finally:
            for _, device in devices:
                _release(device)
        return found
    return vbcable._with_com(work)


# --- volumen de Windows ---
def _volume(device, repair):
    """(volumen de 0 a 1, si está silenciado). Con repair, lo deja al máximo y con sonido."""
    control, level, mute = c_void_p(), c_float(), c_int()
    try:
        _call(device, 3, byref(_guid("{5CDF2C82-841E-4546-9722-0CF74078229A}")), c_uint32(23), None, byref(control))
        _call(control, 9, byref(level))
        _call(control, 15, byref(mute))
        if repair and (mute.value or level.value < 0.99):
            _call(control, 14, c_int(0), None)
            _call(control, 7, c_float(1.0), None)
    finally:
        _release(control)
    return level.value, bool(mute.value)


def _open_cable():
    """El cable no debe estar silenciado ni bajado en Windows: no se nota y deja mudos los sonidos."""
    for flow in (0, 1):
        devices = _endpoints(flow)
        try:
            for name, device in devices:
                if vbcable._is_cable(name):
                    _volume(device, True)
        finally:
            for _, device in devices:
                _release(device)


def _device_of(index):
    """Es de PortAudio, que es quien lo suelta: hacerlo aquí cierra la app de golpe."""
    device = c_void_p()
    if ctypes.CDLL(sd._libname).PaWasapi_GetIMMDevice(c_int(index), byref(device)) != 0 or not device:
        raise OSError("no se encuentra el dispositivo")
    return device


def tone(seconds=0.8):
    return (QUIET * np.sin(2 * np.pi * TONE / RATE * np.arange(round(seconds * RATE)))).astype(np.float32)


def heard(mono):
    """Cuánto del pitido hay en lo grabado: 1 es entero."""
    best = 0.0
    for start in range(0, len(mono) - 4800, 2400):
        piece = mono[start:start + 4800]
        wave = np.exp(-2j * np.pi * TONE / RATE * np.arange(4800))
        best = max(best, 2 * abs(np.mean(piece * wave)) / QUIET)
    return best


def _reaches(engine):
    """Manda el pitido por donde van los sonidos y escucha en CABLE Output, que es lo que oye Discord."""
    api = next(a for a in sd.query_hostapis() if "WASAPI" in a["name"])
    ears = [i for i in api["devices"] if sd.query_devices(i)["max_input_channels"] > 0
            and "cable" in sd.query_devices(i)["name"].lower()]
    ears.sort(key=lambda i: "16" in sd.query_devices(i)["name"])
    for index in ears[:2]:
        taken = []
        with sd.InputStream(device=index, samplerate=RATE, channels=1, dtype="float32", blocksize=480,
                            extra_settings=sd.WasapiSettings(auto_convert=True),
                            callback=lambda data, *_: taken.append(data[:, 0].copy())):
            engine.probe = tone()
            sleep(1)
        if taken and heard(np.concatenate(taken)) > 0.1:
            return True
    return False


def report(engine, step, phones, index, gain):
    """Lista de (si va bien, título, explicación, arreglo). Tarda un par de segundos: no llamar desde la ventana.

    step: el paso de la guía que falta. phones, index y gain: tus cascos, su número y a qué volumen los tienes.
    """
    found = []
    if step in ("instalar", "reiniciar"):
        found.append((False, "Falta VB-CABLE" if step == "instalar" else "Falta reiniciar el PC",
                      "Es el micro virtual que lleva los sonidos a Discord." if step == "instalar" else
                      "VB-CABLE está instalado, pero no funciona bien hasta que reinicies.", step))
    else:
        try:
            vbcable._with_com(_open_cable)
            good = engine.discord_ok and _reaches(engine)
        except Exception:
            good = False
        found.append((good, "Los sonidos llegan a VB-CABLE" if good else "Los sonidos no llegan a VB-CABLE",
                      "La app funciona bien por su parte." if good else
                      "Reinicia el PC. Si sigue igual, en Configuración elige CABLE Input en Salida a Discord.", None))
        try:
            mics = discord_mics()
        except OSError:
            mics = []
        if any(cable for _, cable in mics):
            found.append((True, "Discord usa CABLE Output", "Si oyen tu voz pero no los sonidos, pon el Perfil de entrada "
                          "en Estudio: con los otros, Discord los borra.", "discord"))
        elif mics:
            found.append((False, f"Discord está usando otro micro: {mics[0][0]}",
                          "Por eso no oyen tus sonidos. En Discord, elige como micrófono CABLE Output.", "discord"))
        else:
            found.append((None, "Discord no está en una llamada",
                          "Entra en un canal de voz y pulsa Comprobar otra vez, para ver qué micro usa.", "discord"))
    if index is None:
        found.append((False, "No hay cascos ni altavoces", "Conéctalos y pulsa Comprobar otra vez.", None))
        return found

    def ears():
        device = _device_of(index)
        level, mute = _volume(device, False)
        return level, mute, [[0, role, _id(device)] for flow, role, name in vbcable._defaults()
                             if flow == 0 and vbcable._is_cable(name)]
    try:
        level, mute, wrong = vbcable._with_com(ears)
    except OSError:
        level, mute, wrong = 1, False, []
    if wrong and vbcable.restore(wrong):
        found.append((True, "Arreglado: Windows usaba VB-CABLE como altavoz", f"Ahora usa {phones}.", None))
    if mute or level < 0.02:
        found.append((False, "Tus cascos están en silencio en Windows", f"Sube el volumen de {phones}.", None))
    elif gain < 0.02:
        found.append((False, "Tienes a cero los sonidos para ti", "Tus amigos los oyen, pero tú no.", "volumen"))
    elif not engine.phones_ok:
        found.append((False, "No se puede usar tus cascos", f"Windows no deja abrir {phones}. Elige otros en Configuración.", None))
    else:
        found.append((True, f"Tú los oyes por {phones}", "Si no son tus cascos, cámbialos en Configuración.", None))
    return found
