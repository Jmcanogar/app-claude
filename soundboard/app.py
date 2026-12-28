"""Soundboard: mete memes por el micro para que se oigan en Discord."""
import ctypes
import filecmp
import gc
import hashlib
import json
import math
import os
import queue
import shutil
import sys
import threading
import tkinter as tk
import unicodedata
import webbrowser
from ctypes import wintypes
from pathlib import Path
from time import monotonic, strftime, time
from tkinter import filedialog, messagebox
from types import SimpleNamespace

import customtkinter as ctk
import sounddevice as sd

import actualizar
import arranque
import atajos
import audio
import bandeja
import comprobar
import copia
import cortina
import fondo
import lateral
import personalizar
import rapido
import temas
import vbcable
from tablero import Board, Caption, Player, paint_widget

HERE = Path(__file__).resolve().parent
# instalada como programa, los sonidos y ajustes van aparte: así sobreviven a actualizar o desinstalar
DATA = Path(os.environ["APPDATA"]) / "Soundboard" if getattr(sys, "frozen", False) else HERE
SOUNDS = DATA / "sonidos"
CONFIG = DATA / "config.json"
PHOTOS = DATA / "fondos"
SOUNDS_URL = "https://www.myinstants.com/es/index/es/"
STOP = "__parar__"
MENU = "__menu__"
PREVIEW = "__recorte__"  # lo que suena al probar un recorte
HIDDEN = "--oculta"  # arrancar en segundo plano, para el inicio de Windows
UPDATED = "--actualizada"  # la abre el instalador al terminar de actualizarla

# BG, PANEL, SIDE, CARD, HOVER, ACCENT, RED, GREEN, YELLOW, MUTED, TEXT y PADS (colores), FONT y FONT_BOLD (letras),
# STYLE (la estética) y R (redondea las esquinas como toca): cambian con el tema
globals().update(temas.palette(temas.PRESETS[temas.DEFAULT]))
FONT_ICON = "Segoe MDL2 Assets"
ICONS = {"mic": "\ue720", "cable": "\ue8bd", "phones": "\ue7f6", "folder": "\ued25", "reload": "\ue72c", "copy": "\ue74e", "stop": "\ue71a", "play": "\uf5b0", "sound": "\ue767", "book": "\ue736", "theme": "\ue790", "photo": "\ueb9f", "menu": "\ue8fd", "help": "\ue897", "keys": "\ue765", "gear": "\ue713", "yes": "\ue73e", "no": "\ue711", "info": "\ue946", "star": "\ue734", "starred": "\ue735", "more": "\ue712", "add": "\ue710"}
SEGMENTS = 40

MOD_ALT, MOD_CTRL, MOD_SHIFT, MOD_NOREPEAT = 1, 2, 4, 0x4000
MOUSE = {5: "Ratón lateral 1", 6: "Ratón lateral 2", 4: "Clic de rueda"}
KEY_NAMES = {**MOUSE, **{0x70 + i: f"F{i + 1}" for i in range(24)},
             **{0x60 + i: f"Num {i}" for i in range(10)},
             0x6A: "Num *", 0x6B: "Num +", 0x6D: "Num -", 0x6E: "Num .", 0x6F: "Num /",
             **{c: chr(c) for c in range(0x30, 0x3A)}, **{c: chr(c) for c in range(0x41, 0x5B)}}
ALONE_OK = set(MOUSE) | set(range(0x60, 0x70)) | set(range(0x70, 0x88))  # F1-F24 y teclado numérico


def key_label(combo):
    if not combo:
        return "Poner tecla"
    mods, vk = combo
    parts = [n for bit, n in ((MOD_CTRL, "Ctrl"), (MOD_ALT, "Alt"), (MOD_SHIFT, "Shift")) if mods & bit]
    return " + ".join(parts + [KEY_NAMES[vk]])


def blend(color, amount, base=None):
    """Mezcla un color con el fondo: 1 es el color puro, 0 el fondo."""
    return temas.mix(color, amount, base or BG)


def to_volume(position):
    """Del deslizador (0 a 2) al volumen: la mitad izquierda llega al normal y la derecha hasta 10 veces más."""
    return position if position <= 1 else 10 ** (position - 1)


def to_position(volume):
    return volume if volume <= 1 else min(2.0, 1 + math.log10(volume))


def plain(text):
    """Texto sin mayúsculas, acentos ni guiones, para buscar."""
    text = unicodedata.normalize("NFD", text.lower().replace("-", " ").replace("_", " "))
    return "".join(c for c in text if not unicodedata.combining(c))


class Tip:
    """Explicación que sale al dejar el ratón quieto encima de algo."""

    def __init__(self, widget, text):
        self.widget, self.text, self.window, self.timer = widget, text, None, None
        widget.bind("<Enter>", self.wait, add="+")
        for event in ("<Leave>", "<ButtonPress-1>"):
            widget.bind(event, self.hide, add="+")

    def wait(self, _event):
        self.hide()
        self.timer = self.widget.after(600, self.show)

    def show(self):
        self.timer = None
        self.window = window = tk.Toplevel(self.widget, bg=HOVER)
        window.withdraw()
        window.overrideredirect(True)
        window.attributes("-topmost", True)
        tk.Label(window, text=self.text, bg=CARD, fg=TEXT, font=(FONT, 10), justify="left", padx=10, pady=6,
                 wraplength=320).pack(padx=1, pady=1)
        window.update_idletasks()
        x = min(self.widget.winfo_rootx(), window.winfo_screenwidth() - window.winfo_reqwidth() - 8) \
            if self.widget.winfo_rootx() >= 0 else self.widget.winfo_rootx()
        window.geometry(f"+{x}+{self.widget.winfo_rooty() + self.widget.winfo_height() + 6}")
        window.deiconify()

    def hide(self, _event=None):
        if self.timer:
            self.widget.after_cancel(self.timer)
        if self.window:
            self.window.destroy()
        self.timer = self.window = None


class FileOperation(ctypes.Structure):  # SHFILEOPSTRUCTW
    _fields_ = [("hwnd", wintypes.HWND), ("func", wintypes.UINT), ("source", ctypes.c_void_p),
                ("target", ctypes.c_void_p), ("flags", wintypes.WORD), ("aborted", wintypes.BOOL),
                ("mappings", ctypes.c_void_p), ("title", wintypes.LPCWSTR)]


def downloads_folder():
    """La carpeta Descargas, aunque el usuario la haya movido a otro disco."""
    guid = (ctypes.c_byte * 16)()
    ctypes.windll.ole32.CLSIDFromString("{374DE290-123F-4565-9164-39C4925E467B}", ctypes.byref(guid))
    found = ctypes.c_wchar_p()
    if ctypes.windll.shell32.SHGetKnownFolderPath(ctypes.byref(guid), 0, None, ctypes.byref(found)) == 0:
        return Path(found.value)
    return Path.home() / "Downloads"


def recycle(path):
    """Manda un archivo a la Papelera. Devuelve si lo ha conseguido."""
    source = ctypes.create_unicode_buffer(str(path) + "\0")  # la lista de rutas acaba en doble nulo
    # borrar, con papelera, sin preguntar ni avisos, salvo que no quepa en la papelera
    operation = FileOperation(None, 3, ctypes.addressof(source), None, 0x0040 | 0x0010 | 0x0004 | 0x0400 | 0x4000)
    return ctypes.windll.shell32.SHFileOperationW(ctypes.byref(operation)) == 0 and not path.exists()


class MouseButton:
    """Detecta cada pulsación de un botón mirando su estado, porque RegisterHotKey no admite ratón."""

    def __init__(self, vk):
        self.vk = vk
        self.was_down = True  # si ya estaba pulsado al empezar, no cuenta
        ctypes.windll.user32.GetAsyncKeyState(vk)

    def pressed(self):
        state = ctypes.windll.user32.GetAsyncKeyState(self.vk)
        down = bool(state & 0x8000)
        # el bit 1 avisa de un clic tan corto que ya ha terminado
        new = not self.was_down and (down or bool(state & 1))
        self.was_down = down
        return new


def held_mods():
    state = ctypes.windll.user32.GetAsyncKeyState
    return sum(bit for bit, vk in ((MOD_CTRL, 0x11), (MOD_ALT, 0x12), (MOD_SHIFT, 0x10)) if state(vk) & 0x8000)


HOOKPROC = ctypes.WINFUNCTYPE(ctypes.c_ssize_t, ctypes.c_int, wintypes.WPARAM, wintypes.LPARAM)
hooks = ctypes.WinDLL("user32")
hooks.SetWindowsHookExW.argtypes = [ctypes.c_int, HOOKPROC, wintypes.HINSTANCE, wintypes.DWORD]
hooks.SetWindowsHookExW.restype = wintypes.HHOOK
hooks.UnhookWindowsHookEx.argtypes = [wintypes.HHOOK]
hooks.CallNextHookEx.argtypes = [wintypes.HHOOK, ctypes.c_int, wintypes.WPARAM, wintypes.LPARAM]
hooks.CallNextHookEx.restype = ctypes.c_ssize_t
WHEEL_DOWN, WHEEL_UP, SIDE_DOWN, SIDE_UP = 0x0207, 0x0208, 0x020B, 0x020C
WM_HOTKEY, WM_TIMER, WM_CHANGED, WM_CLICK = 0x0312, 0x0113, 0x8001, 0x8002


class MouseEvent(ctypes.Structure):  # MSLLHOOKSTRUCT
    _fields_ = [("point", wintypes.POINT), ("data", wintypes.DWORD), ("flags", wintypes.DWORD),
                ("time", wintypes.DWORD), ("extra", ctypes.c_size_t)]


class Hotkeys(threading.Thread):
    """Atajos globales: funcionan aunque estés en un juego o en Discord, y no llegan a ningún otro programa."""

    def __init__(self, on_press, on_fail):
        super().__init__(daemon=True)
        self.on_press, self.on_fail = on_press, on_fail
        self.requests = queue.Queue()
        self.ident_win = None
        self.mouse, self.swallowed, self.clicked = {}, set(), queue.SimpleQueue()
        self.hook, self.proc = None, HOOKPROC(self._on_mouse)  # se guarda para que Python no lo borre

    def set(self, bindings):
        self.requests.put(dict(bindings))
        if self.ident_win:
            hooks.PostThreadMessageW(self.ident_win, WM_CHANGED, 0, 0)

    def _match(self, vk):
        """Atajo que toca con ese botón. Si hay varios, el que pide más teclas (Ctrl + lateral antes que lateral)."""
        held = held_mods()
        options = [(bin(mods).count("1"), name) for name, (mods, button) in self.mouse.items()
                   if button == vk and mods & held == mods]
        return max(options)[1] if options else None

    def _on_mouse(self, code, message, data):
        """Windows pregunta aquí antes de dar cada clic a nadie. Devolver 1 lo para. Tiene que ser rápido."""
        if code == 0 and WHEEL_DOWN <= message <= SIDE_UP:
            vk = 4
            if message >= SIDE_DOWN:
                vk = 4 + (MouseEvent.from_address(data).data >> 16)
            if message in (WHEEL_DOWN, SIDE_DOWN):
                name = self._match(vk)
                if name:
                    self.swallowed.add(vk)
                    self.clicked.put(name)
                    hooks.PostThreadMessageW(self.ident_win, WM_CLICK, 0, 0)
                    return 1
                self.swallowed.discard(vk)
            elif message in (WHEEL_UP, SIDE_UP) and vk in self.swallowed:  # el navegador retrocede al soltar
                self.swallowed.discard(vk)
                return 1
        return hooks.CallNextHookEx(None, code, message, data)

    def _set_hook(self, wanted):
        if self.hook:
            hooks.UnhookWindowsHookEx(self.hook)
        self.hook = hooks.SetWindowsHookExW(14, self.proc, None, 0) if wanted else None  # WH_MOUSE_LL

    def run(self):
        user32 = ctypes.windll.user32
        msg = wintypes.MSG()
        active, buttons = {}, []
        user32.PeekMessageW(ctypes.byref(msg), None, 0, 0, 0)  # crea la cola de mensajes del hilo
        self.ident_win = threading.get_native_id()
        ctypes.windll.kernel32.SetThreadPriority(ctypes.c_void_p(-2), 15)  # el ratón pasa por aquí: sin esperas
        user32.SetTimer(None, 0, 15, None)
        while user32.GetMessageW(ctypes.byref(msg), None, 0, 0) > 0:
            bindings = None
            while not self.requests.empty():
                bindings = self.requests.get()
            if bindings is not None:
                self.mouse = {name: combo for name, combo in bindings.items() if combo[1] in MOUSE}
                buttons = [MouseButton(vk) for vk in {combo[1] for combo in self.mouse.values()}]
                if self.mouse and not self.hook:
                    self._set_hook(True)
                for ident in active:
                    user32.UnregisterHotKey(None, ident)
                active = {}
                keys = {name: combo for name, combo in bindings.items() if name not in self.mouse}
                for ident, (name, (mods, vk)) in enumerate(keys.items(), start=1):
                    if user32.RegisterHotKey(None, ident, mods | MOD_NOREPEAT, vk):
                        active[ident] = name
                    else:
                        self.on_fail(key_label((mods, vk)))
            if msg.message == WM_HOTKEY and msg.wParam in active:
                self.on_press(active[msg.wParam])
            while not self.clicked.empty():
                self.on_press(self.clicked.get())
            if self.hook and not self.mouse and not self.swallowed:  # sin atajos de ratón no hace falta
                self._set_hook(False)
            if msg.message == WM_TIMER:
                # Un atajo parado no cuenta como pulsado. Si aquí se ve uno, Windows ha dejado de avisar: se vuelve a pedir
                for button in buttons:
                    name = button.pressed() and self._match(button.vk)
                    if name:
                        self._set_hook(True)
                        self.on_press(name)


class App(ctk.CTk):
    STOP, MENU, key_label = STOP, MENU, staticmethod(key_label)

    def __init__(self, hidden=False):
        # Python limpia la memoria desde cualquier hilo. Si le toca al del audio y hay restos de la ventana,
        # el audio espera a la ventana y la ventana al audio: aquí solo limpia la ventana, en _clean_memory
        gc.disable()
        super().__init__(fg_color=BG)
        self.title("Soundboard")
        self.geometry("1160x780")
        self.minsize(960, 640)
        self.iconbitmap(str(HERE / "icono.ico"))
        SOUNDS.mkdir(parents=True, exist_ok=True)
        self.cfg = {"keys": {}, "mic": None, "cable": None, "phones": None,
                    "mic_gain": 1.0, "friends_gain": 0.3, "phones_gain": 0.4, "gate": -42.0,
                    "voice_only": True, "volumes": {}, "tray_told": False, "background": True, "menu_given": False,
                    "quick_place": "centro", "quick_size": "normal", "quick_spot": None,
                    "sections": [], "section_of": {}, "favorites": {}, "order": [], "size": None,
                    "guide": None, "windows_audio": None, "trims": {}, "wide": False, "discord_told": False, "theme": temas.DEFAULT, "themes": {}}
        try:
            saved = json.loads(CONFIG.read_text(encoding="utf-8"))
            self.cfg.update({"discord_told": True, **saved})  # quien ya la usaba no necesita la guía
        except (OSError, ValueError):
            pass
        self.cfg["themes"] = {n: good for n, t in self.cfg["themes"].items() if (good := temas.clean(t))}
        self._load_theme()
        if self.cfg["size"]:
            self.geometry(self.cfg["size"])
        if not self.cfg["wide"]:  # la barra lateral necesita algo más de ancho que la ventana de antes
            self.cfg["wide"] = True
            self.cfg["size"] = None
            self.geometry("1160x780")
        self.engine = audio.Engine()
        for gain in ("mic_gain", "friends_gain", "phones_gain", "gate", "voice_only"):
            setattr(self.engine, gain, self.cfg[gain])
        self.engine.volumes.update(self.cfg["volumes"])
        self.save_timer = None
        self.volume_pop = self.volume_button = self.menu_pop = None
        self.menu_time = 0
        self.last_size = None
        self.query = ""  # lo que se está buscando
        self.search_timer = self.hover = None
        self.status_time = None  # cuándo borrar el aviso de abajo
        self.downloads = None    # carpeta que se vigila tras pulsar «Descargar sonidos»
        self.downloads_from = self.downloads_until = 0
        self.downloads_seen, self.offered, self.toast = {}, [], None
        self.guide = self.trim = self.custom = self.logo = self.quick = None
        self.view, self.custom_from = "sonidos", None  # pestaña abierta, y desde cuál se entró a personalizar
        self.photo = self.photo_key = self.photo_timer = self.place_timer = None
        self.update_state = None  # texto del aviso de versión nueva y si está trabajando
        self.version = None  # versión nueva que se puede instalar
        self.section = None  # apartado que se está viendo; None es «General»
        self.drag = self.hover_timer = None
        self.curtain = cortina.Curtain(self)
        self.rescale = None
        self.discord_mic = None  # el micro que usa Discord, si no es el cable
        self.discord_wait = 0
        self.checking = False  # mientras se comprueba el sonido no se puede volver a conectar
        self.devices = {"mics": {}, "phones": {}, "cables": {}, "default_mic": None, "default_phones": None, "default_cable": None}
        self.cache, self.waves = {}, {}  # el audio de cada sonido y la forma de su onda
        self.cache_lock = threading.Lock()
        self.ui_queue = queue.Queue()
        self.files = None
        self.capturing = None

        self.actions = queue.Queue()  # lo que piden otros hilos; lo hace _tick
        if not self.cfg["menu_given"]:  # el menú rápido ya viene con su atajo; luego se puede cambiar o quitar
            self.cfg["menu_given"] = True
            if [MOD_ALT, 0x51] not in self.cfg["keys"].values():
                self.cfg["keys"].setdefault(MENU, [MOD_ALT, 0x51])
        self._build()
        self.hotkeys = Hotkeys(self.trigger, lambda key: self.say(
            f"La tecla {key} ya la usa otro programa, pon otra", YELLOW))
        self.hotkeys.start()
        self.signature = audio.device_signature()
        self.devices_changed = self.audio_errors = False
        self.last_refresh = self.retry_wait = 0
        self.refresh_devices()
        self.after(2000, self._watch_audio)
        self._watch_folder()
        self._apply_keys()
        self.bind("<KeyPress>", self._on_key)
        self.bind("<Control-f>", self._focus_search)
        self.bind("<Button-1>", self._click_away, add="+")
        self.bind("<MouseWheel>", self._click_away, add="+")
        self.bind("<MouseWheel>", self._wheel, add="+")
        self.bind("<Button-3>", self._click_away, add="+")
        self.bind("<Configure>", self._resized, add="+")
        # la bandeja vive en otro hilo: deja aquí lo que hay que hacer y _tick lo ejecuta
        self.tray = bandeja.Tray(HERE / "icono.ico", lambda: self.actions.put(self._show),
                                 self.engine.stop_all, lambda: self.actions.put(self._quit))
        tray_ok = self.tray.start()
        self.protocol("WM_DELETE_WINDOW", self._close)
        if hidden and tray_ok:
            self.withdraw()
        else:
            self.after(200, self._first_guide)
        self.after(3000, self._clean_memory, True)
        if UPDATED in sys.argv:
            self.say(f"Actualizada a la versión 1.{actualizar.current()}", GREEN)
        self.after(3000, self._look_for_update)
        self._tick()
        self._paint_title_bar()

    def _paint_title_bar(self):
        """Windows 11: la barra del título, del color de la app."""
        hwnd = wintypes.HWND(int(self.wm_frame(), 16))
        for attribute, color in ((35, BG), (36, TEXT)):
            value = wintypes.DWORD(int(color[5:7] + color[3:5] + color[1:3], 16))
            ctypes.windll.dwmapi.DwmSetWindowAttribute(hwnd, attribute, ctypes.byref(value), 4)

    # --- interfaz ---
    def _button(self, parent, text, command, color=None, **options):
        """Botón macizo si lleva color, o apagado con borde si no."""
        if color:
            style = {"fg_color": color, "hover_color": blend(color, 0.75), "text_color": temas.ink(color)}
        else:
            style = {"fg_color": CARD, "hover_color": HOVER, "text_color": TEXT}
        return ctk.CTkButton(parent, text=text, command=command, corner_radius=R(8),
                             **{"height": 36, "font": ctk.CTkFont(FONT_BOLD, 14), **style, **options})

    def _slider(self, parent, low, high, value, color, command):
        slider = ctk.CTkSlider(parent, from_=low, to=high, height=16, fg_color=CARD, progress_color=color,
                               button_color=TEXT, button_hover_color=color, command=command)
        slider.set(value)
        return slider

    def _number(self, parent, color, limit, apply, done):
        """Casilla de porcentaje: se aplica según escribes; si no es un número, no hace nada."""
        entry = ctk.CTkEntry(parent, width=48, height=28, corner_radius=min(8, R(6)), border_width=1, border_color=HOVER,
                             fg_color=BG, text_color=TEXT, font=ctk.CTkFont(FONT_BOLD, 14), justify="center")

        def show(value):
            entry.delete(0, "end")
            entry.insert(0, f"{value * 100:.0f}")
            entry.value = value

        def typed(_event=None):
            text = entry.get().strip().rstrip("%")
            if text.isdecimal():
                entry.value = min(int(text), limit) / 100
                apply(entry.value)

        def accept(_event):
            typed()
            show(entry.value)
            done()

        def leave(_event):
            show(entry.value)
            self._apply_keys()

        entry.show = show
        entry.bind("<KeyRelease>", typed)
        entry.bind("<Return>", accept)
        entry.bind("<KP_Enter>", accept)
        entry.bind("<Escape>", lambda _event: done())
        # si no, escribir con el teclado numérico lanzaría los sonidos que usen esas teclas
        entry.bind("<FocusIn>", lambda _event: self.hotkeys.set({}))
        entry.bind("<FocusOut>", leave)
        return entry

    def _switch(self, parent, text, command):
        return ctk.CTkSwitch(parent, text=text, command=command, font=ctk.CTkFont(FONT, 14),
                             text_color=TEXT, fg_color=CARD, progress_color=GREEN, button_color=TEXT)

    def _build(self):
        self.grid_columnconfigure(1, weight=1)
        self.grid_rowconfigure(6, weight=1)
        small = ctk.CTkFont(FONT, 13)
        self.back = tk.Canvas(self, bg=BG, highlightthickness=0, bd=0)  # el fondo, detrás de todo
        self.back.place(x=0, y=0, relwidth=1, relheight=1)
        scale = self._get_window_scaling()

        if not self.logo:  # se lee una sola vez: cambiar de tema no depende del disco
            self.logo = tk.PhotoImage(file=str(HERE / "icono.png")).subsample(1)
        number = actualizar.current()
        self.side = lateral.Side(self, self.theme, scale, FONT, FONT_BOLD, FONT_ICON, self.logo,
                                 f"1.{number}  ·  Buscar actualización" if number else "Soundboard para Discord",
                                 number and self._search_update)
        self.side.grid(row=0, column=0, rowspan=9, sticky="nsew")
        self.view_buttons = {
            "atajos": self.side.add(self.side.foot, ICONS["keys"], "Atajos", lambda: self._open_view("atajos")),
            "config": self.side.add(self.side.foot, ICONS["gear"], "Configuración", lambda: self._open_view("config"))}
        self.side.add(self.side.foot, ICONS["theme"], "Temas y fondo", self._toggle_custom)

        head = ctk.CTkFrame(self, fg_color="transparent")
        head.grid(row=0, column=1, sticky="ew", padx=20, pady=(16, 0))
        head.grid_columnconfigure(0, weight=1)
        self.head_title = Caption(head, (FONT_BOLD, -round(24 * scale)), TEXT, BG, height=round(31 * scale))
        self.head_title.grid(row=0, column=0, sticky="ew")
        self.head_note = Caption(head, (FONT, -round(13 * scale)), MUTED, BG, height=round(18 * scale))
        self.head_note.grid(row=1, column=0, sticky="ew")
        self.section_button = self._button(head, ICONS["more"], None, width=36, font=ctk.CTkFont(FONT_ICON, 15))
        self.section_button.bind("<ButtonRelease-1>", lambda e: self._section_menu(e, self.section), add="+")
        self.section_button.grid(row=0, column=1, rowspan=2, padx=(8, 0))
        Tip(self.section_button, "Cambiar el nombre de este apartado, moverlo o borrarlo.")
        actions = ctk.CTkFrame(head, fg_color="transparent")
        actions.grid(row=0, column=3, rowspan=2)
        for column, (text, command, color, width, tip) in enumerate((
                ("Descargar", self._download, None, 100, "Abre MyInstants. Cuando descargues un mp3, la app te ofrecerá añadirlo."),
                ("Añadir sonidos", self._add, ACCENT, 130, "Elige uno o varios archivos de tu PC."))):
            button = self._button(actions, text, command, color, width=width)
            button.grid(row=0, column=column, padx=(8, 0))
            Tip(button, tip)
        self.search = ctk.CTkEntry(head, width=200, height=36, corner_radius=R(8), border_width=1, border_color=HOVER,
                                   fg_color=PANEL, text_color=TEXT, placeholder_text="Buscar sonido  (Ctrl + F)",
                                   placeholder_text_color=MUTED, font=ctk.CTkFont(FONT, 14))
        self.search.grid(row=0, column=2, rowspan=2, padx=(8, 0))
        self.search.bind("<KeyRelease>", self._search_typed)
        self.search.bind("<Escape>", lambda _event: self._clear_search())
        self.search.bind("<FocusIn>", lambda _event: (self.hotkeys.set({}), self.search.configure(border_color=ACCENT)))
        self.search.bind("<FocusOut>", lambda _event: (self._apply_keys(), self.search.configure(border_color=HOVER)))

        self.banner = ctk.CTkFrame(self, fg_color=blend(YELLOW, 0.16), border_color=blend(YELLOW, 0.5), border_width=1,
                                   corner_radius=R(10))
        self.banner.grid(row=1, column=1, sticky="ew", padx=20, pady=(14, 0))
        self.banner.grid_columnconfigure(0, weight=1)
        self.banner_text = ctk.CTkLabel(self.banner, text="", anchor="w", text_color=YELLOW, font=ctk.CTkFont(FONT, 14))
        self.banner_text.grid(row=0, column=0, sticky="w", padx=14, pady=10)
        self._button(self.banner, "Continuar", self._open_guide, YELLOW, width=110).grid(
            row=0, column=1, padx=14)

        self.update_bar = ctk.CTkFrame(self, fg_color=blend(ACCENT, 0.16), border_color=blend(ACCENT, 0.5),
                                       border_width=1, corner_radius=R(10))
        self.update_bar.grid(row=2, column=1, sticky="ew", padx=20, pady=(14, 0))
        self.update_bar.grid_columnconfigure(0, weight=1)
        self.update_text = ctk.CTkLabel(self.update_bar, text="", anchor="w", text_color=ACCENT,
                                        font=ctk.CTkFont(FONT, 14))
        self.update_text.grid(row=0, column=0, sticky="w", padx=14, pady=10)
        self.update_buttons = (self._button(self.update_bar, "Actualizar", self._update_app, ACCENT, width=110),
                               self._button(self.update_bar, "Luego", self._update_later, width=70))
        for i, button in enumerate(self.update_buttons):
            button.grid(row=0, column=i + 1, padx=(0, 14 if i else 8))
        self.update_bar.grid_remove()

        # a la izquierda el micro; a la derecha, apilados, Discord y los cascos
        panel = ctk.CTkFrame(self, fg_color="transparent")
        panel.grid(row=3, column=1, sticky="ew", padx=20, pady=(16, 0))
        panel.grid_columnconfigure((0, 1), weight=1, uniform="p")
        panel.grid_rowconfigure(1, weight=1)
        self.menus = {}

        mic = self._device_card(panel, "mic", "Tu micro", GREEN)
        mic.master.grid(row=0, column=0, rowspan=2, sticky="nsew", padx=(0, 6))
        knobs = ctk.CTkFrame(mic, fg_color="transparent")
        knobs.grid(row=1, column=0, columnspan=2, sticky="ew", pady=(10, 0))
        knobs.grid_columnconfigure((0, 1), weight=1, uniform="k")
        volume = ctk.CTkFrame(knobs, fg_color="transparent")
        volume.grid(row=0, column=0, sticky="ew", padx=(0, 10))
        volume.grid_columnconfigure(0, weight=1)
        self.mic_label = ctk.CTkLabel(volume, text="Volumen", text_color=MUTED, font=small, height=20)
        Tip(self.mic_label, "100 % es tu voz normal, en el centro. A la derecha sube hasta 1000 %: suena muy fuerte "
                            "y distorsionada.")
        self.mic_label.grid(row=0, column=0, sticky="w")
        self.mic_entry = self._number(volume, GREEN, 1000, lambda value: (
            slider.set(to_position(value)), self._mic_volume(value)), self.focus_set)
        self.mic_entry.configure(height=24, width=44)
        self.mic_entry.grid(row=0, column=1)
        ctk.CTkLabel(volume, text="%", text_color=MUTED, font=small, height=20).grid(row=0, column=2, padx=(2, 0))
        slider = self._slider(knobs, 0, 2, to_position(self.cfg["mic_gain"]), GREEN, lambda position: (
            self._mic_volume(to_volume(position)), self.mic_entry.show(to_volume(position))))
        slider.grid(row=1, column=0, sticky="ew", padx=(0, 10))
        self._mic_volume(self.cfg["mic_gain"])
        self.mic_entry.show(self.cfg["mic_gain"])
        self.gate_label = ctk.CTkLabel(knobs, text="", text_color=MUTED, font=small, height=20)
        Tip(self.gate_label, "Corta el micro cuando no hablas. Más a la derecha corta más; si se come tu voz, "
                             "bájalo hacia la izquierda.")
        self.gate_label.grid(row=0, column=1, sticky="w", padx=(10, 0))
        self._slider(knobs, audio.GATE_OFF, -20, self.cfg["gate"], GREEN, self._gate).grid(
            row=1, column=1, sticky="ew", padx=(10, 0))
        self._gate(self.cfg["gate"])
        self.meter = tk.Canvas(mic, height=8, bg=PANEL, highlightthickness=0)
        self.meter.grid(row=2, column=0, columnspan=2, sticky="ew", pady=(12, 0))
        self.meter.bind("<Configure>", self._build_meter)
        self.leds, self.led_colors = [], []
        switches = ctk.CTkFrame(mic, fg_color="transparent")
        switches.grid(row=3, column=0, columnspan=2, sticky="ew", pady=(12, 0))
        switches.grid_columnconfigure((0, 1), weight=1, uniform="k")
        self.mic_switches, self.phones_controls = [], []  # están en la configuración y en la barra de abajo
        self.mic_switch = self._mic_button(switches)
        self.mic_switch.grid(row=0, column=0, sticky="w")
        self.voice_switch = self._switch(switches, "Quitar teclado", lambda: self._gain(
            "voice_only", bool(self.voice_switch.get())))
        self.voice_switch.grid(row=0, column=1, sticky="w", padx=(10, 0))
        Tip(self.voice_switch, "Borra de tu micro el teclado, el ventilador y otros ruidos. Los gritos y las voces raras sí se oyen.")
        if self.engine.denoiser is None:
            self.voice_switch.configure(state="disabled", text="Quitar teclado: no disponible")
        elif self.cfg["voice_only"]:
            self.voice_switch.select()

        self._device_card(panel, "cable", "Salida a Discord", ACCENT).master.grid(
            row=0, column=1, sticky="nsew", padx=(6, 0))
        phones = self._device_card(panel, "phones", "Tus cascos", PADS[1])
        phones.master.grid(row=1, column=1, sticky="nsew", padx=(6, 0), pady=(12, 0))
        self._phones_volume(phones, PADS[1])
        window = ctk.CTkFrame(panel, fg_color=PANEL, corner_radius=R(12), border_width=1, border_color=CARD)
        window.grid(row=2, column=0, columnspan=2, sticky="ew", pady=(12, 0))
        window.grid_columnconfigure((0, 1), weight=1, uniform="w")
        self.start_switch = self._switch(window, "Abrir al encender el PC", self._start_with_pc)
        self.start_switch.grid(row=0, column=0, sticky="w", padx=(16, 0), pady=10)
        Tip(self.start_switch, "Se abre sola y escondida, junto al reloj, para que tus teclas funcionen desde el principio.")
        self.back_switch = self._switch(window, "Seguir abierta al cerrar la ventana", self._keep_open)
        self.back_switch.grid(row=0, column=1, sticky="w", padx=(22, 0), pady=10)
        Tip(self.back_switch, "Encendido: con la X se queda junto al reloj y tus teclas siguen funcionando. "
                              "Apagado: con la X se cierra del todo.")
        if self.cfg["background"]:
            self.back_switch.select()
        self._show_start()
        Tip(self.menus["cable"], "Déjalo en CABLE Input. En Discord, elige como micro CABLE Output.")
        for i, (icon, title, tip, text, command) in enumerate((
                ("theme", "Temas y colores", "Temas hechos o con los colores que tú quieras.", "Personalizar", self._toggle_custom),
                ("photo", "Tu foto de fondo", "Pon la foto que quieras de tu PC.", "Elegir foto", self._choose_photo),
                ("copy", "Copia de todo", "Guarda o carga tus sonidos con sus teclas, apartados, volúmenes y temas.",
                 "Guardar o cargar", self._copy_menu),
                ("reload", "¿No se oye?", "Vuelve a conectar el micro y los cascos, y busca por qué no se oyen los sonidos.",
                 "Comprobar", self._check_sound),
                ("folder", "Carpeta de sonidos", "Donde están guardados tus sonidos.", "Abrir carpeta",
                 lambda: os.startfile(SOUNDS)),
                ("help", "Ayuda", "La guía para conectarla con Discord y el tutorial completo.", "Tutorial", self._tutorial))):
            card = ctk.CTkFrame(panel, fg_color=PANEL, corner_radius=R(12), border_width=1, border_color=CARD)
            card.grid(row=4 + i // 2, column=i % 2, sticky="ew", pady=(10, 0), padx=(6, 0) if i % 2 else (0, 6))
            card.grid_columnconfigure(1, weight=1)
            ctk.CTkLabel(card, text=ICONS[icon], width=24, text_color=ACCENT, font=ctk.CTkFont(FONT_ICON, 15)).grid(
                row=0, column=0, padx=(16, 10), pady=8)
            label = ctk.CTkLabel(card, text=title, text_color=TEXT, font=ctk.CTkFont(FONT, 14))
            label.grid(row=0, column=1, sticky="w")
            button = self._button(card, text, command, width=150, height=32, font=ctk.CTkFont(FONT, 13))
            button.grid(row=0, column=2, padx=(8, 12))
            Tip(label, tip)
            if icon == "copy":
                self.copy_button = button
            elif icon == "help":
                button.configure(width=94)
                self._button(card, "Guía de Discord", self._open_guide, width=130, height=32, font=ctk.CTkFont(FONT, 13)).grid(
                    row=0, column=1, sticky="e")
        self._quick_card(panel).grid(row=3, column=0, columnspan=2, sticky="ew", pady=(10, 0))

        self.board = Board(self, BG, CARD, HOVER, scale, FONT, FONT_BOLD, FONT_ICON, STYLE, self._shown)
        self.board.grid(row=6, column=1, sticky="nsew", padx=(14, 4), pady=(16, 0))
        self.tabs = {}
        self.pads, self.lit, self.bars, self.times = {}, set(), set(), {}
        self.empty = self.board.note

        self.keys_view = atajos.KeysView(self, SimpleNamespace(**temas.palette(self.theme)), FONT, FONT_BOLD)
        self.keys_view.grid(row=3, column=1, rowspan=4, sticky="nsew", padx=20, pady=(16, 0))

        # abajo, siempre a mano: parar, el micro y tu volumen
        dock = ctk.CTkFrame(self, fg_color=PANEL, corner_radius=R(14), border_width=1, border_color=CARD)
        dock.grid(row=7, column=1, sticky="ew", padx=20, pady=(10, 0))
        dock.grid_columnconfigure(2, weight=1)
        self._button(dock, "Parar todo", self.engine.stop_all, RED, width=112).grid(row=0, column=0, padx=(12, 8), pady=11)
        self.stop_key = self._key_button(dock, STOP)
        self.stop_key.configure(width=140, height=36, corner_radius=R(8))
        self.stop_key.grid(row=0, column=1)
        Tip(self.stop_key, "Una tecla para cortar todos los sonidos, también dentro de un juego.")
        self.player = Player(dock, PANEL, TEXT, MUTED, scale, FONT, FONT_BOLD, STYLE)
        self.player.grid(row=0, column=2, sticky="ew", padx=18)
        self._mic_button(dock).grid(row=0, column=3, padx=(0, 14))
        phones = ctk.CTkFrame(dock, fg_color="transparent")
        phones.grid(row=0, column=4, padx=(0, 14))
        icon = ctk.CTkLabel(phones, text=ICONS["phones"], width=24, text_color=PADS[1], font=ctk.CTkFont(FONT_ICON, 16))
        icon.grid(row=0, column=0, padx=(0, 4))
        Tip(icon, "A qué volumen oyes tú los sonidos. No cambia lo que oyen tus amigos.")
        mine = ctk.CTkFrame(phones, fg_color="transparent")
        mine.grid(row=0, column=1)
        self._phones_control(mine, PADS[1])
        self.phones_controls[-1][0].configure(width=100)

        self.status = Caption(self, (FONT, -round(13 * scale)), MUTED, BG, height=round(22 * scale))
        self.status.grid(row=8, column=1, sticky="ew", padx=22, pady=(4, 10))
        self.fixed_keys = {MENU: atajos.Group(self.quick_key, self.keys_view.menu_key), STOP: atajos.Group(self.stop_key, self.keys_view.stop_key)}
        self.views = {"sonidos": (actions, self.board, dock), "config": (panel,), "atajos": (self.keys_view,)}
        self._show_view()

    def _open_view(self, view):
        """Cambia lo que se ve: los sonidos, los atajos o la configuración."""
        self.curtain.drop()
        self._close_volume()
        self._close_menu()
        if self.capturing:
            self._end_capture()
            self.say("")  # quita la ayuda de las teclas
        self.view = view
        if view == "atajos":
            self.keys_view.fill()
        self._show_view()
        self._apply_keys()
        if self.photo:
            self.update_idletasks()  # que cada pieza sepa ya dónde está, para darle su trozo de fondo
            self._place_soon()

    def _show_view(self):
        for name, parts in self.views.items():
            for part in parts:
                part.grid() if name == self.view else part.grid_remove()
            if name in self.view_buttons:
                self.view_buttons[name].set(on=name == self.view)
        self._show_place()

    def _show_place(self):
        """Dónde estás: el título de arriba y la fila encendida de la barra."""
        sounds = self.view == "sonidos"
        for section, tab in self.tabs.items():
            tab.set(on=sounds and section == self.section and not self.query)
        count = len(self.pads)
        self.head_title.configure(text="Resultados" if sounds and self.query else (self.section or "General") if sounds else
                                  "Atajos" if self.view == "atajos" else "Configuración")
        self.head_note.configure(text=f"{count} sonido{'' if count == 1 else 's'}" if sounds else
                                 "Lanza tus sonidos sin abrir la app" if self.view == "atajos" else "Tu micro, tu ventana y tus archivos")
        self.section_button.grid() if sounds and self.section and not self.query else self.section_button.grid_remove()

    def _quick_card(self, parent):
        """Los ajustes del menú rápido: su tecla, dónde sale y su tamaño."""
        card = ctk.CTkFrame(parent, fg_color=PANEL, corner_radius=R(12), border_width=1, border_color=CARD)
        card.grid_columnconfigure(2, weight=1)
        ctk.CTkLabel(card, text=ICONS["menu"], width=24, text_color=ACCENT, font=ctk.CTkFont(FONT_ICON, 15)).grid(
            row=0, column=0, padx=(16, 10), pady=8)
        label = ctk.CTkLabel(card, text="Menú rápido", text_color=TEXT, font=ctk.CTkFont(FONT, 14))
        label.grid(row=0, column=1)
        Tip(label, "Una lista pequeña para lanzar sonidos sin abrir la app. Pulsa su tecla para cambiarla.")
        self.quick_key = self._key_button(card, MENU)
        self.quick_key.configure(width=190, height=32, corner_radius=R(8), font=ctk.CTkFont(FONT, 13))
        self.quick_key.grid(row=0, column=2, sticky="w", padx=(14, 8))
        font = ctk.CTkFont(FONT, 13)
        for column, key, names, width in ((3, "quick_place", rapido.PLACES, 190),
                                          (4, "quick_size", {k: name for k, (name, _) in rapido.SIZES.items()}, 110)):
            menu = ctk.CTkOptionMenu(
                card, values=list(names.values()), width=width, height=32, corner_radius=R(8), fg_color=CARD, button_color=CARD,
                button_hover_color=HOVER, dynamic_resizing=False, text_color=TEXT, font=font, dropdown_font=font,
                dropdown_fg_color=CARD, dropdown_hover_color=HOVER,
                command=lambda name, k=key, all_=names: self._set_quick(k, next(x for x, n in all_.items() if n == name)))
            menu.set(names.get(self.cfg[key]) or next(iter(names.values())))
            menu.grid(row=0, column=column, padx=(0, 12 if column == 4 else 8))
            setattr(self, key, menu)
        return card

    def _set_quick(self, key, value):
        """Cambia el sitio o el tamaño del menú rápido y lo abre, para ver cómo queda."""
        self.cfg[key] = value
        self._save()
        if self.quick:
            self.quick.close()
        self.after(150, self._toggle_quick)
        if key == "quick_place" and value == "mio":
            self.say("Arrástralo por la parte de abajo: se quedará donde lo dejes.", GREEN)

    def _quick_moved(self, spot):
        self.cfg["quick_place"], self.cfg["quick_spot"] = "mio", spot
        self.quick_place.set(rapido.PLACES["mio"])
        self._save_soon()

    def _device_card(self, parent, kind, title, color):
        """Tarjeta con el nombre a la izquierda y su dispositivo a la derecha. Devuelve el interior."""
        frame = ctk.CTkFrame(parent, fg_color=PANEL, corner_radius=R(12), border_width=1, border_color=CARD)
        frame.grid_columnconfigure(0, weight=1)
        box = ctk.CTkFrame(frame, fg_color="transparent")
        box.grid(row=1, column=0, sticky="new", padx=16, pady=14)
        box.grid_columnconfigure(1, weight=1)
        if kind != "mic":  # los dos de la derecha, alineados entre sí
            box.grid_columnconfigure(0, minsize=round(165 * self._get_window_scaling()))
        name = ctk.CTkFrame(box, fg_color="transparent")
        name.grid(row=0, column=0, sticky="w", padx=(0, 12))
        ctk.CTkLabel(name, text=ICONS[kind], width=32, height=32, corner_radius=R(8), fg_color=blend(color, 0.18, PANEL),
                     text_color=color, font=ctk.CTkFont(FONT_ICON, 15)).grid(row=0, column=0, padx=(0, 10))
        ctk.CTkLabel(name, text=title, text_color=TEXT, font=ctk.CTkFont(FONT_BOLD, 15)).grid(row=0, column=1)
        font = ctk.CTkFont(FONT, 13)
        menu = ctk.CTkOptionMenu(box, values=["-"], fg_color=CARD, button_color=CARD, width=120,
                                 button_hover_color=HOVER, dynamic_resizing=False, corner_radius=R(8), height=32,
                                 text_color=TEXT, font=font, dropdown_font=font,
                                 dropdown_fg_color=CARD, dropdown_hover_color=HOVER,
                                 command=lambda name: self._pick(kind, name))
        menu.grid(row=0, column=1, sticky="ew")
        self.menus[kind] = menu
        return box

    def _phones_volume(self, box, color):
        ctk.CTkLabel(box, text="Sonidos para ti", text_color=MUTED, font=ctk.CTkFont(FONT, 13)).grid(
            row=1, column=0, sticky="w", pady=(12, 0))
        row = ctk.CTkFrame(box, fg_color="transparent")
        row.grid(row=1, column=1, sticky="ew", pady=(12, 0))
        self.phones_entry = self._phones_control(row, color)

    def _phones_control(self, row, color):
        """Barra y casilla con el volumen de los sonidos en tus cascos."""
        def change(value, typing=None):
            for other, box in self.phones_controls:
                other.set(value)
                if box is not typing:
                    box.show(value)
            self._gain("phones_gain", value)

        row.grid_columnconfigure(0, weight=1)
        slider = self._slider(row, 0, 1.5, self.cfg["phones_gain"], color, change)
        slider.grid(row=0, column=0, sticky="ew")
        entry = self._number(row, color, 150, lambda value: change(value, entry), self.focus_set)
        entry.show(self.cfg["phones_gain"])
        entry.grid(row=0, column=1, padx=(8, 0))
        self.phones_controls.append((slider, entry))
        ctk.CTkLabel(row, text="%", text_color=MUTED, font=ctk.CTkFont(FONT_BOLD, 14)).grid(
            row=0, column=2, padx=(4, 0))
        return entry

    def _key_text(self, name):
        return key_label(self.cfg["keys"].get(name))

    def _key_colors(self, name):
        """Las teclas ya puestas destacan sobre las que faltan."""
        bright = name in self.cfg["keys"]
        return {"fg_color": blend(TEXT, 0.15 if bright else 0.06, PANEL), "text_color": TEXT if bright else MUTED}

    def _key_button(self, parent, name):
        return ctk.CTkButton(parent, text=self._key_text(name), width=100, height=28,
                             corner_radius=R(7), hover_color=HOVER, font=ctk.CTkFont(FONT, 12),
                             command=lambda: self._capture(name), **self._key_colors(name))

    def _build_meter(self, event):
        self.meter.delete("all")
        step = event.width / SEGMENTS
        self.leds = [self.meter.create_rectangle(i * step, 0, (i + 1) * step - 3, event.height, width=0, fill=CARD)
                     for i in range(SEGMENTS)]
        self.led_colors = [CARD] * SEGMENTS

    def _draw_meter(self):
        level = 20 * math.log10(max(1e-6, self.engine.mic_level * self.engine.mic_gain))
        count = round((level + 60) / 60 * SEGMENTS)
        for i, led in enumerate(self.leds):
            if i >= count:
                color = CARD
            elif not self.engine.gate_open or not self.engine.mic_on:
                color = blend(TEXT, 0.27, PANEL)
            else:
                color = GREEN if i < SEGMENTS * 0.7 else YELLOW if i < SEGMENTS * 0.9 else RED
            if color != self.led_colors[i]:
                self.led_colors[i] = color
                self.meter.itemconfigure(led, fill=color)

    def _light(self, name, on):
        """Pinta un sonido según si está sonando y si tiene el ratón encima."""
        (pad, color), hot = self.pads[name], self.hover == name
        fill = blend(color, STYLE["tint"] + (0.16 if on else 0.07 if hot else 0), BG if STYLE["hollow"] else PANEL)
        edge = color if on else blend(color, 0.6, PANEL) if hot else blend(color, 0.2, CARD) if STYLE["border"] else None
        pad.configure(fg_color=fill, text_color=TEXT, border_color=edge)
        card = self.board.cards[name]
        self.board.canvas.itemconfigure(card.shadow, fill=blend(color, 0.75 if on or hot else 0.4))
        self.board.canvas.itemconfigure(card.stripe, fill=color)
        card.wave.paint(color, blend(color, 0.34 if on else 0.6, fill))
        card.icon.configure(text=ICONS["sound" if on else "play"], fg_color=color, text_color=temas.ink(color))
        self.times[name].configure(text_color=TEXT if on else MUTED)
        if on:
            self.bars.add(name)
        else:
            self.times[name].configure(text=self._duration(name))
            self.bars.discard(name)
            self.board.progress(name, None)
        self.board.arrange(card)

    def _bind_pad(self, widget, name):
        widget.bind("<ButtonPress-1>", lambda e: self._drag_start(e, name), add="+")
        widget.bind("<B1-Motion>", self._drag_move, add="+")
        widget.bind("<ButtonRelease-1>", self._drag_end, add="+")
        widget.bind("<Button-3>", lambda e: self._sound_menu(e, name), add="+")
        widget.bind("<Enter>", lambda _event: self._hover(name, True), add="+")
        widget.bind("<Leave>", lambda _event: self._hover(name, False), add="+")

    def _hover(self, name, on):
        """Al pasar de un trozo de la tarjeta a otro, Windows dice que sales y entras: se espera un poco antes de apagarla."""
        if self.hover_timer:
            self.after_cancel(self.hover_timer)
            self.hover_timer = None
        if not on:
            self.hover_timer = self.after(50, self._hover, None, True)
            return
        old, self.hover = self.hover, name
        for each in {old, name} & self.pads.keys() if old != name else ():
            self._light(each, each in self.lit)

    def _shown(self, name):
        """Si se ven la tecla y el volumen de un sonido, y si tiene el ratón encima."""
        hot, card = self.hover == name or self.capturing == name, self.board.cards[name]
        return (hot or name in self.cfg["keys"], hot or self.volume_button is card.volume or self.cfg["volumes"].get(name, 1) != 1,
                hot or name in self.cfg["favorites"], hot)

    def _duration(self, name, left=1.0):
        """Duración, o lo que queda, como 0:05. Vacío si el sonido aún no se ha cargado."""
        if name not in self.cache:
            return ""
        seconds = max(1, math.ceil(len(self.cache[name][1]) / audio.SR * left - 0.05))
        return f"{seconds // 60}:{seconds % 60:02d}"

    def _draw_progress(self, name, done, copies):
        text = self._duration(name, max(0, 1 - done))
        if copies > 1:
            text = f"×{copies}   {text}"
        if self.times[name].cget("text") != text:
            self.times[name].configure(text=text)
        self.board.progress(name, done)

    def _toggle_volume(self, name, color, button):
        """Abre o cierra el desplegable de volumen de un sonido."""
        was_open = self.volume_button is button
        self._close_volume()
        if was_open:
            return
        pop = ctk.CTkFrame(self, width=230, height=84, fg_color=CARD, border_color=blend(color, 0.55, CARD), border_width=1,
                           corner_radius=R(10))
        pop.grid_propagate(False)
        pop.grid_columnconfigure(2, weight=1)
        small, bold = ctk.CTkFont(FONT, 13), ctk.CTkFont(FONT_BOLD, 14)
        ctk.CTkLabel(pop, text="Volumen", text_color=TEXT, font=bold).grid(
            row=0, column=0, padx=(14, 8), pady=(8, 0))
        entry = self._number(pop, color, 1000, lambda value: (slider.set(to_position(value)), change(value, typing=True)),
                             self._close_volume)
        entry.grid(row=0, column=1, pady=(8, 0))
        ctk.CTkLabel(pop, text="%", text_color=MUTED, font=bold).grid(
            row=0, column=2, sticky="w", padx=(4, 0), pady=(8, 0))

        def change(value, typing=False):
            if not typing:
                entry.show(value)
            button.configure(text=f"{value:.0%} ▾")
            self.engine.volumes[name] = self.cfg["volumes"][name] = round(value, 2)
            self._save_soon()

        def reset():
            slider.set(1)
            change(1)

        volume = self.cfg["volumes"].get(name, 1)
        entry.show(volume)
        ctk.CTkButton(pop, text="100%", width=48, height=26, corner_radius=R(6), fg_color=PANEL, hover_color=HOVER,
                      text_color=TEXT, font=small, command=reset).grid(row=0, column=3, padx=(0, 12), pady=(8, 0))
        slider = self._slider(pop, 0, 2, to_position(volume), color, lambda position: change(to_volume(position)))
        slider.configure(fg_color=BG)
        slider.grid(row=1, column=0, columnspan=4, sticky="ew", padx=10, pady=(6, 0))

        scale = self._get_window_scaling()
        x = (button.winfo_rootx() - self.winfo_rootx() + button.winfo_width()) / scale - 230
        y = (button.winfo_rooty() - self.winfo_rooty() + button.winfo_height()) / scale + 4
        if y + 84 > self.winfo_height() / scale:  # no cabe debajo: se abre hacia arriba
            y -= 84 + button.winfo_height() / scale + 8
        pop.place(x=max(8, x), y=y)
        pop.lift()
        self.volume_pop, self.volume_button = pop, button
        entry.focus_set()
        entry.select_range(0, "end")

    def _close_volume(self):
        self._close_menu()
        if self.volume_pop:
            self.focus_set()
            self.volume_pop.destroy()
            self._apply_keys()
        self.volume_pop = self.volume_button = None
        for card in self.board.cards.values():
            self.board.arrange(card)

    def _set_scaling(self, widgets, window):
        """La ventana ha pasado a un monitor con otra escala: lo que se dibuja a mano hay que rehacerlo a su medida."""
        if self.state() == "zoomed":  # ya la ajusta Windows: cambiarle el tamaño la descolocaría
            ctk.windows.widgets.scaling.CTkScalingBaseClass._set_scaling(self, widgets, window)
            self.after(1000, self._set_scaled_min_max)
        else:
            super()._set_scaling(widgets, window)
        if self.rescale:
            self.after_cancel(self.rescale)
        self.rescale = self.after(200, self._rescaled)

    def _rescaled(self):
        self.rescale = None
        self._restyle()

    def _resized(self, event):
        # Windows avisa también al mover o activar la ventana: solo importa el cambio de tamaño
        if event.widget is self and (event.width, event.height) != self.last_size:
            self.last_size = (event.width, event.height)
            self._close_volume()
            self._photo_soon()
        else:
            self._place_soon()

    def _click_away(self, event):
        if isinstance(self.focus_get(), tk.Entry) and event.widget is not self.focus_get():
            self.focus_set()  # al salir de la casilla vuelven a funcionar las teclas
        # el clic derecho que abre el menú también llega aquí: ese no lo cierra
        opened_now = event.num == 3 and event.time == self.menu_time
        if self.menu_pop and not opened_now and not str(event.widget).startswith(str(self.menu_pop) + "."):
            self._close_menu()
        if self.volume_pop and not str(event.widget).startswith(str(self.volume_pop)) and not (
                event.num == 1 and self.volume_button.contains(event)):
            self._close_volume()

    def _draw_cards(self):
        self._close_volume()
        self._draw_tabs()
        visible = self._visible()
        self.board.clear()
        self.pads, self.lit, self.bars, self.times = {}, set(), set(), {}
        self.hover = None
        self.key_buttons = dict(self.fixed_keys)
        for i, name in enumerate(visible):
            card, color = self.board.add(name), PADS[i % len(PADS)]
            self.pads[name], self.times[name] = (card.pad, color), card.time
            card.pad.configure(text=self._title(name))
            self._light(name, False)
            card.sound = self.waves.get(name)
            for part in (card.pad, card.icon, card.time):
                self._bind_pad(part, name)
            for part in (card.key, card.volume, card.star):
                part.bind("<Enter>", lambda _event, n=name: self._hover(n, True))
                part.bind("<Leave>", lambda _event, n=name: self._hover(n, False))
            card.key.configure(text=self._key_text(name), **self._key_colors(name))
            card.key.button(lambda n=name: self._capture(n), HOVER)
            card.volume.configure(text=f"{self.cfg['volumes'].get(name, 1):.0%} ▾", text_color=MUTED,
                                  fg_color=blend(TEXT, 0.06, PANEL))
            card.volume.button(lambda n=name, c=color, b=card.volume: self._toggle_volume(n, c, b), HOVER)
            self.key_buttons[name] = card.key
            loved = name in self.cfg["favorites"]
            card.star.configure(text=ICONS["starred" if loved else "star"], text_color=YELLOW if loved else MUTED)
            card.star.button(lambda n=name: self._favorite(n), None)
        self.empty.configure(text_color=MUTED, text=f"No hay ningún sonido con «{self.query}»." if self.query else "Aún no hay sonidos. Pulsa «Añadir sonidos» y elige tus mp3." if not self.files else
                             "Ya tienes todos los sonidos en apartados." if self.section is None else
                             "Este apartado está vacío. En «General», arrastra sonidos hasta su nombre.")
        if visible:
            self.empty.configure(text="")
        self._show_place()
        self.board.layout()
        self.board.scroll(-10 ** 6)
        if self.view == "atajos":
            self.keys_view.fill()
        self._place_soon()

    # --- apartados y orden ---
    def _ordered(self):
        """Primero los favoritos; luego, el orden que ha elegido el usuario, con los nuevos al final."""
        place = {name: i for i, name in enumerate(self.cfg["order"])}
        return sorted(self.files, key=lambda n: (n not in self.cfg["favorites"], place.get(n, len(place))))

    def _favorite(self, sound):
        """Pone o quita un favorito: salen los primeros, aquí y en el menú rápido."""
        on = sound not in self.cfg["favorites"]
        if on:
            self.cfg["favorites"][sound] = True
        else:
            del self.cfg["favorites"][sound]
        self._save()
        self._draw_cards()
        self.say(f"{self._title(sound)} está en favoritos: sale de los primeros" if on else
                 f"{self._title(sound)} ya no está en favoritos", GREEN if on else None)

    def _section_of(self, sound):
        """Apartado de un sonido, o None si está en «General»."""
        section = self.cfg["section_of"].get(sound)
        return section if section in self.cfg["sections"] else None

    @staticmethod
    def _title(name):
        title = Path(name).stem.replace("_", " ").replace("-", " ").strip()
        return title[:1].upper() + title[1:]

    def _find(self, text):
        words = plain(text).split()
        return [n for n in self._ordered() if all(w in plain(Path(n).stem) for w in words)] if self.files else []

    def _visible(self):
        if self.query:  # al buscar se miran todos los apartados
            return self._find(self.query)
        return [n for n in self._ordered() if self._section_of(n) == self.section]

    def _focus_search(self, _event=None):
        if not self.capturing:
            self.search.focus_set()
            self.search.select_range(0, "end")

    def _search_typed(self, _event):
        """Busca cuando dejas de escribir un instante, no en cada letra."""
        if self.view != "sonidos":
            self._open_view("sonidos")
        if self.search_timer:
            self.after_cancel(self.search_timer)
        self.search_timer = self.after(150, self._search_now)

    def _search_now(self):
        self.search_timer = None
        query = self.search.get().strip()
        if query != self.query:
            self.query = query
            self._draw_cards()

    def _clear_search(self):
        self.search.delete(0, "end")
        self.focus_set()
        self._search_now()

    def _draw_tabs(self):
        self.side.clear()
        self.tabs = {}
        for section in [None] + self.cfg["sections"]:
            count = sum(1 for n in self.files if self._section_of(n) == section)
            tab = self.side.add(self.side.list, ICONS["folder" if section else "sound"], section or "General",
                                lambda x=section: self._open_section(x), count)
            if section is not None:
                tab.bind("<Button-3>", lambda e, x=section: self._section_menu(e, x), add="+")
            self.tabs[section] = tab
        self.side.add(self.side.list, ICONS["add"], "Nuevo apartado", self._new_section)

    def _open_section(self, section):
        self.curtain.drop()
        if self.capturing:
            self._end_capture()
            self._apply_keys()
        self.section = section
        if self.query:
            self.query = ""
            self.search.delete(0, "end")
            self.search._activate_placeholder()
            self.focus_set()
        self._draw_cards()
        if self.view != "sonidos":
            self._open_view("sonidos")

    def _ask_text(self, title, text, initial, limit):
        """Abre un cuadro para escribir un nombre, con el actual ya puesto. Devuelve "" si se cancela."""
        self._end_capture()
        self.hotkeys.set({})
        dialog = ctk.CTkInputDialog(title=title, text=text, fg_color=PANEL, button_fg_color=ACCENT,
                                    button_hover_color=blend(ACCENT, 0.75), button_text_color=temas.ink(ACCENT),
                                    entry_fg_color=BG, entry_border_color=ACCENT, font=ctk.CTkFont(FONT, 15))

        def prefill():  # el cuadro crea su casilla un instante después de abrirse
            dialog._ok_button.configure(text="Aceptar")
            dialog._cancel_button.configure(text="Cancelar")
            dialog._entry.insert(0, initial)
            dialog._entry.select_range(0, "end")

        dialog.after(60, prefill)
        name = " ".join((dialog.get_input() or "").split())[:limit].strip()
        self._apply_keys()
        return name

    def _ask_name(self, title, initial=""):
        """Pide un nombre de apartado. Devuelve None si se cancela, está vacío o ya existe."""
        name = self._ask_text(title, "Nombre del apartado:", initial, 24)
        if not name or name == initial:
            return None
        if name.lower() in [x.lower() for x in self.cfg["sections"] + ["General"] if x != initial]:
            self.say(f"Ya hay un apartado que se llama {name}", YELLOW)
            return None
        return name

    def _rename_sound(self, sound):
        """Cambia el nombre del archivo y conserva su tecla, volumen, apartado y sitio."""
        old = SOUNDS / sound
        name = self._ask_text("Cambiar nombre", "Nombre del sonido:", old.stem, 60).rstrip(". ")
        if not name or name == old.stem:
            return
        if set(name) & set('\\/:*?"<>|'):
            self.say('El nombre no puede llevar \\ / : * ? " < > |', YELLOW)
            return
        new = name + old.suffix
        if new.lower() != sound.lower() and (SOUNDS / new).exists():
            self.say(f"Ya hay un sonido que se llama {name}", YELLOW)
            return
        order = self._ordered()
        try:
            old.rename(SOUNDS / new)
        except OSError as exc:
            self.say(f"No se ha podido cambiar el nombre: {exc.strerror}", YELLOW)
            return
        for data in (self.cfg["keys"], self.cfg["volumes"], self.cfg["section_of"], self.cfg["trims"], self.cfg["favorites"],
                     self.engine.volumes):
            data.pop(new, None)  # restos de un sonido borrado que se llamaba igual
            if sound in data:
                data[new] = data.pop(sound)
        with self.cache_lock:
            if sound in self.cache:
                self.cache[new] = self.cache.pop(sound)
        self.cfg["order"] = [new if n == sound else n for n in order]
        self.files = sorted((new if n == sound else n for n in self.files), key=str.lower)
        self._save()
        self._draw_cards()
        self._apply_keys()
        self.say(f"Ahora se llama {name}", GREEN)

    def _new_section(self, sound=None):
        name = self._ask_name("Nuevo apartado")
        if name:
            self.cfg["sections"].append(name)
            if sound:
                self._move_to(sound, name)
            else:
                self._save()
                self._draw_cards()
                self.say(f"Arrastra sonidos hasta {name}, a la izquierda, para meterlos ahí")

    def _rename_section(self, old):
        name = self._ask_name("Cambiar nombre", old)
        if name:
            self.cfg["sections"][self.cfg["sections"].index(old)] = name
            self.cfg["section_of"] = {n: name if x == old else x for n, x in self.cfg["section_of"].items()}
            if self.section == old:
                self.section = name
            self._save()
            self._draw_cards()

    def _delete_section(self, section):
        """Borra solo el apartado: sus sonidos vuelven a «General»."""
        self.cfg["sections"].remove(section)
        self.cfg["section_of"] = {n: x for n, x in self.cfg["section_of"].items() if x != section}
        if self.section == section:
            self.section = None
        self._save()
        self._draw_cards()

    def _shift_section(self, section, step):
        sections = self.cfg["sections"]
        i = sections.index(section)
        sections.insert(max(0, i + step), sections.pop(i))
        self._save()
        self._draw_cards()

    def _move_to(self, sound, section):
        if section is None:
            self.cfg["section_of"].pop(sound, None)
        else:
            self.cfg["section_of"][sound] = section
            self.say(f"{Path(sound).stem} está ahora en {section}", GREEN)
        self._save()
        self._draw_cards()

    def _reorder(self, sound, target):
        """Pone un sonido en el sitio de otro y desplaza los demás."""
        order = self._ordered()
        i, j = order.index(sound), order.index(target)
        order.insert(j, order.pop(i))
        self.cfg["order"] = order
        self._save()
        self._draw_cards()

    def _popup_menu(self, event, color, entries):
        """Menú propio: None es una línea, un texto suelto es un título y (texto, acción[, color]) una opción."""
        self._close_volume()
        menu = ctk.CTkFrame(self, fg_color=CARD, border_color=blend(color, 0.55, CARD), border_width=1, corner_radius=R(10))
        scale = self._get_window_scaling()
        height, width = self.winfo_height() / scale, self.winfo_width() / scale
        per_column = max(4, int((height - 40) // 34))  # si no cabe a lo alto, sigue en otra columna
        for i, entry in enumerate(entries):
            row, column = i % per_column, i // per_column
            pad = {"padx": 6, "pady": (6 if row == 0 else 1, 6 if row == per_column - 1 or i == len(entries) - 1 else 1)}
            if entry is None:
                item = tk.Frame(menu, height=1, bg=blend(TEXT, 0.2, PANEL))
                pad.update(padx=14, pady=5)
            elif isinstance(entry, str):
                item = ctk.CTkLabel(menu, text=entry, height=22, anchor="w", text_color=MUTED, font=ctk.CTkFont(FONT, 12))
                pad["padx"] = 18
            else:
                text, command, tint = (*entry, TEXT)[:3]
                item = ctk.CTkButton(menu, text="  " + text, height=30, width=170, anchor="w", corner_radius=R(6),
                                     fg_color="transparent", hover_color=HOVER, text_color=tint,
                                     font=ctk.CTkFont(FONT, 14),
                                     command=lambda c=command: (self._close_menu(), c()))
            item.grid(row=row, column=column, sticky="ew", **pad)
        self.menu_pop, self.menu_time = menu, event.time
        menu.update_idletasks()
        x = (event.x_root - self.winfo_rootx()) / scale + 2
        y = (event.y_root - self.winfo_rooty()) / scale + 2
        menu.place(x=max(8, min(x, width - menu.winfo_reqwidth() / scale - 8)),
                   y=max(8, min(y, height - menu.winfo_reqheight() / scale - 8)))
        menu.lift()

    def _close_menu(self):
        if self.menu_pop:
            self.menu_pop.destroy()
        self.menu_pop = None

    def _section_menu(self, event, section):
        sections = self.cfg["sections"]
        i = sections.index(section)
        entries = [section, ("Cambiar nombre", lambda: self._rename_section(section))]
        if i > 0:
            entries.append(("Subir", lambda: self._shift_section(section, -1)))
        if i < len(sections) - 1:
            entries.append(("Bajar", lambda: self._shift_section(section, 1)))
        entries += [None, ("Borrar apartado", lambda: self._delete_section(section), RED),
                    "Sus sonidos vuelven a General"]
        self._popup_menu(event, ACCENT, entries)

    def _sound_menu(self, event, sound):
        current = self._section_of(sound)
        entries = [("Escuchar solo yo", lambda: self.trigger(sound, only_me=True))]
        if sound in self.engine.playing():
            entries.append(("Parar este sonido", lambda: self.engine.stop_one(sound)))
        entries += [("Quitar de favoritos" if sound in self.cfg["favorites"] else "Poner en favoritos", lambda: self._favorite(sound)),
                    ("Cambiar nombre", lambda: self._rename_sound(sound)),
                    ("Recortar", lambda: self._open_trim(sound)), None, "Mover a"]
        for section in [None] + self.cfg["sections"]:
            title = section or "General"
            if section == current:
                entries.append((f"✓  {title}", lambda: None, self.pads[sound][1]))
            else:
                entries.append((title, lambda x=section: self._move_to(sound, x)))
        entries += [None, ("+  Nuevo apartado", lambda: self._new_section(sound), ACCENT),
                    None, ("Borrar sonido", lambda: self._ask_delete(event, sound), RED)]
        self._popup_menu(event, self.pads[sound][1], entries)

    def _ask_delete(self, event, sound):
        self._popup_menu(event, RED, [f"¿Borrar {Path(sound).stem[:30]}?",
                                      ("Sí, a la Papelera", lambda: self._delete_sound(sound), RED),
                                      ("No", lambda: None)])

    def _delete_sound(self, sound):
        """Su tecla y su apartado se guardan, por si lo recuperas de la Papelera."""
        self.engine.stop_one(sound)
        if recycle(SOUNDS / sound):
            self.say(f"{Path(sound).stem} está en la Papelera")
        else:
            self.say(f"No se ha podido borrar {Path(sound).stem}", YELLOW)
        self._scan_folder()

    def _drag_start(self, event, sound):
        self.drag = {"sound": sound, "x": event.x_root, "y": event.y_root, "ghost": None, "target": None}

    def _drag_target(self, event):
        """Qué hay debajo del ratón: ("sound", nombre), ("tab", apartado) o None."""
        under = self.winfo_containing(event.x_root, event.y_root)
        if under is self.board.canvas:
            name = self.board.pad_at(event.x_root, event.y_root)
            return ("sound", name) if name else None
        for section, tab in self.tabs.items():
            if str(under) == str(tab) or str(under).startswith(str(tab) + "."):
                return "tab", section
        return None

    def _mark(self, target, on):
        if target and target[0] == "sound":
            if on:
                self.pads[target[1]][0].configure(border_color=TEXT)
            else:
                self._light(target[1], target[1] in self.lit)
        elif target:
            self.tabs[target[1]].set(marked=on)

    def _drag_move(self, event):
        drag = self.drag
        if not drag:
            return
        if not drag["ghost"]:
            if abs(event.x_root - drag["x"]) + abs(event.y_root - drag["y"]) < 12:
                return  # todavía es un clic
            color = self.pads[drag["sound"]][1]
            drag["ghost"] = ctk.CTkLabel(self, text="  " + Path(drag["sound"]).stem[:24] + "  ", height=34, corner_radius=R(8),
                                         fg_color=color, text_color=temas.ink(color), font=ctk.CTkFont(FONT_BOLD, 13))
        scale = self._get_window_scaling()
        drag["ghost"].place(x=(event.x_root - self.winfo_rootx()) / scale + 14,
                            y=(event.y_root - self.winfo_rooty()) / scale + 14)
        drag["ghost"].lift()
        target = self._drag_target(event)
        if target == ("sound", drag["sound"]):
            target = None
        if target != drag["target"]:
            self._mark(drag["target"], False)
            self._mark(target, True)
            drag["target"] = target
        canvas = self.board.canvas
        top, bottom = canvas.winfo_rooty(), canvas.winfo_rooty() + canvas.winfo_height()
        if event.y_root > bottom - 24 and canvas.yview()[1] < 1:
            self.board.scroll(12)
        elif top - 6 < event.y_root < top + 24 and canvas.yview()[0] > 0:
            self.board.scroll(-12)

    def _drag_end(self, _event):
        drag, self.drag = self.drag, None
        if not drag:
            return
        if not drag["ghost"]:
            self.trigger(drag["sound"])
            return
        drag["ghost"].destroy()
        self._mark(drag["target"], False)
        if drag["target"]:
            kind, key = drag["target"]
            if kind == "sound":
                self._reorder(drag["sound"], key)
            else:
                self._move_to(drag["sound"], key)

    def say(self, text, color=None):
        """Se puede llamar desde cualquier hilo."""
        self.ui_queue.put((text, color or MUTED))

    def _show_start(self):
        """También se puede cambiar desde Windows: se mira cómo está."""
        if arranque.enabled():
            self.start_switch.select()
        else:
            self.start_switch.deselect()

    def _start_with_pc(self):
        on = bool(self.start_switch.get())
        try:
            arranque.switch(on)
        except OSError:
            self.say("Windows no deja cambiarlo", YELLOW)
        else:
            self.say("Se abrirá sola al encender el PC" if on else "Ya no se abrirá al encender el PC", GREEN)
        self._show_start()

    def _keep_open(self):
        self.cfg["background"] = on = bool(self.back_switch.get())
        self._save()
        self.say("Al cerrar la ventana seguirá junto al reloj" if on else
                 "Al cerrar la ventana se cerrará del todo: tampoco irán tus teclas ni tu micro", GREEN if on else YELLOW)

    def _close(self):
        """La X de la ventana."""
        if self.cfg["background"] and self.tray.ok:
            self._hide()
        else:
            self._quit()

    def _hide(self):
        """Esconde la ventana: el micro y las teclas siguen funcionando."""
        self._end_capture()
        self._close_volume()
        self._close_trim()
        self.focus_set()
        self._apply_keys()
        self.withdraw()
        if not self.cfg["tray_told"]:
            self.cfg["tray_told"] = True
            self.tray.balloon()
        self._save()

    def _show(self):
        self.deiconify()
        self._show_start()
        self._photo_soon()
        self.lift()
        self.focus_force()

    def _clean_memory(self, first=False):
        gc.collect()
        if first:
            gc.freeze()  # lo que dura toda la vida de la app no se vuelve a repasar: así no corta el sonido
        self.after(5000, self._clean_memory)

    def _tick(self):
        while not self.actions.empty():
            action = self.actions.get()
            action()
            if action == self._quit:
                return
        if self.capturing:
            self._capture_mouse()
        while not self.ui_queue.empty():
            text, color = self.ui_queue.get()
            self.status.configure(text=text, text_color=color)
            # los avisos normales se van solos; los problemas se quedan
            self.status_time = monotonic() + 6 if color in (GREEN, MUTED) and not self.capturing else None
        if self.status_time and monotonic() > self.status_time:
            self.status_time = None
            self.status.configure(text="")
        if self.state() == "withdrawn":
            self.after(60, self._tick)
            return
        self._draw_meter()
        progress = self.engine.progress()
        playing = progress.keys() & self.pads.keys()
        for name in playing ^ self.lit:
            self._light(name, name in playing)
        self.lit = playing
        for name in playing:
            self._draw_progress(name, *progress[name])
        if playing or self.player.now and self.player.now[0]:
            self._draw_player(progress)
        for name in self.pads.keys() - playing:  # los que han terminado de cargarse
            if name in self.cache and not self.times[name].cget("text"):
                self.times[name].configure(text=self._duration(name))
                self.board.set_wave(name, self.waves.get(name))
        self.after(30 if playing else 60, self._tick)

    def _draw_player(self, progress):
        """Abajo, lo último que se ha puesto a sonar."""
        names = [n for n in progress if n in self.waves]
        if not names:
            self.player.show("", "", None, 0, MUTED)
            return
        name = names[-1]
        done = progress[name][0]
        color = self.pads[name][1] if name in self.pads else ACCENT
        self.player.show(self._title(name) + (f"  y {len(names) - 1} más" if len(names) > 1 else ""),
                         self._duration(name, max(0, 1 - done)), self.waves[name], done, color)

    # --- sonidos ---
    def _watch_folder(self):
        self._scan_folder()
        self._scan_downloads()
        self.after(2000, self._watch_folder)

    def _scan_folder(self):
        files = sorted((p.name for p in SOUNDS.iterdir() if p.suffix.lower() in audio.EXTENSIONS),
                       key=str.lower)
        if files != self.files:
            self.files = files
            self.capturing = None
            self.drag = None
            self._draw_cards()
            self._apply_keys()
            threading.Thread(target=self._preload, args=(files,), daemon=True).start()

    def _preload(self, files):
        for name in files:
            try:
                self._load(name)
            except Exception as exc:
                self.say(f"No se puede leer {name}: {exc}", YELLOW)

    def _load(self, name):
        path = SOUNDS / name
        trim = self.cfg["trims"].get(name)
        stamp = (path.stat().st_mtime, trim)
        with self.cache_lock:
            if name not in self.cache or self.cache[name][0] != stamp:
                sound = audio.load_sound(path, trim)
                self.waves[name] = audio.outline(sound, 120)
                self.cache[name] = (stamp, sound)
            return self.cache[name][1]

    def trigger(self, name, only_me=False):
        if name == STOP:
            self.engine.stop_all()
            return
        if name == MENU:
            self.actions.put(self._toggle_quick)
            return
        threading.Thread(target=self._play, args=(name, only_me), daemon=True).start()

    def _play(self, name, only_me):
        try:
            self.engine.play(name, self._load(name), only_me)
        except Exception as exc:
            self.say(f"No se puede reproducir {name}: {exc}", YELLOW)
            return
        if only_me:
            self.say(f"Solo lo oyes tú: {Path(name).stem}")
        elif self.engine.discord_ok:
            self.say(f"Sonando: {Path(name).stem}", GREEN)
        else:
            self.say("Solo lo oyes tú: falta la salida a Discord", YELLOW)

    def _add(self):
        patterns = " ".join("*" + ext for ext in sorted(audio.EXTENSIONS))
        self._add_files(filedialog.askopenfilenames(parent=self, filetypes=[("Sonidos", patterns)]))

    def _add_files(self, chosen):
        """Copia archivos a la carpeta de sonidos, en el apartado que esté abierto."""
        added = 0
        for source in map(Path, chosen):
            target, n = SOUNDS / source.name, 2
            while target.exists():
                target = SOUNDS / f"{source.stem} {n}{source.suffix}"
                n += 1
            try:
                shutil.copy2(source, target)
            except OSError as exc:
                self.say(f"No se ha podido añadir {source.name}: {exc.strerror}", YELLOW)
                continue
            added += 1
            self.cfg["trims"].pop(target.name, None)  # resto de un sonido borrado que se llamaba igual
            if self.section is not None:
                self.cfg["section_of"][target.name] = self.section
                self._save()
        if added:
            self._scan_folder()
            self.say("Sonido añadido" if added == 1 else f"{added} sonidos añadidos", GREEN)

    def _download(self):
        """Abre la web y, durante un rato, mira si llegan sonidos nuevos a Descargas."""
        self.downloads = downloads_folder()
        self.downloads_from, self.downloads_until = time(), monotonic() + 1800
        webbrowser.open(SOUNDS_URL)

    def _scan_downloads(self):
        if not self.downloads or monotonic() > self.downloads_until:
            return
        found = []
        try:
            for path in self.downloads.iterdir():
                if path.suffix.lower() in audio.EXTENSIONS - {".mp4", ".webm"} and path not in self.offered:
                    info = path.stat()
                    if max(info.st_mtime, info.st_ctime) >= self.downloads_from and info.st_size:
                        if self.downloads_seen.get(path) == info.st_size:  # ya no crece: ha terminado de bajar
                            found.append(path)
                        self.downloads_seen[path] = info.st_size
        except OSError:
            return
        if found:
            self.offered += found
            self._offer((self.toast.files if self.toast else []) + found)

    def _offer(self, files):
        """Aviso flotante para añadir lo que se acaba de descargar."""
        self._close_toast()
        toast = self.toast = ctk.CTkFrame(self, fg_color=CARD, border_color=blend(ACCENT, 0.55, CARD), border_width=1,
                                          corner_radius=R(12))
        toast.files = files
        name = files[0].stem if len(files[0].stem) <= 34 else files[0].stem[:33] + "…"
        ctk.CTkLabel(toast, text="Sonido descargado" if len(files) == 1 else "Sonidos descargados", height=18,
                     text_color=MUTED, font=ctk.CTkFont(FONT, 12)).grid(row=0, column=0, sticky="w", padx=16, pady=(10, 0))
        ctk.CTkLabel(toast, text=name if len(files) == 1 else f"{len(files)} archivos", height=20, text_color=TEXT,
                     font=ctk.CTkFont(FONT_BOLD, 14)).grid(row=1, column=0, sticky="w", padx=16, pady=(0, 10))
        self._button(toast, "Añadir", lambda: (self._close_toast(), self._add_files(files)), ACCENT, width=80).grid(
            row=0, column=1, rowspan=2, padx=(12, 6))
        self._button(toast, "No", self._close_toast, width=48).grid(row=0, column=2, rowspan=2, padx=(0, 12))
        toast.place(relx=0.5, rely=1, y=-18, anchor="s")
        toast.lift()

    def _close_toast(self):
        if self.toast:
            self.toast.destroy()
        self.toast = None

    # --- copia de todo ---
    def _copy_menu(self):
        button = self.copy_button
        self._popup_menu(SimpleNamespace(x_root=button.winfo_rootx(), time=0,
                                         y_root=button.winfo_rooty() + button.winfo_height()), ACCENT, [
            "Sonidos, teclas, apartados y volúmenes",
            ("Guardar una copia", self._save_copy), ("Cargar una copia", self._load_copy)])

    def _in_background(self, work, done):
        """Hace algo lento fuera de la ventana y luego llama a done(resultado, problema) desde ella."""
        def run():
            result, problem = None, ""
            try:
                result = work()
            except RuntimeError as exc:
                problem = str(exc)
            except Exception as exc:
                problem = f"No se ha podido: {getattr(exc, 'strerror', None) or exc}"
            self.actions.put(lambda: done(result, problem))
        threading.Thread(target=run, daemon=True).start()

    def _save_copy(self):
        target = filedialog.asksaveasfilename(
            parent=self, title="Guardar una copia", defaultextension=".zip", filetypes=[("Copia de la Soundboard", "*.zip")],
            initialfile=f"Copia Soundboard {strftime('%Y-%m-%d')}.zip")
        if not target:
            return
        names = self._ordered()
        settings = copia.settings_of({**self.cfg, "order": names}, names, (STOP, MENU))
        photos = [PHOTOS / t["photo"] for t in self.cfg["themes"].values() if t["photo"] and (PHOTOS / t["photo"]).exists()]
        self.say("Guardando la copia…")
        self._in_background(lambda: copia.save(target, SOUNDS, names, settings, set(photos)), lambda _result, problem: self.say(
            problem or f"Copia guardada con {len(names)} sonidos: {Path(target).name}", YELLOW if problem else GREEN))

    def _load_copy(self):
        source = filedialog.askopenfilename(parent=self, title="Cargar una copia",
                                            filetypes=[("Copia de la Soundboard", "*.zip")])
        if source:
            self.say("Leyendo la copia…")
            self._in_background(lambda: copia.load(source, DATA / "copia", audio.EXTENSIONS, (STOP, MENU), KEY_NAMES),
                                self._copy_read)

    def _copy_read(self, result, problem):
        if problem:
            self.say(problem, YELLOW)
        elif not self.files or messagebox.askokcancel("Cargar una copia", parent=self, message=(
                f"La copia tiene {len(result[0])} sonidos.\n\nLos que ya tengas con el mismo nombre se quedarán como en la "
                "copia, con su tecla, su volumen y su apartado. También se pone su tema. El resto no se toca.")):
            self._apply_copy(*result)
        else:
            self.say("")
        shutil.rmtree(DATA / "copia", ignore_errors=True)

    def _apply_copy(self, names, data):
        """Mete los sonidos ya descomprimidos y pone sus ajustes."""
        mine = {n.lower(): n for n in self.files}  # para Windows, «Boom.mp3» y «boom.mp3» son el mismo
        failed, placed = 0, {STOP: STOP, MENU: MENU}
        for name in names:
            source, target = DATA / "copia" / name, SOUNDS / mine.get(name.lower(), name)
            try:
                if not target.exists() or not filecmp.cmp(source, target, shallow=False):
                    if target.exists() and not recycle(target):
                        raise OSError
                    shutil.move(source, target)
                placed[name] = target.name
            except OSError:
                failed += 1
        cfg = self.cfg
        for part in copia.BY_SOUND:
            for name, real in placed.items():
                if name not in (STOP, MENU) or name in data[part]:
                    cfg[part].pop(real, None)
        for name, combo in data["keys"].items():
            if name in placed:
                for other in [n for n, c in cfg["keys"].items() if c == combo]:  # una tecla, un sonido
                    del cfg["keys"][other]
                cfg["keys"][placed[name]] = combo
        known = {s.lower(): s for s in cfg["sections"]}
        for section in data["sections"]:
            if section.lower() not in known:
                known[section.lower()] = section
                cfg["sections"].append(section)
        for name, section in data["section_of"].items():
            if name in placed:
                cfg["section_of"][placed[name]] = known[section.lower()]
        for part in ("volumes", "trims", "favorites"):
            cfg[part].update({placed[n]: v for n, v in data[part].items() if n in placed})
        order = [placed[n] for n in data["order"] if n in placed]
        cfg["order"] = order + [n for n in self._ordered() if n not in order]
        self.engine.volumes.clear()
        self.engine.volumes.update(cfg["volumes"])
        if data["friends_gain"] is not None:
            self._gain("friends_gain", data["friends_gain"])
        if data["themes"]:
            PHOTOS.mkdir(exist_ok=True)
            for photo in (DATA / "copia" / copia.PHOTOS).glob("*"):
                shutil.move(photo, PHOTOS / photo.name)
            cfg["themes"].update(data["themes"])
        if data["theme"] in temas.PRESETS or data["theme"] in cfg["themes"]:
            cfg["theme"] = data["theme"]
            self._load_theme()
            self._restyle()
        self._save()
        self.files = None  # para que lo dibuje todo otra vez
        self._scan_folder()
        if failed:
            self.say(f"Copia cargada, pero {failed} sonidos no se han podido cambiar", YELLOW)
        else:
            self.say(f"Copia cargada: {len(names)} sonidos", GREEN)

    # --- versiones nuevas ---
    def _look_for_update(self):
        """Mira solo al arrancar la app. Si no hay internet, no molesta."""
        if actualizar.current() is not None:
            self._in_background(lambda: actualizar.newer(DATA / "actualizacion"),
                                lambda found, _problem: found and self._offer_update(found))

    def _search_update(self):
        """A mano: aquí sí se dice qué ha pasado."""
        if self.update_state and self.update_state[1]:
            return  # ya se está instalando
        self.say("Buscando una versión nueva…")

        def done(found, problem):
            if found:
                self.version = None  # aunque antes se eligiera «Luego»
                self._offer_update(found)
                self.say("")
            else:
                self.say(f"No se ha podido mirar: {problem}" if problem else "Ya tienes la última versión",
                         YELLOW if problem else GREEN)
        self._in_background(lambda: actualizar.newer(DATA / "actualizacion"), done)

    def _offer_update(self, version):
        if self.version and self.version["numero"] == version["numero"]:
            return
        self.version = version
        self._update_note(f"Hay una versión nueva: 1.{version['numero']}. La app se cierra y se vuelve a abrir sola.")

    def _update_note(self, text, busy=False):
        self.update_state = (text, busy)
        self.update_text.configure(text=text)
        for button in self.update_buttons:
            button.configure(state="disabled" if busy else "normal")
        self.update_bar.grid()

    def _update_later(self):
        self.update_state = None
        self.update_bar.grid_remove()

    def _update_app(self):
        self._update_note("Descargando la versión nueva…", busy=True)
        self._save()

        def done(program, problem):
            if not problem:
                try:
                    actualizar.install(program)
                    self._update_note("Instalando…", busy=True)
                    self.after(90_000, self._update_stuck)  # si todo va bien, para entonces esta app ya se ha cerrado
                    return
                except OSError as exc:
                    problem = f"No se ha podido abrir el instalador: {exc.strerror}"
            version = self.version
            self._update_note(problem)
            self._in_background(lambda: actualizar.newer(DATA / "actualizacion"),  # por si ha salido otra entretanto
                                lambda found, _problem: setattr(self, "version", found or version))
        self._in_background(lambda: actualizar.fetch(DATA / "actualizacion", self.version), done)

    def _update_stuck(self):
        self._update_note("No se ha instalado. Descárgala de la web que se acaba de abrir y ábrela.")
        webbrowser.open(actualizar.WEB)

    # --- atajos ---
    def _use_keys(self, ideas):
        self._end_capture()
        for name, combo in ideas:
            self.cfg["keys"][name] = combo
            if name in self.key_buttons:
                self.key_buttons[name].configure(text=self._key_text(name), **self._key_colors(name))
        self._apply_keys()
        self._save()
        self.keys_view.fill()
        self.say(f"{key_label(ideas[0][1])} lanza {self._title(ideas[0][0])}" if len(ideas) == 1 else
                 f"Puestos {len(ideas)} atajos. Los ves en cada sonido.", GREEN)

    def _toggle_quick(self):
        """Abre o cierra el menú rápido. También funciona con la ventana cerrada."""
        if self.quick:
            self.quick.close()
            return
        names = self._ordered() if self.files else []
        sounds = [(n, self._title(n), PADS[i % len(PADS)], "  ".join(
                      (["★"] if n in self.cfg["favorites"] else []) + ([key_label(self.cfg["keys"][n])] if n in self.cfg["keys"] else [])))
                  for i, n in enumerate(names)]
        self.quick = rapido.QuickMenu(self, sounds, self._find, self.trigger, lambda: setattr(self, "quick", None),
                                      SimpleNamespace(**temas.palette(self.theme)),
                                      self._get_window_scaling() * rapido.SIZES.get(self.cfg["quick_size"], ("", 1))[1],
                                      FONT, FONT_BOLD, self.cfg["quick_place"], self.cfg["quick_spot"], self._quick_moved)

    # --- temas ---
    def find_theme(self, name):
        return self.cfg["themes"].get(name) or temas.PRESETS.get(name)

    def _load_theme(self):
        """Pone los colores del tema elegido en las variables de este archivo, que son las que usa todo."""
        if not isinstance(self.cfg["theme"], str) or not self.find_theme(self.cfg["theme"]):
            self.cfg["theme"] = temas.DEFAULT
        self.theme = self.find_theme(self.cfg["theme"])
        globals().update(temas.palette(self.theme))
        self.configure(fg_color=BG)

    def _restyle(self):
        """Vuelve a crear la ventana con los colores nuevos. El sonido, el micro y las teclas no se enteran."""
        top = self.custom.top() if self.custom else None
        self._end_capture()
        self._close_volume()
        self._close_trim()
        self._close_guide()
        self._close_toast()
        self.drag = self.custom = self.quick = None
        self.curtain.drop()
        try:
            self.leds, self.photo, self.photo_key = [], None, None
            if self.place_timer:  # iba a repartir el fondo entre piezas que ya no van a estar
                self.after_cancel(self.place_timer)
                self.place_timer = None
            for child in self.winfo_children():
                child.destroy()
            self._build()
            if self.query:
                self.search.insert(0, self.query)
            self._fill_menus()
            self._show_banner()
            if self.update_state:
                self._update_note(*self.update_state)
            if self.files is not None:
                self._draw_cards()
            self.update_idletasks()
            self._refresh_photo()
            if top is not None:
                self.custom = personalizar.Customizer(self, FONT, FONT_BOLD, FONT_ICON, top)
            self._place_photo()
        finally:
            self.curtain.drop()  # y aún falta que se dibuje
        self._paint_title_bar()
        self._apply_keys()

    def _toggle_custom(self):
        if self.custom:
            self._close_custom()
            return
        self._close_volume()
        self._end_capture()
        self._apply_keys()
        self.custom_from = self.view
        self._open_view("sonidos")  # para ver cómo quedan
        self.custom = personalizar.Customizer(self, FONT, FONT_BOLD, FONT_ICON)

    def _close_custom(self):
        if self.custom:
            self.custom.destroy()
            self.custom = None
            self._open_view(self.custom_from)

    def _pick_theme(self, name):
        if name != self.cfg["theme"] and self.find_theme(name):
            self.cfg["theme"] = name
            self._load_theme()
            self._save()
            self._restyle()

    def _own_theme(self):
        """Los que vienen hechos no se tocan: al cambiar algo se crea uno propio con lo que había."""
        name, n = "Mi tema", 2
        while self.find_theme(name):
            name, n = f"Mi tema {n}", n + 1
        self.cfg["themes"][name] = {**self.theme, "pads": list(self.theme["pads"])}
        self.cfg["theme"] = name
        self.theme = self.cfg["themes"][name]

    def _edit_theme(self, live=False, **changes):
        """live: se está moviendo una barra; solo cambia el fondo, sin rehacer la ventana."""
        fresh = self.cfg["theme"] not in self.cfg["themes"]
        if fresh:
            self._own_theme()
        self.theme.update(changes)
        self._save_soon()
        if live:
            self.fresh_theme = fresh or getattr(self, "fresh_theme", False)
            self._photo_soon(60)
        else:
            self._load_theme()
            self._restyle()
            self._tidy_photos()

    def _new_theme(self):
        self._own_theme()
        self._save()
        self._restyle()
        self.say(f"Creado {self.cfg['theme']}. Cambia lo que quieras: se guarda solo.", GREEN)

    def _rename_theme(self):
        old = self.cfg["theme"]
        name = self._ask_text("Nombre del tema", "Nombre del tema:", old, 20)
        if not name or name == old:
            return
        if name.lower() in [n.lower() for n in [*temas.PRESETS, *self.cfg["themes"]] if n != old]:
            self.say(f"Ya hay un tema que se llama {name}", YELLOW)
            return
        self.cfg["themes"] = {name if n == old else n: t for n, t in self.cfg["themes"].items()}
        self.cfg["theme"] = name
        self._save()
        self._restyle()

    def _delete_theme(self):
        name = self.cfg["theme"]
        if messagebox.askyesno("Borrar tema", f"¿Borrar el tema {name}?", parent=self):
            self.cfg["themes"].pop(name, None)
            self.cfg["theme"] = temas.DEFAULT
            self._load_theme()
            self._save()
            self._tidy_photos()
            self._restyle()

    def _choose_photo(self):
        kinds = " ".join("*" + kind for kind in fondo.PHOTOS)
        chosen = filedialog.askopenfilename(parent=self, title="Elige una foto", filetypes=[("Fotos", kinds)])
        if chosen:
            self._use_photo(Path(chosen))

    def _use_photo(self, path):
        """Guarda una copia de la foto junto a los ajustes: da igual si luego se borra o se mueve la original."""
        def work():
            fondo.read_photo(path, 64, 64, "#000000")  # si no se puede abrir, avisa aquí
            data = path.read_bytes()
            name = hashlib.sha256(data).hexdigest()[:16] + path.suffix.lower()
            PHOTOS.mkdir(parents=True, exist_ok=True)
            (PHOTOS / name).write_bytes(data)
            return name
        self._in_background(work, lambda name, problem: self.say(problem, YELLOW) if problem else
                            self._edit_theme(background="foto", photo=name))

    def _tidy_photos(self):
        """Quita las copias de fotos que ya no usa ningún tema."""
        used = {t["photo"] for t in self.cfg["themes"].values()}
        for path in PHOTOS.glob("*") if PHOTOS.exists() else ():
            if temas.PHOTO.fullmatch(path.name) and path.name not in used:
                path.unlink(missing_ok=True)

    def _photo_soon(self, wait=150):
        if self.photo_timer:
            self.after_cancel(self.photo_timer)
        self.photo_timer = self.after(wait, self._refresh_photo)

    def _refresh_photo(self):
        """Prepara el fondo a la medida de la ventana."""
        if self.photo_timer:
            self.after_cancel(self.photo_timer)
            self.photo_timer = None
        width, height, theme = self.winfo_width(), self.winfo_height(), self.theme
        if self.state() in ("withdrawn", "iconic") or min(width, height) < 100:
            return
        key = (width, height, json.dumps(theme))
        if key != self.photo_key:
            self.photo_key = key
            if width * height < 1_300_000:
                try:
                    self._set_photo(key, fondo.picture(theme, PHOTOS, width, height), "")
                except RuntimeError as exc:
                    self._set_photo(key, None, str(exc))
            else:  # en pantalla completa tarda más: que no se quede parada la ventana
                copy = {**theme}
                self._in_background(lambda: fondo.pixels(copy, PHOTOS, width, height), lambda data, problem: self._set_photo(
                    key, data and tk.PhotoImage(data=data, format="ppm"), problem))
        if getattr(self, "fresh_theme", False):  # al mover una barra se ha creado un tema propio: que salga en la lista
            self.fresh_theme = False
            self.after(500, lambda: self.custom and self._restyle())

    def _set_photo(self, key, photo, problem):
        if key != self.photo_key:  # ya ha cambiado otra vez
            return
        if problem:
            self.say(f"No se puede poner el fondo: {problem}", YELLOW)
        self.photo = photo
        self.board.set_photo(photo, self.theme["glass"])
        self._place_photo()

    def _place_soon(self):
        if self.photo and not self.place_timer:
            self.place_timer = self.after_idle(self._place_photo)

    def _place_photo(self):
        """Reparte el fondo entre los huecos de la ventana: cada pieza enseña el trozo que tiene detrás."""
        if self.place_timer:  # si se ha llamado sin esperar, el que estaba pendiente ya no hace falta
            self.after_cancel(self.place_timer)
            self.place_timer = None
        if not self.back.winfo_exists():  # justo se está rehaciendo la ventana: al acabar se vuelve a llamar
            return
        left, top = self.winfo_rootx(), self.winfo_rooty()
        paint_widget(self.back, self.photo, 0, 0, True)
        above = (self.guide, self.trim, self.custom, self.toast, self.volume_pop, self.menu_pop)

        def visit(parent):
            for child in parent.winfo_children():
                if child in above or child is self.back or child is self.side:
                    continue
                if isinstance(child, Board):
                    child.place_photo()
                    continue
                canvas = child if isinstance(child, Caption) else getattr(child, "_canvas", None)
                if canvas is None or not child.winfo_ismapped():
                    continue
                clear = canvas is child or (isinstance(child, ctk.CTkFrame) and child.cget("fg_color") == "transparent")
                paint_widget(canvas, self.photo, child.winfo_rootx() - left, child.winfo_rooty() - top, clear)
                if clear and canvas is not child:
                    visit(child)
        visit(self)

    def _wheel(self, event):
        under = str(self.winfo_containing(event.x_root, event.y_root))
        for place in (self.custom, self.board, self.keys_view, self.side):
            if place and (under == str(place) or under.startswith(str(place) + ".")):
                place.scroll(-event.delta / 120 * 70 * self._get_window_scaling())
                return

    # --- recortar ---
    def _open_trim(self, sound):
        self._close_trim()
        self._end_capture()
        self._apply_keys()
        self.trim = TrimEditor(self, sound)

    def _close_trim(self):
        if self.trim:
            self.engine.stop_one(PREVIEW)
            self.focus_set()
            self.trim.destroy()
            self.trim = None
            self._apply_keys()

    def _set_trim(self, sound, trim):
        """trim es [inicio, final] en segundos, o None para que suene entero."""
        self._close_trim()
        if trim:
            self.cfg["trims"][sound] = trim
        else:
            self.cfg["trims"].pop(sound, None)
        self._save()
        self.engine.stop_one(sound)
        with self.cache_lock:
            self.cache.pop(sound, None)
        if sound in self.times:
            self.times[sound].configure(text="")  # _tick pone la duración nueva cuando esté cargado
        threading.Thread(target=self._preload, args=([sound],), daemon=True).start()
        self.say(f"{Path(sound).stem} recortado" if trim else f"{Path(sound).stem} suena entero", GREEN)

    # --- teclas ---
    def _capture(self, name):
        self._end_capture()
        self.capturing = name
        self.mouse = [MouseButton(vk) for vk in MOUSE]
        self.hotkeys.set({})  # para poder pulsar una tecla ya asignada
        self.key_buttons[name].configure(text="Pulsa tecla o ratón", fg_color=ACCENT, text_color=temas.ink(ACCENT))
        idea = atajos.recommend([name], self.cfg["keys"].values())
        self.say("F1-F11, teclado numérico, botones laterales del ratón o Ctrl/Alt + letra. "
                 + (f"Libre: {key_label(idea[0][1])}. " if idea else "") + "Esc cancela; Supr la quita.")
        self.focus_set()

    def _end_capture(self):
        name, self.capturing = self.capturing, None
        if name in self.key_buttons:
            self.key_buttons[name].configure(text=self._key_text(name), **self._key_colors(name))

    def _on_key(self, event):
        if event.keycode == 0x1B:
            self._close_menu()
            self._close_trim()
            if not self.capturing:
                self._close_custom()
        if not self.capturing:
            return
        vk = event.keycode
        if vk in (0x2E, 0x08):  # Supr o Retroceso
            self.cfg["keys"].pop(self.capturing, None)
        elif vk != 0x1B:
            if vk not in KEY_NAMES:
                return
            mods = ((MOD_CTRL if event.state & 0x4 else 0) | (MOD_SHIFT if event.state & 0x1 else 0)
                    | (MOD_ALT if event.state & 0x20000 else 0))
            if vk not in ALONE_OK and not mods & (MOD_CTRL | MOD_ALT):
                self.say("Esa tecla sola te estorbaría al escribir: combínala con Ctrl o Alt", YELLOW)
                return
            self._assign([mods, vk])
            return
        self._finish_capture()

    def _assign(self, combo):
        for other in [n for n, c in self.cfg["keys"].items() if c == combo]:
            del self.cfg["keys"][other]
            if other in self.key_buttons:
                self.key_buttons[other].configure(text=self._key_text(other), **self._key_colors(other))
        self.cfg["keys"][self.capturing] = combo
        self._finish_capture()

    def _finish_capture(self):
        self._end_capture()
        self.say("")
        self._apply_keys()
        self._save()
        if self.view == "atajos":
            self.keys_view.fill()

    def _capture_mouse(self):
        for button in self.mouse:
            if button.pressed():
                self._assign([held_mods(), button.vk])
                return

    def _apply_keys(self):
        self.hotkeys.set({n: c for n, c in self.cfg["keys"].items() if n in (STOP, MENU) or n in self.files})

    # --- guía para conectarla con Discord ---
    def _guide_state(self):
        """Paso que toca: "instalar", "reiniciar" o "discord"; None si ya está todo hecho."""
        if self.cfg["guide"]:  # VB-CABLE instalado desde aquí en ese momento
            if vbcable.boot_time() < self.cfg["guide"]:
                return "reiniciar"
            return "discord" if self.devices["cables"] else "instalar"
        if not self.devices["cables"]:
            return "instalar"
        return "discord" if self.discord_mic or not self.cfg["discord_told"] else None

    def _look_at_discord(self):
        """Mira qué micro usa Discord: si no es el cable, tus amigos no oyen los sonidos."""
        def done(mics, problem):
            if problem or not mics or not self.devices["cables"]:
                return  # no está en una llamada: se queda lo último que se vio
            before = self.discord_mic, self.cfg["guide"], self.cfg["discord_told"]
            self.discord_mic = None if any(cable for _, cable in mics) else mics[0][0]
            if not self.discord_mic:
                self.cfg["discord_told"] = True
                if self._guide_state() == "discord":
                    self.cfg["guide"] = self.cfg["windows_audio"] = None
            if before != (self.discord_mic, self.cfg["guide"], self.cfg["discord_told"]):
                self._save()
                self._show_banner()
        self._in_background(comprobar.discord_mics, done)

    # --- ¿no se oye? ---
    def _check_sound(self):
        """Vuelve a conectar todo y mira, paso a paso, por qué no se oyen los sonidos."""
        self._check_card([], "Comprobando… Tarda unos segundos.")
        if self.checking:
            return  # la que está en marcha dará el resultado
        self.update_idletasks()
        self.refresh_devices()
        self.checking = True
        phones = self.menus["phones"].get()
        args = self.engine, self._guide_state(), phones, self.devices["phones"].get(phones), self.cfg["phones_gain"]

        def done(found, problem):
            self.checking = False
            if self.guide:
                self._check_card(found or [], f"No se ha podido comprobar: {problem}" if problem else "")
        self._in_background(lambda: comprobar.report(*args), done)

    def _check_card(self, found, note):
        """found: lista de (si va bien, título, explicación, arreglo)."""
        self._close_guide()
        cover = self.guide = ctk.CTkFrame(self, fg_color=BG, corner_radius=0)
        cover.place(x=0, y=0, relwidth=1, relheight=1)
        cover.lift()
        card = ctk.CTkFrame(cover, fg_color=PANEL, corner_radius=R(16), border_width=1, border_color=CARD)
        card.place(relx=0.5, rely=0.5, anchor="center")
        ctk.CTkLabel(card, text="¿No se oyen los sonidos?", text_color=TEXT, font=ctk.CTkFont(FONT_BOLD, 24)).grid(
            row=0, column=0, sticky="w", padx=36, pady=(30, 6))
        for i, (good, title, about, _fix) in enumerate(found, 1):
            color = GREEN if good else YELLOW if good is None else RED
            row = ctk.CTkFrame(card, fg_color="transparent")
            row.grid(row=i, column=0, sticky="w", padx=36, pady=(12, 0))
            ctk.CTkLabel(row, text=ICONS["yes" if good else "info" if good is None else "no"], width=30, height=30,
                         corner_radius=R(8), text_color=color, fg_color=blend(color, 0.18, PANEL),
                         font=ctk.CTkFont(FONT_ICON, 13)).grid(row=0, column=0, rowspan=2, sticky="n", padx=(0, 14), pady=(2, 0))
            for line, (text, tint, font) in enumerate(((title, TEXT, (FONT_BOLD, 15)), (about, MUTED, (FONT, 14)))):
                ctk.CTkLabel(row, text=text, text_color=tint, font=ctk.CTkFont(*font), wraplength=460, justify="left",
                             anchor="w", height=20).grid(row=line, column=1, sticky="w")
        cover.note = ctk.CTkLabel(card, text=note, text_color=MUTED, font=ctk.CTkFont(FONT, 14), wraplength=500, justify="left")
        cover.note.grid(row=20, column=0, sticky="w", padx=36, pady=(8, 0))
        buttons = ctk.CTkFrame(card, fg_color="transparent")
        buttons.grid(row=21, column=0, sticky="w", padx=36, pady=(14, 30))
        fixes = [fix for good, _title, _about, fix in found if fix and good is False] or [
            fix for good, _title, _about, fix in found if fix]
        cover.buttons = []
        if fixes:
            text, command = {"volumen": ("Subirlos", self._raise_phones)}.get(
                fixes[0], ("Ver cómo se hace", lambda step=fixes[0]: self._open_guide(step)))
            cover.buttons.append(self._button(buttons, text, command, ACCENT, width=150, height=40))
        if found or note.startswith("No se"):
            cover.buttons.append(self._button(buttons, "Comprobar otra vez", self._check_sound, width=160, height=40))
        cover.buttons.append(self._button(buttons, "Cerrar", self._close_guide, width=90, height=40))
        for i, button in enumerate(cover.buttons):
            button.grid(row=0, column=i, padx=(0, 10))

    def _raise_phones(self):
        self.phones_controls[0][0]._command(0.4)
        self._check_sound()

    def _first_guide(self):
        if self._guide_state():
            self._open_guide()

    def _open_guide(self, step=None, notice=""):
        """Tapa la ventana con un solo paso de la guía, con su botón."""
        self._close_guide()
        step = step or self._guide_state() or "discord"
        if step == "instalar" and self.cfg["guide"] and not notice:
            notice = "VB-CABLE no ha quedado instalado. Vuelve a intentarlo."
        title, body, points = {
            "instalar": ("Conecta la app con Discord",
                         "Hace falta VB-CABLE, un micro virtual gratis. La app lo descarga de su web oficial y lo abre por ti.",
                         ("Pulsa Instalar VB-CABLE.", "Cuando Windows te pida permiso, pulsa Sí.",
                          "En la ventana que se abre, pulsa Install Driver y espera a que avise de que ha terminado.")),
            "reiniciar": ("Reinicia el PC",
                          "VB-CABLE ya está instalado, pero no funciona bien hasta que reinicies.",
                          ("Guarda lo que tengas abierto.", "Usa Reiniciar, no Apagar.",
                           "Al volver, la app se abre sola y sigue por aquí.")),
            "discord": ("Elige el micro en Discord",
                        "En Discord, abre Ajustes (la rueda) y entra en Voz y vídeo. Cambia estas tres cosas:",
                        ("Micrófono: CABLE Output (VB-Audio Virtual Cable).", "Altavoces: tus cascos de siempre.",
                         "Perfil de entrada: Estudio. Con los otros, Discord borra los sonidos.")),
        }[step]
        cover = self.guide = ctk.CTkFrame(self, fg_color=BG, corner_radius=R(0))
        cover.place(x=0, y=0, relwidth=1, relheight=1)
        cover.lift()
        card = ctk.CTkFrame(cover, fg_color=PANEL, corner_radius=R(16), border_width=1, border_color=CARD)
        card.place(relx=0.5, rely=0.5, anchor="center")
        number = ("instalar", "reiniciar", "discord").index(step)
        marks = ctk.CTkFrame(card, fg_color="transparent")
        marks.grid(row=0, column=0, sticky="w", padx=36, pady=(32, 0))
        for i in range(3):
            ctk.CTkFrame(marks, width=44, height=5, corner_radius=R(2), fg_color=ACCENT if i <= number else CARD).grid(
                row=0, column=i, padx=(0, 6))
        ctk.CTkLabel(marks, text=f"Paso {number + 1} de 3", text_color=MUTED, height=18,
                     font=ctk.CTkFont(FONT, 13)).grid(row=0, column=3, padx=(8, 0))
        ctk.CTkLabel(card, text=title, text_color=TEXT, font=ctk.CTkFont(FONT_BOLD, 24)).grid(
            row=1, column=0, sticky="w", padx=36, pady=(16, 4))
        wrap = {"justify": "left", "anchor": "w"}
        ctk.CTkLabel(card, text=body, text_color=MUTED, font=ctk.CTkFont(FONT, 15), wraplength=520, **wrap).grid(
            row=2, column=0, sticky="w", padx=36)
        steps = ctk.CTkFrame(card, fg_color="transparent")
        steps.grid(row=3, column=0, sticky="w", padx=36, pady=(18, 0))
        for i, text in enumerate(points):
            ctk.CTkLabel(steps, text=str(i + 1), width=28, height=28, corner_radius=R(8), text_color=ACCENT,
                         fg_color=blend(ACCENT, 0.18, PANEL), font=ctk.CTkFont(FONT_BOLD, 14)).grid(
                row=i, column=0, sticky="n", pady=(0, 10), padx=(0, 12))
            ctk.CTkLabel(steps, text=text, text_color=TEXT, font=ctk.CTkFont(FONT, 15), wraplength=480, **wrap).grid(
                row=i, column=1, sticky="w", pady=(0, 10))
        cover.note = ctk.CTkLabel(card, text=notice, text_color=YELLOW, font=ctk.CTkFont(FONT, 14), wraplength=520, **wrap)
        cover.note.grid(row=4, column=0, sticky="w", padx=36, pady=(4, 0))
        buttons = ctk.CTkFrame(card, fg_color="transparent")
        buttons.grid(row=5, column=0, sticky="w", padx=36, pady=(12, 32))
        cover.buttons = [self._button(buttons, text, command, color, width=width, height=40)
                         for text, command, color, width in {
            "instalar": (("Instalar VB-CABLE", self._install_cable, ACCENT, 180),
                         ("Abrir su web", lambda: webbrowser.open(vbcable.WEB), None, 120),
                         ("Ahora no", self._close_guide, None, 100)),
            "reiniciar": (("Reiniciar ahora", self._restart, ACCENT, 160), ("Luego", self._close_guide, None, 90)),
            "discord": (("Ya está", self._finish_guide, ACCENT, 110),
                        ("Abrir Discord", self._open_discord, None, 130), ("Comprobar", self._check_sound, None, 110)),
        }[step]]
        for i, button in enumerate(cover.buttons):
            button.grid(row=0, column=i, padx=(0, 10))

    def _close_guide(self):
        if self.guide:
            self.guide.destroy()
        self.guide = None

    def _finish_guide(self):
        self.cfg["guide"] = self.cfg["windows_audio"] = None
        self.cfg["discord_told"] = True
        self._save()
        self._close_guide()
        self._show_banner()

    def _install_cable(self):
        for button in self.guide.buttons:
            button.configure(state="disabled")
        self._guide_note("Descargando VB-CABLE de su web…")
        try:
            before = vbcable.defaults()
        except OSError:
            before = []
        self.cfg["windows_audio"] = before  # VB-CABLE se pone de altavoz y micro de Windows; luego se deshace
        self._save()

        def work():
            problem = ""
            try:
                program = vbcable.download(DATA)
                self.actions.put(lambda: self._guide_note(
                    "Pulsa Sí cuando Windows te pida permiso. Luego pulsa Install Driver en la ventana que se abre."))
                if not vbcable.run_setup(program):
                    problem = "Hace falta tu permiso para instalarlo. Pulsa otra vez y elige Sí."
                elif not vbcable.installed():
                    problem = "No se ha instalado. Pulsa otra vez y, en la ventana que se abre, elige Install Driver."
            except Exception as exc:
                problem = str(exc) if isinstance(exc, RuntimeError) else f"No se ha podido instalar: {exc}"
            self.actions.put(lambda: self._cable_done(problem))
        threading.Thread(target=work, daemon=True).start()

    def _guide_note(self, text):
        if self.guide:
            self.guide.note.configure(text=text, text_color=ACCENT)

    def _cable_done(self, problem):
        if problem:
            self._open_guide("instalar", problem)
            return
        self.cfg["guide"] = time()
        self._save()
        try:
            vbcable.open_after_restart(HERE / "app.py")
        except OSError:
            pass  # solo es una comodidad: puede abrirla él
        self.refresh_devices()
        self._open_guide("reiniciar")

    def _restart(self):
        self._save()
        vbcable.restart()

    def _open_discord(self):
        try:
            os.startfile("discord://-/settings/voice")
        except OSError:
            self.guide.note.configure(text="No encuentro Discord en este PC. Ábrelo tú.")

    def _show_banner(self):
        state = self._guide_state()
        if state:
            self.banner_text.configure(text={
                "instalar": "Tus amigos aún no te oyen: falta instalar VB-CABLE, el micro virtual gratis.",
                "reiniciar": "Reinicia el PC para terminar de instalar VB-CABLE.",
                "discord": f"No oyen tus sonidos: Discord usa otro micro ({self.discord_mic[:28]})." if self.discord_mic else
                           "Ya casi está: falta elegir el micro en Discord."}[state])
            self.banner.grid()
        else:
            self.banner.grid_remove()

    # --- dispositivos ---
    def _watch_audio(self):
        """Vuelve a conectar solo cuando cambian los dispositivos o alguno deja de responder."""
        if self.checking:
            self.after(2000, self._watch_audio)
            return
        signature, now = audio.device_signature(), monotonic()
        broken = self.audio_errors or bool(self.engine.lost())
        if signature != self.signature:
            self.signature, self.devices_changed = signature, True  # espera a que se estabilice
        elif self.devices_changed and (broken or not self.engine.playing()):
            self.retry_wait = 0
            self.refresh_devices()
        elif broken and now - self.last_refresh >= self.retry_wait:
            self.retry_wait = min(60, max(5, self.retry_wait * 2))  # cada vez más espaciado
            self.refresh_devices()
        elif not broken and now - self.last_refresh > 10:
            self.retry_wait = 0
        if now > self.discord_wait and self.devices["cables"]:
            self.discord_wait = now + 10
            self._look_at_discord()
        self.after(2000, self._watch_audio)

    def refresh_devices(self):
        self.devices_changed, self.audio_errors, self.last_refresh = False, False, monotonic()
        self.engine.close()
        if self.cfg["windows_audio"]:
            try:
                vbcable.restore(self.cfg["windows_audio"])
            except OSError:
                self.say("Revisa en Windows qué altavoces y micro están elegidos", YELLOW)
        try:
            sd._terminate()  # PortAudio solo ve los dispositivos nuevos al reiniciarse
            sd._initialize()
            self.devices = audio.list_devices()
        except Exception as exc:
            self.audio_errors = True
            self.say(f"Error de audio: {exc}", RED)
            return
        self._fill_menus()
        self._show_banner()
        self._start()

    def _fill_menus(self):
        for kind, group in (("mic", "mics"), ("cable", "cables"), ("phones", "phones")):
            names = list(self.devices[group])
            wanted = self.cfg[kind] if self.cfg[kind] in names else self.devices["default_" + kind]
            self.menus[kind].configure(values=names or ["No hay"])
            self.menus[kind].set(wanted or "No hay")

    def _pick(self, kind, name):
        self.cfg[kind] = name
        self._save()
        self._start()

    def _start(self):
        errors = self.engine.start(*(self.devices[group].get(self.menus[kind].get()) for kind, group in
                                     (("mic", "mics"), ("cable", "cables"), ("phones", "phones"))))
        self.audio_errors = bool(errors)
        if errors:
            self.say(" | ".join(errors), RED)
        elif self.engine.discord_ok:
            self.say("Todo listo", GREEN)
        else:
            self.say("Los sonidos solo los oyes tú hasta que instales VB-CABLE", YELLOW)

    def _gain(self, name, value):
        self.cfg[name] = value
        setattr(self.engine, name, value)
        self._save_soon()

    def _mic_volume(self, value):
        self._gain("mic_gain", value)
        self.mic_label.configure(text_color=YELLOW if value > 2 else MUTED)

    def _gate(self, value):
        self._gain("gate", value)
        self.gate_label.configure(text="Filtro de ruido: apagado" if value <= audio.GATE_OFF
                                  else f"Filtro de ruido: {value:.0f} dB")

    def _mic_button(self, parent):
        switch = self._switch(parent, "Micro abierto", lambda: self._mic(bool(switch.get())))
        Tip(switch, "Si lo cierras, en Discord solo se oyen los sonidos.")
        self.mic_switches.append(switch)
        self._mic(self.engine.mic_on)
        return switch

    def _mic(self, on):
        self.engine.mic_on = on
        for switch in self.mic_switches:
            switch.select() if on else switch.deselect()
            switch.configure(text="Micro abierto" if on else "Micro cerrado")

    def _tutorial(self):
        folder = Path(sys.executable).parent if getattr(sys, "frozen", False) else HERE
        try:
            os.startfile(folder / "TUTORIAL.html")
        except OSError:
            self.say("No encuentro el tutorial", YELLOW)

    def _save_soon(self):
        """Guarda cuando dejas de mover la barra, no en cada paso."""
        if self.save_timer:
            self.after_cancel(self.save_timer)
        self.save_timer = self.after(600, self._save)

    def _save(self):
        if self.state() != "zoomed":
            self.cfg["size"] = self.geometry().split("+")[0].split("-")[0]
        text = json.dumps(self.cfg, indent=2, ensure_ascii=False)
        # se escribe aparte y se cambia de golpe: si se va la luz a medias no se pierden los ajustes
        draft = CONFIG.with_suffix(".tmp")
        try:
            draft.write_text(text, encoding="utf-8")
            os.replace(draft, CONFIG)
        except OSError:
            CONFIG.write_text(text, encoding="utf-8")

    def _quit(self):
        self.tray.close()
        self._save()
        self.engine.close()
        self.destroy()



class TrimEditor(ctk.CTkFrame):
    """Tapa la ventana con la onda de un sonido, para elegir dónde empieza y dónde acaba."""
    WIDTH, HEIGHT, SHORTEST = 680, 150, 0.1

    def __init__(self, app, sound):
        super().__init__(app, fg_color=BG, corner_radius=R(0))
        self.app, self.sound, self.mono, self.dragging = app, sound, None, None
        self.color = app.pads[sound][1] if sound in app.pads else ACCENT
        self.place(x=0, y=0, relwidth=1, relheight=1)
        self.lift()
        card = ctk.CTkFrame(self, fg_color=PANEL, corner_radius=R(16), border_width=1, border_color=CARD)
        card.place(relx=0.5, rely=0.5, anchor="center")
        name = Path(sound).stem
        ctk.CTkLabel(card, text="Recortar", text_color=TEXT, font=ctk.CTkFont(FONT_BOLD, 24)).grid(
            row=0, column=0, sticky="w", padx=32, pady=(26, 0))
        ctk.CTkLabel(card, text=name if len(name) <= 70 else name[:69] + "…", text_color=MUTED,
                     font=ctk.CTkFont(FONT, 15)).grid(row=1, column=0, sticky="w", padx=32)
        scale = app._get_window_scaling()
        self.w, self.h = int(self.WIDTH * scale), int(self.HEIGHT * scale)
        self.canvas = tk.Canvas(card, width=self.w, height=self.h, bg=BG, highlightthickness=0, cursor="sb_h_double_arrow")
        self.canvas.grid(row=2, column=0, padx=32, pady=(16, 0))
        self.canvas.create_text(self.w / 2, self.h / 2, text="Cargando…", fill=MUTED, font=(FONT, 12), tags="wait")
        self.canvas.bind("<Button-1>", self._press)
        self.canvas.bind("<B1-Motion>", self._move)

        times = ctk.CTkFrame(card, fg_color="transparent")
        times.grid(row=3, column=0, sticky="ew", padx=32, pady=(14, 0))
        times.grid_columnconfigure(2, weight=1)
        font = ctk.CTkFont(FONT, 14)
        self.entries = []
        for i, text in enumerate(("Empieza en", "Acaba en")):
            box = ctk.CTkFrame(times, fg_color="transparent")
            box.grid(row=0, column=i, padx=(0, 22))
            ctk.CTkLabel(box, text=text, text_color=MUTED, font=font).grid(row=0, column=0, padx=(0, 8))
            entry = ctk.CTkEntry(box, width=72, height=30, corner_radius=R(6), border_width=1, border_color=HOVER,
                                 fg_color=BG, text_color=TEXT, font=ctk.CTkFont(FONT_BOLD, 14), justify="center")
            entry.grid(row=0, column=1)
            ctk.CTkLabel(box, text="s", text_color=MUTED, font=font).grid(row=0, column=2, padx=(6, 0))
            entry.bind("<Return>", lambda _event: app.focus_set())  # al salir de la casilla se aplica
            entry.bind("<KP_Enter>", lambda _event: app.focus_set())
            entry.bind("<FocusIn>", lambda _event: app.hotkeys.set({}))
            entry.bind("<FocusOut>", lambda _event, x=i: self._typed(x))
            self.entries.append(entry)
        self.length = ctk.CTkLabel(times, text="", text_color=TEXT, font=ctk.CTkFont(FONT_BOLD, 14))
        self.length.grid(row=0, column=2, sticky="e")
        self.note = ctk.CTkLabel(card, text="Arrastra los bordes de la onda. El archivo original no se toca.",
                                 text_color=MUTED, font=font)
        self.note.grid(row=4, column=0, sticky="w", padx=32, pady=(10, 0))

        row = ctk.CTkFrame(card, fg_color="transparent")
        row.grid(row=5, column=0, sticky="ew", padx=32, pady=(14, 28))
        row.grid_columnconfigure(3, weight=1)
        self.play = app._button(row, "Escuchar", self._listen, width=100)
        self.buttons = [self.play, app._button(row, "Quitar silencios", lambda: self._select(*audio.sounding(self.mono)), width=136),
                        app._button(row, "Entero", lambda: self._select(0, self.total), width=80),
                        app._button(row, "Guardar", self._save, ACCENT, width=100)]
        for button, column in zip(self.buttons, (0, 1, 2, 5)):
            button.grid(row=0, column=column, padx=(8 if column else 0, 0))
            button.configure(state="disabled")
        app._button(row, "Cancelar", app._close_trim, width=96).grid(row=0, column=4)
        app._in_background(lambda: audio.read_sound(SOUNDS / sound), self._ready)

    def _ready(self, mono, problem):
        if self.app.trim is not self:  # se ha cerrado antes de terminar de cargar
            return
        self.canvas.delete("wait")
        if problem:
            self._say(problem, YELLOW)
            return
        self.mono, self.total = mono, len(mono) / audio.SR
        self.shortest = min(self.SHORTEST, self.total)
        step = max(3, round(4 * self.w / self.WIDTH))
        self.bars = []
        for i, height in enumerate(audio.outline(mono, self.w // step)):
            half = max(1, height * (self.h / 2 - 12))
            x = i * step + step / 2
            self.bars.append((x, self.canvas.create_line(x, self.h / 2 - half, x, self.h / 2 + half, width=step - 1)))
        self.head = self.canvas.create_line(-9, 0, -9, self.h, fill=TEXT, width=2)
        self.edges = [(self.canvas.create_line(0, 0, 0, self.h, fill=TEXT, width=3),
                       self.canvas.create_rectangle(0, 0, 0, 0, fill=TEXT, width=0)) for _ in range(2)]
        for button in self.buttons:
            button.configure(state="normal")
        self._select(*(self.app.cfg["trims"].get(self.sound) or (0, self.total)))
        self._follow()

    def _say(self, text, color=None):
        self.note.configure(text=text, text_color=color or MUTED)

    def _select(self, start, end):
        self.app.engine.stop_one(PREVIEW)
        end = min(max(end, self.shortest), self.total)
        self.start, self.end = max(0, min(start, end - self.shortest)), end
        spots = [self.start / self.total * self.w, self.end / self.total * self.w]
        dark = blend(self.color, 0.25)
        for x, bar in self.bars:
            self.canvas.itemconfigure(bar, fill=self.color if spots[0] <= x <= spots[1] else dark)
        grip = self.h * 0.16
        for (line, handle), x, inside in zip(self.edges, spots, (1, -1)):
            x = min(max(x, 1), self.w - 2)
            self.canvas.coords(line, x, 0, x, self.h)
            self.canvas.coords(handle, x, self.h / 2 - grip, x + inside * self.w * 0.012, self.h / 2 + grip)
        for entry, value in zip(self.entries, (self.start, self.end)):
            entry.delete(0, "end")
            entry.insert(0, f"{value:.2f}".replace(".", ","))
        self.length.configure(text=f"Dura {self.end - self.start:.2f} s".replace(".", ","))

    def _typed(self, which):
        self.app._apply_keys()
        if self.mono is None:
            return
        values = [self.start, self.end]
        try:
            value = float(self.entries[which].get().strip().replace(",", "."))
            if math.isfinite(value) and abs(value - values[which]) > 0.005:  # sin tocarla no se pierde precisión
                values[which] = max(0, value)
        except ValueError:
            pass
        if values[0] >= values[1]:
            values = [self.start, self.end]
        self._select(*values)

    def _press(self, event):
        if self.mono is not None:
            middle = (self.start + self.end) / 2 / self.total * self.w
            self.dragging = 0 if event.x < middle else 1
            self._move(event)

    def _move(self, event):
        if self.mono is None or self.dragging is None:
            return
        value = min(max(event.x / self.w, 0), 1) * self.total
        if self.dragging == 0:
            self._select(min(value, self.end - self.shortest), self.end)
        else:
            self._select(self.start, max(value, self.start + self.shortest))

    def _piece(self):
        """El trozo elegido, listo para sonar; None si está en silencio."""
        try:
            return audio.level(audio.cut(self.mono, (self.start, self.end)))
        except RuntimeError:
            self._say("Ese trozo está en silencio. Elige otro.", YELLOW)
            return None

    def _listen(self):
        engine = self.app.engine
        if PREVIEW in engine.playing():
            engine.stop_one(PREVIEW)
            return
        piece = self._piece()
        if piece is not None:
            self._say("Solo lo oyes tú." if engine.phones_ok else "No puedo reproducirlo: revisa «Tus cascos».",
                      MUTED if engine.phones_ok else YELLOW)
            engine.volumes[PREVIEW] = self.app.cfg["volumes"].get(self.sound, 1)
            engine.play(PREVIEW, piece, only_me=True)

    def _follow(self):
        """Mueve la línea que marca por dónde va."""
        if self.app.trim is not self:
            return
        done = self.app.engine.progress().get(PREVIEW)
        x = -9 if done is None else (self.start + min(1, done[0]) * (self.end - self.start)) / self.total * self.w
        self.canvas.coords(self.head, x, 0, x, self.h)
        text = "Escuchar" if done is None else "Parar"
        if self.play.cget("text") != text:
            self.play.configure(text=text)
        self.after(40, self._follow)

    def _save(self):
        self.app.focus_set()
        self.app.update_idletasks()
        if self._piece() is not None:
            whole = self.start < 0.005 and self.end > self.total - 0.005
            self.app._set_trim(self.sound, None if whole else [round(self.start, 3), round(self.end, 3)])


if __name__ == "__main__":
    kernel32 = ctypes.WinDLL("kernel32", use_last_error=True)
    mutex = kernel32.CreateMutexW(None, False, "SoundboardMemesDiscord")
    if ctypes.get_last_error() == 183:  # ya hay una abierta: dos a la vez duplicarían tu voz
        if HIDDEN not in sys.argv and not bandeja.wake_running():
            messagebox.showinfo("Soundboard", "La soundboard ya está abierta.")
        sys.exit()
    # para que la barra de tareas muestre el icono de la app y no el de Python
    ctypes.windll.shell32.SetCurrentProcessExplicitAppUserModelID("Soundboard.Memes.Discord")
    ctk.set_appearance_mode("dark")
    App(HIDDEN in sys.argv).mainloop()
