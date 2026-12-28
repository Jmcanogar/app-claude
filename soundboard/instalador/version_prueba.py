"""Prepara la copia de prueba: aislada, sin micro ni cable, y deja un informe."""
import pathlib, sys
b = pathlib.Path(sys.argv[1])
def sub(p, pairs):
    s = p.read_text(encoding="utf-8")
    for a, c in pairs:
        assert s.count(a) == 1, a; s = s.replace(a, c)
    p.write_text(s, encoding="utf-8")
sub(b/"prueba/src/bandeja.py", [('CLASS_NAME = "SoundboardBandeja"', 'CLASS_NAME = "SoundboardBandejaPrueba"')])
sub(b/"prueba/src/arranque.py", [('NAME = "Soundboard"', 'NAME = "Soundboard Prueba"')])
web = (b/"prueba/web"); (web/"version.json").unlink(missing_ok=True)
sub(b/"prueba/src/actualizar.py", [('"https://github.com/Jmcanogar/app-claude/releases/download/soundboard/"', repr(web.resolve().as_uri() + "/"))])
sub(b/"prueba/src/app.py", [('"SoundboardMemesDiscord"', '"SoundboardMemesPrueba"'), ('/ "Soundboard" if', '/ "SoundboardPrueba" if'),
 ("            self.devices = audio.list_devices()\n", "            self.devices = {**audio.list_devices(), 'mics': {}, 'cables': {}, 'default_mic': None, 'default_cable': None}\n"),
 ("    App(HIDDEN in sys.argv).mainloop()", '''    app = App(HIDDEN in sys.argv)
    app.engine.phones_gain = 0
    fallos = []
    pathlib_web = Path(''' + repr(str(web.resolve())) + ''')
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
        for accion in (lambda: app._open_view("config"), lambda: (HERE.parent/"TUTORIAL.html").stat(), lambda: app._open_view("sonidos"), lambda: app._sound_menu(Raton, app.files[0]), app._close_menu,
                       lambda: app._toggle_volume(app.files[0], PADS[0], app.key_buttons[app.files[0]]), app._close_volume,
                       lambda: app._reorder(app.files[0], app.files[1]), app._scan_folder, downloads_folder, app.refresh_devices):
            intenta(accion)
        for paso in ("instalar", "reiniciar", "discord"): intenta(lambda: app._open_guide(paso))
        intenta(app._close_guide)
        def copia_entera():
            copia.save(DATA/"copia.zip", SOUNDS, app.files, copia.settings_of(app.cfg, app.files, STOP))
            app._apply_copy(*copia.load(DATA/"copia.zip", DATA/"copia", audio.EXTENSIONS, STOP, KEY_NAMES))
        intenta(copia_entera)
        def con_windows():
            for on in (False, True):  # queda puesto: al desinstalar tiene que quitarse
                arranque.switch(on)
                assert arranque.enabled() == on, "abrir con Windows"
        intenta(con_windows)
        def menu_rapido():
            app._toggle_quick()
            app.update()
            assert len(app.quick.rows) == len(app.files), "faltan sonidos en el menú rápido"
            app._toggle_quick()
            for sitio in rapido.PLACES:
                app.cfg["quick_place"] = sitio
                app._toggle_quick()
                app._toggle_quick()
            app._open_view("atajos")
            app._use_keys(app.keys_view.ideas)
            assert all(n in app.cfg["keys"] for n in app.files), "atajos recomendados"
            app.cfg["keys"].clear()
            app._apply_keys()
            app._open_view("sonidos")
        intenta(menu_rapido)
        def favoritos():
            ultimo = app._ordered()[-1]
            app._favorite(ultimo)
            assert app._ordered()[0] == ultimo and next(iter(app.board.cards)) == ultimo, "favoritos"
            assert ultimo in app.waves, "la onda"
            app._favorite(ultimo)
            assert not app.cfg["favorites"], "quitar favorito"
        intenta(favoritos)
        intenta(comprobar.discord_mics)
        def comprobacion():
            cascos = app.menus["phones"].get()
            pasos = comprobar.report(app.engine, app._guide_state(), cascos, app.devices["phones"].get(cascos), 1)
            assert pasos[0][3] == "instalar", "comprobar"
            app._check_card(pasos, "")
            app._close_guide()
        intenta(comprobacion)
        intenta(app._toggle_custom)
        for tema in temas.PRESETS: intenta(lambda: app._pick_theme(tema))
        for estilo in temas.STYLES: intenta(lambda: app._edit_theme(style=estilo))
        intenta(lambda: app._edit_theme(background="foto", photo=None))
        def con_foto():
            PHOTOS.mkdir(exist_ok=True)
            shutil.copy(HERE/"icono.png", PHOTOS/"0123456789abcdef.png")
            app._edit_theme(photo="0123456789abcdef.png")
            for tema in (app.theme, *temas.PRESETS.values()):  # con la ventana oculta la app no lo prepara
                foto = fondo.picture(tema, PHOTOS, 300, 200)
                assert tema["background"] == "liso" or foto.width() == 300, "el fondo no se ve"
        intenta(con_foto)
        intenta(app._close_custom)
        intenta(lambda: app._open_trim(app.files[0]))
        intenta(app._close_trim)
        intenta(lambda: app._set_trim(app.files[0], [0.2, 0.7]))
        intenta(lambda: app._set_trim(app.files[0], None))
        def espera_version():
            aviso = pathlib_web/"version.json"
            if aviso.exists() and app.version is None:
                intenta(lambda: app._offer_update(actualizar.newer(DATA/"actualizacion")))
                aviso.unlink()  # solo una vez: la app que se abra después no debe repetirlo
                app._update_app()
            else:
                app.after(300, espera_version)
        app.after(1500, espera_version)
        intenta(vbcable.defaults)
        intenta(lambda: vbcable.download(DATA).stat())  # la descarga oficial sigue existiendo y es la misma
        for name in app.files: app.trigger(name)
        app.after(700, lambda: (DATA/"informe.json").write_text(json.dumps({"exe": sys.executable, "sonidos": app.files,
            "suena": list(app.engine.playing()), "fallos": fallos, "actualizada": UPDATED in sys.argv, "ruido": app.engine.denoiser is not None, "salida": [type(x).__name__ for x in app.engine.streams],
            "bandeja": app.tray.ok, "ventana": app.state(), "estado": app.status.cget("text")}), encoding="utf-8"))
    app.after(3000, report)
    app.mainloop()''')])
