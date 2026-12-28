"""Abrir la app, escondida, al encender el PC."""
import os
import sys
import winreg
from pathlib import Path

NAME = "Soundboard"
RUN = r"Software\Microsoft\Windows\CurrentVersion\Run"
# aquí apunta Windows lo que se desactiva desde el Administrador de tareas
APPROVED = r"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved"
SHORTCUT = Path(os.environ["APPDATA"]) / r"Microsoft\Windows\Start Menu\Programs\Startup" / f"{NAME}.lnk"


def _command():
    program = Path(sys.executable)
    if getattr(sys, "frozen", False):
        return f'"{program}" --oculta'
    return f'"{program.with_name("pythonw.exe")}" "{Path(__file__).resolve().with_name("app.py")}" --oculta'


def _read(path, name):
    try:
        with winreg.OpenKey(winreg.HKEY_CURRENT_USER, path) as key:
            return winreg.QueryValueEx(key, name)[0]
    except OSError:
        return None


def _delete(path, name):
    try:
        with winreg.OpenKey(winreg.HKEY_CURRENT_USER, path, 0, winreg.KEY_SET_VALUE) as key:
            winreg.DeleteValue(key, name)
    except FileNotFoundError:
        pass


def _allowed(kind, name):
    state = _read(rf"{APPROVED}\{kind}", name)
    return not state or not state[0] & 1  # impar: desactivado


def enabled():
    return (_read(RUN, NAME) == _command() and _allowed("Run", NAME)
            or SHORTCUT.exists() and _allowed("StartupFolder", SHORTCUT.name))


def switch(on):
    """Puede dar OSError si Windows no deja cambiarlo."""
    if on:
        with winreg.CreateKey(winreg.HKEY_CURRENT_USER, RUN) as key:
            winreg.SetValueEx(key, NAME, 0, winreg.REG_SZ, _command())
        _delete(rf"{APPROVED}\Run", NAME)
    else:
        _delete(RUN, NAME)
    SHORTCUT.unlink(missing_ok=True)  # el acceso directo de antes: sobra en los dos casos
