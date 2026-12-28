// Conversor de archivos: fotos, vídeos, audio y PDF, y MP3 a partir de un enlace.
// Se compila con compilar.ps1 (usa el compilador de C# que ya trae Windows).
// Para desarrollar: --probar <informe> [archivos...] pasa las pruebas; --captura <carpeta> guarda imágenes.
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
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

[assembly: AssemblyTitle("Conversor de archivos")]
[assembly: AssemblyProduct("Conversor de archivos")]
[assembly: AssemblyVersion("1.0.0.0")]

static class Programa
{
    public const string Nombre = "Conversor de archivos";
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length >= 2 && args[0] == "--probar") return Pruebas.Todas(args[1], args.Skip(2).ToList());
        Application app = new Application();
        app.DispatcherUnhandledException += (s, e) =>
        {
            e.Handled = true;
            MessageBox.Show("Ha ocurrido un error inesperado:\n\n" + e.Exception.Message, Nombre, MessageBoxButton.OK, MessageBoxImage.Error);
        };
        Ventana v = new Ventana(app);
        if (args.Length == 2 && args[0] == "--captura") v.Capturar(args[1]);
        else v.Anadir(args);
        return app.Run(v.W);
    }
}

class Accion
{
    public string Titulo, Que;
    public Clase Clase;
    /// Todos los archivos dan un solo resultado (unir), en vez de uno por archivo.
    public Func<List<string>, Action<double>, CancellationToken, Task<string>> Juntos;
    public Func<string, Action<double>, CancellationToken, Task<string>> Uno;
    public UIElement Extra;
}

class Ventana
{
    public readonly Window W;
    readonly Application app;
    readonly ObservableCollection<Elemento> lista = new ObservableCollection<Elemento>();
    readonly List<Accion> acciones = new List<Accion>();
    Accion elegida;
    CancellationTokenSource corte;
    string resultado;
    int mb = 10;
    readonly TextBox paginas = new TextBox { Text = "1", Margin = new Thickness(0, 8, 0, 0) };

    T E<T>(string n) where T : class { return (T)W.FindName(n); }
    static void Ver(UIElement e, bool si) { e.Visibility = si ? Visibility.Visible : Visibility.Collapsed; }
    bool Ocupado { get { return corte != null; } }

    static Func<string, Action<double>, CancellationToken, Task<string>> Simple(Func<string, string> f) { return (r, a, c) => Task.Run(() => f(r)); }

    public Ventana(Application app)
    {
        this.app = app;
        W = Base.Crear(app, "#7CB8FF", "#08213D", "#0B5CAD");

        WrapPanel tamanos = new WrapPanel { Margin = new Thickness(-4, 6, 0, 0) };
        foreach (int n in new[] { 10, 25, 50, 100 })
        {
            int x = n;
            RadioButton b = new RadioButton { Content = n + " MB", GroupName = "mb", IsChecked = n == 10, Padding = new Thickness(10, 5, 10, 5) };
            b.Checked += delegate { mb = x; };
            tamanos.Children.Add(b);
        }
        System.Windows.Automation.AutomationProperties.SetName(paginas, "Páginas que quieres sacar");

        acciones.Add(new Accion { Clase = Clase.Foto, Titulo = "Fotos a JPG", Que = "El formato que abre cualquier móvil o web.", Uno = Simple(Motor.FotoJpg) });
        acciones.Add(new Accion { Clase = Clase.Foto, Titulo = "Fotos a PNG", Que = "Sin pérdida y con transparencias.", Uno = Simple(Motor.FotoPng) });
        acciones.Add(new Accion { Clase = Clase.Foto, Titulo = "Fotos más ligeras", Que = "Las pasa a JPG y las reduce para enviarlas.", Uno = Simple(Motor.FotoReducir) });
        acciones.Add(new Accion { Clase = Clase.Foto, Titulo = "Fotos a un PDF", Que = "Todas juntas, una por página y en este orden.", Juntos = (r, a, c) => Task.Run(() => Motor.FotosPdf(r, a, c)) });
        acciones.Add(new Accion { Clase = Clase.Video, Titulo = "Vídeo a MP3", Que = "Guarda solo el sonido.", Uno = (r, a, c) => Motor.Audio(r, false, null, a, c) });
        acciones.Add(new Accion { Clase = Clase.Video, Titulo = "Vídeo a MP4", Que = "Para que se vea en cualquier sitio.", Uno = Motor.VideoMp4 });
        acciones.Add(new Accion { Clase = Clase.Video, Titulo = "Vídeo que no pase de…", Que = "Baja la calidad lo justo para poder enviarlo.", Uno = (r, a, c) => Motor.VideoPeso(r, mb, a, c), Extra = tamanos });
        acciones.Add(new Accion { Clase = Clase.Audio, Titulo = "Audio a MP3", Que = "Pesa poco y suena en todas partes.", Uno = (r, a, c) => Motor.Audio(r, false, null, a, c) });
        acciones.Add(new Accion { Clase = Clase.Audio, Titulo = "Audio a WAV", Que = "Sin comprimir, para editarlo.", Uno = (r, a, c) => Motor.Audio(r, true, null, a, c) });
        acciones.Add(new Accion { Clase = Clase.Pdf, Titulo = "Unir los PDF", Que = "Uno solo, en el orden de la lista.", Juntos = (r, a, c) => Task.Run(() => Motor.PdfUnir(r)) });
        acciones.Add(new Accion { Clase = Clase.Pdf, Titulo = "Sacar páginas de un PDF", Que = "Escribe cuáles, por ejemplo: 1-3, 5", Uno = (r, a, c) => { string t = paginas.Text; return Task.Run(() => Motor.PdfPaginas(r, t)); }, Extra = paginas });
        acciones.Add(new Accion { Clase = Clase.Pdf, Titulo = "PDF a fotos", Que = "Una imagen JPG por cada página.", Uno = Motor.PdfFotos });

        E<ItemsControl>("Lista").ItemsSource = lista;
        E<Button>("Anadir").Click += delegate
        {
            Microsoft.Win32.OpenFileDialog d = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Filter = Elemento.Filtro, Title = "Añadir archivos" };
            if (d.ShowDialog(W) == true) Anadir(d.FileNames);
        };
        E<Button>("Vaciar").Click += delegate { lista.Clear(); Decir(""); Refrescar(); };
        E<Button>("Hacer").Click += delegate { Convertir(); };
        E<Button>("Parar").Click += delegate { if (corte != null) { corte.Cancel(); E<Button>("Parar").IsEnabled = false; } };
        E<Button>("Ver").Click += delegate { if (File.Exists(resultado) || Directory.Exists(resultado)) Process.Start("explorer.exe", "/select,\"" + resultado + "\""); };
        E<Button>("Bajar").Click += delegate { DeEnlace(); };
        TextBox url = E<TextBox>("Url");
        url.TextChanged += delegate { Ver(E<UIElement>("Pista"), url.Text == ""); };
        url.KeyDown += (s, e) => { if (e.Key == Key.Enter && !Ocupado) DeEnlace(); };
        E<ItemsControl>("Lista").AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((s, e) =>
        {
            Button b = e.OriginalSource as Button;
            if (b == null || Ocupado) return;
            Elemento x = (Elemento)b.DataContext;
            int i = lista.IndexOf(x);
            if ((string)b.Tag == "quitar") lista.RemoveAt(i);
            if ((string)b.Tag == "subir" && i > 0) lista.Move(i, i - 1);
            if ((string)b.Tag == "bajar" && i < lista.Count - 1) lista.Move(i, i + 1);
            Refrescar();
        }));
        W.Drop += (s, e) => { string[] f = e.Data.GetData(DataFormats.FileDrop) as string[]; if (f != null && !Ocupado) Anadir(f); };
        W.Closing += (s, e) => { if (Ocupado) { e.Cancel = true; Decir("Hay una conversión en marcha. Pulsa Parar antes de cerrar."); } };
        Refrescar();
    }

    void Decir(string t) { E<TextBlock>("Estado").Text = t; }

    public void Anadir(IEnumerable<string> rutas)
    {
        int no = 0;
        foreach (string r in rutas.SelectMany(x => Directory.Exists(x) ? Directory.GetFiles(x).OrderBy(f => f) : (IEnumerable<string>)new[] { x }))
        {
            Clase c = Elemento.DeRuta(r);
            if (c == Clase.Otro || !File.Exists(r)) { no++; continue; }
            if (lista.Any(x => x.Ruta.Equals(r, StringComparison.OrdinalIgnoreCase))) continue;
            Elemento e = new Elemento { Ruta = Path.GetFullPath(r), Clase = c };
            e.Poner(Base.Tamano(new FileInfo(r).Length), "");
            lista.Add(e);
        }
        Decir(no == 0 ? "" : no == 1 ? "1 archivo no se ha añadido porque no sé convertirlo." : no + " archivos no se han añadido porque no sé convertirlos.");
        Refrescar();
    }

    void Refrescar()
    {
        List<Accion> l = acciones.Where(a => lista.Any(e => e.Clase == a.Clase)).ToList();
        StackPanel p = E<StackPanel>("Acciones");
        if (!l.Contains(elegida)) elegida = l.FirstOrDefault();
        foreach (RadioButton b in p.Children.OfType<RadioButton>()) b.Content = null;
        foreach (Accion a in acciones) if (a.Extra != null && System.Windows.Media.VisualTreeHelper.GetParent(a.Extra) is Panel) ((Panel)System.Windows.Media.VisualTreeHelper.GetParent(a.Extra)).Children.Remove(a.Extra);
        p.Children.Clear();
        foreach (Accion a in l)
        {
            Accion x = a;
            StackPanel s = new StackPanel();
            s.Children.Add(new TextBlock { Text = a.Titulo, FontWeight = FontWeights.SemiBold });
            s.Children.Add(new TextBlock { Text = a.Que, Style = (Style)app.FindResource("Gris"), FontSize = 13, Margin = new Thickness(0, 2, 0, 0) });
            if (a.Extra != null) { s.Children.Add(a.Extra); Ver(a.Extra, a == elegida); }
            RadioButton b = new RadioButton { Content = s, GroupName = "accion", IsChecked = a == elegida, Margin = new Thickness(0, 0, 0, 4), HorizontalContentAlignment = HorizontalAlignment.Stretch };
            System.Windows.Automation.AutomationProperties.SetName(b, a.Titulo);
            b.Checked += delegate { elegida = x; foreach (Accion o in acciones) if (o.Extra != null) Ver(o.Extra, o == x); Botones(); };
            p.Children.Add(b);
        }
        Ver(E<UIElement>("SinAcciones"), l.Count == 0);
        Ver(E<UIElement>("Hueco"), lista.Count == 0);
        Ver(E<UIElement>("Vaciar"), lista.Count > 0);
        Botones();
    }

    void Botones()
    {
        int n = elegida == null ? 0 : lista.Count(e => e.Clase == elegida.Clase);
        Button h = E<Button>("Hacer");
        h.Content = n > 1 && elegida.Juntos == null ? "Convertir " + n + " archivos" : elegida != null && elegida.Titulo.StartsWith("Unir") ? "Unir" : "Convertir";
        h.IsEnabled = n > 0;
        Ver(h, !Ocupado); Ver(E<UIElement>("Parar"), Ocupado); Ver(E<UIElement>("Barra"), Ocupado);
        Ver(E<UIElement>("Ver"), !Ocupado && resultado != null);
        E<UIElement>("Bajar").IsEnabled = E<UIElement>("Url").IsEnabled = E<UIElement>("Anadir").IsEnabled = E<UIElement>("Vaciar").IsEnabled = E<UIElement>("Acciones").IsEnabled = !Ocupado;
        if (!Ocupado && resultado == null && lista.Count > 0 && E<TextBlock>("Estado").Text == "") Decir("Se guarda junto al original, que no se modifica.");
    }

    void Empezar() { corte = new CancellationTokenSource(); resultado = null; E<Button>("Parar").IsEnabled = true; E<ProgressBar>("Barra").Value = 0; Botones(); }
    void Acabar(string t) { Motor.Soltar(); corte.Dispose(); corte = null; Decir(t); Botones(); }

    Action<double> Avance(Func<double, double> f)
    {
        IProgress<double> p = new Progress<double>(v => E<ProgressBar>("Barra").Value = f(v));
        return p.Report;
    }

    static string Peso(string r) { return Directory.Exists(r) ? Base.Cuantos(Directory.GetFiles(r).Length, "imagen", "imágenes") : Base.Tamano(new FileInfo(r).Length); }

    async void Convertir() { await ConvertirYa(); }

    async Task ConvertirYa()
    {
        if (Ocupado || elegida == null) return;
        Accion a = elegida;
        List<Elemento> l = lista.Where(e => e.Clase == a.Clase).ToList();
        if (l.Count == 0) return;
        Empezar();
        CancellationToken c = corte.Token;
        if (a.Juntos != null)
        {
            Decir("Trabajando…");
            string fin;
            try { resultado = await a.Juntos(l.Select(e => e.Ruta).ToList(), Avance(v => v), c); fin = "Listo: " + Path.GetFileName(resultado) + " (" + Peso(resultado) + ")"; }
            catch (OperationCanceledException) { fin = "Parado."; }
            catch (Exception e) { fin = e.Message; }
            Acabar(fin);
            return;
        }
        int bien = 0, igual = 0, mal = 0;
        for (int i = 0; i < l.Count && !c.IsCancellationRequested; i++)
        {
            int k = i;
            string antes = Base.Tamano(new FileInfo(l[i].Ruta).Exists ? new FileInfo(l[i].Ruta).Length : 0);
            Decir(l.Count == 1 ? "Convirtiendo…" : "Convirtiendo " + (i + 1) + " de " + l.Count + "…");
            l[i].Poner("Convirtiendo…", "");
            try
            {
                string s = await a.Uno(l[i].Ruta, Avance(v => (k + v) / l.Count), c);
                resultado = s; bien++;
                l[i].Poner("Listo: " + Path.GetFileName(s) + "  ·  de " + antes + " a " + Peso(s), "bien");
            }
            catch (SinCambiosException e) { igual++; l[i].Poner(e.Message + "  ·  " + antes, ""); }
            catch (OperationCanceledException) { l[i].Poner("Parado  ·  " + antes, ""); }
            catch (Exception e) { mal++; l[i].Poner(e.Message, "mal"); }
        }
        List<string> t = new List<string>();
        if (bien > 0) t.Add(bien == 1 ? "1 convertido" : bien + " convertidos");
        if (igual > 0) t.Add(igual + " sin cambios porque no hacía falta");
        if (mal > 0) t.Add(mal == 1 ? "1 con error" : mal + " con errores");
        if (c.IsCancellationRequested) t.Add("parado antes de terminar");
        string x = string.Join(", ", t);
        Acabar(char.ToUpper(x[0]) + x.Substring(1) + ".");
    }

    [DllImport("shell32.dll")]
    static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint op, IntPtr token, out IntPtr ruta);
    static string Descargas()
    {
        IntPtr p;
        if (SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, IntPtr.Zero, out p) == 0)
            try { return Marshal.PtrToStringUni(p); } finally { Marshal.FreeCoTaskMem(p); }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    }

    string destino = Descargas();

    async void DeEnlace() { await DeEnlaceYa(); }

    async Task DeEnlaceYa()
    {
        if (Ocupado) return;
        string u = Enlace.Validar(E<TextBox>("Url").Text);
        if (u == null) { Decir("Pega un enlace completo, de los que empiezan por https://"); return; }
        if (!Enlace.Listo && MessageBox.Show(W, "Para usar enlaces hace falta yt-dlp, un programa gratuito y de código abierto.\n\n¿Lo descargo de su página oficial en GitHub? Ocupa unos 25 MB y solo se hace una vez.", Programa.Nombre, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        Empezar();
        string fin;
        try
        {
            if (!Enlace.Listo) { Decir("Descargando yt-dlp…"); await Enlace.Instalar(Avance(v => v), corte.Token); }
            Decir("Buscando el vídeo…");
            IProgress<Tuple<string, double>> p = new Progress<Tuple<string, double>>(v => { if (!Ocupado) return; Decir(v.Item1); E<ProgressBar>("Barra").Value = v.Item2; });
            resultado = await Enlace.Mp3(u, destino, (t, v) => p.Report(Tuple.Create(t, v)), corte.Token);
            fin = "Listo: " + Path.GetFileName(resultado) + " (" + Peso(resultado) + ")";
            E<TextBox>("Url").Text = "";
        }
        catch (OperationCanceledException) { fin = "Parado."; }
        catch (Exception e) { fin = e.Message; }
        Acabar(fin);
    }

    public void Capturar(string d)
    {
        W.WindowStartupLocation = WindowStartupLocation.Manual;
        W.Left = -6000; W.Top = 0; W.ShowActivated = false; W.ShowInTaskbar = false;
        Action<string> foto = n => Base.Foto(E<FrameworkElement>("Raiz"), Path.Combine(d, n + ".png"));
        W.Loaded += async delegate
        {
            await Task.Delay(400); foto("1-vacio");
            string ej = Path.Combine(d, "ejemplos");
            Anadir(Directory.GetFiles(ej, "*.jpg").Concat(Directory.GetFiles(ej, "*.png")).ToArray());
            elegida = acciones[2]; Refrescar(); await Task.Delay(300); foto("2-fotos");
            await ConvertirYa(); await Task.Delay(300); foto("3-hecho");
            lista.Clear(); resultado = null; Decir(""); Anadir(Directory.GetFiles(ej, "*.mp4")); elegida = acciones[6]; Refrescar(); await Task.Delay(300); foto("4-video");
            Task t = ConvertirYa(); await Task.Delay(1500); foto("5-en-marcha"); await t; await Task.Delay(200); foto("6-video-hecho");
            Base.Colores(app, false, "#7CB8FF", "#08213D", "#0B5CAD"); W.Width = 800; W.Height = 560;
            lista.Clear(); resultado = null; Decir(""); Anadir(Directory.GetFiles(ej, "*.pdf")); elegida = acciones[10]; Refrescar(); await Task.Delay(300); foto("7-claro-pdf");
            destino = Path.Combine(d, "enlace"); Directory.CreateDirectory(destino);
            E<TextBox>("Url").Text = "https://www.youtube.com/watch?v=aqz-KE-bpKQ";
            t = DeEnlaceYa(); await Task.Delay(3000); corte.Cancel(); await t; await Task.Delay(200); foto("8-enlace-parado");
            t = DeEnlaceYa(); for (int i = 0; i < 60 && E<ProgressBar>("Barra").Value < .3; i++) await Task.Delay(100); foto("9-enlace"); await t; await Task.Delay(200); foto("10-enlace-hecho");
            W.Close();
        };
    }
}
