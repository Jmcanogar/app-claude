// A Punto: el usuario elige qué optimizar en Windows, con cada opción explicada y reversible.
// Se compila con compilar.ps1 (usa el compilador de C# que ya trae Windows).
//
// Sin tocar nada del equipo:  "A Punto.exe" --simular
// Para desarrollar:           --captura <carpeta>   guarda una imagen de cada pantalla (simulado)
//                             --probar <archivo>    prueba el motor en una clave y carpeta aparte
using System;
using System.Collections.Generic;
using System.ComponentModel;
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
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

[assembly: AssemblyTitle("A Punto")]
[assembly: AssemblyProduct("A Punto")]
[assembly: AssemblyDescription("Optimiza Windows eligiendo qué cambiar")]
[assembly: AssemblyVersion("1.0.0.0")]

static class Programa
{
    [STAThread]
    static int Main(string[] args)
    {
        string modo = args.Length > 0 ? args[0] : "";
        if (modo == "--probar" && args.Length == 2) return Pruebas.Todas(args[1]);
        Reg.EnMemoria = modo == "--simular" || modo == "--captura";
        if (Reg.EnMemoria) Entorno.Admin = true;

        bool primera;
        using (new Mutex(true, Reg.EnMemoria ? "APunto-simulado" : "APunto", out primera))
        {
            if (!primera) { MessageBox.Show("A Punto ya está abierto.", "A Punto"); return 0; }
            Application app = new Application();
            app.DispatcherUnhandledException += delegate(object s, DispatcherUnhandledExceptionEventArgs e)
            {
                e.Handled = true;
                MessageBox.Show("Ha ocurrido un error inesperado:\n\n" + e.Exception.Message, "A Punto", MessageBoxButton.OK, MessageBoxImage.Error);
            };
            Ventana v = new Ventana();
            if (modo == "--captura") { v.Capturar(args[1]); return app.Run(v.W); }
            return app.Run(v.W);
        }
    }
}

class Ventana
{
    public readonly Window W;
    readonly List<Opcion> opciones = Catalogo.Crear();
    readonly ListBox menu;
    readonly TextBox buscar;
    readonly DispatcherTimer reloj = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
    bool appsListas, ocupado, parar;
    Action capaSi, capaNo;

    T E<T>(string nombre) where T : class { return (T)W.FindName(nombre); }
    static void Ver(UIElement e, bool si) { e.Visibility = si ? Visibility.Visible : Visibility.Collapsed; }

    public Ventana()
    {
        using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Ventana.xaml")) W = (Window)XamlReader.Load(s);
        using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("icono.ico"))
        {
            BitmapDecoder d = BitmapDecoder.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            W.Icon = d.Frames[0];
            E<Image>("Logo").Source = d.Frames.OrderBy(f => f.PixelWidth).Last();
        }
        if (Entorno.Simulado) W.Title = "A Punto (simulación: no cambia nada)";
        Tema();

        menu = E<ListBox>("Menu");
        buscar = E<TextBox>("Buscar");
        menu.ItemsSource = Catalogo.Paginas;
        menu.SelectionChanged += delegate { if (menu.SelectedItem != null) { if (buscar.Text != "") buscar.Text = ""; Mostrar(); } };
        buscar.TextChanged += delegate
        {
            Ver(E<UIElement>("Pista"), buscar.Text == "");
            if (buscar.Text != "") menu.SelectedItem = null;
            else if (menu.SelectedItem == null) menu.SelectedIndex = 0;
            if (menu.SelectedItem == null) Mostrar();
        };

        Punto("recomendado", "\uE930", "Recomendado", "Limpieza y ajustes sin pegas para cualquier equipo. Empieza por aquí si dudas.");
        Punto("espacio", "\uEDA2", "Liberar espacio", "Borra temporales, descargas de actualizaciones y cachés de tus navegadores.");
        Punto("juegos", "\uE7FC", "Jugar mejor", "Modo Juego, plan de alto rendimiento y nada que interrumpa la partida.");
        Punto("privacidad", "\uE72E", "Más privacidad", "Quita anuncios y sugerencias, y reduce los datos que salen del equipo.");

        E<Button>("Recomendadas").Click += delegate { foreach (Opcion o in Visibles()) if (o.Recomendada) o.Marcada = true; };
        E<Button>("Desmarcar").Click += delegate { foreach (Opcion o in opciones) o.Marcada = false; };
        E<Button>("Revisar").Click += delegate { Repasar(); };
        E<Button>("DeshacerTodo").Click += delegate { Deshacer(opciones.Where(o => o.Deshacible).ToList()); };
        E<Button>("CapaSi").Click += delegate { if (capaSi != null) capaSi(); };
        E<Button>("CapaNo").Click += delegate { if (capaNo != null) capaNo(); };
        E<ItemsControl>("Opciones").AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(delegate(object s, RoutedEventArgs e)
        {
            Button b = e.OriginalSource as Button;
            if (b != null && (string)b.Tag == "deshacer") Deshacer(new List<Opcion> { (Opcion)b.DataContext });
        }));
        W.PreviewKeyDown += delegate(object s, KeyEventArgs e)
        {
            if (e.Key == Key.Escape && E<Grid>("Capa").IsVisible && !ocupado && capaNo != null) { capaNo(); e.Handled = true; }
        };
        W.Closing += delegate(object s, CancelEventArgs e)
        {
            if (!ocupado) return;
            e.Cancel = true;
            MessageBox.Show(W, "Hay una tarea en marcha. Pulsa «Parar» y espera a que termine la actual.", "A Punto");
        };

        foreach (Opcion o in opciones)
        {
            o.Leer();
            o.PropertyChanged += delegate(object s, PropertyChangedEventArgs e) { if (e.PropertyName == "Marcada") Contar(); };
        }
        Equipo();
        reloj.Tick += delegate { if (E<UIElement>("PanelInicio").IsVisible) Medidores(); };
        reloj.Start();
        menu.SelectedIndex = 0;
        Contar();
        W.SourceInitialized += delegate { BarraTitulo(); };
        W.Loaded += async delegate { await Task.WhenAll(MedirTodo(), BuscarApps()); };
    }

    // ----- Aspecto -----

    bool oscuro;
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr v, int atributo, ref int valor, int tamano);

    void BarraTitulo()
    {
        int si = oscuro ? 1 : 0;
        DwmSetWindowAttribute(new WindowInteropHelper(W).Handle, 20, ref si, 4);
    }

    void Tema(bool? forzar = null)
    {
        // Sigue el modo claro u oscuro que tenga puesto Windows.
        object v = Reg.Leer("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme");
        oscuro = forzar ?? (v is int && (int)v == 0);
        string[] nombres = { "Fondo", "Lateral", "Panel", "Encima", "Borde", "Texto", "Suave", "Acento", "SobreAcento", "Aviso", "Error" };
        string[] colores = oscuro
            ? new[] { "#16191B", "#101315", "#212629", "#1C2023", "#2E3438", "#EDF1F2", "#A3AEB3", "#4FD1B0", "#06231C", "#E9B65C", "#FF8A7A" }
            : new[] { "#FBFCFC", "#EFF3F3", "#FFFFFF", "#F1F5F5", "#D8DFE0", "#172023", "#546267", "#0B7560", "#FFFFFF", "#8A5300", "#B3261E" };
        for (int i = 0; i < nombres.Length; i++)
        {
            SolidColorBrush b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(colores[i]));
            b.Freeze();
            W.Resources[nombres[i]] = b;
        }
        if (W.IsLoaded) BarraTitulo();
    }

    void Punto(string perfil, string icono, string titulo, string texto)
    {
        StackPanel p = new StackPanel();
        TextBlock i = new TextBlock { Text = icono, FontFamily = (FontFamily)W.Resources["Iconos"], FontSize = 20, Margin = new Thickness(0, 0, 0, 8) };
        i.SetResourceReference(TextBlock.ForegroundProperty, "Acento");
        p.Children.Add(i);
        p.Children.Add(new TextBlock { Text = titulo, FontWeight = FontWeights.SemiBold, FontSize = 16 });
        p.Children.Add(new TextBlock { Text = texto, Style = (Style)W.Resources["Gris"], Margin = new Thickness(0, 3, 0, 0) });
        Button b = new Button { Content = p, Style = (Style)W.Resources["Punto"], Margin = new Thickness(6), VerticalContentAlignment = VerticalAlignment.Top };
        System.Windows.Automation.AutomationProperties.SetName(b, titulo);
        b.Click += delegate { Partir(perfil, titulo); };
        E<Panel>("Puntos").Children.Add(b);
    }

    // ----- Datos -----

    [StructLayout(LayoutKind.Sequential)]
    struct EstadoMemoria { public uint Tamano, Carga; public ulong Total, Libre, a, b, c, d, e; }
    [DllImport("kernel32.dll")]
    static extern bool GlobalMemoryStatusEx(ref EstadoMemoria m);
    [DllImport("kernel32.dll")]
    static extern ulong GetTickCount64();

    void Equipo()
    {
        const string cv = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";
        string edicion = Convert.ToString(Reg.Leer("HKLM", cv, "ProductName"));
        // Windows 11 sigue diciendo "Windows 10" en este valor.
        if (Entorno.Win11) edicion = edicion.Replace("Windows 10", "Windows 11");
        E<TextBlock>("Equipo").Text = Environment.MachineName + "  ·  " + edicion + " " + Reg.Leer("HKLM", cv, "DisplayVersion");
        string cpu = Convert.ToString(Reg.Leer("HKLM", @"HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString")).Trim();
        List<string> gpus = new List<string>();
        for (int i = 0; i < 6; i++)
        {
            string g = Convert.ToString(Reg.Leer("HKLM", @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}\000" + i, "DriverDesc"));
            if (g != "" && !g.Contains("Virtual") && !g.Contains("Basic") && !gpus.Contains(g)) gpus.Add(g);
        }
        E<TextBlock>("Piezas").Text = string.Join("  ·  ", new[] { cpu }.Concat(gpus).Where(x => x != ""));
        Medidores();
    }

    void Medidores()
    {
        EstadoMemoria m = new EstadoMemoria();
        m.Tamano = (uint)Marshal.SizeOf(m);
        if (GlobalMemoryStatusEx(ref m))
        {
            E<TextBlock>("Memoria").Text = Entorno.Tamano((long)(m.Total - m.Libre)) + " de " + Entorno.Tamano((long)m.Total);
            E<ProgressBar>("BarraMemoria").Value = m.Carga;
        }
        DriveInfo d = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory));
        E<TextBlock>("NombreDisco").Text = "Disco " + d.Name.TrimEnd('\\') + " en uso";
        E<TextBlock>("Disco").Text = Entorno.Tamano(d.TotalSize - d.AvailableFreeSpace) + " de " + Entorno.Tamano(d.TotalSize);
        E<ProgressBar>("BarraDisco").Value = 100.0 * (d.TotalSize - d.AvailableFreeSpace) / d.TotalSize;
        TimeSpan t = TimeSpan.FromMilliseconds(GetTickCount64());
        E<TextBlock>("Encendido").Text = t.Days > 0 ? t.Days + (t.Days == 1 ? " día" : " días") : t.Hours > 0 ? t.Hours + " h " + t.Minutes + " min" : t.Minutes + " min";
        E<TextBlock>("ConsejoReinicio").Text = t.Days >= 7 ? "Reiniciar suele aligerar el equipo." : "";
    }

    async Task MedirTodo()
    {
        await Task.Run(delegate
        {
            foreach (Opcion o in opciones) try { o.Medir(); } catch (Exception) { }
        });
    }

    async Task BuscarApps()
    {
        HashSet<string> hay;
        try { hay = await Task.Run(() => Catalogo.PaquetesInstalados()); }
        catch (Exception) { hay = new HashSet<string>(); }
        opciones.RemoveAll(o => o.Paquete != null && !hay.Contains(o.Paquete));
        appsListas = true;
        if (PaginaActual == "apps" || PaginaActual == null) Mostrar();
    }

    // ----- Navegación -----

    string PaginaActual { get { Pagina p = menu.SelectedItem as Pagina; return p == null ? null : p.Id; } }

    static string SinTildes(string s)
    {
        return new string((s ?? "").Normalize(System.Text.NormalizationForm.FormD)
            .Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark).ToArray()).ToLowerInvariant();
    }

    List<Opcion> Visibles()
    {
        IEnumerable<Opcion> l = opciones.Where(o => o.Paquete == null || appsListas);
        if (PaginaActual == "cambios") return l.Where(o => o.Deshacible).ToList();
        if (PaginaActual != null) return l.Where(o => o.Pagina == PaginaActual).ToList();
        string[] palabras = SinTildes(buscar.Text).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        return l.Where(o => { string t = SinTildes(o.Titulo + " " + o.Que + " " + o.Ojo); return palabras.All(p => t.Contains(p)); }).ToList();
    }

    void Mostrar()
    {
        Pagina p = menu.SelectedItem as Pagina;
        string id = PaginaActual;
        E<TextBlock>("Titulo").Text = p == null ? "Resultados" : p.Nombre;
        E<TextBlock>("Subtitulo").Text = p == null ? "Opciones que coinciden con «" + buscar.Text.Trim() + "»." : p.Subtitulo;

        bool lista = id != "inicio" && id != "arranque";
        List<Opcion> visibles = lista ? Visibles() : new List<Opcion>();
        Ver(E<UIElement>("PanelInicio"), id == "inicio");
        Ver(E<UIElement>("Opciones"), lista);
        Ver(E<UIElement>("Arranque"), id == "arranque");
        Ver(E<UIElement>("Recomendadas"), lista && id != "cambios" && visibles.Any(o => o.Recomendada && o.PuedeMarcar));
        Ver(E<UIElement>("DeshacerTodo"), id == "cambios" && visibles.Count > 0);
        E<ItemsControl>("Opciones").ItemsSource = visibles;

        string vacio = "";
        if (id == "arranque")
        {
            List<ProgramaInicio> l = ProgramaInicio.Leer();
            E<ItemsControl>("Arranque").ItemsSource = l;
            if (l.Count == 0) vacio = "Ningún programa se abre solo al encender.";
        }
        else if (lista && visibles.Count == 0)
            vacio = id == "apps" ? (appsListas ? "No queda ninguna de estas apps instalada." : "Buscando las apps instaladas…")
                : id == "cambios" ? "Todavía no has activado ningún ajuste. Cuando lo hagas, aparecerá aquí para que puedas deshacerlo."
                : "No hay ninguna opción con esas palabras. Prueba con otra, como «disco» o «anuncios».";
        E<TextBlock>("Vacio").Text = vacio;
        Ver(E<UIElement>("Vacio"), vacio != "");
        E<ScrollViewer>("Desplazar").ScrollToTop();
    }

    List<Opcion> Marcadas() { return opciones.Where(o => o.Marcada).ToList(); }

    void Contar()
    {
        int n = Marcadas().Count;
        Ver(E<UIElement>("Barra"), n > 0);
        E<TextBlock>("Cuenta").Text = n == 1 ? "1 opción marcada" : n + " opciones marcadas";
    }

    // ----- Capa: repasar, aplicar y resultado -----

    void AbrirCapa(string titulo, string texto, IEnumerable<Opcion> lista, string plantilla, string si, Action alSi, string no, Action alNo)
    {
        E<TextBlock>("CapaTitulo").Text = titulo;
        E<TextBlock>("CapaTexto").Text = texto;
        Ver(E<UIElement>("CapaTexto"), texto != "");
        ItemsControl l = E<ItemsControl>("CapaLista");
        l.ItemTemplate = plantilla == null ? null : (DataTemplate)W.Resources[plantilla];
        l.ItemsSource = lista;
        Ver(E<UIElement>("CapaDesplazar"), lista != null);
        Ver(E<UIElement>("CapaBarra"), false);
        Ver(E<UIElement>("CapaPunto"), false);
        Button bsi = E<Button>("CapaSi"), bno = E<Button>("CapaNo");
        bsi.Content = si; capaSi = alSi; Ver(bsi, si != null);
        bno.Content = no; capaNo = alNo; Ver(bno, no != null);
        bsi.IsEnabled = bno.IsEnabled = true;
        E<Grid>("Principal").IsEnabled = false;
        Ver(E<UIElement>("Capa"), true);
        E<ScrollViewer>("CapaDesplazar").ScrollToTop();
        W.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(delegate { if (bsi.IsVisible) bsi.Focus(); else bno.Focus(); }));
    }

    void CerrarCapa()
    {
        Ver(E<UIElement>("Capa"), false);
        E<Grid>("Principal").IsEnabled = true;
        E<ItemsControl>("CapaLista").ItemsSource = null;
    }

    void Partir(string perfil, string titulo)
    {
        foreach (Opcion o in opciones) o.Marcada = Catalogo.EnPerfil(perfil, o);
        if (Marcadas().Count > 0) Repasar();
        else AbrirCapa("Nada pendiente", "Tu equipo ya tiene todo lo que incluye «" + titulo + "».", null, null, "Entendido", CerrarCapa, null, CerrarCapa);
    }

    void Repasar()
    {
        List<Opcion> l = Marcadas();
        if (l.Count == 0) return;
        bool ajustes = l.Any(o => o.EsAjuste);
        AbrirCapa("Vas a aplicar " + (l.Count == 1 ? "1 opción" : l.Count + " opciones"),
            "Desmarca lo que no quieras." + (ajustes ? " Los ajustes se pueden deshacer después; lo que se borra o se repara, no." : " Estas acciones no se pueden deshacer."),
            l, "FilaOpcion", "Aplicar ahora", delegate { Aplicar(Marcadas()); }, "Volver", CerrarCapa);
        CheckBox punto = E<CheckBox>("CapaPunto");
        punto.IsChecked = ajustes && Entorno.Admin;
        Ver(punto, ajustes && Entorno.Admin);
    }

    async void Aplicar(List<Opcion> l)
    {
        if (l.Count == 0) { CerrarCapa(); return; }
        CheckBox punto = E<CheckBox>("CapaPunto");
        if (punto.IsVisible && punto.IsChecked == true && l.Any(o => o.EsAjuste))
        {
            ocupado = true;
            AbrirCapa("Creando un punto de restauración", "Puede tardar alrededor de un minuto. Todavía no se ha cambiado nada.", null, null, null, null, null, null);
            ProgressBar b = E<ProgressBar>("CapaBarra");
            b.IsIndeterminate = true;
            Ver(b, true);
            string problema;
            try { problema = await Task.Run(() => Catalogo.PuntoRestauracion()); }
            catch (Exception e) { problema = e.Message; }
            b.IsIndeterminate = false;
            ocupado = false;
            if (problema != null)
            {
                AbrirCapa("Seguimos sin punto nuevo", problema + " Aun así, A Punto guarda el valor original de cada ajuste para que puedas deshacerlo.",
                    null, null, "Continuar", delegate { Lanzar(l, "Aplicando", o => o.Ejecutar()); }, "Cancelar", CerrarCapa);
                return;
            }
        }
        Lanzar(l, "Aplicando", o => o.Ejecutar());
    }

    void Deshacer(List<Opcion> l)
    {
        if (l.Count == 0 || ocupado) return;
        Action hacer = delegate { Lanzar(l, "Deshaciendo", o => { o.Deshacer(); return o.Reiniciar ? "Deshecho. Se notará al reiniciar" : "Deshecho"; }); };
        if (l.Count == 1) hacer();
        else AbrirCapa("¿Deshacer " + l.Count + " ajustes?", "Windows volverá a los valores que tenías antes de usar A Punto.", null, null, "Deshacer todo", hacer, "Cancelar", CerrarCapa);
    }

    async void Lanzar(List<Opcion> l, string verbo, Func<Opcion, string> hacer)
    {
        ocupado = true; parar = false;
        foreach (Opcion o in l) o.PonerResultado(Resultado.Pendiente, "");
        Button no = E<Button>("CapaNo");
        AbrirCapa(verbo, "", l, "FilaResultado", null, null, l.Count > 1 ? "Parar" : null, delegate
        {
            parar = true; no.IsEnabled = false;
            E<TextBlock>("CapaTexto").Text = "Parando cuando termine la opción actual…";
        });
        ProgressBar barra = E<ProgressBar>("CapaBarra");
        TextBlock texto = E<TextBlock>("CapaTexto");
        Ver(barra, true); Ver(texto, true);
        barra.Value = 0; barra.Maximum = l.Count;

        for (int i = 0; i < l.Count && !parar; i++)
        {
            Opcion o = l[i];
            if (l.Count > 1) texto.Text = (i + 1) + " de " + l.Count; else texto.Text = "Un momento…";
            o.PonerResultado(Resultado.EnMarcha, o.Nota == null || o.Nota.StartsWith("No se") ? "" : o.Nota);
            FrameworkElement fila = E<ItemsControl>("CapaLista").ItemContainerGenerator.ContainerFromItem(o) as FrameworkElement;
            if (fila != null) fila.BringIntoView();
            try
            {
                string r = await Task.Run(() => hacer(o));
                o.PonerResultado(Resultado.Hecha, r);
                o.Marcada = false;
            }
            catch (OmitidaException e) { o.PonerResultado(Resultado.Omitida, e.Message); }
            catch (UnauthorizedAccessException) { o.PonerResultado(Resultado.Fallida, "Windows no ha dado permiso para este cambio."); }
            catch (Exception e) { o.PonerResultado(Resultado.Fallida, e.Message); }
            barra.Value = i + 1;
        }

        foreach (Opcion o in l)
        {
            if (o.Resultado == Resultado.Pendiente) o.PonerResultado(Resultado.Omitida, "No se ha llegado a hacer");
            o.Leer();
        }
        ocupado = false;
        int bien = l.Count(o => o.Resultado == Resultado.Hecha), omitidas = l.Count(o => o.Resultado == Resultado.Omitida), mal = l.Count - bien - omitidas;
        List<string> partes = new List<string>();
        partes.Add(bien == 1 ? "1 completada" : bien + " completadas");
        if (omitidas > 0) partes.Add(omitidas == 1 ? "1 sin hacer" : omitidas + " sin hacer");
        if (mal > 0) partes.Add(mal == 1 ? "1 con error" : mal + " con errores");
        string resumen = string.Join(", ", partes) + ".";
        if (l.Any(o => o.Reiniciar && o.Resultado == Resultado.Hecha)) resumen += " Reinicia cuando te venga bien para notar todos los cambios.";
        Action cerrar = delegate { CerrarCapa(); Mostrar(); };
        AbrirCapa(mal > 0 ? "Terminado con errores" : bien == 0 ? "No se ha hecho nada" : "Listo", resumen, l, "FilaResultado", "Cerrar", cerrar, null, cerrar);
        Tema();
        await MedirTodo();
    }

    // ----- Capturas para revisar el aspecto -----

    public void Capturar(string carpeta)
    {
        Directory.CreateDirectory(carpeta);
        W.WindowStartupLocation = WindowStartupLocation.Manual;
        W.Left = -6000; W.Top = 0; W.ShowActivated = false; W.ShowInTaskbar = false;
        Action<string> foto = delegate(string nombre)
        {
            FrameworkElement r = E<FrameworkElement>("Raiz");
            RenderTargetBitmap b = new RenderTargetBitmap((int)r.ActualWidth, (int)r.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            b.Render(r);
            PngBitmapEncoder p = new PngBitmapEncoder();
            p.Frames.Add(BitmapFrame.Create(b));
            using (FileStream f = File.Create(Path.Combine(carpeta, nombre + ".png"))) p.Save(f);
        };
        W.Loaded += async delegate
        {
            while (!appsListas) await Task.Delay(200);
            await Task.Delay(3000);
            foreach (Pagina p in Catalogo.Paginas) { menu.SelectedItem = p; await Task.Delay(250); foto(p.Id); }
            menu.SelectedIndex = 0;
            Partir("recomendado", ""); await Task.Delay(400); foto("z1-repasar");
            Aplicar(Marcadas()); await Task.Delay(300);
            while (ocupado) await Task.Delay(100);
            await Task.Delay(300); foto("z2-resultado");
            capaSi(); menu.SelectedItem = Catalogo.Paginas.Last(); await Task.Delay(300); foto("z3-cambios");
            Lanzar(opciones.Where(o => o.Deshacible).ToList(), "Deshaciendo", o => { o.Deshacer(); return "Deshecho"; });
            await Task.Delay(300); while (ocupado) await Task.Delay(100);
            capaSi(); await Task.Delay(200); foto("z4-deshecho");
            Tema(false); W.Width = 860; W.Height = 560;
            menu.SelectedItem = Catalogo.Paginas[1]; foreach (Opcion o in opciones.Take(3)) o.Marcada = true;
            await Task.Delay(300); foto("z5-claro-pequeno");
            menu.SelectedIndex = 0; await Task.Delay(300); foto("z6-claro-inicio");
            buscar.Text = "raton"; await Task.Delay(300); foto("z7-buscar");
            W.Close();
        };
    }
}
