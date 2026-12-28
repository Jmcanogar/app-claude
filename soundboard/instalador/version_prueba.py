"""Prepara la copia de prueba: aislada, sin micro ni cable, y deja un informe."""
import pathlib, sys
b = pathlib.Path(sys.argv[1])
def sub(p, pairs):
    s = p.read_text(encoding="utf-8")
    for a, c in pairs:
        assert s.count(a) == 1, a; s = s.replace(a, c)
    p.write_text(s, encoding="utf-8")
sub(b/"prueba/src/bandeja.py", [('CLASS_NAME = "SoundboardBandeja"', 'CLASS_NAME = "SoundboardBandejaPrueba"')])
sub(b/"prueba/src/app.py", [('"SoundboardMemesDiscord"', '"SoundboardMemesPrueba"'), ('/ "Soundboard" if', '/ "SoundboardPrueba" if'),
 ("            self.devices = audio.list_devices()\n", "            self.devices = {**audio.list_devices(), 'mics': {}, 'cables': {}, 'default_mic': None, 'default_cable': None}\n"),
 ("    App(HIDDEN in sys.argv).mainloop()", '''    app = App(HIDDEN in sys.argv)
    app.engine.phones_gain = 0
    fallos = []
    app.report_callback_exception = lambda kind, value, _tb: fallos.append(repr(value))
    def intenta(accion):
        try: accion()
        except Exception as exc: fallos.append(repr(exc))
    def report():
        class Raton: x_root = y_root = time = 0
        def cuadro():
            dialogo = [w for w in app.winfo_children() if isinstance(w, ctk.CTkInputDialog)][0]
            dialogo._cancel_event()
        app.after(300, lambda: intenta(cuadro))
        intenta(lambda: app._ask_text("Prueba", "Prueba", "x", 10))
        for accion in (app._toggle_panel, app._toggle_panel, lambda: app._sound_menu(Raton, app.files[0]), app._close_menu,
                       lambda: app._toggle_volume(app.files[0], PADS[0], app.key_buttons[app.files[0]]), app._close_volume,
                       lambda: app._reorder(app.files[0], app.files[1]), app._scan_folder, downloads_folder, app.refresh_devices):
            intenta(accion)
        for paso in ("instalar", "reiniciar", "discord"): intenta(lambda: app._open_guide(paso))
        intenta(app._close_guide)
        intenta(vbcable.defaults)
        intenta(lambda: vbcable.download(DATA).stat())  # la descarga oficial sigue existiendo y es la misma
        for name in app.files: app.trigger(name)
        app.after(700, lambda: (DATA/"informe.json").write_text(json.dumps({"exe": sys.executable, "sonidos": app.files,
            "suena": list(app.engine.playing()), "fallos": fallos, "ruido": app.engine.denoiser is not None, "salida": [type(x).__name__ for x in app.engine.streams],
            "bandeja": app.tray.ok, "ventana": app.state(), "estado": app.status.cget("text")}), encoding="utf-8"))
    app.after(3000, report)
    app.mainloop()''')])
