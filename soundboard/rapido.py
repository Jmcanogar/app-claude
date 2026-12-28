"""Menú rápido: una ventana pequeña, encima de todo, para lanzar un sonido sin abrir la app."""
import ctypes
import tkinter as tk
from ctypes import wintypes
from tkinter import font as tkfont

import temas
from tablero import Board, Part

user32 = ctypes.WinDLL("user32")
user32.GetForegroundWindow.restype = wintypes.HWND
user32.GetAncestor.argtypes, user32.GetAncestor.restype = [wintypes.HWND, wintypes.UINT], wintypes.HWND
user32.SetForegroundWindow.argtypes = user32.BringWindowToTop.argtypes = [wintypes.HWND]
user32.GetWindowThreadProcessId.argtypes = [wintypes.HWND, ctypes.c_void_p]
user32.MonitorFromPoint.argtypes, user32.MonitorFromPoint.restype = [wintypes.POINT, wintypes.DWORD], wintypes.HANDLE
user32.GetMonitorInfoW.argtypes = [wintypes.HANDLE, ctypes.c_void_p]
WIDTH, ROW, COLUMNS, SHOWN = 520, 42, 2, 9  # SHOWN: filas a la vista
PLACES = {"centro": "En el centro", "raton": "Junto al ratón", "arriba-izquierda": "Arriba a la izquierda",
          "arriba-derecha": "Arriba a la derecha", "abajo-izquierda": "Abajo a la izquierda",
          "abajo-derecha": "Abajo a la derecha", "mio": "Donde yo lo deje"}
SIZES = {"pequeno": ("Pequeño", 0.8), "normal": ("Normal", 1), "grande": ("Grande", 1.25)}


class MonitorInfo(ctypes.Structure):
    _fields_ = [("size", wintypes.DWORD), ("whole", wintypes.RECT), ("work", wintypes.RECT), ("flags", wintypes.DWORD)]


class QuickMenu(tk.Toplevel):
    # se dibuja con las mismas piezas que los sonidos de la ventana grande
    shape, fit = Board.shape, Board.fit

    def __init__(self, app, sounds, find, play, closed, colors, scale, font, bold, where="centro", spot=None, moved=None):
        """sounds: lista de (nombre, título, color, atajo). find: filtra con lo escrito.

        where: una de PLACES. spot: dónde se dejó la última vez. moved: se llama al arrastrarlo."""
        super().__init__(app, bg=temas.mix(colors.ACCENT, 0.6, colors.PANEL))
        self.withdraw()
        self.overrideredirect(True)
        self.attributes("-topmost", True)
        self.sounds, self.find, self.play, self.closed, self.c, self.scale = sounds, find, play, closed, colors, scale
        self.glass, self.shapes, self.cut = 0, {}, {}
        self.rows, self.at = [], 0
        self.where, self.spot, self.moved, self.grip = where, spot, moved, None
        px, c = self.px, colors
        self.fonts = {name: tkfont.Font(self, family=family, size=-px(size)) for name, family, size in (
            ("title", bold, 14), ("small", font, 12), ("search", font, 15))}
        inside = tk.Frame(self, bg=c.BG)
        inside.pack(fill="both", expand=True, padx=1, pady=1)
        self.entry = tk.Entry(inside, bg=c.PANEL, fg=c.TEXT, insertbackground=c.TEXT, bd=0, font=self.fonts["search"],
                              highlightthickness=px(8), highlightbackground=c.PANEL, highlightcolor=c.PANEL)
        self.entry.pack(fill="x", padx=px(12), pady=(px(12), px(8)))
        rows = min(SHOWN, max(1, -(-len(sounds) // COLUMNS)))
        self.canvas = tk.Canvas(inside, bg=c.BG, highlightthickness=0, bd=0, height=px(rows * ROW), yscrollincrement=1)
        self.canvas.pack(fill="x", padx=px(9))
        hint = tk.Label(inside, text="Escribe para buscar  ·  1-9 o clic para lanzarlo  ·  Arrastra aquí para moverlo", bg=c.BG,
                        fg=c.MUTED, font=self.fonts["small"], cursor="fleur")
        hint.pack(fill="x", ipady=px(8))
        for part in (hint, inside):
            part.bind("<ButtonPress-1>", self._grab)
            part.bind("<B1-Motion>", self._drag)
            part.bind("<ButtonRelease-1>", self._drop)
        self.entry.bind("<Key>", self._key)
        self.entry.bind("<KeyRelease>", lambda _event: self._draw())
        self.bind("<MouseWheel>", lambda e: self._scroll(-e.delta / 120 * px(ROW)))
        self.typed, self.mouse = None, self.winfo_pointerxy()
        self._draw()
        self.before = user32.GetForegroundWindow()  # al cerrar se vuelve ahí: al juego, por ejemplo
        self._place(px(WIDTH))
        self.bind("<FocusOut>", lambda _event: self.after(60, self._left))
        self._to_front()

    def px(self, size):
        return round(size * self.scale)

    def _place(self, width):
        """En la pantalla donde está el ratón, o en la que se dejó, y siempre entero a la vista."""
        self.update_idletasks()
        point, info = wintypes.POINT(), MonitorInfo(size=ctypes.sizeof(MonitorInfo))
        user32.GetCursorPos(ctypes.byref(point))
        mouse = point.x, point.y
        if self.where == "mio" and self.spot:
            point.x, point.y = self.spot[0] + width // 2, self.spot[1] + self.winfo_reqheight() // 2
        user32.GetMonitorInfoW(user32.MonitorFromPoint(point, 2), ctypes.byref(info))
        work, height = info.work, self.winfo_reqheight()
        x, y, gap = (work.left + work.right - width) // 2, (work.top + work.bottom - height) // 2, self.px(16)
        if self.where == "raton":
            x, y = mouse[0] + gap, mouse[1] + gap
        elif self.where == "mio" and self.spot:
            x, y = self.spot
        elif "-" in self.where:
            x = work.left + gap if "izquierda" in self.where else work.right - width - gap
            y = work.top + gap if "arriba" in self.where else work.bottom - height - gap
        x, y = max(work.left, min(x, work.right - width)), max(work.top, min(y, work.bottom - height))
        self.geometry(f"{width}x{height}+{x}+{y}")
        self.deiconify()
        self.update_idletasks()
        corner = ctypes.c_int(2)  # esquinas redondas, en Windows 11
        ctypes.windll.dwmapi.DwmSetWindowAttribute(wintypes.HWND(self._handle()), 33, ctypes.byref(corner), 4)

    def _grab(self, event):
        self.grip = event.x_root - self.winfo_x(), event.y_root - self.winfo_y()

    def _drag(self, event):
        if self.grip:
            self.geometry(f"+{event.x_root - self.grip[0]}+{event.y_root - self.grip[1]}")
            self.spot = event.x_root - self.grip[0], event.y_root - self.grip[1]
            self.where = "mio"

    def _drop(self, _event):
        if self.grip and self.where == "mio" and self.moved:
            self.moved(list(self.spot))
        self.grip = None

    def _handle(self):
        return user32.GetAncestor(self.winfo_id(), 2)

    def _to_front(self):
        """Windows no deja ponerse delante a cualquiera: hay que pedirlo junto al programa que está ahora."""
        mine = self._handle()
        self.lift()
        user32.SetForegroundWindow(mine)
        if user32.GetForegroundWindow() != mine and self.before:
            me, other = ctypes.windll.kernel32.GetCurrentThreadId(), user32.GetWindowThreadProcessId(self.before, None)
            joined = user32.AttachThreadInput(me, other, True)
            user32.BringWindowToTop(mine)
            user32.SetForegroundWindow(mine)
            if joined:
                user32.AttachThreadInput(me, other, False)
        self.entry.focus_force()

    def _draw(self):
        text = self.entry.get()
        if text == self.typed:
            return
        self.typed, self.at = text, 0
        for row in self.rows:
            for part in row[1:]:
                self.canvas.delete(part.tag)
        self.canvas.delete("aviso")
        px, c, cell = self.px, self.c, (self.px(WIDTH) - 2 - 2 * self.px(9)) / COLUMNS
        self.rows = []
        wanted = self.find(text)
        for i, (name, title, color, key) in enumerate(s for s in self.sounds if s[0] in wanted):
            pad = Part(self, self.fonts["title"], c.R(9), anchor="w")
            dot = Part(self, self.fonts["small"], 12 if c.R(1) else 0)
            combo = Part(self, self.fonts["small"], anchor="e")
            x, y, w, h = i % COLUMNS * cell + px(3), i // COLUMNS * px(ROW), cell - px(6), px(ROW - 6)
            taken = self.fonts["small"].measure(key) + px(16) if key else 0
            pad.text_at = (px(42), h / 2)
            pad.configure(text=self.fit(title, self.fonts["title"], w - px(52) - taken), text_color=c.TEXT)
            dot.configure(text=str(i + 1) if i < 9 else "", fg_color=color, text_color=temas.ink(color))
            combo.configure(text=key, text_color=c.MUTED)
            combo.text_at = (w - px(10), h / 2)
            pad.place(x, y, w, h)
            dot.place(x + px(8), y + (h - px(24)) / 2, px(24), px(24))
            combo.place(x, y, w, h)
            for part in (pad, dot, combo):
                for event in ("<Enter>", "<Motion>"):
                    part.bind(event, lambda e, at=i: self._pointed(e, at))
                part.bind("<ButtonRelease-1>", lambda _event, n=name: self._launch(n))
            self.rows.append((name, pad, dot, combo))
        if not self.rows:
            self.canvas.create_text(px(WIDTH) / 2, px(ROW), text="No hay ningún sonido con ese nombre" if text else
                                    "Aún no hay sonidos", fill=c.MUTED, font=self.fonts["search"], tags="aviso")
        self.canvas.configure(scrollregion=(0, 0, 1, max(self.canvas.winfo_reqheight(), -(-len(self.rows) // COLUMNS) * px(ROW))))
        self.canvas.yview_moveto(0)
        self._select(0)

    def _pointed(self, event, at):
        """Si el ratón está quieto no cuenta: puede haber salido el menú justo debajo de él."""
        if (event.x_root, event.y_root) != self.mouse:
            self.mouse = event.x_root, event.y_root
            if at != self.at:
                self._select(at)

    def _select(self, at):
        self.at, c = at, self.c
        for i, (_name, pad, dot, _combo) in enumerate(self.rows):
            on = i == at
            pad.configure(fg_color=temas.mix(dot.cget("fg_color"), 0.32 if on else 0.1, c.PANEL),
                          border_color=dot.cget("fg_color") if on else None)

    def _scroll(self, pixels):
        self.canvas.yview_scroll(round(pixels), "units")

    def _key(self, event):
        digit = event.keysym.removeprefix("KP_")
        step = {"Down": COLUMNS, "Up": -COLUMNS, "Right": 1, "Left": -1}.get(event.keysym)
        if event.keysym == "Escape":
            self.close()
        elif event.keysym in ("Return", "KP_Enter"):
            if self.rows:
                self._launch(self.rows[self.at][0])
        elif digit in "123456789":
            if int(digit) <= len(self.rows):
                self._launch(self.rows[int(digit) - 1][0])
        elif step and self.rows:
            if 0 <= self.at + step < len(self.rows):
                self._select(self.at + step)
                pad, top = self.rows[self.at][1], self.canvas.canvasy(0)
                self._scroll(min(0, pad.y - top) + max(0, pad.y + self.px(ROW) - top - self.canvas.winfo_height()))
        else:
            return None
        return "break"

    def _launch(self, name):
        self.play(name)
        self.close()

    def _left(self):
        """Se ha pulsado en otro sitio."""
        if self.winfo_exists() and not self.focus_displayof():
            self.close(back=False)

    def close(self, back=True):
        before = self.before
        self.closed()
        self.destroy()
        if back and before:
            user32.SetForegroundWindow(before)
