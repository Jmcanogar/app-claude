// Monitor en pantalla: datos del PC en una esquina mientras juegas.
// Se compila con compilar.ps1 (usa el compilador de C# que ya trae Windows).
// Para desarrollar: --probar <informe> pasa las pruebas; --probar-fps <informe> prueba los FPS (pide permiso); --captura <carpeta> guarda imágenes.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

[assembly: AssemblyTitle("Monitor en pantalla")]
[assembly: AssemblyProduct("Monitor en pantalla")]
[assembly: AssemblyVersion("1.0.0.0")]

static class Programa
{
    public const string Nombre = "Monitor en pantalla";
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length == 3 && args[0] == "--fps") return Contador.Ayudante(args[1], int.Parse(args[2]));
        if (args.Length == 3 && args[0] == "--permiso") return Permiso.Cambiar(args[1] == "poner", args[2]);
        if (args.Length == 2 && args[0] == "--probar") return Pruebas.Todas(args[1]);
        if (args.Length == 2 && args[0] == "--probar-fps") return Pruebas.DeFps(args[1]);
        bool captura = args.Length == 2 && args[0] == "--captura", primera;
        using (EventWaitHandle abrir = new EventWaitHandle(false, EventResetMode.AutoReset, captura ? null : "MonitorEnPantalla-abrir", out primera))
        {
            if (!primera) { abrir.Set(); return 0; }   // ya estaba abierta: que enseñe su ventana
            Application app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.DispatcherUnhandledException += (s, e) =>
            {
                e.Handled = true;
                MessageBox.Show("Ha ocurrido un error inesperado:\n\n" + e.Exception.Message, Nombre, MessageBoxButton.OK, MessageBoxImage.Error);
            };
            Ventana v = new Ventana(app, !captura);
            if (captura) v.Capturar(args[1]);
            else
            {
                ThreadPool.RegisterWaitForSingleObject(abrir, delegate { app.Dispatcher.BeginInvoke(new Action(v.Abrir)); }, null, -1, false);
                if (!args.Contains("--oculta")) v.Abrir();
            }
            return app.Run();
        }
    }
}

class Ventana
{
    public readonly Window W;
    readonly Application app;
    readonly Ajustes a;
    readonly bool deVerdad;
    readonly Encima panel = new Encima();
    readonly Vista muestra = new Vista();
    readonly Fps fps = new Fps();
    readonly Dictionary<string, TextBlock> valores = new Dictionary<string, TextBlock>();
    readonly Forms.NotifyIcon bandeja;
    readonly DispatcherTimer reloj = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) }, sitio = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
    readonly Task<Lector> lector = Task.Run(() => new Lector());
    Dictionary<string, Dato> datos = new Dictionary<string, Dato>();
    bool leyendo, visible = true, saliendo, avisado, pedido, volviendo;
    Action teclasListas = delegate { };
    bool teclaPanel, teclaEsquina;
    int juego;
    List<string> abiertos = new List<string>();
    bool mirando;
    List<Juego> juegos = new List<Juego>();
    readonly Dictionary<int, Juego> rutas = new Dictionary<int, Juego>();
    readonly Dictionary<int, DateTime> desde = new Dictionary<int, DateTime>();

    const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";

    T E<T>(string n) where T : class { return (T)W.FindName(n); }

    public Ventana(Application app, bool deVerdad)
    {
        this.app = app; this.deVerdad = deVerdad;
        W = Base.Crear(app, "#7CF0A8", "#06281A", "#0B6B3E");
        a = deVerdad ? Ajustes.Cargar() : new Ajustes();
        E<Viewbox>("Muestra").Child = muestra;
        Opciones();
        Filas();
        Tecla("Quitar o poner el panel", () => a.TeclaPanel, t => a.TeclaPanel = t);
        Tecla("Cambiar de sitio", () => a.TeclaEsquina, t => a.TeclaEsquina = t);
        E<Button>("Reponer").Click += delegate
        {
            Ajustes n = new Ajustes();
            a.Esquina = n.Esquina; a.Tamano = n.Tamano; a.Forma = n.Forma; a.Fondo = n.Fondo; a.Color = n.Color; a.Cuando = n.Cuando; a.Pantalla = n.Pantalla; a.Borde = n.Borde; a.Letra = n.Letra; a.Nombres = n.Nombres; a.Avisos = n.Avisos; a.Ritmo = n.Ritmo;
            a.TeclaPanel = n.TeclaPanel; a.TeclaEsquina = n.TeclaEsquina; a.Orden = n.Orden; a.Puestos = n.Puestos;
            fps.Dispose(); visible = true; Opciones(); Filas(); Teclas(); Cambio();
        };
        // Checked y Unchecked, y no Click: así también valen los lectores de pantalla.
        E<StackPanel>("Datos").AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((s, e) => { if (e.OriginalSource is Button) AlPulsar(e.OriginalSource); }));
        E<StackPanel>("Datos").AddHandler(ToggleButton.CheckedEvent, new RoutedEventHandler((s, e) => AlPulsar(e.OriginalSource)));
        E<StackPanel>("Datos").AddHandler(ToggleButton.UncheckedEvent, new RoutedEventHandler((s, e) => AlPulsar(e.OriginalSource)));
        E<Button>("Mostrar").Click += delegate { Alternar(); };
        E<RadioButton>("VerJuegos").Checked += delegate { E<UIElement>("ParteDatos").Visibility = Visibility.Collapsed; E<UIElement>("ParteJuegos").Visibility = Visibility.Visible; if (deVerdad) BuscarJuegos(); };
        E<RadioButton>("VerDatos").Checked += delegate { E<UIElement>("ParteJuegos").Visibility = Visibility.Collapsed; E<UIElement>("ParteDatos").Visibility = Visibility.Visible; };
        E<Button>("BuscarExe").Click += delegate
        {
            Microsoft.Win32.OpenFileDialog f = new Microsoft.Win32.OpenFileDialog { Filter = "Programas|*.exe", Title = "Elige el programa del juego" };
            if (f.ShowDialog(W) == true) AnadirJuego(f.FileName);
        };
        CheckBox una = E<CheckBox>("SinPreguntar");
        if (deVerdad)
        {
            una.IsChecked = Permiso.Dado;
            una.Checked += delegate { if (!volviendo) UnaVez(una, true); };
            una.Unchecked += delegate { if (!volviendo) UnaVez(una, false); };
            // Con el permiso guardado, los FPS arrancan solos, también al encender el PC.
            if (QuiereFps && fps.Libre) fps.Empezar();
            app.Dispatcher.BeginInvoke(new Action(BuscarJuegos));
            reloj.Tick += delegate { MirarAbiertos(); };
        }
        fps.Cambia += () => app.Dispatcher.BeginInvoke(new Action(() => { Montar(); Contar(); }));

        CheckBox arr = E<CheckBox>("Arranque");
        if (deVerdad)
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Run)) arr.IsChecked = k != null && k.GetValue(Programa.Nombre) != null;
            RoutedEventHandler alArranque = delegate
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Run))
                    if (arr.IsChecked == true) k.SetValue(Programa.Nombre, "\"" + Assembly.GetExecutingAssembly().Location + "\" --oculta"); else k.DeleteValue(Programa.Nombre, false);
            };
            arr.Checked += alArranque; arr.Unchecked += alArranque;
            bandeja = new Forms.NotifyIcon { Text = Programa.Nombre, Visible = true };
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("icono.ico")) bandeja.Icon = new System.Drawing.Icon(s, Forms.SystemInformation.SmallIconSize);
            Forms.ContextMenuStrip m = new Forms.ContextMenuStrip();
            m.Items.Add("Ajustes", null, delegate { Abrir(); });
            m.Items.Add("Mostrar u ocultar el panel", null, delegate { Alternar(); });
            m.Items.Add("Salir", null, delegate { Salir(); });
            bandeja.ContextMenuStrip = m;
            bandeja.DoubleClick += delegate { Abrir(); };
            panel.SourceInitialized += delegate { HwndSource.FromHwnd(panel.Asa).AddHook(Mensaje); Teclas(); };
            app.SessionEnding += delegate { Salir(); };
        }
        if (!deVerdad) Teclas();
        W.Closing += (s, e) =>
        {
            if (saliendo || !deVerdad) return;
            e.Cancel = true; W.Hide();
            if (!avisado) { avisado = true; bandeja.ShowBalloonTip(4000, Programa.Nombre, "Sigue en marcha. Para cerrarlo, clic derecho en este icono y Salir.", Forms.ToolTipIcon.None); }
        };
        reloj.Tick += delegate { Leer(); };
        sitio.Tick += delegate { Colocar(); };
        Montar();
        panel.Show();
        reloj.Start(); sitio.Start(); app.Dispatcher.BeginInvoke(new Action(Leer)); Colocar(); Contar();
    }

    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr v, int id, int m, int t);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr v, int id);
    IntPtr Mensaje(IntPtr v, int m, IntPtr w, IntPtr l, ref bool hecho) { if (m == 0x312) { if (w.ToInt32() == 1) Alternar(); else Mover(); } return IntPtr.Zero; }

    void Teclas()
    {
        SoltarTeclas();
        teclaPanel = Poner(1, a.TeclaPanel); teclaEsquina = Poner(2, a.TeclaEsquina);
        teclasListas();
    }
    void SoltarTeclas() { if (deVerdad) { UnregisterHotKey(panel.Asa, 1); UnregisterHotKey(panel.Asa, 2); } }
    bool Poner(int id, int t) { return t != 0 && (!deVerdad || RegisterHotKey(panel.Asa, id, 0x4000 | t >> 8, t & 255)); }

    public static string NombreTecla(int t)
    {
        if (t == 0) return "Sin atajo";
        int m = t >> 8, k = t & 255;
        string n = k >= 0x30 && k <= 0x39 ? ((char)k).ToString() : k >= 0x60 && k <= 0x69 ? "Num " + (k - 0x60) : new Forms.KeysConverter().ConvertToString(null, Base.Es, (Forms.Keys)k);
        return ((m & 2) != 0 ? "Ctrl + " : "") + ((m & 1) != 0 ? "Alt + " : "") + ((m & 4) != 0 ? "Mayús + " : "") + ((m & 8) != 0 ? "Win + " : "") + n;
    }

    /// Una tecla suelta solo vale si es de función: una letra dejaría de escribirse en todo Windows.
    public static bool Vale(int t) { int k = t & 255; return k >= 0x70 && k <= 0x87 || (t >> 8 & 11) != 0; }

    void Tecla(string rotulo, Func<int> leer, Action<int> poner)
    {
        DockPanel d = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        Button b = new Button { MinWidth = 190, Padding = new Thickness(12, 6, 12, 6) };
        DockPanel.SetDock(b, Dock.Right); d.Children.Add(b);
        d.Children.Add(new TextBlock { Text = rotulo, VerticalAlignment = VerticalAlignment.Center });
        Action pintar = () =>
        {
            b.Content = NombreTecla(leer()) + (leer() != 0 && !(rotulo.StartsWith("Quitar") ? teclaPanel : teclaEsquina) ? " (ocupado)" : "");
            System.Windows.Automation.AutomationProperties.SetName(b, rotulo + ": " + b.Content);
        };
        teclasListas += pintar;
        bool oyendo = false;
        Action acabar = () => { if (!oyendo) return; oyendo = false; Teclas(); Contar(); };
        b.Click += delegate { if (oyendo) return; oyendo = true; SoltarTeclas(); b.Content = "Pulsa las teclas…"; b.Focus(); E<TextBlock>("Estado").Text = "Esc lo deja como estaba. Supr lo deja sin atajo."; };
        b.LostKeyboardFocus += delegate { acabar(); };
        b.PreviewKeyDown += (s, e) =>
        {
            if (!oyendo) return;
            e.Handled = true;
            Key k = e.Key == Key.System ? e.SystemKey : e.Key;
            if (k == Key.Escape) { acabar(); return; }
            if (k == Key.LeftCtrl || k == Key.RightCtrl || k == Key.LeftShift || k == Key.RightShift || k == Key.LeftAlt || k == Key.RightAlt || k == Key.LWin || k == Key.RWin) return;
            ModifierKeys m = Keyboard.Modifiers;
            int t = ((m & ModifierKeys.Alt) != 0 ? 1 : 0) | ((m & ModifierKeys.Control) != 0 ? 2 : 0) | ((m & ModifierKeys.Shift) != 0 ? 4 : 0);
            t = t << 8 | KeyInterop.VirtualKeyFromKey(k);
            if (t == 0x2E) t = 0;
            else if (!Vale(t)) { E<TextBlock>("Estado").Text = "Añade Ctrl o Alt, o usa una tecla de F1 a F12."; return; }
            else if (t == a.TeclaPanel || t == a.TeclaEsquina) { if (t != leer()) { E<TextBlock>("Estado").Text = "Ese atajo ya lo usas para lo otro."; return; } }
            poner(t); acabar(); Guardar();
        };
        E<StackPanel>("Atajos").Children.Add(d);
        pintar();
    }

    static readonly int[] Sitios = { 0, 4, 1, 3, 5, 2 };   // en el sentido de las agujas del reloj
    void Mover() { a.Esquina = Sitios[(Array.IndexOf(Sitios, a.Esquina) + 1) % 6]; Opciones(); Cambio(); }

    void Opciones()
    {
        E<StackPanel>("Opciones").Children.Clear();
        int[] orden = { 0, 4, 1, 2, 5, 3 };
        Opcion("Sitio", new[] { "Arriba izq.", "Arriba centro", "Arriba der.", "Abajo izq.", "Abajo centro", "Abajo der." }, Array.IndexOf(orden, a.Esquina), i => a.Esquina = orden[i]);
        Opcion("Borde", new[] { "Pegado", "Normal", "Separado" }, a.Borde, i => a.Borde = i);
        Opcion("Forma", new[] { "En lista", "En una línea" }, a.Forma, i => a.Forma = i);
        Opcion("Tamaño", new[] { "Pequeño", "Mediano", "Grande", "Enorme" }, a.Tamano, i => a.Tamano = i);
        Opcion("Letra", new[] { "Normal", "Gruesa", "De consola" }, a.Letra, i => a.Letra = i);
        Opcion("Nombres", new[] { "Cortos", "Completos", "Sin nombres" }, a.Nombres, i => a.Nombres = i);
        Opcion("Fondo", new[] { "Sin fondo", "Suave", "Oscuro", "Negro" }, a.Fondo, i => a.Fondo = i);
        Opcion("Color", new[] { "Blanco", "Verde", "Azul", "Naranja", "Amarillo", "Rosa", "Lila", "Turquesa" }, a.Color, i => a.Color = i);
        Opcion("Avisos", new[] { "En amarillo y rojo", "Sin avisos" }, a.Avisos, i => a.Avisos = i);
        PonerCuando();
        Opcion("Pantalla", new[] { "Donde juegas", "La otra" }, a.Pantalla, i => a.Pantalla = i);
        Opcion("Cada", new[] { "Medio segundo", "1 segundo", "2 segundos" }, a.Ritmo, i => a.Ritmo = i);
    }

    public void Abrir() { W.Show(); if (W.WindowState == WindowState.Minimized) W.WindowState = WindowState.Normal; W.Activate();
        // Si dejó puestos los FPS, el permiso se pide al abrir la ventana y no al encender el PC ni en mitad de un juego.
        if (QuiereFps && !fps.Activo && !pedido) { pedido = true; app.Dispatcher.BeginInvoke(new Action(() => fps.Empezar()), DispatcherPriority.ApplicationIdle); }
    }

    void Salir() { if (saliendo) return; saliendo = true; SoltarTeclas(); fps.Dispose(); bandeja.Visible = false; bandeja.Dispose(); app.Shutdown(); }

    void Alternar() { visible = !visible; Colocar(); Contar(); }

    void Contar()
    {
        E<Button>("Mostrar").Content = visible ? "Ocultar panel" : "Mostrar panel";
        E<TextBlock>("Estado").Text = !visible ? "El panel está oculto." + (teclaPanel ? " Vuelve con " + NombreTecla(a.TeclaPanel) + "." : "")
            : a.Puestos.Count == 0 ? "Marca algún dato para que salga el panel."
            : (a.Cuando == 2 ? "Saldrá solo en los juegos marcados." : a.Cuando == 1 ? "Saldrá cuando un juego ocupe toda la pantalla." : "El panel está en pantalla.") + (teclaPanel ? " " + NombreTecla(a.TeclaPanel) + " lo quita o lo pone." : "");
    }

    void Guardar()
    {
        if (!deVerdad) return;
        try { a.Guardar(); }
        catch (IOException) { E<TextBlock>("Estado").Text = "No se han podido guardar los ajustes."; }
        catch (UnauthorizedAccessException) { E<TextBlock>("Estado").Text = "No se han podido guardar los ajustes."; }
    }

    void Cambio() { Montar(); Contar(); Guardar(); }

    void Opcion(string rotulo, string[] textos, int elegida, Action<int> poner, string donde = "Opciones")
    {
        DockPanel d = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        d.Children.Add(new TextBlock { Text = rotulo, Style = (Style)W.FindResource("Rotulo") });
        WrapPanel w = new WrapPanel();
        for (int i = 0; i < textos.Length; i++)
        {
            int k = i;
            RadioButton b = new RadioButton { Content = textos[i], GroupName = rotulo, IsChecked = i == elegida, Padding = new Thickness(9, 5, 9, 5) };
            System.Windows.Automation.AutomationProperties.SetName(b, rotulo + ": " + textos[i]);
            b.Checked += delegate { poner(k); Cambio(); };
            w.Children.Add(b);
        }
        d.Children.Add(w);
        E<StackPanel>(donde).Children.Add(d);
    }

    void PonerCuando()
    {
        E<StackPanel>("Cuando").Children.Clear();
        Opcion("El panel sale", new[] { "Siempre", "A pantalla completa", "Solo en los marcados" }, a.Cuando, i => a.Cuando = i, "Cuando");
    }

    // ----- Juegos -----

    async void BuscarJuegos()
    {
        if (juegos.Count == 0) E<TextBlock>("Cuantos").Text = "Buscando juegos…";
        List<Juego> l = await Task.Run(() => Juegos.Buscar());
        List<string> n = deVerdad ? await Task.Run(() => Juegos.Abiertos()) : abiertos;
        juegos = a.Mezclar(l); abiertos = n;
        rutas.Clear();
        FilasJuegos();
    }

    /// Rehacer la lista quita lo que hay bajo el ratón: solo si ha cambiado algo y sin ningún botón pulsado.
    async void MirarAbiertos()
    {
        if (mirando || !W.IsVisible || E<RadioButton>("VerJuegos").IsChecked != true) return;
        mirando = true;
        try
        {
            List<string> n = await Task.Run(() => Juegos.Abiertos());
            if (abiertos.OrderBy(x => x).SequenceEqual(n.OrderBy(x => x)) || Mouse.LeftButton == MouseButtonState.Pressed || (Forms.Control.MouseButtons & Forms.MouseButtons.Left) != 0) return;
            abiertos = n;
            FilasJuegos();
        }
        finally { mirando = false; }
    }

    static readonly string[] NoJuegos = { "claude", "discord", "steam", "steamwebhelper", "epicgameslauncher", "chrome", "msedge", "firefox", "opera", "brave", "spotify", "whatsapp", "code", "explorer", "obs64", "riotclientux", "riotclientservices" };

    void FilasJuegos()
    {
        StackPanel p = E<StackPanel>("Juegos"), o = E<StackPanel>("Abiertos");
        p.Children.Clear(); o.Children.Clear();
        foreach (Juego j in juegos)
        {
            Juego x = j;
            DockPanel d = new DockPanel { MinHeight = 28 };
            if (j.AMano)
            {
                Button q = new Button { Style = (Style)W.FindResource("Mini"), Content = "\uE711", ToolTip = "Quitar de la lista", Margin = new Thickness(6, 0, 0, 0) };
                System.Windows.Automation.AutomationProperties.SetName(q, "Quitar " + j.Nombre + " de la lista");
                q.Click += delegate { juegos.Remove(x); a.Guardados.RemoveAll(g => g.Clave == x.Clave); rutas.Clear(); FilasJuegos(); Guardar(); };
                DockPanel.SetDock(q, Dock.Right); d.Children.Add(q);
            }
            bool abierto = abiertos.Any(j.Es);
            TextBlock t = new TextBlock { Text = abierto ? "Abierto ahora" : j.Origen == "Windows" ? "" : j.Origen, Style = (Style)app.FindResource("Gris"), TextWrapping = TextWrapping.NoWrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 6, 0) };
            if (abierto) t.SetResourceReference(TextBlock.ForegroundProperty, "Acento");
            DockPanel.SetDock(t, Dock.Right); d.Children.Add(t);
            CheckBox c = new CheckBox { Style = (Style)app.FindResource("Casilla"), IsChecked = j.Puesto, VerticalAlignment = VerticalAlignment.Center, Content = new TextBlock { Text = j.Nombre, TextTrimming = TextTrimming.CharacterEllipsis } };
            System.Windows.Automation.AutomationProperties.SetName(c, j.Nombre);
            RoutedEventHandler h = delegate { x.Puesto = c.IsChecked == true; Recordar(x); SoloMarcados(); };
            c.Checked += h; c.Unchecked += h;
            d.Children.Add(c);
            p.Children.Add(Fila(d));
        }
        foreach (string r in abiertos.Where(r => !juegos.Any(j => j.Es(r)) && !NoJuegos.Contains(Path.GetFileNameWithoutExtension(r).ToLowerInvariant())))
        {
            string ruta = r;
            DockPanel d = new DockPanel { MinHeight = 28 };
            Button b = new Button { Style = (Style)app.FindResource("Discreto"), Content = "Añadir", Padding = new Thickness(10, 4, 10, 4) };
            string n = Juegos.NombreDe(r);
            System.Windows.Automation.AutomationProperties.SetName(b, "Añadir " + n);
            b.Click += delegate { AnadirJuego(ruta); };
            DockPanel.SetDock(b, Dock.Right); d.Children.Add(b);
            d.Children.Add(new TextBlock { Text = n, ToolTip = r, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            o.Children.Add(Fila(d));
        }
        E<UIElement>("RotuloAbiertos").Visibility = o.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        E<TextBlock>("Cuantos").Text = juegos.Count == 0 ? "No he encontrado juegos." : Base.Cuantos(juegos.Count, "juego", "juegos") + ". Los nuevos se marcan solos.";
    }

    Border Fila(UIElement dentro)
    {
        Border f = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 5, 6, 5), Margin = new Thickness(0, 0, 0, 4), Child = dentro };
        f.SetResourceReference(Border.BackgroundProperty, "Panel");
        return f;
    }

    void Recordar(Juego j) { a.Guardados.RemoveAll(g => g.Clave == j.Clave); if (j.AMano || !j.Puesto) a.Guardados.Add(j); }

    /// Tocar la lista solo tiene sentido si el panel le hace caso.
    void SoloMarcados() { if (a.Cuando != 2) { a.Cuando = 2; PonerCuando(); } rutas.Clear(); Cambio(); }

    void AnadirJuego(string ruta)
    {
        if (juegos.Any(j => j.Es(ruta))) { E<TextBlock>("Estado").Text = "Ese juego ya está en la lista."; return; }
        Juego n = new Juego { Nombre = Juegos.NombreDe(ruta), Origen = "Añadido por ti", Clave = "\\" + Path.GetFileName(ruta).ToLowerInvariant(), AMano = true };
        Recordar(n);
        juegos = juegos.Concat(new[] { n }).OrderBy(j => j.Nombre, StringComparer.CurrentCultureIgnoreCase).ToList();
        SoloMarcados(); FilasJuegos();
    }

    /// El juego de la lista al que pertenece un programa. Se recuerda para no preguntar cuatro veces por segundo.
    Juego DeQuien(int pid)
    {
        Juego j;
        if (pid == 0 || rutas.TryGetValue(pid, out j)) return pid == 0 ? null : rutas[pid];
        if (rutas.Count > 200) rutas.Clear();
        string r = Juegos.Ruta(pid);
        return rutas[pid] = juegos.FirstOrDefault(x => x.Es(r));
    }

    void Filas()
    {
        StackPanel p = E<StackPanel>("Datos");
        p.Children.Clear(); valores.Clear();
        foreach (string id in a.Orden)
        {
            Tipo t = Tipo.Todos.First(x => x.Id == id);
            DockPanel d = new DockPanel();
            StackPanel flechas = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 0, 0) };
            foreach (string s in new[] { "subir", "bajar" })
            {
                Button b = new Button { Style = (Style)W.FindResource("Mini"), Content = s == "subir" ? "\uE70E" : "\uE70D", Tag = s + " " + id, ToolTip = s == "subir" ? "Subir" : "Bajar" };
                System.Windows.Automation.AutomationProperties.SetName(b, (s == "subir" ? "Subir " : "Bajar ") + t.Nombre);
                flechas.Children.Add(b);
            }
            DockPanel.SetDock(flechas, Dock.Right); d.Children.Add(flechas);
            TextBlock v = new TextBlock { Style = (Style)app.FindResource("Gris"), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.NoWrap, Margin = new Thickness(10, 0, 0, 0) };
            DockPanel.SetDock(v, Dock.Right); d.Children.Add(v); valores[id] = v;
            CheckBox c = new CheckBox { Style = (Style)app.FindResource("Casilla"), Content = t.Nombre, IsChecked = a.Puestos.Contains(id), Tag = "poner " + id, VerticalAlignment = VerticalAlignment.Center };
            d.Children.Add(c);
            Border f = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 5, 6, 5), Margin = new Thickness(0, 0, 0, 4), Child = d };
            f.SetResourceReference(Border.BackgroundProperty, "Panel");
            p.Children.Add(f);
        }
        Valores();
    }

    void AlPulsar(object origen)
    {
        if (volviendo) return;
        string[] q = ((string)((FrameworkElement)origen).Tag).Split(' ');
        int i = a.Orden.IndexOf(q[1]);
        if (q[0] == "poner")
        {
            CheckBox c = (CheckBox)origen;
            if (c.IsChecked != true) { a.Puestos.Remove(q[1]); if (!QuiereFps) fps.Dispose(); }
            else if (DeFps(q[1]) && !PedirFps()) { volviendo = true; c.IsChecked = false; volviendo = false; return; }
            else a.Puestos.Add(q[1]);
        }
        else
        {
            int j = q[0] == "subir" ? i - 1 : i + 1;
            if (j < 0 || j >= a.Orden.Count) return;
            a.Orden.RemoveAt(i); a.Orden.Insert(j, q[1]);
            Filas();
        }
        Cambio();
    }

    async void UnaVez(CheckBox c, bool poner)
    {
        string t = poner ? "Windows te pedirá permiso ahora y no volverá a preguntar por los FPS.\n\nPara eso añade tu usuario al grupo \"" + Permiso.Nombre + "\", que solo deja leer datos de rendimiento. Empieza a valer cuando cierres sesión o reinicies el PC.\n\nPuedes quitarlo desmarcando esta casilla. Al desinstalar la app no se quita solo."
            : "Windows te pedirá permiso para quitarlo. Después volverá a preguntar cada vez que quieras ver los FPS.";
        bool bien = MessageBox.Show(W, t, Programa.Nombre, MessageBoxButton.OKCancel, MessageBoxImage.Information) == MessageBoxResult.OK;
        if (bien) { c.IsEnabled = false; bien = await Task.Run(() => Permiso.Pedir(poner)); c.IsEnabled = true; }
        if (!bien) { volviendo = true; c.IsChecked = !poner; volviendo = false; E<TextBlock>("Estado").Text = "No se ha cambiado el permiso."; return; }
        E<TextBlock>("Estado").Text = poner ? "Hecho. Cierra sesión o reinicia el PC y Windows no volverá a preguntar." : "Permiso quitado. Vale desde que vuelvas a iniciar sesión.";
    }

    static bool DeFps(string id) { return id == "fps" || id == "bajos"; }
    bool QuiereFps { get { return a.Puestos.Any(DeFps); } }

    bool PedirFps()
    {
        if (fps.Activo || !deVerdad) return true;
        if (fps.Libre) return fps.Empezar();
        if (MessageBox.Show(W, "Windows solo deja contar los FPS con permiso de administrador.\n\nTe lo pedirá ahora y cada vez que abras la app con los FPS marcados, salvo que marques \"Dar el permiso de los FPS una sola vez\". La app solo mira cuántos fotogramas salen: no toca el juego.", Programa.Nombre, MessageBoxButton.OKCancel, MessageBoxImage.Information) != MessageBoxResult.OK) return false;
        pedido = true;
        return fps.Empezar();
    }

    /// Los FPS solo ocupan sitio en el panel cuando hay permiso para contarlos.
    IEnumerable<Tipo> EnPanel { get { return a.Visibles.Where(t => !DeFps(t.Id) || fps.Activo || !deVerdad); } }

    void Montar()
    {
        panel.Vista.Montar(a, EnPanel); muestra.Montar(a, a.Visibles);
        muestra.HorizontalAlignment = HorizontalAlignment.Center;
        Viewbox m = E<Viewbox>("Muestra");
        reloj.Interval = TimeSpan.FromSeconds(new[] { .5, 1, 2 }[a.Ritmo]);
        m.HorizontalAlignment = a.Esquina > 3 ? HorizontalAlignment.Center : a.Esquina % 2 == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        m.Margin = new Thickness(new[] { 0, 10, 26 }[a.Borde]);
        m.VerticalAlignment = a.Esquina < 2 || a.Esquina == 4 ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        Poner();
        app.Dispatcher.BeginInvoke(new Action(Colocar), DispatcherPriority.Loaded);
    }

    void Poner() { panel.Vista.Poner(datos); muestra.Poner(datos); Valores(); }

    void Valores()
    {
        foreach (KeyValuePair<string, TextBlock> kv in valores)
        {
            Dato d;
            string t = datos.TryGetValue(kv.Key, out d) ? d.Texto : "";
            if (t == "" && datos.Count > 0 && kv.Key != "red" && kv.Key != "subida") t = DeFps(kv.Key) ? (fps.Activo ? "–" : a.Puestos.Contains(kv.Key) ? "Falta el permiso" : "Pide permiso") : kv.Key == "tiempo" ? "Al jugar" : kv.Key == "ping" ? "" : "No disponible";
            kv.Value.Text = t;
        }
    }

    async void Leer()
    {
        if (leyendo) return;
        leyendo = true;
        try
        {
            Lector l = await lector;
            bool ping = a.Puestos.Contains("ping");
            Dictionary<string, Dato> d = await Task.Run(() => l.Leer(ping));
            if (fps.Activo && fps.Valor > 0) { d["fps"] = new Dato(fps.Valor.ToString(), 0); if (fps.Bajos > 0) d["bajos"] = new Dato(fps.Bajos.ToString(), 0); }
            if (juego != 0) d["tiempo"] = new Dato(Lector.Duracion(DateTime.UtcNow - desde[juego]), 0);
            datos = d;
            Poner();
        }
        finally { leyendo = false; }
    }

    void Colocar()
    {
        Delante.Rect z;
        int pid = Delante.Completa(out z);
        int delante = Delante.Pid();
        Juego j = DeQuien(delante);
        if (j != null && pid == 0) z = Delante.Zona();   // juego en ventana: el panel va a su pantalla
        juego = j != null ? delante : pid;
        if (juego != 0 && !desde.ContainsKey(juego)) desde[juego] = DateTime.UtcNow;
        bool si = visible && (a.Cuando == 0 || a.Cuando == 1 && pid != 0 || a.Cuando == 2 && j != null && j.Puesto);
        panel.Vista.Opacity = si ? 1 : 0;
        if (deVerdad) panel.Colocar(a.Pantalla == 1 ? Delante.Otra(z) : z, a.Esquina, a.Borde);
    }

    public void Capturar(string d)
    {
        W.WindowStartupLocation = WindowStartupLocation.Manual;
        W.Left = -6000; W.Top = 0; W.ShowActivated = false; W.ShowInTaskbar = false;
        Action<string> foto = n => Base.Foto(E<FrameworkElement>("Raiz"), Path.Combine(d, n + ".png"));
        W.Loaded += async delegate
        {
            await Task.Delay(3500); foto("1-ajustes"); Base.Foto(panel.Vista, Path.Combine(d, "panel-lista.png"));
            a.Forma = 1; a.Esquina = 2; a.Color = 1; a.Fondo = 0; Montar(); await Task.Delay(1500); foto("2-linea"); Base.Foto(panel.Vista, Path.Combine(d, "panel-linea.png"));
            Base.Colores(app, false, "#7CF0A8", "#06281A", "#0B6B3E"); W.Width = 960; W.Height = 560; a.Forma = 0; a.Fondo = 2; a.Tamano = 2; a.Puestos = new HashSet<string>(a.Orden); Filas(); Montar(); await Task.Delay(1500); foto("3-claro");
            Base.Colores(app, true, "#7CF0A8", "#06281A", "#0B6B3E"); W.Width = 1000; W.Height = 1240; a.Puestos = new HashSet<string> { "fps", "gpu", "gputemp", "cpu", "ram", "ping" }; a.Tamano = 1; a.Fondo = 1; a.Color = 0; a.Esquina = 1; Opciones(); Filas(); Montar(); await Task.Delay(1500); foto("4-todo");
            E<RadioButton>("VerJuegos").IsChecked = true; W.Height = 740; a.Cuando = 2; PonerCuando();
            juegos = new[] { "Counter-Strike 2|Steam", "EA SPORTS FC 26|Steam", "Fortnite|Epic", "Minecraft Java|Minecraft", "Roblox|Roblox", "Rocket League|Epic", "VALORANT|Riot" }.Select(x => new Juego { Nombre = x.Split('|')[0], Origen = x.Split('|')[1], Clave = x, Puesto = !x.StartsWith("Minecraft") }).ToList();
            FilasJuegos(); Contar(); await Task.Delay(400); foto("5-juegos");
            app.Shutdown();
        };
        W.Show();
    }
}
