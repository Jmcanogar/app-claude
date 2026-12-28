"""Los sonidos, dibujados en un solo lienzo: es la única forma de que el fondo se vea a través de ellos."""
import tkinter as tk
from tkinter import font as tkfont

import customtkinter as ctk
import numpy as np

import fondo
import temas

CARD_HEIGHT, CHIP_HEIGHT, VOLUME_WIDTH, GAP, INSET, ICON = 102, 28, 62, 12, 12, 38
# cómo se dibuja la onda: ancho de cada barra y hueco entre ellas
WAVES = {"barras": (3, 2), "gruesas": (6, 3), "finas": (2, 2), "lineas": (1, 3), "bloques": (6, 2), "onda": (4, 0)}
FLAT = np.full(120, 0.0)


class Wave:
    """La onda de un sonido en un lienzo: lo que ya ha sonado va en un color y lo que falta en otro."""

    def __init__(self, canvas, kind, scale, tags=()):
        self.canvas, self.kind, self.scale = canvas, kind, scale
        self.bar, self.gap = (max(1, round(n * scale)) if n else 0 for n in WAVES[kind])
        self.items = [canvas.create_polygon(0, 0, 0, 0, 0, 0, width=0, tags=tags, state="hidden") for _ in range(2)]
        self.source, self.area, self.heights, self.cut, self.colors = FLAT, None, None, None, None

    def place(self, source, x, y, w, h):
        """source: la altura de la onda, de 0 a 1, por columnas; None si aún no se ha cargado."""
        source = FLAT if source is None else source
        if self.area == (x, y, w, h) and self.source is source:
            return
        self.source, self.area = source, (x, y, w, h)
        count = max(1, int((w + self.gap) // (self.bar + self.gap)))
        edges = np.linspace(0, len(source), count + 1).astype(int)[:-1]
        heights = np.maximum.reduceat(source, np.minimum(edges, len(source) - 1)) ** 0.75 * h / 2
        if self.kind == "bloques":
            step = max(2, h / 8)
            heights = np.round(heights / step) * step
        self.heights = np.maximum(heights, max(1, self.scale))
        done, self.cut = self.cut, None
        self.progress(done or 0, True)

    def progress(self, done, columns=False):
        """done: de 0 a 1."""
        if self.heights is None:
            return
        cut = min(done, len(self.heights)) if columns else round(len(self.heights) * min(1, max(0, done)))
        if cut == self.cut:
            return
        self.cut = cut
        for item, first, last in ((self.items[0], 0, cut), (self.items[1], cut, len(self.heights))):
            if self.kind == "onda" and first:
                first -= 1  # que las dos mitades se toquen
            if last - first < (2 if self.kind == "onda" else 1) or not self.area[2]:
                self.canvas.itemconfigure(item, state="hidden")
                continue
            self.canvas.coords(item, *self._points(first, last))
            self.canvas.itemconfigure(item, state="normal")

    def _points(self, first, last):
        x, y, _w, h = self.area
        middle, step = y + h / 2, self.bar + self.gap
        up, down = [], []
        for i in range(first, last):
            left, tall = x + i * step, float(self.heights[i])
            if self.kind == "onda":
                up += (left, middle - tall)
                down.append((left, middle + tall))
            else:
                right = left + self.bar
                up += (left, middle, left, middle - tall, right, middle - tall, right, middle)
                down.append((left, middle, left, middle + tall, right, middle + tall, right, middle))
        for part in reversed(down):
            up += part if self.kind == "onda" else (part[6], part[7], part[4], part[5], part[2], part[3], part[0], part[1])
        return up

    def paint(self, done, left):
        if self.colors != (done, left):
            self.colors = done, left
            for item, color in zip(self.items, (done, left)):
                self.canvas.itemconfigure(item, fill=color)

    def show(self, on):
        if not on:
            self.area = self.heights = None  # al volver se dibuja otra vez
            for item in self.items:
                self.canvas.itemconfigure(item, state="hidden")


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
        self.spare = 0  # sitio que deja libre el texto a la derecha
        self.solid = False  # que no se transparente con foto de fondo
        self.text_at = None  # dónde va el texto dentro del trozo; None es en el centro
        self.hover, self.over = None, False  # color con el ratón encima
        self.upper, self.changed = False, None  # todo en mayúsculas; a quién avisar si cambia
        self.shape = self.canvas.create_image(0, 0, anchor="nw", tags=self.tag)
        self.label = self.canvas.create_text(0, 0, font=font, anchor=anchor, tags=self.tag)

    def configure(self, **look):
        if any(self.look[k] != v for k, v in look.items()):
            self.look.update(look)
            self.draw()
            if self.changed:
                self.changed()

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
        room = self.w - (dx if self.anchor == "w" else 0) - self.board.px(10) - self.spare
        text = self.board.fit(look["text"].upper() if self.upper else look["text"], self.font, room)
        self.canvas.itemconfigure(self.label, text=text, fill=look["text_color"] or "")

    def show(self, on):
        self.canvas.itemconfigure(self.tag, state="normal" if on else "hidden")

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
        fonts, style, canvas = board.fonts, board.style, board.canvas
        rounding = lambda radius: min(18, radius * style["round"])
        self.name = name
        self.shadow = canvas.create_rectangle(0, 0, 0, 0, width=0, state="hidden")
        self.pad = Part(board, fonts["title"], rounding(12), anchor="w")
        self.pad.upper = style["upper"]
        canvas.addtag_withtag(self.pad.tag, self.shadow)
        self.stripe = canvas.create_rectangle(0, 0, 0, 0, width=0, state="hidden", tags=self.pad.tag)
        self.icon = Part(board, fonts["icon"], ICON / 2 if style["round"] >= 1 else rounding(8))
        self.icon.solid = True
        self.time = Part(board, fonts["small"], anchor="w")
        self.key = Part(board, fonts["small"], rounding(8))
        self.volume = Part(board, fonts["small"], rounding(8))
        self.star = Part(board, fonts["star"])
        self.key.changed = self.volume.changed = lambda: board.arrange(self)
        self.parts = (self.pad, self.icon, self.time, self.key, self.volume, self.star)
        self.wave = Wave(canvas, style["wave"], board.scale, self.pad.tag)
        self.sound = None  # la forma de su onda


class Board(tk.Frame):
    def __init__(self, parent, bg, bar, bar_hover, scale, font, bold, icons, style, shown):
        """shown(nombre) dice si hay que enseñar su tecla, su volumen y su estrella."""
        super().__init__(parent, bg=bg)
        self.scale, self.style, self.shown = scale, style, shown
        self.fonts = {name: tkfont.Font(self, family=family, size=-self.px(size)) for name, family, size in (
            ("title", bold, 15), ("small", font, 12), ("icon", icons, 15), ("star", icons, 14), ("note", font, 16))}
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
        radius = min(radius, w / 2 / self.scale, h / 2 / self.scale)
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
        self.columns = max(2, int(width / self.scale // 205))
        self.shapes = {}
        cell = width / self.columns
        for i, card in enumerate(self.cards.values()):
            x, y = (i % self.columns) * cell + px(GAP / 2), i // self.columns * px(CARD_HEIGHT + GAP)
            w = int(cell - px(GAP))
            words = px(INSET + ICON + 10)
            card.pad.text_at = (words, px(INSET + 11))
            lift = px(4) if self.style["shadow"] else 0
            card.pad.place(x, y, w - lift, px(CARD_HEIGHT) - lift)
            w -= lift
            if lift:
                self.canvas.coords(card.shadow, x + lift, y + lift, x + w + lift, y + px(CARD_HEIGHT))
                self.canvas.itemconfigure(card.shadow, state="normal")
            if self.style["stripe"]:
                self.canvas.coords(card.stripe, x, y + px(4), x + px(3), y + px(CARD_HEIGHT - 4))
                self.canvas.itemconfigure(card.stripe, state="normal")
            card.icon.place(x + px(INSET), y + px(INSET), px(ICON), px(ICON))
            card.time.place(x + words, y + px(INSET + 20), w - words - px(INSET), px(18))
            self.arrange(card)
        rows = -(-len(self.cards) // self.columns)
        self.height = rows * px(CARD_HEIGHT + GAP)
        self.note.place(0, px(30), width, px(40))
        self.canvas.configure(scrollregion=(0, 0, width, max(self.height, self.canvas.winfo_height())))
        self._bar()
        self._moved(*self.canvas.yview())

    def arrange(self, card):
        """La fila de abajo: la onda y, si hacen falta, la tecla y el volumen."""
        px, pad = self.px, card.pad
        if not pad.w or card.name not in self.cards:
            return
        key, volume, star, hot = self.shown(card.name)
        card.star.place(pad.x + pad.w - px(33), pad.y + px(7), px(28), px(28))
        card.star.show(star)
        spare = px(24) if star else 0
        if pad.spare != spare:
            pad.spare = spare
            pad.draw()
        left, right = pad.x + px(INSET), pad.x + pad.w - px(INSET)
        low = pad.y + px(CARD_HEIGHT - INSET - CHIP_HEIGHT) - (px(4) if self.style["shadow"] else 0)
        room = right - left - px(VOLUME_WIDTH + 6)
        width = room if hot else min(room, card.key.font.measure(card.key.cget("text")) + px(20))
        card.key.place(left, low, width, px(CHIP_HEIGHT))
        card.volume.place(right - px(VOLUME_WIDTH), low, px(VOLUME_WIDTH), px(CHIP_HEIGHT))
        card.key.show(key)
        card.volume.show(volume)
        if key:
            left += width + px(10)
        if volume:
            right -= px(VOLUME_WIDTH + 10)
        fits = right - left > px(20)
        if fits:
            card.wave.place(card.sound, left, low + px(1), right - left, px(CHIP_HEIGHT - 2))
        else:
            card.wave.show(False)

    def set_wave(self, name, sound):
        card = self.cards[name]
        if card.sound is not sound:
            card.sound = sound
            self.arrange(card)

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

    def progress(self, name, done):
        """Rellena la onda mientras suena; None la deja como estaba."""
        self.cards[name].wave.progress(done or 0)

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


class Player(tk.Canvas):
    """Lo que está sonando: su nombre, lo que queda y la onda."""

    def __init__(self, parent, bg, text, muted, scale, font, bold, style):
        self.px = lambda size: round(size * scale)
        super().__init__(parent, bg=bg, highlightthickness=0, bd=0, height=self.px(42), width=self.px(60))
        self.text, self.muted, self.upper = text, muted, style["upper"]
        self.title, self.small = tkfont.Font(self, family=bold, size=-self.px(13)), tkfont.Font(self, family=font, size=-self.px(12))
        self.name = self.create_text(0, 0, anchor="nw", font=self.title)
        self.time = self.create_text(0, 0, anchor="ne", font=self.small, fill=muted)
        self.wave = Wave(self, style["wave"], scale)
        self.now = None
        self.bind("<Configure>", lambda _event: self.show(*(self.now or ("", "", None, 0, muted)), force=True))

    def show(self, name, left, sound, done, color, force=False):
        """Sin nombre, no suena nada."""
        now, width = (name, left, sound, done, color), self.winfo_width()
        if width < self.px(100):  # en la ventana pequeña no cabe nada que se entienda
            self.itemconfigure(self.name, text="")
            self.itemconfigure(self.time, text="")
            self.wave.show(False)
            self.now = now
            return
        fresh = force or not self.now or self.now[0] != name or self.now[2] is not sound
        if fresh or self.now[1] != left:
            self.itemconfigure(self.time, text=left)
            self.coords(self.time, width, self.px(1))
        if fresh:
            text = name or "Nada sonando"
            text = text.upper() if self.upper else text
            while len(text) > 1 and self.title.measure(text) > width - self.px(44):
                text = text[:-2].rstrip() + "…"
            self.itemconfigure(self.name, text=text, fill=self.text if name else self.muted)
            self.wave.paint(color, temas.mix(color, 0.35, self["bg"]) if name else temas.mix(self.muted, 0.4, self["bg"]))
            self.wave.place(sound, 0, self.px(20), width, self.px(21))
        self.wave.progress(done)
        self.now = now
