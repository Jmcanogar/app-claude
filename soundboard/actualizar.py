"""Mira en GitHub si hay una versión nueva de la app, la descarga y la instala encima."""
import ctypes
import hashlib
import json
import os
import subprocess
from pathlib import Path

BASE = "https://github.com/Jmcanogar/app-claude/releases/download/soundboard/"
INSTALLER = "Instalar-Soundboard.exe"
WEB = "https://jmcanogar.github.io/app-claude/soundboard/"
HERE = Path(__file__).resolve().parent


def current():
    """Número de la versión instalada; None si se ejecuta desde el código, que no se actualiza así."""
    try:
        return int((HERE / "numero.txt").read_text())
    except (OSError, ValueError):
        return None


def _download(name, folder):
    folder.mkdir(parents=True, exist_ok=True)
    target = folder / name
    target.unlink(missing_ok=True)
    ctypes.windll.wininet.DeleteUrlCacheEntryW(BASE + name)  # Windows podría dar una copia guardada
    # lo descarga Windows, que ya trae las conexiones seguras
    if ctypes.windll.urlmon.URLDownloadToFileW(None, BASE + name, str(target), 0, None) != 0:
        raise RuntimeError("No se ha podido descargar. Revisa tu conexión a internet.")
    return target


def newer(folder):
    """{"numero", "sha256"} de la versión publicada si es más nueva que esta; si no, None."""
    mine = current()
    if mine is None:
        return None
    data = json.loads(_download("version.json", Path(folder)).read_text(encoding="utf-8-sig"))
    found = {"numero": int(data["numero"]), "sha256": str(data["sha256"]).lower()}
    return found if found["numero"] > mine else None


def fetch(folder, version):
    """Descarga el instalador y comprueba que es exactamente el publicado."""
    program = _download(INSTALLER, Path(folder))
    if hashlib.sha256(program.read_bytes()).hexdigest() != version["sha256"]:
        program.unlink()
        raise RuntimeError("La descarga no ha llegado bien. Prueba dentro de un rato.")
    return program


def install(program):
    """Abre el instalador, que cierra esta app, cambia sus archivos y la vuelve a abrir."""
    env = {k: v for k, v in os.environ.items() if not k.startswith("_PYI")}
    env["PYINSTALLER_RESET_ENVIRONMENT"] = "1"  # si no, la app nueva se creería parte de esta
    ctypes.windll.kernel32.SetDllDirectoryW(None)
    subprocess.Popen([str(program), "/SILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/REABRIR=1"],
                     cwd=str(program.parent), env=env)
