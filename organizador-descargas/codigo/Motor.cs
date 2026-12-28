// Motor: clasifica, mueve y busca repetidos. Nada se borra: los sobrantes van a la papelera.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Xml.Linq;

class Archivo : INotifyPropertyChanged
{
    public string Ruta { get; set; }
    public string Nombre { get { return Path.GetFileName(Ruta); } }
    public long Bytes;
    public DateTime Fecha;
    /// El original de un grupo de repetidos: se queda siempre.
    public bool SeQueda { get; set; }
    public bool PuedeMarcar { get { return !SeQueda; } }
    public string Detalle { get; set; }
    public string Tamano { get { return Base.Tamano(Bytes); } }
    public Grupo Grupo;
    bool marcado;
    public bool Marcado { get { return marcado; } set { if (SeQueda || marcado == value) return; marcado = value; Avisar("Marcado"); if (Grupo != null) Grupo.Cambio(); } }
    public event PropertyChangedEventHandler PropertyChanged;
    void Avisar(string p) { if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs(p)); }
}

class Grupo : INotifyPropertyChanged
{
    public string Titulo { get; set; }
    public string Icono { get; set; }
    public string Detalle { get; set; }
    public string Carpeta;
    public List<Archivo> Archivos { get; set; }
    public Action AlCambiar;
    bool abierto, enBloque;
    public bool Abierto { get { return abierto; } set { abierto = value; Avisar("Abierto"); } }

    public bool? Marcado
    {
        get
        {
            List<Archivo> l = Archivos.Where(a => a.PuedeMarcar).ToList();
            int n = l.Count(a => a.Marcado);
            return n == 0 ? false : n == l.Count ? true : (bool?)null;
        }
        set
        {
            enBloque = true;
            foreach (Archivo a in Archivos) a.Marcado = value == true;
            enBloque = false;
            Cambio();
        }
    }
    public void Cambio() { if (enBloque) return; Avisar("Marcado"); if (AlCambiar != null) AlCambiar(); }
    public event PropertyChangedEventHandler PropertyChanged;
    void Avisar(string p) { if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs(p)); }
}

class Tipo
{
    public string Nombre, Icono;
    public string[] Extensiones;
    public Tipo(string n, string i, string e) { Nombre = n; Icono = i; Extensiones = e.Split(' ').Select(x => "." + x).ToArray(); }
}

static class Motor
{
    public static readonly Tipo[] Tipos =
    {
        new Tipo("Fotos", "\uEB9F", "jpg jpeg jfif png gif bmp webp heic heif avif tif tiff svg ico psd raw cr2 nef"),
        new Tipo("Vídeos", "\uE714", "mp4 mov mkv avi wmv webm m4v mpg mpeg 3gp flv"),
        new Tipo("Música", "\uE8D6", "mp3 wav flac m4a aac ogg opus wma mid"),
        new Tipo("Documentos", "\uE8A5", "pdf doc docx odt rtf txt md xls xlsx xlsm ods csv ppt pptx odp epub"),
        new Tipo("Comprimidos", "\uF012", "zip rar 7z tar gz tgz bz2 xz iso"),
        new Tipo("Instaladores", "\uE896", "exe msi msix msixbundle appx appxbundle"),
    };

    static readonly string[] AMedias = { ".crdownload", ".part", ".partial", ".download", ".opdownload", ".tmp" };

    [DllImport("shell32.dll")]
    static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint op, IntPtr token, out IntPtr ruta);

    public static string Descargas()
    {
        IntPtr p;
        if (SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, IntPtr.Zero, out p) == 0)
            try { return Marshal.PtrToStringUni(p); } finally { Marshal.FreeCoTaskMem(p); }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    }

    /// Motivo por el que no se puede ordenar esa carpeta, o null si se puede.
    public static string Pega(string carpeta)
    {
        if (!Directory.Exists(carpeta)) return "Esa carpeta no existe.";
        string c = Path.GetFullPath(carpeta).TrimEnd('\\') + "\\";
        if (Path.GetPathRoot(c).TrimEnd('\\') + "\\" == c) return "No se puede ordenar un disco entero. Elige una carpeta.";
        foreach (Environment.SpecialFolder f in new[] { Environment.SpecialFolder.Windows, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86,
            Environment.SpecialFolder.CommonApplicationData, Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.LocalApplicationData })
        {
            string r = Environment.GetFolderPath(f);
            // La carpeta temporal vive dentro de AppData y no tiene peligro: la usan las pruebas.
            if (r != "" && c.StartsWith(r + "\\", StringComparison.OrdinalIgnoreCase) && !c.StartsWith(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase))
                return "Esa carpeta es de Windows o de tus programas. Moverla podría estropearlos.";
        }
        if (c.TrimEnd('\\').Equals(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), StringComparison.OrdinalIgnoreCase))
            return "Elige una carpeta concreta, como Descargas o Escritorio.";
        return null;
    }

    static bool Normal(FileInfo f)
    {
        if ((f.Attributes & (FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint)) != 0) return false;
        if (AMedias.Contains(f.Extension.ToLowerInvariant())) return false;
        // Un archivo .part o .crdownload al lado indica que el navegador aún lo está bajando.
        return !AMedias.Any(e => File.Exists(f.FullName + e));
    }

    static bool SoloEnLaNube(FileInfo f) { return ((int)f.Attributes & 0x441000) != 0; }

    static Archivo Nuevo(FileInfo f)
    {
        DateTime d = f.CreationTime > f.LastWriteTime ? f.CreationTime : f.LastWriteTime;
        return new Archivo { Ruta = f.FullName, Bytes = f.Length, Fecha = d, Detalle = Hace(d) };
    }

    public static string Hace(DateTime d)
    {
        int dias = (int)(DateTime.Now - d).TotalDays;
        if (dias < 1) return "hoy";
        if (dias < 31) return "hace " + Base.Cuantos(dias, "día", "días");
        if (dias < 365) return "hace " + Base.Cuantos(dias / 30, "mes", "meses");
        return "hace " + Base.Cuantos(dias / 365, "año", "años");
    }

    // ----- Ordenar -----

    public static List<Grupo> Clasificar(string carpeta, out int sinTipo)
    {
        List<FileInfo> todos = new DirectoryInfo(carpeta).GetFiles().Where(Normal).ToList();
        // Un .exe junto a archivos .dll suele ser un programa que dejaría de abrirse al separarlo.
        bool hayDll = todos.Any(f => f.Extension.Equals(".dll", StringComparison.OrdinalIgnoreCase));
        List<Grupo> l = new List<Grupo>();
        int con = 0;
        foreach (Tipo t in Tipos)
        {
            List<Archivo> a = todos.Where(f => t.Extensiones.Contains(f.Extension.ToLowerInvariant())).Select(Nuevo).OrderBy(x => x.Nombre, StringComparer.CurrentCultureIgnoreCase).ToList();
            if (a.Count == 0) continue;
            con += a.Count;
            bool marcar = !(hayDll && t.Nombre == "Instaladores");
            l.Add(Agrupar(new Grupo { Titulo = t.Nombre, Icono = t.Icono, Carpeta = Path.Combine(carpeta, t.Nombre), Archivos = a,
                Detalle = Base.Cuantos(a.Count, "archivo", "archivos") + "  ·  " + Base.Tamano(a.Sum(x => x.Bytes)) + (marcar ? "" : "  ·  sin marcar porque puede haber un programa suelto") }, marcar));
        }
        sinTipo = todos.Count - con;
        return l;
    }

    static Grupo Agrupar(Grupo g, bool marcar)
    {
        foreach (Archivo a in g.Archivos) { a.Marcado = marcar; a.Grupo = g; }
        return g;
    }

    public static string Mover(List<Grupo> grupos, out int movidos, out List<string> fallos)
    {
        movidos = 0; fallos = new List<string>();
        Lote lote = new Lote { Id = Guid.NewGuid().ToString("N"), Fecha = DateTime.Now };
        foreach (Grupo g in grupos)
        {
            List<Archivo> l = g.Archivos.Where(a => a.Marcado).ToList();
            if (l.Count == 0) continue;
            if (!Directory.Exists(g.Carpeta))
            {
                try { Directory.CreateDirectory(g.Carpeta); } catch (Exception e) { if (!DeDisco(e)) throw; foreach (Archivo a in l) fallos.Add(a.Nombre); continue; }
                lote.Carpetas.Add(g.Carpeta);
            }
            foreach (Archivo a in l)
            {
                string destino = Base.Libre(Path.Combine(g.Carpeta, a.Nombre));
                // Se apunta antes de mover: si se corta la luz, se puede deshacer igual.
                lote.Movimientos.Add(Tuple.Create(a.Ruta, destino));
            }
            Historial.Guardar(lote);
            foreach (Archivo a in l)
            {
                int i = lote.Movimientos.FindIndex(m => m.Item1 == a.Ruta);
                try
                {
                    // Dos archivos no pueden acabar con el mismo nombre: File.Move falla si ya existe.
                    File.Move(a.Ruta, lote.Movimientos[i].Item2);
                    movidos++;
                }
                catch (Exception e) { if (!DeDisco(e)) throw; fallos.Add(a.Nombre); lote.Movimientos.RemoveAt(i); }
            }
        }
        if (movidos == 0) { foreach (string c in lote.Carpetas) BorrarSiVacia(c); Historial.Quitar(lote.Id); return null; }
        Historial.Guardar(lote);
        return lote.Id;
    }

    static bool DeDisco(Exception e) { return e is IOException || e is UnauthorizedAccessException; }

    static void BorrarSiVacia(string c)
    {
        try { if (Directory.Exists(c) && !Directory.EnumerateFileSystemEntries(c).Any()) Directory.Delete(c); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public static int Deshacer(Lote lote, out List<string> fallos)
    {
        int n = 0; fallos = new List<string>();
        List<Tuple<string, string>> quedan = new List<Tuple<string, string>>();
        foreach (Tuple<string, string> m in lote.Movimientos)
        {
            // Si ya no está allí es que lo has movido o borrado tú después.
            if (!File.Exists(m.Item2)) continue;
            try { Directory.CreateDirectory(Path.GetDirectoryName(m.Item1)); File.Move(m.Item2, Base.Libre(m.Item1)); n++; }
            catch (Exception e) { if (!DeDisco(e)) throw; fallos.Add(Path.GetFileName(m.Item2)); quedan.Add(m); }
        }
        foreach (string c in lote.Carpetas) BorrarSiVacia(c);
        if (quedan.Count == 0) Historial.Quitar(lote.Id);
        else { lote.Movimientos = quedan; Historial.Guardar(lote); }
        return n;
    }

    // ----- Repetidos y grandes: la carpeta y las que crea esta app -----

    static List<FileInfo> Todos(string carpeta)
    {
        List<FileInfo> l = new DirectoryInfo(carpeta).GetFiles().ToList();
        foreach (Tipo t in Tipos)
        {
            DirectoryInfo d = new DirectoryInfo(Path.Combine(carpeta, t.Nombre));
            if (d.Exists && (d.Attributes & FileAttributes.ReparsePoint) == 0) l.AddRange(d.GetFiles());
        }
        return l.Where(f => Normal(f) && f.Length > 0).ToList();
    }

    static string Huella(string ruta)
    {
        using (SHA256 h = SHA256.Create())
        using (FileStream f = new FileStream(ruta, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.SequentialScan))
            return Convert.ToBase64String(h.ComputeHash(f));
    }

    public static List<Grupo> Repetidos(string carpeta, Action<string> avance)
    {
        List<Grupo> l = new List<Grupo>();
        // Solo se comparan por dentro los que pesan exactamente lo mismo.
        List<IGrouping<long, FileInfo>> posibles = Todos(carpeta).Where(f => !SoloEnLaNube(f)).GroupBy(f => f.Length).Where(g => g.Count() > 1).ToList();
        int total = posibles.Sum(g => g.Count()), hechos = 0;
        foreach (IGrouping<long, FileInfo> mismos in posibles)
        {
            Dictionary<string, List<FileInfo>> por = new Dictionary<string, List<FileInfo>>();
            foreach (FileInfo f in mismos)
            {
                avance("Comparando " + (++hechos) + " de " + total + "…");
                string h;
                try { h = Huella(f.FullName); } catch (Exception e) { if (!DeDisco(e)) throw; continue; }
                if (!por.ContainsKey(h)) por[h] = new List<FileInfo>();
                por[h].Add(f);
            }
            foreach (List<FileInfo> iguales in por.Values.Where(x => x.Count > 1))
            {
                // Se queda el de nombre más corto ("foto" antes que "foto (1)") y, si empatan, el más antiguo.
                List<Archivo> a = iguales.OrderBy(f => f.Name.Length).ThenBy(f => f.CreationTime).Select(Nuevo).ToList();
                foreach (Archivo x in a) x.Detalle = Relativa(carpeta, x.Ruta) + "  ·  " + x.Detalle;
                a[0].SeQueda = true; a[0].Detalle = "Se queda  ·  " + a[0].Detalle;
                long sobra = a.Skip(1).Sum(x => x.Bytes);
                l.Add(Agrupar(new Grupo { Titulo = a[0].Nombre, Icono = "\uE8C8", Archivos = a, Abierto = true,
                    Detalle = Base.Cuantos(a.Count - 1, "copia de más", "copias de más") + "  ·  " + Base.Tamano(sobra) }, true));
            }
        }
        return l.OrderByDescending(g => g.Archivos.Skip(1).Sum(a => a.Bytes)).ToList();
    }

    static string Relativa(string carpeta, string ruta)
    {
        string d = Path.GetDirectoryName(ruta);
        return d.Equals(carpeta.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) ? "sin ordenar" : "en " + Path.GetFileName(d);
    }

    public const long Grande = 50L * 1024 * 1024;

    public static List<Grupo> Grandes(string carpeta)
    {
        List<Archivo> a = Todos(carpeta).Where(f => f.Length >= Grande).Select(Nuevo).OrderByDescending(x => x.Bytes).ToList();
        foreach (Archivo x in a) x.Detalle = "De " + x.Detalle + "  ·  " + Relativa(carpeta, x.Ruta);
        List<Grupo> l = new List<Grupo>();
        if (a.Count > 0)
            l.Add(Agrupar(new Grupo { Titulo = "Archivos de más de 50 MB", Icono = "\uEDA2", Archivos = a, Abierto = true,
                Detalle = Base.Cuantos(a.Count, "archivo", "archivos") + "  ·  " + Base.Tamano(a.Sum(x => x.Bytes)) }, false));
        return l;
    }

    /// En las pruebas se cambia por una carpeta normal.
    public static Action<string> Papelera = APapelera;

    public static long Tirar(List<Grupo> grupos, out int tirados, out List<string> fallos)
    {
        long bytes = 0; tirados = 0; fallos = new List<string>();
        foreach (Grupo g in grupos)
        {
            Archivo original = g.Archivos.FirstOrDefault(a => a.SeQueda);
            foreach (Archivo a in g.Archivos.Where(x => x.Marcado))
                try
                {
                    // Última comprobación: la copia que se queda sigue ahí y es idéntica.
                    if (original != null && Huella(original.Ruta) != Huella(a.Ruta)) { fallos.Add(a.Nombre); continue; }
                    Papelera(a.Ruta);
                    if (File.Exists(a.Ruta)) { fallos.Add(a.Nombre); continue; }
                    tirados++; bytes += a.Bytes;
                }
                catch (Exception e) { if (!DeDisco(e)) throw; fallos.Add(a.Nombre); }
        }
        return bytes;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Operacion { public IntPtr Ventana; public uint Que; public string De, A; public ushort Opciones; [MarshalAs(UnmanagedType.Bool)] public bool Cancelada; public IntPtr Mapa; public string Titulo; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHFileOperation(ref Operacion o);

    static void APapelera(string ruta)
    {
        Operacion o = new Operacion();
        o.Que = 3; o.De = ruta + "\0";
        // Permitir deshacer, sin preguntas, y avisar si por tamaño no cabe en la papelera.
        o.Opciones = 0x40 | 0x10 | 0x4 | 0x400 | 0x4000;
        int r = SHFileOperation(ref o);
        if (r != 0) throw new IOException("Windows no ha podido enviarlo a la papelera (código " + r + ").");
    }
}

// ----- Historial para deshacer -----

class Lote
{
    public string Id;
    public DateTime Fecha;
    public List<string> Carpetas = new List<string>();
    public List<Tuple<string, string>> Movimientos = new List<Tuple<string, string>>();
    public string Titulo { get { return Base.Cuantos(Movimientos.Count, "archivo ordenado", "archivos ordenados"); } }
    public string Detalle { get { return Fecha.ToString("d 'de' MMMM, H:mm", Base.Es) + (Movimientos.Count > 0 ? "  ·  " + Path.GetDirectoryName(Movimientos[0].Item1) : ""); } }
}

static class Historial
{
    public static string Archivo = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Organizador de descargas", "historial.xml");

    static XElement Raiz()
    {
        if (File.Exists(Archivo))
            try { return XElement.Load(Archivo); }
            catch (System.Xml.XmlException) { File.Move(Archivo, Archivo + "." + DateTime.Now.Ticks + ".roto"); }
        return new XElement("historial");
    }

    static void Escribir(XElement x)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Archivo));
        x.Save(Archivo + ".nuevo");
        if (File.Exists(Archivo)) File.Replace(Archivo + ".nuevo", Archivo, null); else File.Move(Archivo + ".nuevo", Archivo);
    }

    public static List<Lote> Leer()
    {
        return Raiz().Elements("lote").Select(e => new Lote
        {
            Id = (string)e.Attribute("id"), Fecha = (DateTime)e.Attribute("fecha"),
            Carpetas = e.Elements("carpeta").Select(c => c.Value).ToList(),
            Movimientos = e.Elements("archivo").Select(m => Tuple.Create((string)m.Attribute("de"), (string)m.Attribute("a"))).ToList()
        }).OrderByDescending(l => l.Fecha).ToList();
    }

    public static void Quitar(string id) { XElement r = Raiz(); r.Elements("lote").Where(e => (string)e.Attribute("id") == id).Remove(); Escribir(r); }

    public static void Guardar(Lote l)
    {
        XElement r = Raiz();
        r.Elements("lote").Where(e => (string)e.Attribute("id") == l.Id).Remove();
        r.Add(new XElement("lote", new XAttribute("id", l.Id), new XAttribute("fecha", l.Fecha), l.Carpetas.Select(c => new XElement("carpeta", c)),
            l.Movimientos.Select(m => new XElement("archivo", new XAttribute("de", m.Item1), new XAttribute("a", m.Item2)))));
        Escribir(r);
    }
}
