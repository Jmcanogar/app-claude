"""Barra lateral: los apartados, y abajo los atajos, la configuración y los temas."""
import tkinter as tk
from tkinter import font as tkfont
from types import SimpleNamespace

import fondo
import temas
from tablero import Caption

WIDTH, ROW = 212, 38


class Item(tk.Canvas):
    """Una fila de la barra: icono, nombre y cuántos sonidos tiene."""

    def __init__(self, side, parent, icon, text, command, count=None):
        px, c = side.px, side.c
        super().__init__(parent, height=px(ROW), width=px(WIDTH - 24), bg=c.SIDE, highlightthickness=0, bd=0, cursor="hand2")
        self.side, self.text, self.command, self.count = side, text, command, count
        self.on = self.hot = self.marked = False
        self.shape = self.create_image(0, 0, anchor="nw")
        self.icon = self.create_text(px(20), px(ROW / 2), text=icon, font=side.fonts["icon"])
        self.label = self.create_text(px(38), px(ROW / 2), anchor="w", font=side.fonts["item"])
        self.number = self.create_text(0, px(ROW / 2), anchor="e", font=side.fonts["small"], text="" if count is None else count)
        self.bind("<Configure>", lambda _event: self.draw())
        self.bind("<Enter>", lambda _event: self.set(hot=True))
        self.bind("<Leave>", lambda _event: self.set(hot=False))
        self.bind("<ButtonRelease-1>", lambda e: 0 <= e.x < self.winfo_width() and 0 <= e.y < self.winfo_height() and command())

    def invoke(self):
        self.command()

    def cget(self, name):
        return self.text if name == "text" else super().cget(name)

    def set(self, **state):
        for name, value in state.items():
            setattr(self, name, value)
        self.draw()

    def draw(self):
        c, px, width = self.side.c, self.side.px, self.winfo_width()
        if width < 20:
            return
        fill = temas.mix(c.ACCENT, 0.18, c.SIDE) if self.on else temas.mix(c.TEXT, 0.07, c.SIDE) if self.hot or self.marked else None
        self.image = fill and fondo.rounded(width, px(ROW), min(px(c.R(9)), px(ROW) / 2), fill, c.TEXT if self.marked else None)
        self.itemconfigure(self.shape, image=self.image or "")
        self.itemconfigure(self.icon, fill=c.ACCENT if self.on else c.MUTED)
        text, room = self.text, width - px(38) - px(14) - (self.side.fonts["small"].measure(str(self.count)) + px(8) if self.count is not None else 0)
        while len(text) > 1 and self.side.fonts["item"].measure(text) > room:
            text = text[:-2].rstrip() + "…"
        self.itemconfigure(self.label, text=text, fill=c.TEXT if self.on or self.hot else temas.mix(c.TEXT, 0.8, c.SIDE))
        self.itemconfigure(self.number, fill=c.ACCENT if self.on else c.MUTED)
        self.coords(self.number, width - px(12), px(ROW / 2))


class Side(tk.Frame):
    def __init__(self, app, theme, scale, font, bold, icons, logo, note, search=None):
        """note: el texto de abajo del todo; search: qué hacer al pulsarlo, si se puede."""
        self.c = c = SimpleNamespace(**temas.palette(theme))
        self.scale = scale
        px = self.px
        super().__init__(app, bg=c.SIDE, width=px(WIDTH))
        self.fonts = {name: tkfont.Font(self, family=family, size=-px(size)) for name, family, size in (
            ("item", font, 14), ("small", font, 12), ("icon", icons, 15))}
        self.pack_propagate(False)
        tk.Frame(self, bg=c.CARD, width=1).pack(side="right", fill="y")
        head = tk.Frame(self, bg=c.SIDE)
        head.pack(fill="x", padx=px(14), pady=(px(14), px(16)))
        Caption(head, None, c.TEXT, c.SIDE, image=logo).pack(side="left", padx=(0, px(8)))
        Caption(head, (bold, -px(19)), c.TEXT, c.SIDE, "Soundboard").pack(side="left")
        label = tk.Label(self, text=note, bg=c.SIDE, fg=c.MUTED, font=self.fonts["small"], anchor="w")
        label.pack(side="bottom", fill="x", padx=px(22), pady=(px(4), px(12)))
        if search:
            label.configure(cursor="hand2")
            label.bind("<Enter>", lambda _event: label.configure(fg=c.ACCENT))
            label.bind("<Leave>", lambda _event: label.configure(fg=c.MUTED))
            label.bind("<ButtonRelease-1>", lambda _event: search())
        self.foot = tk.Frame(self, bg=c.SIDE)
        self.foot.pack(side="bottom", fill="x", padx=px(11))
        tk.Frame(self, bg=c.CARD, height=1).pack(side="bottom", fill="x", padx=px(20), pady=px(8))
        self.canvas = tk.Canvas(self, bg=c.SIDE, highlightthickness=0, bd=0, yscrollincrement=1, width=10, height=10)
        self.canvas.pack(fill="both", expand=True, padx=px(11))
        self.list = tk.Frame(self.canvas, bg=c.SIDE)
        self.canvas.create_window(0, 0, window=self.list, anchor="nw", tags="lista")
        self.canvas.bind("<Configure>", lambda e: self.canvas.itemconfigure("lista", width=e.width))
        self.list.bind("<Configure>", lambda e: self.canvas.configure(scrollregion=(0, 0, 1, e.height)))

    def px(self, size):
        return round(size * self.scale)

    def add(self, parent, icon, text, command, count=None):
        item = Item(self, parent, icon, text, command, count)
        item.pack(fill="x", pady=(0, self.px(3)))
        return item

    def clear(self):
        for item in self.list.winfo_children():
            item.destroy()

    def scroll(self, pixels):
        if self.canvas.yview() != (0.0, 1.0):
            self.canvas.yview_scroll(round(pixels), "units")
