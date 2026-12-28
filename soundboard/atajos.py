"""Pestaña de atajos: el del menú rápido, el de parar y recomendaciones para los sonidos que no tienen."""
import ctypes
import tkinter as tk

import customtkinter as ctk

ALT, CTRL, SHIFT = 1, 2, 4
# Ctrl + Alt no: en los teclados en español es Alt Gr, y hace falta para escribir @ o #.
# Tampoco Alt + F4, Ctrl + F4, Ctrl + F5 ni Shift + F10, que ya hacen algo en casi todos los programas
IDEAS = [[ALT, 0x30 + n] for n in (1, 2, 3, 4, 5, 6, 7, 8, 9, 0)] \
    + [[CTRL, 0x6F + n] for n in (1, 2, 3, 6, 7, 8, 9, 10, 11, 12)] \
    + [[mods, button] for mods in (CTRL, SHIFT, ALT) for button in (5, 6)] \
    + [[SHIFT, 0x6F + n] for n in (1, 2, 3, 6, 7, 8, 9, 11, 12)]


def free(combo):
    """Si ningún programa abierto tiene cogida esa tecla. Los botones del ratón no se pueden preguntar."""
    mods, key = combo
    if key < 7:
        return True
    user32 = ctypes.windll.user32
    if not user32.RegisterHotKey(None, 0xB000, mods, key):
        return False
    user32.UnregisterHotKey(None, 0xB000)
    return True


def recommend(names, used, most=99):
    """Un atajo libre para cada sonido, mientras queden: [(nombre, atajo)]."""
    used = [list(combo) for combo in used]
    ideas = (combo for combo in IDEAS if combo not in used and free(combo))
    return list(zip(names[:most], ideas))


class Group:
    """Varios botones de la misma tecla, que cambian a la vez."""

    def __init__(self, *buttons):
        self.buttons = buttons

    def configure(self, **options):
        for button in self.buttons:
            button.configure(**options)


class KeysView(ctk.CTkFrame):
    def __init__(self, app, c, font, bold):
        super().__init__(app, fg_color="transparent")
        self.app, self.c, self.font, self.bold = app, c, font, bold
        self.grid_columnconfigure((0, 1), weight=1, uniform="a")
        self.grid_rowconfigure(1, weight=1)
        self.menu_key = self._card(0, "Menú rápido", "Púlsalo en cualquier sitio y sale una lista pequeña con tus "
                                   "sonidos. Eliges uno y se cierra.", app.MENU, ("Probarlo", app._toggle_quick))
        self.stop_key = self._card(1, "Parar todo", "Corta todos los sonidos a la vez, también dentro de un juego.", app.STOP)
        card = ctk.CTkFrame(self, fg_color=c.PANEL, corner_radius=c.R(12), border_width=1, border_color=c.CARD)
        card.grid(row=1, column=0, columnspan=2, sticky="nsew", pady=(12, 0))
        card.grid_columnconfigure(0, weight=1)
        card.grid_rowconfigure(2, weight=1)
        ctk.CTkLabel(card, text="Atajos recomendados", text_color=c.TEXT, font=ctk.CTkFont(bold, 15)).grid(
            row=0, column=0, sticky="w", padx=16, pady=(12, 0))
        self.about = ctk.CTkLabel(card, text="", text_color=c.MUTED, font=ctk.CTkFont(font, 13), height=20)
        self.about.grid(row=1, column=0, sticky="w", padx=16, pady=(0, 8))
        self.all = app._button(card, "Poner todos", self._use_all, c.ACCENT, width=120)
        self.all.grid(row=0, column=1, rowspan=2, padx=16, pady=(12, 8))
        self.canvas = tk.Canvas(card, bg=c.PANEL, highlightthickness=0, bd=0, yscrollincrement=1)
        self.canvas.grid(row=2, column=0, columnspan=2, sticky="nsew", padx=(10, 2), pady=(0, 10))
        bar = ctk.CTkScrollbar(card, fg_color="transparent", button_color=c.CARD, button_hover_color=c.HOVER, width=14,
                               command=self.canvas.yview)
        bar.grid(row=2, column=2, sticky="ns", pady=(0, 10), padx=(0, 3))
        self.canvas.configure(yscrollcommand=bar.set)
        self.list = None
        self.canvas.bind("<Configure>", lambda e: self.canvas.itemconfigure("lista", width=e.width))
        self.ideas = []

    def _card(self, column, title, about, name, extra=None):
        c = self.c
        card = ctk.CTkFrame(self, fg_color=c.PANEL, corner_radius=c.R(12), border_width=1, border_color=c.CARD)
        card.grid(row=0, column=column, sticky="nsew", padx=(6, 0) if column else (0, 6))
        card.grid_columnconfigure(1, weight=1)
        ctk.CTkLabel(card, text=title, text_color=c.TEXT, font=ctk.CTkFont(self.bold, 15)).grid(
            row=0, column=0, columnspan=2, sticky="w", padx=16, pady=(12, 0))
        ctk.CTkLabel(card, text=about, text_color=c.MUTED, font=ctk.CTkFont(self.font, 13), justify="left", anchor="nw",
                     wraplength=330, height=40).grid(row=1, column=0, columnspan=2, sticky="w", padx=16, pady=(2, 8))
        key = self.app._key_button(card, name)
        key.configure(width=200, height=34, corner_radius=c.R(8), font=ctk.CTkFont(self.font, 13))
        key.grid(row=2, column=0, sticky="w", padx=(16, 8), pady=(0, 14))
        if extra:
            self.app._button(card, extra[0], extra[1], width=90, height=34, font=ctk.CTkFont(self.font, 13)).grid(
                row=2, column=1, sticky="w", pady=(0, 14))
        return key

    def fill(self):
        app, c = self.app, self.c
        for name, button in ((app.MENU, self.menu_key), (app.STOP, self.stop_key)):
            button.configure(text=app._key_text(name), **app._key_colors(name))
        without = [n for n in app._ordered() if n not in app.cfg["keys"]]
        self.ideas = recommend(without, app.cfg["keys"].values())
        self.about.configure(text="Todos tus sonidos tienen ya su atajo." if app.files and not without else
                             "Cuando añadas sonidos, aquí te saldrá un atajo para cada uno." if not without else
                             "Están libres. Pulsa uno para ponérselo a su sonido, o ponlos todos de golpe.")
        self.all.grid() if self.ideas else self.all.grid_remove()
        if self.list:
            self.list.destroy()
        self.canvas.delete("all")
        self.list = ctk.CTkFrame(self.canvas, fg_color=c.PANEL, corner_radius=c.R(0))
        self.list.grid_columnconfigure((0, 1), weight=1, uniform="i")
        for i, (name, combo) in enumerate(self.ideas):
            row = ctk.CTkFrame(self.list, fg_color="transparent")
            row.grid(row=i // 2, column=i % 2, sticky="ew", padx=6, pady=3)
            row.grid_columnconfigure(0, weight=1)
            title = app._title(name)
            ctk.CTkLabel(row, text=title if len(title) <= 26 else title[:25] + "…", anchor="w", text_color=c.TEXT,
                         font=ctk.CTkFont(self.font, 14)).grid(row=0, column=0, sticky="w")
            ctk.CTkButton(row, text=app.key_label(combo), width=150, height=30, corner_radius=c.R(8), fg_color=c.CARD,
                          hover_color=c.HOVER, text_color=c.ACCENT, font=ctk.CTkFont(self.font, 13),
                          command=lambda n=name, k=combo: app._use_keys([(n, k)])).grid(row=0, column=1, padx=(8, 0))
        self.canvas.create_window(0, 0, window=self.list, anchor="nw", tags="lista", width=self.canvas.winfo_width())
        self.list.update_idletasks()
        self.canvas.configure(scrollregion=(0, 0, 1, self.list.winfo_reqheight()))
        self.canvas.yview_moveto(0)

    def _use_all(self):
        self.app._use_keys(self.ideas)

    def scroll(self, pixels):
        if self.canvas.yview() != (0.0, 1.0):
            self.canvas.yview_scroll(round(pixels), "units")
