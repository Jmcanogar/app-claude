// Pruebas: no cambian nada del PC. El panel de prueba se ve un instante en la pantalla.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

static class Pruebas
{
    static readonly StringBuilder informe = new StringBuilder();
    static int fallos;
    static void Comprobar(bool bien, string que) { if (!bien) fallos++; informe.AppendLine((bien ? "bien   " : "FALLO  ") + que); }

    [StructLayout(LayoutKind.Sequential)] struct Punto { public int X, Y; }
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Punto p);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr v, out Delante.Rect r);

    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr v, uint q);
    static bool Encimada(IntPtr a, IntPtr b) { for (IntPtr v = GetWindow(b, 3); v != IntPtr.Zero; v = GetWindow(v, 3)) if (v == a) return true; return false; }

    static void Esperar(int ms)
    {
        DispatcherFrame f = new DispatcherFrame();
        DispatcherTimer t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        t.Tick += delegate { t.Stop(); f.Continue = false; };
        t.Start(); Dispatcher.PushFrame(f);
    }

    static int Fin(string archivo) { informe.AppendLine(fallos == 0 ? "TODO BIEN" : fallos + " FALLOS"); File.WriteAllText(archivo, informe.ToString(), Encoding.UTF8); return fallos == 0 ? 0 : 1; }

    public static int Todas(string archivo)
    {
        string c = Path.Combine(Path.GetTempPath(), "MonitorPrueba-" + Guid.NewGuid().ToString("N"));
        try
        {
            using (Lector l = new Lector())
            {
                l.Leer(true); Thread.Sleep(1200);
                System.Diagnostics.Stopwatch s = System.Diagnostics.Stopwatch.StartNew();
                Dictionary<string, Dato> d = l.Leer(true);
                informe.AppendLine("       " + l.NombreGrafica + ": " + string.Join(", ", d.Select(x => x.Key + " " + x.Value.Texto)) + " (" + s.ElapsedMilliseconds + " ms)");
                Comprobar(new[] { "cpu", "cpuv", "ram", "hora" }.All(d.ContainsKey), "lee procesador, memoria y hora");
                Comprobar(s.ElapsedMilliseconds < 300, "leer es rápido");
            }
            Comprobar(Ventana.NombreTecla(6 * 256 + 0x79) == "Ctrl + Mayús + F10" && Ventana.NombreTecla(0x77) == "F8" && Ventana.NombreTecla(1 * 256 + 0x31) == "Alt + 1" && Ventana.Vale(0x77) && !Ventana.Vale(0x41) && !Ventana.Vale(4 * 256 + 0x41) && Ventana.Vale(2 * 256 + 0x41), "atajos: nombres claros y sin letras sueltas");
            Delante.Rect una; Delante.Completa(out una); Delante.Rect otra = Delante.Otra(una);
            Comprobar(otra.X2 > otra.X && (System.Windows.Forms.Screen.AllScreens.Length == 1 || otra.X != una.X), "encuentra la otra pantalla");
            string yo0 = System.Security.Principal.WindowsIdentity.GetCurrent().User.Value;
            bool dado = Permiso.Dado;
            informe.AppendLine("       grupo: " + Permiso.Nombre + ", dado: " + dado + ", en esta sesión: " + Permiso.EnSesion);
            Comprobar(Permiso.Nombre.Length > 5 && (dado || !Permiso.EnSesion), "sabe si el permiso de los FPS está dado");
            // Sin ser administrador Windows tiene que negarse: así se prueba la orden sin cambiar nada.
            if (!new System.Security.Principal.WindowsPrincipal(System.Security.Principal.WindowsIdentity.GetCurrent()).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator))
                Comprobar(Permiso.Cambiar(!dado, yo0) == 5 && Permiso.Dado == dado, "sin ser administrador no se puede cambiar el permiso");
            long seg = 10000000, t0 = 1000 * seg;
            Comprobar(Contador.Calcular(Enumerable.Range(0, 61).Select(i => t0 + i * seg / 60), t0 + seg) == 60, "FPS: 60 fotogramas en un segundo son 60");
            Comprobar(Contador.Calcular(new long[] { t0 }, t0) == 0 && Contador.Calcular(new[] { t0, t0 + seg / 60 }, t0 + 3 * seg) == 0, "FPS: un juego parado no cuenta");

            // Tiendas de mentira en una carpeta temporal.
            string st = Path.Combine(c, "Steam"), lib = Path.Combine(c, "Otra biblioteca"), ep = Path.Combine(c, "Epic"), fo = Path.Combine(c, "Fortnite");
            foreach (string x in new[] { st + @"\steamapps\common\Portal", lib + @"\steamapps\common\cs", lib + @"\steamapps\common\red", ep, fo }) Directory.CreateDirectory(x);
            File.WriteAllText(st + @"\steamapps\libraryfolders.vdf", "\"path\"  \"" + lib.Replace("\\", "\\\\") + "\"");
            File.WriteAllText(st + @"\steamapps\appmanifest_1.acf", "\"name\" \"Portal\" \"installdir\" \"Portal\""); File.WriteAllText(lib + @"\steamapps\appmanifest_2.acf", "\"name\" \"Counter-Strike 2\" \"installdir\" \"cs\"");
            File.WriteAllText(lib + @"\steamapps\appmanifest_3.acf", "\"name\" \"Steamworks Common Redistributables\" \"installdir\" \"red\""); File.WriteAllText(st + @"\steamapps\appmanifest_4.acf", "\"name\" \"Borrado\" \"installdir\" \"no\"");
            List<Juego> js = Juegos.DeSteam(st);
            Comprobar(js.Select(j => j.Nombre).OrderBy(x => x).SequenceEqual(new[] { "Counter-Strike 2", "Portal" }) && js.First(j => j.Nombre[0] == 'C').Es(lib.ToUpper() + @"\steamapps\common\cs\bin\cs2.exe") && !js.Any(j => j.Es(lib + @"\steamapps\common\cs-otro\x.exe")), "Steam: encuentra los juegos de todas sus bibliotecas");
            File.WriteAllText(ep + @"\a.item", "{ \"InstallLocation\": \"" + fo.Replace("\\", "\\\\") + "\", \"DisplayName\": \"Fortnite\" }");
            Comprobar(Juegos.DeEpic(ep).Single().Es(fo + @"\FortniteGame\F.exe"), "Epic: encuentra los juegos");
            Ajustes.Archivo = Path.Combine(c, "juegos.xml");
            Ajustes g1 = new Ajustes { Cuando = 2 }; g1.Guardados.Add(new Juego { Nombre = "Portal", Clave = js.First(j => j.Nombre == "Portal").Clave, Puesto = false }); g1.Guardados.Add(new Juego { Nombre = "Mío", Clave = @"\mio.exe", AMano = true }); g1.Guardar();
            List<Juego> mz = Ajustes.Cargar().Mezclar(js);
            Comprobar(string.Join(",", mz.Select(j => j.Nombre + "=" + j.Puesto)) == "Counter-Strike 2=True,Mío=True,Portal=False", "recuerda los juegos quitados y los añadidos");
            Comprobar(Juegos.Limpio("FortniteClient-Win64-Shipping") == "Fortnite" && Juegos.Limpio("GenshinImpact") == "Genshin Impact" && Juegos.Limpio("cs2") == "cs2", "nombres de juego legibles");
            Comprobar(Juegos.Ruta(System.Diagnostics.Process.GetCurrentProcess().Id).EndsWith("Monitor en pantalla.exe"), "sabe qué programa hay delante");
            System.Diagnostics.Stopwatch sj = System.Diagnostics.Stopwatch.StartNew(); List<Juego> pc = Juegos.Buscar();
            informe.AppendLine("       juegos de este PC (" + sj.ElapsedMilliseconds + " ms): " + string.Join(", ", pc.Select(j => j.Nombre + " [" + j.Origen + "]")));

            List<long> marcas = Enumerable.Range(0, 1000).Select(i => t0 + i * seg / 100 + (i / 100) * seg / 20).ToList();   // a 100, con un tirón de 60 ms cada 100
            Comprobar(Contador.Bajos(marcas) >= 15 && Contador.Bajos(marcas) <= 18 && Contador.Bajos(marcas.Take(50)) == 0, "1 % bajo: detecta los tirones");

            Ajustes.Archivo = Path.Combine(c, "ajustes.xml");
            Ajustes a = Ajustes.Cargar();
            Comprobar(a.Visibles.Any(), "sin ajustes guardados sale con datos útiles");
            a.Esquina = 3; a.Fondo = 2; a.Orden.Reverse(); a.Puestos = new HashSet<string> { "hora", "gpu" }; a.Guardar();
            Ajustes b = Ajustes.Cargar();
            Comprobar(b.Esquina == 3 && b.Fondo == 2 && b.Visibles.Select(x => x.Id).SequenceEqual(new[] { "hora", "gpu" }), "guarda y recupera los ajustes y el orden");
            File.WriteAllText(Ajustes.Archivo, "<ajustes esquina='99'><dato id='inventado' puesto='si'/>"); Comprobar(Ajustes.Cargar().Esquina == 1, "ajustes estropeados: vuelve a los normales");

            IntPtr antes = GetForegroundWindow();
            Encima p = new Encima();
            p.Vista.Montar(a, a.Visibles); p.Show(); Esperar(150);
            Delante.Rect z, r = new Delante.Rect(); Delante.Completa(out z);
            bool dentro = true;
            for (int i = 0; i < 4; i++)
            {
                p.Colocar(z, i, 1); Esperar(60); GetWindowRect(p.Asa, out r);
                dentro &= r.X >= z.X && r.Y >= z.Y && r.X2 <= z.X2 && r.Y2 <= z.Y2 && (i % 2 == 0) == (r.X - z.X < z.X2 - r.X2) && (i < 2) == (r.Y - z.Y < z.Y2 - r.Y2);
            }
            Comprobar(dentro, "el panel cae en las cuatro esquinas, dentro de la pantalla");
            Comprobar(WindowFromPoint(new Punto { X = (r.X + r.X2) / 2, Y = (r.Y + r.Y2) / 2 }) != p.Asa, "los clics lo atraviesan");
            Comprobar(GetForegroundWindow() != p.Asa && (GetForegroundWindow() == antes || antes == IntPtr.Zero), "no quita el foco");
            Window g = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, WindowState = WindowState.Maximized, Background = Brushes.Black, Topmost = true };
            g.Show(); g.Activate(); Esperar(400);
            int yo = System.Diagnostics.Process.GetCurrentProcess().Id;
            if (Delante.Pid() == yo)
            {
                Comprobar(Delante.Completa(out z) == yo, "reconoce un juego sin bordes a pantalla completa");
                p.Colocar(z, 1, 1); Esperar(60); GetWindowRect(p.Asa, out r);
                Comprobar(Encimada(p.Asa, new System.Windows.Interop.WindowInteropHelper(g).Handle), "el panel queda por encima del juego");
                g.WindowStyle = WindowStyle.SingleBorderWindow; g.ResizeMode = ResizeMode.CanResize; Esperar(300);
                Comprobar(Delante.Completa(out z) == 0, "una ventana maximizada normal no cuenta como juego");
            }
            else informe.AppendLine("       (Windows no ha puesto delante la ventana de prueba: pantalla completa sin comprobar)");
            g.Close();
            double ancho = p.Vista.ActualWidth;
            p.Vista.Poner(new Dictionary<string, Dato> { { "hora", new Dato("9:01", 0) }, { "gpu", new Dato("100 %", 2) } }); Esperar(60);
            Comprobar(Math.Abs(p.Vista.ActualWidth - ancho) < .5, "no cambia de ancho con los valores");
            p.Close();
        }
        catch (Exception e) { fallos++; informe.AppendLine("FALLO  " + e); }
        finally { if (Directory.Exists(c)) Directory.Delete(c, true); }
        return Fin(archivo);
    }

    /// Con permiso: una ventana animada que dibuja al ritmo de la pantalla.
    public static int DeFps(string archivo)
    {
        try
        {
            using (Fps f = new Fps { Fijo = System.Diagnostics.Process.GetCurrentProcess().Id })
            {
                Comprobar(f.Empezar(), "se da permiso");
                System.Windows.Shapes.Rectangle q = new System.Windows.Shapes.Rectangle { Width = 60, Height = 60, Fill = Brushes.SeaGreen, HorizontalAlignment = HorizontalAlignment.Left };
                Window w = new Window { Title = "Prueba de FPS", Width = 420, Height = 160, Content = q, WindowStartupLocation = WindowStartupLocation.CenterScreen, Topmost = true };
                List<int> tomas = new List<int>(); int dibujos = 0;
                CompositionTarget.Rendering += delegate { dibujos++; q.Margin = new Thickness(dibujos % 300, 0, 0, 0); };
                w.Show(); w.Activate();
                for (int i = 0; i < 30 && !f.Activo; i++) { Esperar(500); w.Activate(); }
                Comprobar(f.Activo, "el proceso con permiso responde");
                dibujos = 0; System.Diagnostics.Stopwatch s = System.Diagnostics.Stopwatch.StartNew();
                for (int i = 0; i < 8; i++) { Esperar(500); if (i > 2) tomas.Add(f.Valor); }
                double real = dibujos / s.Elapsed.TotalSeconds; tomas.Sort();
                informe.AppendLine("       dibuja a " + Math.Round(real) + ", cuenta " + string.Join(" ", tomas) + "\r\n       yo soy " + f.Fijo + "; " + f.Detalle);
                foreach (System.Diagnostics.Process x in System.Diagnostics.Process.GetProcesses()) if (f.Detalle.Contains(" " + x.Id + "=")) informe.AppendLine("       " + x.Id + " " + x.ProcessName);
                Comprobar(tomas.Count > 0 && Math.Abs(tomas[tomas.Count / 2] - real) < real * .15, "cuenta bien los FPS");
                w.Close();
            }
        }
        catch (Exception e) { fallos++; informe.AppendLine("FALLO  " + e); }
        return Fin(archivo);
    }
}
