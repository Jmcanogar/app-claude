// Organizador de descargas: ordena una carpeta por tipos, quita repetidos y permite deshacer.
// Se compila con compilar.ps1 (usa el compilador de C# que ya trae Windows).
// Para desarrollar: --probar <archivo> pasa las pruebas; --captura <carpeta> guarda imágenes con archivos de ejemplo.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

[assembly: AssemblyTitle("Organizador de descargas")]
[assembly: AssemblyProduct("Organizador de descargas")]
[assembly: AssemblyVersion("1.0.0.0")]

static class Programa
{
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--probar") return Pruebas.Todas(args[1]);
        Application app = new Application();
        app.DispatcherUnhandledException += (s, e) =>
        {
            e.Handled = true;
            MessageBox.Show("Ha ocurrido un error inesperado:\n\n" + e.Exception.Message, "Organizador de descargas", MessageBoxButton.OK, MessageBoxImage.Error);
        };
        bool captura = args.Length == 2 && args[0] == "--captura";
        Ventana v = new Ventana(app, captura ? Pruebas.Ejemplo(args[1]) : Motor.Descargas());
        if (captura) v.Capturar(args[1]);
        return app.Run(v.W);
    }
}

class Ventana
{
    public readonly Window W;
    readonly Application app;
    string carpeta, vista = "ordenar", ultimo;
    List<Grupo> grupos = new List<Grupo>();
    bool ocupado;
    int turno;

    T E<T>(string n) where T : class { return (T)W.FindName(n); }
    static void Ver(UIElement e, bool si) { e.Visibility = si ? Visibility.Visible : Visibility.Collapsed; }

    public Ventana(Application app, string inicial)
    {
        this.app = app;
        W = Base.Crear(app, "#FF9F6E", "#35140A", "#AD4316");
        carpeta = inicial;
        E<Button>("Cambiar").Click += delegate
        {
            using (System.Windows.Forms.FolderBrowserDialog d = new System.Windows.Forms.FolderBrowserDialog { Description = "Elige la carpeta que quieres ordenar", SelectedPath = carpeta, ShowNewFolderButton = false })
                if (d.ShowDialog() == System.Windows.Forms.DialogResult.OK) Poner(d.SelectedPath);
        };
        E<Button>("Abrir").Click += delegate { if (Directory.Exists(carpeta)) Process.Start("explorer.exe", "\"" + carpeta + "\""); };
        E<Button>("Hacer").Click += delegate { Hacer(); };
        E<Button>("Vuelta").Click += delegate { Lote l = Historial.Leer().FirstOrDefault(x => x.Id == ultimo); if (l != null) Deshacer(l); };
        foreach (RadioButton r in E<Panel>("Pestanas").Children) { RadioButton x = r; r.Checked += delegate { vista = (string)x.Tag; ultimo = null; Cargar(null); }; }
        E<ItemsControl>("Lista").AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((s, e) =>
        {
            Button b = e.OriginalSource as Button;
            if (b == null) return;
            if ((string)b.Tag == "ver") { Grupo g = (Grupo)b.DataContext; g.Abierto = !g.Abierto; }
            if ((string)b.Tag == "deshacer") Deshacer((Lote)b.DataContext);
        }));
        W.Drop += (s, e) =>
        {
            string[] f = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (f != null && f.Length > 0 && !ocupado) Poner(Directory.Exists(f[0]) ? f[0] : Path.GetDirectoryName(f[0]));
        };
        W.Closing += (s, e) => { if (ocupado) { e.Cancel = true; Decir("Espera a que termine; son unos segundos."); } };
        W.Loaded += delegate { Cargar(null); };
    }

    void Decir(string t) { E<TextBlock>("Estado").Text = t; }

    void Poner(string c)
    {
        string pega = Motor.Pega(c);
        if (pega != null) { MessageBox.Show(W, pega, "Organizador de descargas"); return; }
        carpeta = c; ultimo = null;
        Cargar(null);
    }

    async void Cargar(string mensaje) { await CargarYa(mensaje); }

    async Task CargarYa(string mensaje)
    {
        int mio = ++turno;
        E<TextBlock>("Nombre").Text = Path.GetFileName(carpeta.TrimEnd('\\'));
        E<TextBlock>("Ruta").Text = carpeta;
        ItemsControl lista = E<ItemsControl>("Lista");
        lista.ItemsSource = null;
        grupos = new List<Grupo>();
        E<TextBlock>("Explica").Text = "";
        Botones();
        Ver(E<UIElement>("Vuelta"), false);

        if (vista == "historial")
        {
            List<Lote> lotes = Historial.Leer();
            E<TextBlock>("Explica").Text = lotes.Count == 0 ? "Cuando ordenes una carpeta, aparecerá aquí para que puedas dejarla como estaba."
                : "Devuelve los archivos al sitio donde estaban. Lo que enviaste a la papelera se recupera desde la papelera de Windows.";
            lista.ItemTemplate = (DataTemplate)W.Resources["FilaLote"];
            lista.ItemsSource = lotes;
            Decir(mensaje ?? "");
            return;
        }

        string v = vista, c = carpeta;
        int sinTipo = 0;
        Decir("Mirando la carpeta…");
        Progress<string> avance = new Progress<string>(t => { if (mio == turno) Decir(t); });
        List<Grupo> l;
        try
        {
            l = await Task.Run(() => v == "ordenar" ? Motor.Clasificar(c, out sinTipo) : v == "repetidos" ? Motor.Repetidos(c, t => ((IProgress<string>)avance).Report(t)) : Motor.Grandes(c));
        }
        catch (Exception e)
        {
            if (mio == turno) { E<TextBlock>("Explica").Text = "No se ha podido leer la carpeta. " + e.Message; Decir(""); }
            return;
        }
        if (mio != turno) return;
        grupos = l;
        foreach (Grupo g in l) g.AlCambiar = delegate { Botones(); Decir(Resumen()); Ver(E<UIElement>("Vuelta"), false); };
        lista.ItemTemplate = (DataTemplate)W.Resources["FilaGrupo"];
        lista.ItemsSource = l;
        string queda = sinTipo == 0 ? "" : " " + (sinTipo == 1 ? "Otro archivo se queda" : "Otros " + sinTipo + " archivos se quedan") + " donde está" + (sinTipo == 1 ? "" : "n") + " porque no " + (sinTipo == 1 ? "es" : "son") + " de ningún tipo conocido.";
        E<TextBlock>("Explica").Text =
            v == "ordenar" ? (l.Count == 0 ? "No hay nada suelto que ordenar." : "Cada grupo irá a una carpeta con su nombre. Tus carpetas no se tocan.") + queda
            : v == "repetidos" ? (l.Count == 0 ? "No hay archivos repetidos." : "Son idénticos por dentro, aunque se llamen distinto. Siempre se queda uno.")
            : l.Count == 0 ? "No hay archivos de más de 50 MB." : "Marca los que ya no necesites. Los instaladores suelen sobrar cuando el programa ya está instalado.";
        E<ScrollViewer>("Desplazar").ScrollToTop();
        Botones();
        Decir(mensaje ?? Resumen());
        Ver(E<UIElement>("Vuelta"), mensaje != null && ultimo != null);
    }

    List<Archivo> Marcados() { return grupos.SelectMany(g => g.Archivos).Where(a => a.Marcado).ToList(); }

    string Resumen()
    {
        List<Archivo> l = Marcados();
        if (grupos.Count == 0) return "";
        if (l.Count == 0) return "No hay nada marcado.";
        return Base.Tamano(l.Sum(a => a.Bytes)) + (vista == "ordenar" ? " en total. Se puede deshacer." : " irán a la papelera. El espacio se libera al vaciarla.");
    }

    void Botones()
    {
        int n = Marcados().Count;
        Button b = E<Button>("Hacer");
        Ver(b, grupos.Count > 0);
        b.IsEnabled = n > 0 && !ocupado;
        b.Content = vista == "ordenar" ? "Ordenar " + Base.Cuantos(n, "archivo", "archivos") : "Enviar " + n.ToString("N0", Base.Es) + " a la papelera";
        E<UIElement>("Pestanas").IsEnabled = E<UIElement>("Cambiar").IsEnabled = E<UIElement>("Lista").IsEnabled = !ocupado;
    }

    static string Fallos(List<string> f)
    {
        if (f.Count == 0) return "";
        return " No se " + (f.Count == 1 ? "ha podido con 1, quizá porque está abierto: " : "ha podido con " + f.Count + ", quizá porque están abiertos: ")
            + string.Join(", ", f.Take(3)) + (f.Count > 3 ? "…" : ".");
    }

    async void Hacer() { await HacerYa(); }

    async Task HacerYa()
    {
        if (ocupado || Marcados().Count == 0) return;
        ocupado = true; Botones();
        bool ordenar = vista == "ordenar";
        Decir(ordenar ? "Ordenando…" : "Enviando a la papelera…");
        List<Grupo> l = grupos;
        List<string> fallos = new List<string>();
        int n = 0; long bytes = 0;
        string mensaje;
        try
        {
            await Task.Run(() => { if (ordenar) ultimo = Motor.Mover(l, out n, out fallos); else bytes = Motor.Tirar(l, out n, out fallos); });
            mensaje = ordenar ? (n == 1 ? "1 archivo ordenado." : Base.Cuantos(n, "", "archivos ordenados.")) : Base.Tamano(bytes) + " en la papelera (" + Base.Cuantos(n, "archivo", "archivos") + ").";
            if (n == 0) mensaje = "No se ha cambiado nada.";
            mensaje += Fallos(fallos);
        }
        catch (Exception e) { mensaje = "Se ha parado por un error: " + e.Message; }
        ocupado = false;
        await CargarYa(mensaje);
    }

    async void Deshacer(Lote lote)
    {
        if (ocupado) return;
        ocupado = true; Botones();
        Decir("Devolviendo los archivos a su sitio…");
        string mensaje;
        try
        {
            List<string> fallos = null;
            int n = await Task.Run(() => Motor.Deshacer(lote, out fallos));
            mensaje = (n == 1 ? "1 archivo ha vuelto a su sitio." : n + " archivos han vuelto a su sitio.") + Fallos(fallos);
        }
        catch (Exception e) { mensaje = "Se ha parado por un error: " + e.Message; }
        ocupado = false; ultimo = null;
        Cargar(mensaje);
    }

    public void Capturar(string destino)
    {
        W.WindowStartupLocation = WindowStartupLocation.Manual;
        W.Left = -6000; W.Top = 0; W.ShowActivated = false; W.ShowInTaskbar = false;
        Action<string> foto = n => Base.Foto(E<FrameworkElement>("Raiz"), Path.Combine(destino, n + ".png"));
        Action<int> ir = i => ((RadioButton)E<Panel>("Pestanas").Children[i]).IsChecked = true;
        W.Loaded += async delegate
        {
            await Task.Delay(900); grupos[0].Abierto = true; grupos[0].Archivos[1].Marcado = false; await Task.Delay(200); foto("1-ordenar");
            await HacerYa(); await Task.Delay(300); foto("2-ordenado");
            ir(1); await Task.Delay(900); foto("3-repetidos");
            ir(2); await Task.Delay(500); foto("4-grandes");
            ir(3); await Task.Delay(300); foto("5-deshacer");
            Deshacer(Historial.Leer()[0]); await Task.Delay(600);
            Base.Colores(app, false, "#FF9F6E", "#35140A", "#AD4316"); W.Width = 700; W.Height = 500;
            ir(0); await Task.Delay(700); foto("6-claro");
            Directory.Delete(carpeta, true); File.Delete(Historial.Archivo);
            W.Close();
        };
    }
}
