"""Fondos de la ventana: dibujados aquí, o una foto que abre Windows (así no hace falta otra librería)."""
import ctypes
import random
import struct
import tkinter as tk
import zlib
from ctypes import byref, c_double, c_int, c_uint32, c_void_p, c_wchar_p

import numpy as np

from salida import _call, _guid, _release
from temas import mix, rgb

PHOTOS = (".jpg", ".jpeg", ".jfif", ".png", ".webp", ".bmp", ".gif", ".tif", ".tiff", ".heic", ".avif")
BGRA = "{6FDDC324-4E03-4BFE-B185-3D77768DC90F}"
MAX_PIXELS = 200_000_000


class _Variant(ctypes.Structure):  # PROPVARIANT con un número pequeño
    _fields_ = [("kind", ctypes.c_uint16), ("pad", ctypes.c_uint16 * 3), ("value", ctypes.c_uint64),
                ("more", ctypes.c_uint64)]


def _orientation(frame):
    """Cómo hay que girar la foto: los móviles la guardan tumbada y lo apuntan aparte."""
    reader = c_void_p()
    try:
        _call(frame, 8, byref(reader))
        value = _Variant()
        _call(reader, 5, c_wchar_p("/app1/ifd/{ushort=274}"), byref(value))
        return value.value & 0xFFFF if value.kind == 18 else 1
    except OSError:
        return 1  # no lo dice
    finally:
        _release(reader)


def _cover(size, width, height):
    """Medidas para que tape todo el hueco sin deformarse."""
    scale = max(width / size[0], height / size[1])
    return max(width, round(size[0] * scale)), max(height, round(size[1] * scale))


def read_photo(path, width, height, bg):
    """La foto recortada a esa medida, como matriz alto x ancho x 3. RuntimeError si no se puede abrir."""
    ole32 = ctypes.windll.ole32
    ready = ole32.CoInitializeEx(None, 2)
    opened = []

    def new():
        opened.append(c_void_p())
        return opened[-1]
    try:
        factory, decoder, frame, converter, scaler = (new() for _ in range(5))
        ctypes.oledll.ole32.CoCreateInstance(byref(_guid("{CACAF262-9370-4615-A13B-9F5539DA4C0A}")), None, 1,
                                             byref(_guid("{EC5EC8A9-C395-4314-9C77-54D7A935FF70}")), byref(factory))
        _call(factory, 3, c_wchar_p(str(path)), None, c_uint32(0x80000000), c_int(0), byref(decoder))
        _call(decoder, 13, c_uint32(0), byref(frame))
        w, h = c_uint32(), c_uint32()
        _call(frame, 3, byref(w), byref(h))
        if not w.value or not h.value or w.value * h.value > MAX_PIXELS:
            raise RuntimeError("Esa foto es demasiado grande.")
        turn = _orientation(frame)
        sideways = turn in (5, 6, 7, 8)
        size = _cover((w.value, h.value), *((height, width) if sideways else (width, height)))
        if size[0] * size[1] > MAX_PIXELS // 4:
            raise RuntimeError("Esa foto es demasiado alargada.")
        _call(factory, 11, byref(scaler))
        _call(scaler, 8, frame, c_uint32(size[0]), c_uint32(size[1]), c_int(3))
        _call(factory, 10, byref(converter))
        _call(converter, 8, scaler, byref(_guid(BGRA)), c_int(0), None, c_double(0), c_int(0))
        data = np.empty((size[1], size[0], 4), dtype=np.uint8)
        _call(converter, 7, None, c_uint32(size[0] * 4), c_uint32(data.nbytes), c_void_p(data.ctypes.data))
    except OSError:
        raise RuntimeError("No se puede abrir esa foto. Prueba con un JPG o un PNG.") from None
    finally:
        for pointer in reversed(opened):
            _release(pointer)
        if ready >= 0:
            ole32.CoUninitialize()
    if turn in (2, 4, 5, 7):
        data = data[:, ::-1]
    data = np.rot90(data, {3: 2, 4: 2, 5: 1, 6: 3, 7: 3, 8: 1}.get(turn, 0))
    top, left = (data.shape[0] - height) // 2, (data.shape[1] - width) // 2
    data = data[top:top + height, left:left + width].astype(np.float32)
    alpha = data[..., 3:] / 255
    return data[..., 2::-1] * alpha + np.array(rgb(bg), dtype=np.float32) * (1 - alpha)


def _vec(color):
    return np.array(rgb(color), dtype=np.float32)


def draw(kind, width, height, theme):
    """Uno de los fondos dibujados, con los colores del tema."""
    y, x = np.mgrid[0:height, 0:width].astype(np.float32)
    bg, accent, second, third = (_vec(c) for c in (theme["bg"], theme["accent"], theme["pads"][1], theme["pads"][4]))

    def paint(image, color, amount):
        return image + (color - image) * np.clip(amount, 0, 1)[..., None]

    image = np.broadcast_to(bg, (height, width, 3)).copy()
    if kind == "degradado":
        across = (x / width + y / height) / 2
        image = paint(image, accent, 0.5 * np.clip(1 - across * 1.7, 0, 1))
        image = paint(image, third, 0.5 * np.clip(across * 1.7 - 0.7, 0, 1))
    elif kind == "estrellas":
        for color, cx, cy, size in ((accent, 0.2, 0.75, 0.55), (second, 0.85, 0.3, 0.5)):  # nebulosas
            far = np.hypot((x / width - cx), (y / height - cy) * height / width) / size
            image = paint(image, color, 0.3 * np.clip(1 - far, 0, 1) ** 2)
        dice = random.Random(7)  # siempre el mismo cielo
        for _ in range(width * height // 3500):
            px, py, radius = dice.randrange(width), dice.randrange(height), dice.choice((0.6, 0.7, 0.8, 1.1, 1.6))
            near = slice(max(0, py - 4), py + 5), slice(max(0, px - 4), px + 5)
            glow = np.exp(-((x[near] - px) ** 2 + (y[near] - py) ** 2) / (2 * radius ** 2)) * dice.uniform(0.35, 1)
            image[near] = paint(image[near], _vec(theme["text"]), glow)
    elif kind == "ondas":
        for i, color in enumerate((accent, second, third, accent)):
            line = height * (0.3 + 0.18 * i) + height * 0.07 * (
                np.sin(x / width * (5 + i) + i * 1.9) + 0.5 * np.sin(x / width * (11 - i) + i))
            image = paint(image, color, 0.13 * np.clip(y - line, 0, 1))
    elif kind == "cuadricula":
        horizon = height * 0.45
        far = np.hypot(x - width / 2, (y - horizon) * 1.3) / (width * 0.5)
        image = paint(image, second, 0.35 * np.clip(1 - far, 0, 1) ** 2)
        depth = np.maximum(y - horizon, 0.5) / (height - horizon)
        thick = 1.3 / np.maximum(y - horizon, 1)
        across = (x - width / 2) / width / depth * 5
        rows = 1.2 / depth
        lines = np.maximum(np.clip(1.2 - np.abs(across - np.round(across)) / (thick * 2.6 * height / width), 0, 1),
                           np.clip(1.2 - np.abs(rows - np.round(rows)) / (thick * 1.2 / depth), 0, 1))
        image = paint(image, accent, np.where(y > horizon, 0.6 * lines * np.clip(depth * 3, 0, 1), 0))
        image = paint(image, accent, np.clip(1.5 - np.abs(y - horizon), 0, 1))
    # un poco de grano: sin él, los degradados suaves salen a franjas
    grain = np.array(random.Random(1).choices(range(-8, 9), k=4096), dtype=np.float32) / 16
    return image + np.resize(grain, height * width + height)[:height * width].reshape(height, width, 1)


def pixels(theme, folder, width, height):
    """El fondo del tema con su intensidad, como archivo PPM; None si es liso. Vale en cualquier hilo."""
    if theme["background"] == "liso" or (theme["background"] == "foto" and not theme["photo"]):
        return None
    if theme["background"] == "foto":
        image = read_photo(folder / theme["photo"], width, height, theme["bg"])
    else:
        image = draw(theme["background"], width, height, theme)
    image = image + (_vec(theme["bg"]) - image) * theme["dim"]
    return b"P6 %d %d 255\n" % (width, height) + np.clip(image + 0.5, 0, 255).astype(np.uint8).tobytes()


def picture(theme, folder, width, height):
    data = pixels(theme, folder, width, height)
    return data and tk.PhotoImage(data=data, format="ppm")


def rounded(width, height, radius, fill, border=None, alpha=1.0):
    """Rectángulo de esquinas redondas, con bordes suaves y tan transparente como se pida."""
    def inside(r, inset):
        x = np.abs(np.arange(width) + 0.5 - width / 2) - (width / 2 - inset - r)
        y = np.abs(np.arange(height) + 0.5 - height / 2)[:, None] - (height / 2 - inset - r)
        far = np.hypot(np.maximum(x, 0), np.maximum(y, 0)) + np.minimum(np.maximum(x, y), 0) - r
        return np.clip(0.5 - far, 0, 1)

    outer = inside(radius, 0)
    image = np.empty((height, width, 4), dtype=np.float32)
    image[..., :3] = rgb(fill)
    image[..., 3] = outer * alpha * 255
    if border:
        edge = (outer - inside(max(radius - 1, 0), 1)).clip(0, 1)[..., None]
        image[..., :3] += (np.array(rgb(border), dtype=np.float32) - image[..., :3]) * edge
        image[..., 3] = outer * 255 * (alpha + (1 - alpha) * 0.6 * edge[..., 0])
    raw = np.zeros((height, 1 + width * 4), dtype=np.uint8)  # cada línea de un PNG empieza por su filtro: 0
    raw[:, 1:] = (image + 0.5).astype(np.uint8).reshape(height, -1)

    def chunk(kind, data):
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data))
    return tk.PhotoImage(format="png", data=b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(
        ">2I5B", width, height, 8, 6, 0, 0, 0)) + chunk(b"IDAT", zlib.compress(raw.tobytes(), 1)) + chunk(b"IEND", b""))
