"""Panel de la derecha para elegir tema, colores y fondo. Los cambios se ven al momento."""
import tkinter as tk
from tkinter import colorchooser
from types import SimpleNamespace

import customtkinter as ctk

import fondo
import temas

WIDTH = 336


class Customizer(ctk.CTkFrame):
    def __init__(self, app, font, bold, icons, top=0.0):
        c = self.c = SimpleNamespace(**temas.palette(app.theme))
        self.unreadable = min(temas.contrast(c.TEXT, c.PANEL), temas.contrast(c.TEXT, c.BG)) < 3
        if self.unreadable:  # que al menos este panel se lea, para poder arreglarlo
            c.TEXT = temas.ink(c.PANEL)
            c.MUTED = temas.mix(c.TEXT, 0.65, c.PANEL)
            c.CARD, c.HOVER = temas.mix(c.TEXT, 0.12, c.PANEL), temas.mix(c.TEXT, 0.2, c.PANEL)
        super().__init__(app, width=WIDTH, fg_color=c.PANEL, bg_color=c.PANEL, corner_radius=self.c.R(0), border_width=0)
        self.app, self.font, self.bold = app, font, bold
        self.place(relx=1, rely=0, relheight=1, anchor="ne")
        tk.Frame(self, bg=c.HOVER, width=1).place(x=0, y=0, relheight=1)
        self.grid_propagate(False)
        self.grid_rowconfigure(1, weight=1)
        self.grid_columnconfigure(0, weight=1)
        head = ctk.CTkFrame(self, fg_color="transparent")
        head.grid(row=0, column=0, sticky="ew", padx=(20, 14), pady=(14, 6))
        head.grid_columnconfigure(0, weight=1)
        ctk.CTkLabel(head, text="Personalizar", text_color=c.TEXT, font=ctk.CTkFont(bold, 20)).grid(row=0, column=0, sticky="w")
        ctk.CTkButton(head, text="\ue711", width=34, height=34, corner_radius=self.c.R(8), fg_color=c.PANEL, hover_color=c.HOVER,
                      text_color=c.TEXT, font=ctk.CTkFont(icons, 12), command=app._close_custom).grid(row=0, column=1)
        self.canvas = tk.Canvas(self, bg=c.PANEL, highlightthickness=0, bd=0, yscrollincrement=1)
        self.canvas.grid(row=1, column=0, sticky="nsew", padx=(3, 0))
        bar = ctk.CTkScrollbar(self, fg_color="transparent", button_color=c.CARD, button_hover_color=c.HOVER, width=14,
                               command=self.canvas.yview)
        bar.grid(row=1, column=1, sticky="ns")
        self.canvas.configure(yscrollcommand=bar.set)
        self.body = ctk.CTkFrame(self.canvas, fg_color=c.PANEL, corner_radius=self.c.R(0))
        self.body.grid_columnconfigure(0, weight=1)
        inside = self.canvas.create_window(0, 0, window=self.body, anchor="nw")
        self.canvas.bind("<Configure>", lambda e: self.canvas.itemconfigure(inside, width=e.width))
        self.body.bind("<Configure>", lambda _e: self.canvas.configure(scrollregion=self.canvas.bbox("all")))
        self.row = 0
        self._themes()
        self._styles()
        self._colors()
        self._background()
        self.lift()
        self.update_idletasks()
        self.canvas.configure(scrollregion=self.canvas.bbox("all"))
        self.canvas.yview_moveto(top)

    def top(self):
        return self.canvas.yview()[0]

    def scroll(self, pixels):
        if self.canvas.yview() != (0.0, 1.0):
            self.canvas.yview_scroll(round(pixels), "units")

    # --- piezas ---
    def _add(self, widget, gap=0, **options):
        widget.grid(row=self.row, column=0, sticky="ew", padx=(17, 6), pady=(gap, 0), **options)
        self.row += 1
        return widget

    def _title(self, text):
        self._add(ctk.CTkLabel(self.body, text=text, anchor="w", height=22, text_color=self.c.TEXT,
                               font=ctk.CTkFont(self.bold, 15)), 18 if self.row else 2)

    def _group(self, columns, gap=8):
        box = self._add(ctk.CTkFrame(self.body, fg_color="transparent"), gap)
        box.grid_columnconfigure(tuple(range(columns)), weight=1, uniform="x")
        return box

    def _button(self, parent, text, command, on=False):
        c = self.c
        return ctk.CTkButton(parent, text=text, command=command, height=32, width=40, corner_radius=self.c.R(8), font=ctk.CTkFont(self.font, 13),
                             fg_color=c.ACCENT if on else c.CARD, hover_color=temas.mix(c.ACCENT, 0.8, c.PANEL) if on else c.HOVER,
                             text_color=temas.ink(c.ACCENT) if on else c.TEXT)

    # --- temas ---
    def _themes(self):
        app = self.app
        ctk.CTkButton(self._group(1, 2), text="Poner una foto mía de fondo", command=app._choose_photo, height=38, corner_radius=self.c.R(8),
                      fg_color=self.c.ACCENT, hover_color=temas.mix(self.c.ACCENT, 0.8, self.c.PANEL),
                      text_color=temas.ink(self.c.ACCENT), font=ctk.CTkFont(self.bold, 14)).grid(sticky="ew", padx=3)
        self._title("Temas")
        box = self._group(3)
        names = [*temas.PRESETS, *app.cfg["themes"]]
        for i, name in enumerate(names):
            self._sample(box, name, app.find_theme(name)).grid(row=i // 3, column=i % 3, padx=3, pady=3, sticky="ew")
        own = app.cfg["theme"] in app.cfg["themes"]
        box = self._group(3 if own else 1)
        for i, (text, action) in enumerate((("Crear tema", app._new_theme), ("Nombre", app._rename_theme),
                                            ("Borrar", app._delete_theme))[:3 if own else 1]):
            self._button(box, text, action).grid(row=0, column=i, sticky="ew", padx=3)

    def _sample(self, parent, name, theme):
        """Miniatura de un tema, con su nombre."""
        c, chosen = self.c, name == self.app.cfg["theme"]
        scale = self._get_widget_scaling()
        px = lambda n: round(n * scale)
        style = temas.STYLES[theme.get("style", temas.STYLE)]
        bend = style["round"]
        frame = ctk.CTkFrame(parent, fg_color=c.PANEL, corner_radius=self.c.R(10), border_width=2, border_color=c.ACCENT if chosen else c.CARD)
        frame.grid_columnconfigure(0, weight=1)
        mini = tk.Canvas(frame, width=px(80), height=px(42), bg=theme["bg"], highlightthickness=0, cursor="hand2")
        mini.grid(row=0, column=0, padx=5, pady=(5, 0))
        mini.keep = [fondo.rounded(px(70), px(32), px(5 * bend), theme["panel"]), fondo.rounded(px(58), px(8), px(3 * min(bend, 1.3)), theme["accent"])]
        mini.create_image(px(5), px(5), anchor="nw", image=mini.keep[0])
        mini.create_image(px(11), px(23), anchor="nw", image=mini.keep[1])
        for i, color in enumerate(theme["pads"][:3]):
            mini.keep.append(fondo.rounded(px(17), px(9), px(3 * min(bend, 1.4)), color))
            mini.create_image(px(11 + i * 20.5), px(10), anchor="nw", image=mini.keep[-1])
        label = ctk.CTkLabel(frame, text=name if len(name) <= 12 else name[:11] + "…", height=20, cursor="hand2",
                             text_color=c.TEXT if chosen else c.MUTED, font=ctk.CTkFont(style["font"], 12))
        label.grid(row=1, column=0, pady=(1, 4), padx=4)
        for widget in (frame, mini, label):
            widget.bind("<Button-1>", lambda _event: self.app.after_idle(self.app._pick_theme, name))
        return frame

    def _styles(self):
        """La forma de todo: esquinas, letra, bordes y ondas."""
        self._title("Estética")
        box = self._group(3)
        for i, (key, style) in enumerate(temas.STYLES.items()):
            on = key == self.app.theme.get("style", temas.STYLE)
            button = self._button(box, style["name"], lambda k=key: self.app._edit_theme(style=k), on)
            button.configure(font=ctk.CTkFont(style["bold"], 13), corner_radius=min(16, round(8 * style["round"])))
            button.grid(row=i // 3, column=i % 3, sticky="ew", padx=3, pady=3)

    # --- colores ---
    def _swatch(self, parent, color, title, apply, width=30):
        def choose():
            found = colorchooser.askcolor(color, parent=self.app, title=title)[1]
            if found:
                apply(found)
        return ctk.CTkButton(parent, text="", width=width, height=30, corner_radius=self.c.R(8), fg_color=color, hover_color=color,
                             border_width=1, border_color=temas.mix(self.c.TEXT, 0.35, self.c.PANEL), command=choose)

    def _colors(self):
        app, c = self.app, self.c
        self._title("Colores")
        box = self._group(2)
        for i, (key, text) in enumerate(temas.COLORS.items()):
            cell = ctk.CTkFrame(box, fg_color="transparent")
            cell.grid(row=i // 2, column=i % 2, sticky="w", pady=4, padx=3)
            self._swatch(cell, app.theme[key], text, lambda found, k=key: app._edit_theme(**{k: found})).grid(row=0, column=0)
            ctk.CTkLabel(cell, text=text, text_color=c.TEXT, font=ctk.CTkFont(self.font, 13)).grid(row=0, column=1, padx=(10, 0))
        self._add(ctk.CTkLabel(self.body, text="Sonidos", anchor="w", height=20, text_color=c.MUTED,
                               font=ctk.CTkFont(self.font, 13)), 6)
        box = self._group(6, 4)
        for i, color in enumerate(app.theme["pads"]):
            def apply(found, at=i):
                app._edit_theme(pads=[found if j == at else x for j, x in enumerate(app.theme["pads"])])
            self._swatch(box, color, f"Sonidos: color {i + 1}", apply, 38).grid(row=0, column=i, padx=3)
        if self.unreadable:
            self._add(ctk.CTkLabel(self.body, text="Las letras casi no se leen con esos colores.", anchor="w", justify="left",
                                   wraplength=280, text_color=c.YELLOW, font=ctk.CTkFont(self.font, 13)), 8)

    # --- fondo ---
    def _background(self):
        app, theme = self.app, self.app.theme
        self._title("Fondo")
        box = self._group(3)
        for i, (kind, text) in enumerate(temas.BACKGROUNDS.items()):
            action = (lambda k=kind: app._edit_theme(background=k)) if kind != "foto" or theme["photo"] else app._choose_photo
            self._button(box, text, action, on=kind == theme["background"]).grid(
                row=i // 3, column=i % 3, sticky="ew", padx=3, pady=3)
        if theme["background"] == "foto":
            self._button(self._group(1, 5), "Cambiar la foto", app._choose_photo).grid(row=0, column=0, sticky="ew", padx=3)
        if theme["background"] != "liso":
            self._share("Intensidad del fondo", 1 - theme["dim"], 0.1, 1, lambda v: app._edit_theme(live=True, dim=round(1 - v, 2)))
            self._share("Transparencia de los sonidos", theme["glass"], 0, 0.9,
                        lambda v: app._edit_theme(live=True, glass=round(v, 2)))
        self._add(ctk.CTkFrame(self.body, height=16, fg_color="transparent"))

    def _share(self, text, value, low, high, apply):
        c = self.c
        row = self._group(1, 12)
        ctk.CTkLabel(row, text=text, anchor="w", height=20, text_color=c.MUTED, font=ctk.CTkFont(self.font, 13)).grid(
            row=0, column=0, sticky="w", padx=3)
        number = ctk.CTkLabel(row, text=f"{value:.0%}", height=20, text_color=c.TEXT, font=ctk.CTkFont(self.bold, 13))
        number.grid(row=0, column=1, padx=3)

        def moved(new):
            number.configure(text=f"{new:.0%}")
            apply(new)
        slider = ctk.CTkSlider(row, from_=low, to=high, height=16, fg_color=c.CARD, progress_color=c.ACCENT, button_color=c.TEXT,
                               button_hover_color=c.ACCENT, command=moved)
        slider.set(value)
        slider.grid(row=1, column=0, columnspan=2, sticky="ew", pady=(4, 0))
