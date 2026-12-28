"""Los sonidos, dibujados en un solo lienzo: es la única forma de que el fondo se vea a través de ellos."""
import tkinter as tk
from tkinter import font as tkfont

import customtkinter as ctk

import fondo

CARD_HEIGHT, CHIP_HEIGHT, VOLUME_WIDTH, GAP, INSET, ICON = 104, 28, 64, 12, 12, 38


class Part:
    """Un trozo del lienzo que se maneja como si fuera un botón: configure, cget, bind y su posición."""
    count = 0

    def __init__(self, board, font, radius=0, anchor="center"):
        Part.count += 1
        self.board, self.canvas, self.font, self.radius, self.anchor = board, board.canvas, font, radius, anchor
        self.tag = f"parte{Part.count}"
        self.look = {"text": "", "fg_color": None, "text_color": None, "border_color": None}
        self.x = self.y = self.w = self.h = 0
        self.binds = []
        self.solid = False  # que no se transparente con foto de fondo
        self.text_at = None  # dónde va el texto dentro del trozo; None es en el centro
        self.hover, self.over = None, False  # color con el ratón encima
        self.shape = self.canvas.create_image(0, 0, anchor="nw", tags=self.tag)
        self.label = self.canvas.create_text(0, 0, font=font, anchor=anchor, tags=self.tag)

    def configure(self, **look):
        if any(self.look[k] != v for k, v in look.items()):
            self.look.update(look)
            self.draw()

    def cget(self, name):
        return self.look[name]

    def place(self, x, y, w, h):
        self.x, self.y, self.w, self.h = round(x), round(y), round(w), round(h)
        self.draw()

    def draw(self):
        if not self.w:
            return
        look = self.look
        fill = self.hover if self.over and self.hover else look["fg_color"]
        if fill:
            image = self.board.shape(self.w, self.h, self.radius, fill, look["border_color"], self.solid)
            self.canvas.itemconfigure(self.shape, image=image)
            self.image = image  # sin guardarla, desaparece
            self.canvas.coords(self.shape, self.x, self.y)
        else:
            self.canvas.itemconfigure(self.shape, image="")
        dx, dy = self.text_at or (self.w / 2 if self.anchor == "center" else 0, self.h / 2)
        self.canvas.coords(self.label, self.x + dx, self.y + dy)
        room = self.w - (dx if self.anchor == "w" else 0) - self.board.px(10 if self.radius else 0)
        text = self.board.fit(look["text"], self.font, room)
        self.canvas.itemconfigure(self.label, text=text, fill=look["text_color"] or "")

    def bind(self, event, action, add=None):
        self.binds.append((event, self.canvas.tag_bind(self.tag, event, action, add="+")))

    def button(self, action, hover):
        """Que se comporte como un botón."""
        self.hover = hover

        def enter(on):
            self.over = on
            self.canvas.configure(cursor="hand2" if on else "")
            self.draw()
        self.bind("<Enter>", lambda _event: enter(True))
        self.bind("<Leave>", lambda _event: enter(False))
        self.bind("<ButtonRelease-1>", lambda event: self.contains(event) and action())

    def contains(self, event):
        x, y = event.x_root - self.winfo_rootx(), event.y_root - self.winfo_rooty()
        return event.widget is self.canvas and 0 <= x < self.w and 0 <= y < self.h

    def winfo_rootx(self):
        return self.canvas.winfo_rootx() + self.x - round(self.canvas.canvasx(0))

    def winfo_rooty(self):
        return self.canvas.winfo_rooty() + self.y - round(self.canvas.canvasy(0))

    def winfo_width(self):
        return self.w

    def winfo_height(self):
        return self.h


class Card:
    def __init__(self, board, name):
        fonts = board.fonts
        self.name = name
        self.pad = Part(board, fonts["title"], 14, anchor="w")
        self.icon = Part(board, fonts["icon"], ICON / 2)
        self.icon.solid = True
        self.time = Part(board, fonts["small"], anchor="w")
        self.key = Part(board, fonts["small"], 8)
        self.volume = Part(board, fonts["small"], 8)
        self.parts = (self.pad, self.icon, self.time, self.key, self.volume)
        self.bar = board.canvas.create_rectangle(0, 0, 0, 0, width=0, state="hidden", tags=self.pad.tag)


class Board(tk.Frame):
    def __init__(self, parent, bg, bar, bar_hover, scale, font, bold, icons):
        super().__init__(parent, bg=bg)
        self.scale = scale
        self.fonts = {name: tkfont.Font(self, family=family, size=-self.px(size)) for name, family, size in (
            ("title", bold, 15), ("small", font, 12), ("icon", icons, 15), ("note", font, 16))}
        self.canvas = tk.Canvas(self, bg=bg, highlightthickness=0, bd=0, yscrollincrement=1)
        self.scrollbar = ctk.CTkScrollbar(self, fg_color="transparent", bg_color=bg, button_color=bar,
                                          button_hover_color=bar_hover, command=self._scrolled, width=14)
        self.canvas.pack(side="left", fill="both", expand=True)
        self.canvas.configure(yscrollcommand=self._moved)
        self.canvas.bind("<Configure>", lambda _event: self.layout())
        self.photo = None  # imagen de toda la ventana; aquí se ve el trozo que toca
        self.photo_item = self.canvas.create_image(0, 0, anchor="nw")
        self.glass = 0
        self.cards, self.shapes, self.cut = {}, {}, {}
        self.columns = self.height = 0
        self.note = Part(self, self.fonts["note"])

    def px(self, size):
        return round(size * self.scale)

    def clear(self):
        for card in self.cards.values():
            for part in card.parts:
                self.canvas.delete(part.tag)
                for event, command in part.binds:
                    self.canvas.tk.call(str(self.canvas), "bind", part.tag, event, "")
                    self.canvas.deletecommand(command)
        self.cards = {}
        self.canvas.configure(cursor="")

    def add(self, name):
        card = self.cards[name] = Card(self, name)
        return card

    def shape(self, w, h, radius, fill, border, solid=False):
        key = (w, h, radius, fill, border, solid)
        if key not in self.shapes:
            if len(self.shapes) > 150:
                self.shapes = {}
            self.shapes[key] = fondo.rounded(w, h, self.px(radius), fill, border, 1 if solid else 1 - self.glass)
        return self.shapes[key]

    def fit(self, text, font, width):
        """Recorta el texto con puntos suspensivos si no cabe."""
        key = (text, str(font), width)
        if key not in self.cut:
            if len(self.cut) > 500:
                self.cut.clear()
            short = text
            while len(short) > 1 and font.measure(short) > width:
                short = short[:-2].rstrip() + "…"
            self.cut[key] = short
        return self.cut[key]

    def layout(self):
        """Coloca las tarjetas en columnas."""
        px = self.px
        width = self.canvas.winfo_width() - px(10)  # sitio para la barra
        if width < 50:
            return
        self.columns = max(2, int(width / self.scale // 215))
        self.shapes = {}
        cell = width / self.columns
        for i, card in enumerate(self.cards.values()):
            x, y = (i % self.columns) * cell + px(GAP / 2), i // self.columns * px(CARD_HEIGHT + GAP)
            w = int(cell - px(GAP))
            inner, words = w - 2 * px(INSET), px(INSET + ICON + 10)
            card.pad.text_at = (words, px(INSET + 11))
            card.pad.place(x, y, w, px(CARD_HEIGHT))
            card.icon.place(x + px(INSET), y + px(INSET), px(ICON), px(ICON))
            card.time.place(x + words, y + px(INSET + 20), w - words - px(INSET), px(18))
            low = y + px(CARD_HEIGHT - INSET - CHIP_HEIGHT)
            card.key.place(x + px(INSET), low, inner - px(VOLUME_WIDTH + 6), px(CHIP_HEIGHT))
            card.volume.place(x + px(INSET) + inner - px(VOLUME_WIDTH), low, px(VOLUME_WIDTH), px(CHIP_HEIGHT))
        rows = -(-len(self.cards) // self.columns)
        self.height = rows * px(CARD_HEIGHT + GAP)
        self.note.place(0, px(30), width, px(40))
        self.canvas.configure(scrollregion=(0, 0, width, max(self.height, self.canvas.winfo_height())))
        self._bar()
        self._moved(*self.canvas.yview())

    def _bar(self):
        needed = self.height > self.canvas.winfo_height() > 1
        if needed and not self.scrollbar.winfo_ismapped():
            self.scrollbar.place(relx=1, rely=0, relheight=1, anchor="ne")
        elif not needed:
            self.scrollbar.place_forget()

    def _scrolled(self, *args):
        self.canvas.yview(*args)

    def _moved(self, first, last):
        self.scrollbar.set(first, last)
        self.place_photo()

    def scroll(self, pixels):
        if self.height > self.canvas.winfo_height():
            self.canvas.yview_scroll(round(pixels), "units")

    def set_photo(self, photo, glass):
        self.photo, self.glass = photo, glass if photo else 0
        self.shapes = {}
        self.canvas.itemconfigure(self.photo_item, image=photo or "")
        for card in self.cards.values():
            for part in card.parts:
                part.draw()
        self.place_photo()

    def place_photo(self):
        """El fondo se queda quieto aunque las tarjetas se muevan."""
        if self.photo:
            top = self.winfo_toplevel()
            self.canvas.coords(self.photo_item, self.canvas.canvasx(0) - self.canvas.winfo_rootx() + top.winfo_rootx(),
                               self.canvas.canvasy(0) - self.canvas.winfo_rooty() + top.winfo_rooty())
            bar = self.scrollbar
            if bar.winfo_ismapped():
                paint_widget(bar._canvas, self.photo, bar.winfo_rootx() - top.winfo_rootx(),
                             bar.winfo_rooty() - top.winfo_rooty(), True)
                bar._canvas.tag_raise("scrollbar_parts")

    def progress(self, name, done, color):
        """Raya que avanza mientras suena; None la quita."""
        card, px = self.cards[name], self.px
        if done is None:
            self.canvas.itemconfigure(card.bar, state="hidden")
            return
        pad = card.pad
        left, top = pad.x + px(INSET), pad.y + px(INSET + ICON + 5)
        full = pad.w - 2 * px(INSET)
        self.canvas.coords(card.bar, left, top, left + max(1, full * min(1, done)), top + max(2, px(3)))
        self.canvas.itemconfigure(card.bar, state="normal", fill=color)
        self.canvas.tag_raise(card.bar)

    def pad_at(self, x_root, y_root):
        """El sonido que hay en ese punto de la pantalla, o None."""
        x = self.canvas.canvasx(x_root - self.canvas.winfo_rootx())
        y = self.canvas.canvasy(y_root - self.canvas.winfo_rooty())
        for name, card in self.cards.items():
            pad = card.pad
            if pad.x <= x < pad.x + pad.w and pad.y <= y < pad.y + pad.h:
                return name
        return None


class Caption(tk.Canvas):
    """Texto (o imagen) suelto sobre el fondo. Una etiqueta normal taparía la foto con un rectángulo."""

    def __init__(self, parent, font, color, bg, text="", image=None, height=None):
        self.face = tkfont.Font(parent, font=font)
        self.words = self.item = None
        super().__init__(parent, bg=bg, highlightthickness=0, bd=0,
                         height=image.height() if image else height or self.face.metrics("linespace"),
                         width=image.width() if image else self.face.measure(text) + 2)
        self.words, self.fixed = text, bool(text or image)
        if image:
            self.create_image(0, 0, anchor="nw", image=image, tags="texto")
        else:
            self.item = self.create_text(0, 0, anchor="nw", font=self.face, fill=color, text=text, tags="texto")

    def configure(self, text=None, text_color=None, **options):
        if text is not None and self.item:
            self.words = text
            self.itemconfigure(self.item, text=text)
        if text_color is not None and self.item:
            self.itemconfigure(self.item, fill=text_color)
        if options or (text is None and text_color is None):
            return super().configure(**options)

    def cget(self, name):
        return self.words if name == "text" else super().cget(name)


def paint_widget(canvas, photo, x, y, on_top):
    """Pone detrás (o encima, si el widget es transparente) el trozo del fondo que le toca."""
    item = getattr(canvas, "fondo_item", None)
    if item is None:
        if not photo:
            return
        item = canvas.fondo_item = canvas.create_image(0, 0, anchor="nw", tags="fondo")
        lower = canvas.tag_lower

        def keep_under(*args):  # la librería manda sus formas al fondo del todo: la foto va aún más abajo
            lower(*args)
            if not canvas.fondo_top:
                lower(item)
        canvas.tag_lower = keep_under
    canvas.fondo_top = on_top
    canvas.itemconfigure(item, image=photo or "")
    canvas.coords(item, -x, -y)
    if on_top:
        canvas.tag_raise(item)
        canvas.tag_raise("texto")
    else:
        canvas.tag_lower(item)
