// Lo que comparten las apps: aspecto claro u oscuro, tamaños en texto y capturas.
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

static class Base
{
    public static readonly CultureInfo Es = CultureInfo.GetCultureInfo("es-ES");
    static bool oscuro;

    public static string Tamano(long bytes)
    {
        if (bytes < 1024 * 1024) return Math.Max(1, bytes / 1024) + " KB";
        double mb = bytes / 1048576.0;
        if (mb < 1024) return mb.ToString(mb < 10 ? "0.0" : "0", Es) + " MB";
        return (mb / 1024).ToString("0.0", Es) + " GB";
    }

    public static string Cuantos(int n, string uno, string varios) { return n == 1 ? "1 " + uno : n.ToString("N0", Es) + " " + varios; }

    static Stream Recurso(string n) { return Assembly.GetExecutingAssembly().GetManifestResourceStream(n); }

    /// Ruta que no existe todavía: si está ocupada, añade (2), (3)...
    public static string Libre(string ruta)
    {
        string r = ruta;
        for (int i = 2; File.Exists(r) || Directory.Exists(r); i++)
            r = Path.Combine(Path.GetDirectoryName(ruta), Path.GetFileNameWithoutExtension(ruta) + " (" + i + ")" + Path.GetExtension(ruta));
        return r;
    }

    public static Window Crear(Application app, string acentoOscuro, string sobreOscuro, string acentoClaro)
    {
        using (Stream s = Recurso("Estilo.xaml")) app.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Load(s));
        object v = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1);
        oscuro = v is int && (int)v == 0;
        Colores(app, oscuro, acentoOscuro, sobreOscuro, acentoClaro);
        Window w;
        using (Stream s = Recurso("Ventana.xaml")) w = (Window)XamlReader.Load(s);
        using (Stream s = Recurso("icono.ico")) w.Icon = BitmapDecoder.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames.OrderBy(f => f.PixelWidth).Last();
        w.SourceInitialized += delegate
        {
            int si = oscuro ? 1 : 0;
            DwmSetWindowAttribute(new WindowInteropHelper(w).Handle, 20, ref si, 4);
        };
        return w;
    }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr v, int atributo, ref int valor, int tamano);

    public static void Colores(Application app, bool oscuro, string acentoOscuro, string sobreOscuro, string acentoClaro)
    {
        string[] n = { "Fondo", "Lateral", "Panel", "Encima", "Borde", "Texto", "Suave", "Aviso", "Error", "Acento", "SobreAcento" };
        string[] c = oscuro
            ? new[] { "#17191C", "#111315", "#23262A", "#1D2023", "#30343A", "#EFF1F3", "#A6ADB6", "#E9B65C", "#FF8A7A", acentoOscuro, sobreOscuro }
            : new[] { "#FBFBFC", "#F0F2F4", "#FFFFFF", "#F1F3F5", "#D9DDE2", "#181B1F", "#565E68", "#8A5300", "#B3261E", acentoClaro, "#FFFFFF" };
        for (int i = 0; i < n.Length; i++)
        {
            SolidColorBrush b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c[i]));
            b.Freeze();
            app.Resources[n[i]] = b;
        }
    }

    public static void Foto(FrameworkElement r, string archivo)
    {
        r.UpdateLayout();
        RenderTargetBitmap b = new RenderTargetBitmap((int)r.ActualWidth, (int)r.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        b.Render(r);
        PngBitmapEncoder p = new PngBitmapEncoder();
        p.Frames.Add(BitmapFrame.Create(b));
        using (FileStream f = File.Create(archivo)) p.Save(f);
    }
}
