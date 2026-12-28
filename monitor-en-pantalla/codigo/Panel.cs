// El panel que se ve sobre los juegos, y los ajustes que lo definen.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Xml.Linq;

class Ajustes
{
    public static string Archivo = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Monitor en pantalla", "ajustes.xml");
    public List<string> Orden = Tipo.Todos.Select(t => t.Id).ToList();
    public HashSet<string> Puestos = new HashSet<string> { "gpu", "gputemp", "cpu", "ram", "ping" };
    // Cada ajuste es la posición de la opción elegida.
    public int Esquina = 1, Tamano = 1, Forma = 0, Fondo = 1, Color = 0, Cuando = 0, Pantalla = 0, Borde = 1, Letra = 0, Nombres = 0, Avisos = 0, Ritmo = 1;
    /// Teclas de cada atajo: modificadores * 256 + tecla. 0 es sin atajo.
    public int TeclaPanel = 6 * 256 + 0x79, TeclaEsquina = 6 * 256 + 0x7A;

    /// Los juegos que se han quitado o añadido; los demás los encuentra la app cada vez.
    public List<Juego> Guardados = new List<Juego>();

    /// Junta lo encontrado con lo que eligió el usuario.
    public List<Juego> Mezclar(List<Juego> encontrados)
    {
        List<Juego> l = encontrados.ToList();
        foreach (Juego g in Guardados)
        {
            Juego j = l.FirstOrDefault(x => x.Clave == g.Clave);
            if (j != null) j.Puesto = g.Puesto; else if (g.AMano) l.Add(g);
        }
        return l.OrderBy(j => j.Nombre, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public IEnumerable<Tipo> Visibles { get { return Orden.Where(Puestos.Contains).Select(i => Tipo.Todos.First(t => t.Id == i)); } }

    public static Ajustes Cargar()
    {
        Ajustes a = new Ajustes();
        try
        {
            if (!File.Exists(Archivo)) return a;
            XElement x = XElement.Load(Archivo);
            Func<string, int, int, int> n = (k, max, def) => { int v; return int.TryParse((string)x.Attribute(k), out v) && v >= 0 && v < max ? v : def; };
            a.Esquina = n("esquina", 6, a.Esquina); a.Tamano = n("tamano", 4, a.Tamano); a.Forma = n("forma", 2, 0); a.Fondo = n("fondo", 4, 1); a.Color = n("color", 8, 0); a.Cuando = n("cuando", 3, 0);
            a.Pantalla = n("pantalla", 2, 0); a.Borde = n("borde", 3, 1); a.Letra = n("letra", 3, 0); a.Nombres = n("nombres", 3, 0); a.Avisos = n("avisos", 2, 0); a.Ritmo = n("ritmo", 3, 1);
            a.TeclaPanel = n("teclapanel", 16 * 256, a.TeclaPanel); a.TeclaEsquina = n("teclaesquina", 16 * 256, a.TeclaEsquina);
            List<string> ids = x.Elements("dato").Select(e => (string)e.Attribute("id")).Where(i => Tipo.Todos.Any(t => t.Id == i)).Distinct().ToList();
            a.Orden = ids.Concat(a.Orden.Where(i => !ids.Contains(i))).ToList();
            a.Guardados = x.Elements("juego").Where(e => ((string)e.Attribute("clave") ?? "").Length > 3).Select(e => new Juego { Clave = (string)e.Attribute("clave"), Nombre = (string)e.Attribute("nombre") ?? "", Origen = "Añadido por ti", Puesto = (string)e.Attribute("puesto") != "no", AMano = (string)e.Attribute("amano") == "si" }).ToList();
            a.Puestos = new HashSet<string>(x.Elements("dato").Where(e => (string)e.Attribute("puesto") == "si").Select(e => (string)e.Attribute("id")));
        }
        catch (System.Xml.XmlException) { }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return a;
    }

    public void Guardar()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Archivo));
        new XElement("ajustes", new XAttribute("esquina", Esquina), new XAttribute("tamano", Tamano), new XAttribute("forma", Forma), new XAttribute("fondo", Fondo), new XAttribute("color", Color), new XAttribute("cuando", Cuando),
            new XAttribute("pantalla", Pantalla), new XAttribute("borde", Borde), new XAttribute("letra", Letra), new XAttribute("nombres", Nombres), new XAttribute("avisos", Avisos), new XAttribute("ritmo", Ritmo),
            new XAttribute("teclapanel", TeclaPanel), new XAttribute("teclaesquina", TeclaEsquina),
            Orden.Select(i => new XElement("dato", new XAttribute("id", i), new XAttribute("puesto", Puestos.Contains(i) ? "si" : "no"))),
            Guardados.Select(j => new XElement("juego", new XAttribute("clave", j.Clave), new XAttribute("nombre", j.Nombre), new XAttribute("puesto", j.Puesto ? "si" : "no"), new XAttribute("amano", j.AMano ? "si" : "no")))).Save(Archivo);
    }
}

/// El dibujo del panel. Lo usan la ventana de verdad y la muestra de los ajustes.
class Vista : Border
{
    static readonly string[] Colores = { "#FFFFFF", "#7CF08A", "#7CC4FF", "#FFB86B", "#FFE66D", "#FF9BD2", "#C9A7FF", "#6FF0E6" };
    static readonly double[] Letra = { 11, 14, 18, 24 };
    readonly Dictionary<string, TextBlock> valores = new Dictionary<string, TextBlock>();
    Brush normal;
    bool avisos;

    static Brush B(string c) { SolidColorBrush b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c)); b.Freeze(); return b; }
    static readonly Brush Alto = B("#FFC857"), Mucho = B("#FF7B6B");

    public Vista() { CornerRadius = new CornerRadius(6); SnapsToDevicePixels = true; IsHitTestVisible = false; }

    public void Montar(Ajustes a, IEnumerable<Tipo> tipos)
    {
        double t = Letra[a.Tamano];
        bool linea = a.Forma == 1;
        avisos = a.Avisos == 0;
        normal = B(Colores[a.Color]);
        valores.Clear();
        Background = B(new[] { "#00000000", "#A00B0D10", "#D00B0D10", "#FF0B0D10" }[a.Fondo]);
        Padding = new Thickness(t * .75, t * .45, t * .75, t * .45);
        TextElement.SetFontFamily(this, new FontFamily(a.Letra == 2 ? "Cascadia Mono, Consolas" : "Segoe UI Variable Text, Segoe UI"));
        FontWeight grosor = a.Letra == 1 ? FontWeights.Bold : FontWeights.SemiBold;
        TextElement.SetFontWeight(this, a.Letra == 1 ? FontWeights.SemiBold : FontWeights.Normal);
        TextElement.SetFontSize(this, t);
        // Sin fondo, una sombra mantiene legibles las letras sobre escenas claras.
        Effect = a.Fondo == 0 ? new DropShadowEffect { ShadowDepth = 0, BlurRadius = 4, Color = System.Windows.Media.Colors.Black, Opacity = 1 } : null;
        Grid g = new Grid();
        int i = 0;
        foreach (Tipo x in tipos)
        {
            TextBlock n = new TextBlock { Text = a.Nombres == 1 ? x.Nombre : x.Corto, Foreground = B("#D0D5DB"), Margin = new Thickness(linea && i > 0 ? t * 1.2 : 0, 0, a.Nombres == 2 ? 0 : t * (linea ? .45 : 1.1), 0) };
            if (a.Nombres == 2) n.Text = "";
            TextBlock v = new TextBlock { Text = "–", Foreground = normal, FontWeight = grosor, TextAlignment = TextAlignment.Right };
            // Hueco para el valor más ancho: así el panel no cambia de tamaño cada segundo.
            TextBlock hueco = new TextBlock { Text = x.Ancho, FontWeight = grosor, Visibility = Visibility.Hidden };
            foreach (TextBlock b in new[] { v, hueco }) b.SetValue(Typography.NumeralAlignmentProperty, FontNumeralAlignment.Tabular);
            Grid c = new Grid(); c.Children.Add(hueco); c.Children.Add(v);
            if (linea) { g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); Grid.SetColumn(n, i * 2); Grid.SetColumn(c, i * 2 + 1); }
            else
            {
                if (i == 0) { g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); }
                g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); Grid.SetRow(n, i); Grid.SetRow(c, i); Grid.SetColumn(c, 1);
            }
            g.Children.Add(n); g.Children.Add(c);
            valores[x.Id] = v;
            i++;
        }
        Child = g;
        Visibility = i == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    public void Poner(Dictionary<string, Dato> d)
    {
        foreach (KeyValuePair<string, TextBlock> kv in valores)
        {
            Dato x;
            bool hay = d.TryGetValue(kv.Key, out x);
            kv.Value.Text = hay ? x.Texto : "–";
            kv.Value.Foreground = !hay || !avisos || x.Nivel == 0 ? normal : x.Nivel == 1 ? Alto : Mucho;
        }
    }
}

/// Ventana transparente, siempre encima, que deja pasar los clics y nunca quita el foco al juego.
class Encima : Window
{
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr Estilo(IntPtr v, int i);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr Estilo(IntPtr v, int i, IntPtr x);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr v, IntPtr tras, int x, int y, int an, int al, int f);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr v, out Delante.Rect r);
    public readonly Vista Vista = new Vista();
    public IntPtr Asa;

    public Encima()
    {
        Title = "Panel"; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; AllowsTransparency = true; Background = Brushes.Transparent;
        Topmost = true; ShowInTaskbar = false; ShowActivated = false; Focusable = false; SizeToContent = SizeToContent.WidthAndHeight; Left = -9000; Top = -9000;
        Content = Vista;
        SourceInitialized += delegate
        {
            Asa = new WindowInteropHelper(this).Handle;
            Estilo(Asa, -20, new IntPtr(Estilo(Asa, -20).ToInt64() | 0x20 | 0x80 | 0x08000000));   // deja pasar los clics, fuera de Alt+Tab, sin foco
        };
    }

    public void Colocar(Delante.Rect z, int esquina, int borde)
    {
        Delante.Rect r;
        if (Asa == IntPtr.Zero || !GetWindowRect(Asa, out r)) return;
        int m = borde == 0 ? 0 : Math.Max(8, (z.Y2 - z.Y) / 90) * (borde == 2 ? 4 : 1), an = r.X2 - r.X, al = r.Y2 - r.Y;
        SetWindowPos(Asa, new IntPtr(-1), esquina > 3 ? (z.X + z.X2 - an) / 2 : esquina % 2 == 0 ? z.X + m : z.X2 - an - m, esquina < 2 || esquina == 4 ? z.Y + m : z.Y2 - al - m, 0, 0, 0x1 | 0x10 | 0x200);
    }
}
