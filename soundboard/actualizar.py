"""Mira en GitHub si hay una versión nueva de la app, la descarga y la instala encima."""
import ctypes
import hashlib
import json
import os
import subprocess
from pathlib import Path
from time import sleep

BASE = "https://github.com/Jmcanogar/app-claude/releases/download/soundboard/"
WAITS = 4, 10, 20  # segundos entre intentos: mientras se publica una versión, el archivo falta un momento
INSTALLER = "Instalar-Soundboard.exe"
WEB = "https://jmcanogar.github.io/app-claude/soundboard/"
HERE = Path(__file__).resolve().parent


def current():
    """Número de la versión instalada; None si se ejecuta desde el código, que no se actualiza así."""
    try:
        return int((HERE / "numero.txt").read_text())
    except (OSError, ValueError):
        return None


def _curl(url, target):
    """Otro camino, por si Windows no deja con el suyo: el curl que trae Windows 10 y 11."""
    curl = Path(os.environ.get("SystemRoot", r"C:\Windows")) / "System32" / "curl.exe"
    try:
        return subprocess.run([str(curl), "-fsSL", "--connect-timeout", "10", "--max-time", "300", "-o", str(target), url],
                              creationflags=subprocess.CREATE_NO_WINDOW, stdin=subprocess.DEVNULL,
                              capture_output=True).returncode == 0
    except OSError:
        return False


def _download(name, folder, waits=()):
    """waits: segundos de espera antes de cada nuevo intento."""
    folder.mkdir(parents=True, exist_ok=True)
    target = folder / name
    target.unlink(missing_ok=True)
    for wait in (0, *waits):
        sleep(wait)
        ctypes.windll.wininet.DeleteUrlCacheEntryW(BASE + name)  # Windows podría dar una copia guardada
        # lo descarga Windows, que ya trae las conexiones seguras
        code = ctypes.windll.urlmon.URLDownloadToFileW(None, BASE + name, str(target), 0, None)
        if code == 0 and target.exists() or _curl(BASE + name, target):
            return target
    raise RuntimeError(f"No se ha podido descargar. Prueba otra vez en un minuto (error {code & 0xFFFFFFFF:X}).")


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
    program = _download(INSTALLER, Path(folder), WAITS)
    if hashlib.sha256(program.read_bytes()).hexdigest() != version["sha256"]:
        latest = newer(folder)  # quizá ha salido otra desde que se miró
        if latest and hashlib.sha256(program.read_bytes()).hexdigest() == latest["sha256"]:
            return program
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
