"""Temas: los que vienen hechos y los que crea cada uno. De unos pocos colores salen todos los demás."""
import re

BACKGROUNDS = {"liso": "Liso", "degradado": "Degradado", "estrellas": "Estrellas", "ondas": "Ondas",
               "cuadricula": "Cuadrícula", "foto": "Foto"}
COLORS = {"bg": "Fondo", "panel": "Paneles", "accent": "Botones", "text": "Letras"}
PHOTO = re.compile(r"[0-9a-f]{16}\.[a-z0-9]{2,5}")  # las fotos se guardan con este nombre, nunca con el original


# la estética: forma, letra, bordes, color de las tarjetas y cómo se dibuja la onda de cada sonido
_BASE = {"font": "Segoe UI", "bold": "Segoe UI Semibold", "round": 1, "wave": "barras", "tint": 0, "border": True,
         "upper": False, "shadow": False, "stripe": False, "hollow": False}
STYLES = {
    "estudio": {**_BASE, "name": "Estudio"},
    "cristal": {**_BASE, "name": "Cristal", "font": "Segoe UI Semilight", "round": 1.8, "wave": "onda", "tint": 0.13},
    "arcade": {**_BASE, "name": "Arcade", "bold": "Consolas", "round": 0, "wave": "bloques",
               "upper": True, "shadow": True},
    "carrera": {**_BASE, "name": "Carrera", "font": "Bahnschrift", "bold": "Bahnschrift SemiBold", "round": 0.3,
                "wave": "finas", "upper": True, "stripe": True, "border": False},
    "revista": {**_BASE, "name": "Revista", "bold": "Georgia", "round": 0, "wave": "lineas", "hollow": True},
    "suave": {**_BASE, "name": "Suave", "font": "Trebuchet MS", "bold": "Trebuchet MS", "round": 2, "wave": "gruesas",
              "tint": 0.16, "border": False},
}
STYLE = "estudio"  # el de los temas creados antes de que existieran


def _theme(bg, panel, accent, text, pads, background="liso", dim=0.3, glass=0.25, style=STYLE):
    return {"bg": bg, "panel": panel, "accent": accent, "text": text, "pads": pads.split(), "background": background,
            "photo": None, "dim": dim, "glass": glass, "style": style}


DEFAULT = "Neón"
PRESETS = {
    "Neón": _theme("#0c0e15", "#141722", "#22d3ee", "#eceef6", "#38bdf8 #f472b6 #34d399 #fbbf24 #a78bfa #fb923c"),
    "Galaxia": _theme("#080b1c", "#131a38", "#7c9cff", "#e9edff", "#7c9cff #c084fc #5eead4 #f0abfc #93c5fd #fda4af",
                      "estrellas", 0.1, 0.3, "cristal"),
    "Retro": _theme("#140a26", "#25143f", "#ff4fa3", "#fbeaff", "#ff4fa3 #22d3ee #c084fc #ffb347 #7dd3fc #f9f871",
                    "cuadricula", 0.15, 0.3, "arcade"),
    "Bosque": _theme("#0c1510", "#15231b", "#7ddc8a", "#e8f3ea", "#7ddc8a #c5d86d #5fc9b0 #e0b15e #9ad1d4 #d98f6c",
                     "ondas", 0.15, 0.25, "suave"),
    "Atardecer": _theme("#1f0f1a", "#301a28", "#ff8f5a", "#ffeee6", "#ff8f5a #ff6b81 #ffc15e #d57eeb #ff9ebb #f4d58d",
                        "degradado", 0.1, 0.3, "cristal"),
    "Fuego": _theme("#0f0d0e", "#1c1819", "#ff4438", "#f6f1f0", "#ff4438 #ff8a3d #ffc145 #e8505b #d9d2d0 #ff6f61",
                    style="carrera"),
    "Negro": _theme("#000000", "#101010", "#f2f2f2", "#f2f2f2", "#f2f2f2 #c9c9c9 #a6a6a6 #dedede #b8b8b8 #969696",
                    style="revista"),
    "Claro": _theme("#e9edf5", "#ffffff", "#2563eb", "#1c2333", "#2563eb #db2777 #059669 #d97706 #7c3aed #ea580c"),
    "Algodón": _theme("#fbe4ef", "#fffafd", "#d6408a", "#43213a", "#d6408a #8b5cf6 #0ea5b7 #e0774f #4f7df0 #b04fc4",
                      "degradado", 0.25, 0.2, "suave"),
}


def rgb(color):
    return tuple(int(color[i:i + 2], 16) for i in (1, 3, 5))


def mix(color, amount, base):
    return "#" + "".join(f"{round(a * amount + b * (1 - amount)):02x}" for a, b in zip(rgb(color), rgb(base)))


def _light(color):
    channels = [c / 255 / 12.92 if c <= 10 else ((c / 255 + 0.055) / 1.055) ** 2.4 for c in rgb(color)]
    return sum(c * k for c, k in zip(channels, (0.2126, 0.7152, 0.0722)))


def contrast(one, other):
    """De 1 (no se distinguen) a 21."""
    high, low = sorted((_light(one), _light(other)), reverse=True)
    return (high + 0.05) / (low + 0.05)


def ink(color):
    """Letras oscuras o claras, las que mejor se lean sobre ese color."""
    return "#0a0c12" if contrast("#0a0c12", color) >= contrast("#ffffff", color) else "#ffffff"


def palette(theme):
    """Todos los colores de la app, con los nombres que usa app.py."""
    bg, panel, accent, text = (theme[k] for k in COLORS)
    colors = {"BG": bg, "PANEL": panel, "ACCENT": accent, "TEXT": text, "PADS": tuple(theme["pads"]),
              "CARD": mix(text, 0.07, panel), "HOVER": mix(text, 0.14, panel), "MUTED": mix(text, 0.68 if _light(panel) > 0.3 else 0.58, panel),
              "RED": "#fb5570", "GREEN": "#34d399", "YELLOW": "#fbbf24", "SIDE": mix(panel, 0.6, bg)}
    if _light(panel) > 0.3:  # sobre claro, los avisos necesitan tonos más oscuros
        colors.update(RED="#cf2743", GREEN="#0b8a5c", YELLOW="#9a6200")
    if {k: theme[k] for k in COLORS} == {k: PRESETS[DEFAULT][k] for k in COLORS}:
        colors.update(CARD="#1e2231", HOVER="#2a3044", MUTED="#8b93ab")
    style = STYLES[theme.get("style", STYLE)]
    return {**colors, "STYLE": style, "FONT": style["font"], "FONT_BOLD": style["bold"],
            "R": lambda radius: min(18, round(radius * style["round"]))}


def clean(theme):
    """Devuelve el tema si está bien, o None: puede venir de una copia de otra persona."""
    def color(value):
        return isinstance(value, str) and re.fullmatch(r"#[0-9a-fA-F]{6}", value)

    def share(value):
        return isinstance(value, (int, float)) and not isinstance(value, bool) and 0 <= value <= 1

    if not isinstance(theme, dict) or not all(color(theme.get(k)) for k in COLORS):
        return None
    pads = theme.get("pads")
    if not isinstance(pads, list) or len(pads) != 6 or not all(map(color, pads)):
        return None
    if not isinstance(theme.get("background"), str) or theme["background"] not in BACKGROUNDS:
        return None
    if not share(theme.get("dim")) or not share(theme.get("glass")):
        return None
    photo = theme.get("photo")
    if photo is not None and not (isinstance(photo, str) and PHOTO.fullmatch(photo)):
        return None
    style = theme.get("style", STYLE)
    if not isinstance(style, str) or style not in STYLES:
        style = STYLE
    return {**{k: theme[k] for k in (*COLORS, "pads", "background", "photo", "dim", "glass")}, "style": style}
