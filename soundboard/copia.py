"""Copia de los sonidos con sus teclas, apartados, volúmenes y recortes, en un solo archivo zip."""
import json
import os
import shutil
import zipfile
from pathlib import Path

import temas

BY_SOUND = ("keys", "volumes", "section_of", "trims", "favorites")
SETTINGS = "ajustes.json"
FOLDER = "sonidos/"
PHOTOS = "fondos/"
MAX_SIZE = 4 * 1024 ** 3  # descomprimido; por si el archivo está hecho para llenar el disco
NOT_A_COPY = "Ese archivo no es una copia de la Soundboard."


def _set(extra):
    return {extra} if isinstance(extra, str) else set(extra)


def settings_of(cfg, names, extra):
    """Los ajustes que van en la copia. El micro y los cascos no: cambian de un PC a otro."""
    wanted = set(names) | _set(extra)
    data = {part: {n: v for n, v in cfg[part].items() if n in wanted} for part in BY_SOUND}
    return json.dumps({"soundboard": 1, **data, "sections": cfg["sections"], "friends_gain": cfg["friends_gain"],
                       "theme": cfg["theme"], "themes": cfg["themes"],
                       "order": [n for n in cfg["order"] if n in wanted]}, ensure_ascii=False, indent=2)


def save(target, sounds, names, settings, photos=()):
    target = Path(target)
    draft = target.with_name(target.name + ".tmp")  # si falla a medias no estropea una copia anterior
    try:
        with zipfile.ZipFile(draft, "w") as pack:
            pack.writestr(SETTINGS, settings)
            for name in names:
                pack.write(Path(sounds) / name, FOLDER + name)
            for photo in photos:
                pack.write(photo, PHOTOS + photo.name)
        os.replace(draft, target)
    finally:
        draft.unlink(missing_ok=True)


def _number(value, low, high):
    return isinstance(value, (int, float)) and not isinstance(value, bool) and low <= value <= high


def _clean(raw, names, extra, valid_keys):
    """Se queda solo con lo que tiene sentido: el archivo puede venir de otra persona."""
    def part(name):
        value = raw.get(name)
        return value if isinstance(value, dict) else {}

    sections = []
    for section in raw.get("sections") if isinstance(raw.get("sections"), list) else []:
        if isinstance(section, str) and 0 < len(section) <= 24 and section.lower() not in [
                s.lower() for s in sections + ["General"]]:
            sections.append(section)
    themes = {n.strip(): temas.clean(t) for n, t in part("themes").items()
              if 0 < len(n.strip()) <= 20 and n.isprintable() and n not in temas.PRESETS and temas.clean(t)}
    order = raw.get("order") if isinstance(raw.get("order"), list) else []
    return {
        "keys": {n: c for n, c in part("keys").items() if n in names | _set(extra) and isinstance(c, list) and len(c) == 2
                 and all(type(x) is int for x in c) and 0 <= c[0] <= 7 and c[1] in valid_keys},
        "volumes": {n: v for n, v in part("volumes").items() if n in names and _number(v, 0, 10)},
        "section_of": {n: s for n, s in part("section_of").items() if n in names and s in sections},
        "trims": {n: t for n, t in part("trims").items() if n in names and isinstance(t, list) and len(t) == 2
                  and all(_number(x, 0, 1e6) for x in t) and t[0] < t[1]},
        "favorites": {n: True for n, on in part("favorites").items() if n in names and on is True},
        "sections": sections, "themes": themes,
        "theme": raw["theme"] if isinstance(raw.get("theme"), str) else None,
        "order": [n for n in dict.fromkeys(x for x in order if isinstance(x, str)) if n in names],
        "friends_gain": raw["friends_gain"] if _number(raw.get("friends_gain"), 0, 2) else None}


def load(source, folder, extensions, extra, valid_keys):
    """Saca los sonidos a una carpeta vacía. Devuelve (nombres, ajustes)."""
    folder = Path(folder)
    shutil.rmtree(folder, ignore_errors=True)
    folder.mkdir(parents=True)
    try:
        with zipfile.ZipFile(source) as pack:
            if pack.getinfo(SETTINGS).file_size > 10_000_000:
                raise RuntimeError(NOT_A_COPY)
            raw = json.loads(pack.read(SETTINGS))
            if not isinstance(raw, dict) or "soundboard" not in raw:
                raise RuntimeError(NOT_A_COPY)
            sounds = {}
            for info in pack.infolist():
                name = info.filename[len(FOLDER):]
                if (info.filename.startswith(FOLDER) and Path(name).suffix.lower() in extensions
                        and not set(name) & set('\\/:*?"<>|') and name.isprintable()):
                    sounds.setdefault(name.lower(), (name, info))
            photos = [info for info in pack.infolist() if info.filename.startswith(PHOTOS)
                      and temas.PHOTO.fullmatch(info.filename[len(PHOTOS):])]
            if sum(info.file_size for info in [*photos, *(info for _, info in sounds.values())]) > MAX_SIZE:
                raise RuntimeError("La copia es demasiado grande.")
            (folder / PHOTOS).mkdir()
            for name, info in [*sounds.values(), *((info.filename, info) for info in photos)]:
                with pack.open(info) as origin, open(folder / name, "wb") as target:
                    shutil.copyfileobj(origin, target)
    except (zipfile.BadZipFile, KeyError, ValueError, RecursionError):
        raise RuntimeError(NOT_A_COPY) from None
    names = [name for name, _ in sounds.values()]
    return names, _clean(raw, set(names), extra, valid_keys)
