// Motor: lee y cambia Windows, y guarda siempre el valor original para poder deshacer.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using System.Xml.Linq;
using Microsoft.Win32;

/// La acción no se ha hecho por un motivo normal (por ejemplo, el navegador está abierto).
class OmitidaException : Exception { public OmitidaException(string m) : base(m) { } }

static class Entorno
{
    /// En simulación los cambios se quedan en la memoria: Windows no se toca.
    public static bool Simulado { get { return Reg.EnMemoria; } }
    public static bool Admin;
    public static readonly int Build;
    public static readonly CultureInfo Es = CultureInfo.GetCultureInfo("es-ES");

    static Entorno()
    {
        using (WindowsIdentity yo = WindowsIdentity.GetCurrent())
            Admin = new WindowsPrincipal(yo).IsInRole(WindowsBuiltInRole.Administrator);
        int.TryParse(Convert.ToString(Reg.Leer("HKLM", @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuildNumber")), out Build);
    }

    public static bool Win11 { get { return Build >= 22000; } }

    public static string Tamano(long bytes)
    {
        if (bytes < 1024 * 1024) return (bytes / 1024) + " KB";
        double mb = bytes / 1048576.0;
        return mb < 1024 ? mb.ToString("0", Es) + " MB" : (mb / 1024).ToString(mb < 102400 ? "0.0" : "0", Es) + " GB";
    }

    public static string Sistema32(string exe) { return Path.Combine(Environment.SystemDirectory, exe); }
}

static class Reg
{
    /// Solo para las pruebas: todo el registro se lee y escribe dentro de esta clave de HKCU.
    public static string Prefijo;
    static readonly Dictionary<string, object> capa = new Dictionary<string, object>();
    static readonly object Borrado = new object();

    static string Id(string raiz, string clave, string nombre) { return (raiz + "\\" + clave + "|" + nombre).ToLowerInvariant(); }

    static RegistryKey Base(string raiz)
    {
        bool maquina = raiz == "HKLM" && Prefijo == null;
        return RegistryKey.OpenBaseKey(maquina ? RegistryHive.LocalMachine : RegistryHive.CurrentUser, RegistryView.Registry64);
    }

    static string Ruta(string raiz, string clave) { return Prefijo == null ? clave : Prefijo + "\\" + raiz + "\\" + clave; }

    public static object Leer(string raiz, string clave, string nombre)
    {
        RegistryValueKind tipo;
        return Leer(raiz, clave, nombre, out tipo);
    }

    public static object Leer(string raiz, string clave, string nombre, out RegistryValueKind tipo)
    {
        tipo = RegistryValueKind.Unknown;
        object v;
        if (EnMemoria)
            lock (capa)
                if (capa.TryGetValue(Id(raiz, clave, nombre), out v))
                {
                    if (v == Borrado) return null;
                    tipo = TipoDe(v);
                    return v;
                }
        using (RegistryKey b = Base(raiz))
        using (RegistryKey k = b.OpenSubKey(Ruta(raiz, clave)))
        {
            if (k == null) return null;
            v = k.GetValue(nombre, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            if (v != null) tipo = k.GetValueKind(nombre);
            return v;
        }
    }

    // Evita depender del constructor estático de Entorno, que a su vez usa Reg.
    public static bool EnMemoria;

    public static RegistryValueKind TipoDe(object v)
    {
        if (v is int) return RegistryValueKind.DWord;
        if (v is long) return RegistryValueKind.QWord;
        if (v is byte[]) return RegistryValueKind.Binary;
        if (v is string[]) return RegistryValueKind.MultiString;
        return RegistryValueKind.String;
    }

    public static void Escribir(string raiz, string clave, string nombre, object valor, RegistryValueKind tipo)
    {
        if (EnMemoria) { lock (capa) capa[Id(raiz, clave, nombre)] = valor; return; }
        using (RegistryKey b = Base(raiz))
        using (RegistryKey k = b.CreateSubKey(Ruta(raiz, clave)))
            k.SetValue(nombre, valor, tipo);
    }

    /// Borra el valor y las claves vacías que se crearon por debajo de "ancestro".
    public static void Borrar(string raiz, string clave, string nombre, string ancestro)
    {
        if (EnMemoria) { lock (capa) capa[Id(raiz, clave, nombre)] = Borrado; return; }
        using (RegistryKey b = Base(raiz))
        {
            // Si no llegó a escribirse no hay nada que borrar, y Windows podría negar el permiso.
            if (Leer(raiz, clave, nombre) != null)
                using (RegistryKey k = b.OpenSubKey(Ruta(raiz, clave), true)) k.DeleteValue(nombre, false);
            if (ancestro == null) return;
            string actual = clave;
            while (actual.Length > ancestro.Length && actual.StartsWith(ancestro, StringComparison.OrdinalIgnoreCase))
            {
                using (RegistryKey k = b.OpenSubKey(Ruta(raiz, actual)))
                    if (k != null && (k.ValueCount > 0 || k.SubKeyCount > 0)) return;
                // Una clave vacía no tiene efecto: si Windows la protege, se deja.
                try { b.DeleteSubKey(Ruta(raiz, actual), false); }
                catch (Exception e) { if (Reg.EsRechazo(e)) return; throw; }
                int corte = actual.LastIndexOf('\\');
                if (corte < 0) return;
                actual = actual.Substring(0, corte);
            }
        }
    }

    public static bool EsRechazo(Exception e)
    {
        return e is UnauthorizedAccessException || e is System.Security.SecurityException || e is IOException;
    }

    public static string AncestroExistente(string raiz, string clave)
    {
        using (RegistryKey b = Base(raiz))
            while (true)
            {
                using (RegistryKey k = b.OpenSubKey(Ruta(raiz, clave)))
                    if (k != null) return clave;
                int corte = clave.LastIndexOf('\\');
                if (corte < 0) return "";
                clave = clave.Substring(0, corte);
            }
    }

    public static string[] Nombres(string raiz, string clave)
    {
        using (RegistryKey b = Base(raiz))
        using (RegistryKey k = b.OpenSubKey(Ruta(raiz, clave)))
            return k == null ? new string[0] : k.GetValueNames();
    }

    public static string ATexto(object v)
    {
        if (v is byte[]) return Convert.ToBase64String((byte[])v);
        if (v is string[]) return Convert.ToBase64String(Encoding.UTF8.GetBytes(string.Join("\0", (string[])v)));
        // En base64 para que ningún carácter raro estropee el XML.
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(Convert.ToString(v, CultureInfo.InvariantCulture)));
    }

    public static object DeTexto(string s, RegistryValueKind tipo)
    {
        byte[] crudo = Convert.FromBase64String(s);
        if (tipo == RegistryValueKind.Binary) return crudo;
        string texto = Encoding.UTF8.GetString(crudo);
        if (tipo == RegistryValueKind.DWord) return int.Parse(texto, CultureInfo.InvariantCulture);
        if (tipo == RegistryValueKind.QWord) return long.Parse(texto, CultureInfo.InvariantCulture);
        if (tipo == RegistryValueKind.MultiString) return texto.Split('\0');
        return texto;
    }
}

static class Proceso
{
    /// Ejecuta un programa sin ventana y devuelve su código de salida.
    public static int Ejecutar(string exe, string args, out string salida)
    {
        ProcessStartInfo i = new ProcessStartInfo(exe, args);
        i.UseShellExecute = false;
        i.CreateNoWindow = true;
        i.RedirectStandardOutput = true;
        i.RedirectStandardError = true;
        i.WorkingDirectory = Environment.SystemDirectory;
        StringBuilder sb = new StringBuilder();
        DataReceivedEventHandler leer = delegate(object s, DataReceivedEventArgs e) { if (e.Data != null) lock (sb) sb.AppendLine(e.Data); };
        using (Process p = new Process())
        {
            p.StartInfo = i;
            p.OutputDataReceived += leer;
            p.ErrorDataReceived += leer;
            p.Start();
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            p.WaitForExit();
            lock (sb) salida = sb.ToString();
            return p.ExitCode;
        }
    }

    public static void Exigir(string exe, string args, params int[] tambienBien)
    {
        string salida;
        int c = Ejecutar(Entorno.Sistema32(exe), args, out salida);
        if (c != 0 && !tambienBien.Contains(c))
            throw new Exception(Path.GetFileNameWithoutExtension(exe) + " ha fallado (código " + c + ").");
    }

    public static int PowerShell(string guion, out string salida)
    {
        string b64 = Convert.ToBase64String(Encoding.Unicode.GetBytes("$ProgressPreference='SilentlyContinue';" + guion));
        return Ejecutar(Entorno.Sistema32(@"WindowsPowerShell\v1.0\powershell.exe"),
            "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + b64, out salida);
    }
}

// ---------- Cambios reversibles ----------

abstract class Cambio
{
    public abstract bool Activo();
    public abstract XElement Guardar();
    public abstract void Aplicar();
    public abstract void Restaurar(XElement copia);
}

class CambioRegistro : Cambio
{
    readonly string raiz, clave, nombre;
    readonly object valor, siFalta;

    /// siFalta: cómo se comporta Windows cuando el valor no existe.
    public CambioRegistro(string raiz, string clave, string nombre, object valor, object siFalta = null)
    {
        this.raiz = raiz; this.clave = clave; this.nombre = nombre; this.valor = valor; this.siFalta = siFalta;
    }

    public bool Maquina { get { return raiz == "HKLM" || clave.StartsWith(@"Software\Policies", StringComparison.OrdinalIgnoreCase); } }

    public override bool Activo()
    {
        object v = Reg.Leer(raiz, clave, nombre) ?? siFalta;
        return v != null && Convert.ToString(v) == Convert.ToString(valor);
    }

    public override XElement Guardar()
    {
        RegistryValueKind tipo;
        object v = Reg.Leer(raiz, clave, nombre, out tipo);
        XElement e = new XElement("registro", new XAttribute("raiz", raiz), new XAttribute("clave", clave), new XAttribute("nombre", nombre));
        if (v == null) e.Add(new XAttribute("ancestro", Reg.AncestroExistente(raiz, clave)));
        else e.Add(new XAttribute("tipo", tipo.ToString()), new XAttribute("datos", Reg.ATexto(v)));
        return e;
    }

    public override void Aplicar()
    {
        try { Reg.Escribir(raiz, clave, nombre, valor, Reg.TipoDe(valor)); }
        catch (Exception e)
        {
            if (Reg.EsRechazo(e)) throw new Exception("Windows protege este ajuste y no deja que lo cambien otros programas. No se ha cambiado nada.");
            throw;
        }
    }

    public override void Restaurar(XElement e)
    {
        // Solo se restaura lo que está en el catálogo, aunque alguien edite el archivo.
        if ((string)e.Attribute("raiz") != raiz || (string)e.Attribute("clave") != clave || (string)e.Attribute("nombre") != nombre)
            throw new Exception("La copia no corresponde a este ajuste.");
        if (e.Attribute("tipo") == null) { Reg.Borrar(raiz, clave, nombre, (string)e.Attribute("ancestro")); return; }
        RegistryValueKind tipo = (RegistryValueKind)Enum.Parse(typeof(RegistryValueKind), (string)e.Attribute("tipo"));
        Reg.Escribir(raiz, clave, nombre, Reg.DeTexto((string)e.Attribute("datos"), tipo), tipo);
    }
}

class CambioServicio : Cambio
{
    readonly string nombre;
    public CambioServicio(string nombre) { this.nombre = nombre; }

    string Clave { get { return @"SYSTEM\CurrentControlSet\Services\" + nombre; } }
    static bool SoloRegistro { get { return Entorno.Simulado || Reg.Prefijo != null; } }

    public static bool Existe(string n) { return Reg.Leer("HKLM", @"SYSTEM\CurrentControlSet\Services\" + n, "Start") != null; }

    public override bool Activo() { return Convert.ToString(Reg.Leer("HKLM", Clave, "Start")) == "4"; }

    public override XElement Guardar()
    {
        bool enMarcha = false;
        if (!SoloRegistro)
            using (ServiceController s = new ServiceController(nombre))
                enMarcha = s.Status == ServiceControllerStatus.Running || s.Status == ServiceControllerStatus.StartPending;
        return new XElement("servicio", new XAttribute("nombre", nombre),
            new XAttribute("inicio", Convert.ToString(Reg.Leer("HKLM", Clave, "Start"))),
            new XAttribute("retrasado", Convert.ToString(Reg.Leer("HKLM", Clave, "DelayedAutostart")) == "1"),
            new XAttribute("enMarcha", enMarcha));
    }

    public override void Aplicar()
    {
        if (SoloRegistro) { Reg.Escribir("HKLM", Clave, "Start", 4, RegistryValueKind.DWord); return; }
        Proceso.Exigir("sc.exe", "config \"" + nombre + "\" start= disabled");
        // Si no se deja parar ahora, ya no arrancará la próxima vez.
        try { Parar(nombre); } catch (InvalidOperationException) { } catch (System.ServiceProcess.TimeoutException) { }
    }

    public override void Restaurar(XElement e)
    {
        if ((string)e.Attribute("nombre") != nombre) throw new Exception("La copia no corresponde a este ajuste.");
        string inicio = (string)e.Attribute("inicio");
        if (SoloRegistro) { Reg.Escribir("HKLM", Clave, "Start", int.Parse(inicio), RegistryValueKind.DWord); return; }
        string modo = inicio == "2" ? ((bool)e.Attribute("retrasado") ? "delayed-auto" : "auto") : inicio == "4" ? "disabled" : "demand";
        Proceso.Exigir("sc.exe", "config \"" + nombre + "\" start= " + modo);
        if ((bool)e.Attribute("enMarcha"))
            try { using (ServiceController s = new ServiceController(nombre)) if (s.Status == ServiceControllerStatus.Stopped) s.Start(); }
            catch (InvalidOperationException) { }
    }

    /// Para el servicio y dice si estaba en marcha.
    public static bool Parar(string n)
    {
        using (ServiceController s = new ServiceController(n))
        {
            if (s.Status == ServiceControllerStatus.Stopped) return false;
            if (s.Status != ServiceControllerStatus.StopPending) s.Stop();
            s.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(30));
            return true;
        }
    }
}

class CambioPlanEnergia : Cambio
{
    const string Clave = @"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes";
    const string Alto = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
    const string Maximo = "e9a42b02-d5df-448d-aa00-03f14749eb61";

    static string Actual() { return Convert.ToString(Reg.Leer("HKLM", Clave, "ActivePowerScheme")).ToLowerInvariant(); }
    static bool SoloRegistro { get { return Entorno.Simulado || Reg.Prefijo != null; } }

    static void Poner(string guid)
    {
        if (SoloRegistro) { Reg.Escribir("HKLM", Clave, "ActivePowerScheme", guid, RegistryValueKind.String); return; }
        string nada;
        string exe = Entorno.Sistema32("powercfg.exe");
        if (Proceso.Ejecutar(exe, "/setactive " + guid, out nada) == 0) return;
        // En algunos equipos el plan está oculto y primero hay que crearlo.
        if (guid == Alto) Proceso.Ejecutar(exe, "/duplicatescheme " + Alto + " " + Alto, out nada);
        if (Proceso.Ejecutar(exe, "/setactive " + guid, out nada) != 0)
            throw new Exception("Este equipo no permite ese plan de energía.");
    }

    public override bool Activo() { string a = Actual(); return a == Alto || a == Maximo; }
    public override XElement Guardar() { return new XElement("plan", new XAttribute("guid", Actual())); }
    public override void Aplicar() { Poner(Alto); }
    public override void Restaurar(XElement e) { Poner(Guid.Parse((string)e.Attribute("guid")).ToString()); }
}

class CambioHibernacion : Cambio
{
    const string Clave = @"SYSTEM\CurrentControlSet\Control\Power";

    static void Poner(bool si)
    {
        if (Entorno.Simulado || Reg.Prefijo != null) Reg.Escribir("HKLM", Clave, "HibernateEnabled", si ? 1 : 0, RegistryValueKind.DWord);
        else Proceso.Exigir("powercfg.exe", si ? "/hibernate on" : "/hibernate off");
    }

    // Si nadie la ha cambiado nunca, Windows solo guarda el valor por defecto.
    static string Valor() { return Convert.ToString(Reg.Leer("HKLM", Clave, "HibernateEnabled") ?? Reg.Leer("HKLM", Clave, "HibernateEnabledDefault")); }
    public static bool Disponible() { return Valor() != ""; }
    public override bool Activo() { return Valor() == "0"; }
    public override XElement Guardar() { return new XElement("hibernacion", new XAttribute("activa", !Activo())); }
    public override void Aplicar() { Poner(false); }
    public override void Restaurar(XElement e) { Poner((bool)e.Attribute("activa")); }
}

// ---------- Copia de los valores originales ----------

static class Copia
{
    public static string Archivo = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "A Punto", "cambios.xml");
    static XElement raiz;

    static XElement Raiz
    {
        get
        {
            if (raiz != null) return raiz;
            if (!Entorno.Simulado && File.Exists(Archivo))
                try { raiz = XElement.Load(Archivo); }
                catch (System.Xml.XmlException) { File.Move(Archivo, Archivo + "." + DateTime.Now.Ticks + ".roto"); }
            return raiz ?? (raiz = new XElement("cambios"));
        }
    }

    public static void Olvidar() { raiz = null; }

    public static XElement Buscar(string id) { return Raiz.Elements("opcion").FirstOrDefault(x => (string)x.Attribute("id") == id); }

    public static void Poner(string id, IEnumerable<XElement> valores)
    {
        Raiz.Add(new XElement("opcion", new XAttribute("id", id), new XAttribute("fecha", DateTime.Now.ToString("s")), valores));
        Escribir();
    }

    public static void Quitar(string id)
    {
        XElement e = Buscar(id);
        if (e != null) { e.Remove(); Escribir(); }
    }

    static void Escribir()
    {
        if (Entorno.Simulado) return;
        Directory.CreateDirectory(Path.GetDirectoryName(Archivo));
        string nuevo = Archivo + ".nuevo";
        Raiz.Save(nuevo);
        if (File.Exists(Archivo)) File.Replace(nuevo, Archivo, null); else File.Move(nuevo, Archivo);
    }
}

// ---------- Limpieza de archivos ----------

class Carpeta
{
    public string Ruta;
    /// Solo borra lo que lleve más de un día sin tocarse y no esté usando ningún programa.
    public bool SoloViejo;
    public Carpeta(string ruta, bool soloViejo = false) { Ruta = ruta; SoloViejo = soloViejo; }
}

static class Limpieza
{
    static bool EsEnlace(FileSystemInfo f) { return (f.Attributes & FileAttributes.ReparsePoint) != 0; }

    static bool Reciente(FileSystemInfo f)
    {
        DateTime limite = DateTime.UtcNow.AddDays(-1);
        return f.LastWriteTimeUtc > limite || f.CreationTimeUtc > limite;
    }

    static FileSystemInfo[] Hijos(DirectoryInfo d)
    {
        try { return d.GetFileSystemInfos(); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return new FileSystemInfo[0];
    }

    /// Una carpeta temporal se conserva entera si algo de dentro es reciente o está abierto.
    static bool Conservar(FileSystemInfo f, bool mirarUso)
    {
        if (EsEnlace(f)) return true;
        DirectoryInfo d = f as DirectoryInfo;
        if (d != null) return Hijos(d).Any(h => EsEnlace(h) ? false : Conservar(h, mirarUso));
        if (Reciente(f)) return true;
        if (!mirarUso) return false;
        try { using (((FileInfo)f).Open(FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete)) return false; }
        catch (IOException) { return true; }
        catch (UnauthorizedAccessException) { return false; }
    }

    static IEnumerable<FileSystemInfo> Borrables(Carpeta c, bool mirarUso)
    {
        DirectoryInfo d = new DirectoryInfo(c.Ruta);
        // Nunca se vacía la raíz de un disco ni una carpeta que en realidad sea un enlace a otra.
        if (!d.Exists || d.Parent == null || EsEnlace(d)) yield break;
        foreach (FileSystemInfo f in Hijos(d))
        {
            if (EsEnlace(f)) continue;
            if (c.SoloViejo && (Reciente(f) || Conservar(f, mirarUso))) continue;
            yield return f;
        }
    }

    static long Medir(FileSystemInfo f)
    {
        if (EsEnlace(f)) return 0;
        DirectoryInfo d = f as DirectoryInfo;
        if (d != null) return Hijos(d).Sum(h => Medir(h));
        try { return ((FileInfo)f).Length; } catch (IOException) { return 0; }
    }

    public static long Medir(IEnumerable<Carpeta> cs) { return cs.Sum(c => Borrables(c, false).Sum(f => Medir(f))); }

    static long Borrar(FileSystemInfo f)
    {
        if (EsEnlace(f)) return 0;
        long total = 0;
        try
        {
            DirectoryInfo d = f as DirectoryInfo;
            if (d != null)
            {
                foreach (FileSystemInfo h in Hijos(d)) total += Borrar(h);
                if (d.GetFileSystemInfos().Length == 0) d.Delete();
                return total;
            }
            long n = ((FileInfo)f).Length;
            if ((f.Attributes & FileAttributes.ReadOnly) != 0) f.Attributes = FileAttributes.Normal;
            f.Delete();
            return n;
        }
        // Lo que está en uso o protegido se deja como está.
        catch (IOException) { return total; }
        catch (UnauthorizedAccessException) { return total; }
    }

    public static long Vaciar(IEnumerable<Carpeta> cs)
    {
        if (Entorno.Simulado) return Medir(cs);
        long total = 0;
        foreach (Carpeta c in cs)
            foreach (FileSystemInfo f in Borrables(c, true)) total += Borrar(f);
        return total;
    }

    // Papelera

    [StructLayout(LayoutKind.Sequential)]
    struct InfoPapelera { public int Tamano; public long Bytes; public long Elementos; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHQueryRecycleBin(string raiz, ref InfoPapelera info);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHEmptyRecycleBin(IntPtr ventana, string raiz, uint opciones);

    public static long MedirPapelera()
    {
        InfoPapelera i = new InfoPapelera();
        i.Tamano = Marshal.SizeOf(i);
        return SHQueryRecycleBin(null, ref i) == 0 ? i.Bytes : 0;
    }

    public static long VaciarPapelera()
    {
        InfoPapelera i = new InfoPapelera();
        i.Tamano = Marshal.SizeOf(i);
        if (SHQueryRecycleBin(null, ref i) == 0 && i.Elementos == 0) return 0;
        if (!Entorno.Simulado)
        {
            int r = SHEmptyRecycleBin(IntPtr.Zero, null, 7);
            if (r != 0) throw new Win32Exception(r);
        }
        return i.Bytes;
    }
}

// ---------- Opciones ----------

enum Resultado { Pendiente, EnMarcha, Hecha, Omitida, Fallida }

class Opcion : INotifyPropertyChanged
{
    public string Id { get; set; }
    public string Pagina { get; set; }
    public string Titulo { get; set; }
    public string Que { get; set; }
    /// Lo que conviene saber antes de marcarla. Vacío si no tiene pegas.
    public string Ojo { get; set; }
    public string Nota { get; set; }
    public bool Recomendada, Admin, Reiniciar;
    public Func<bool> Disponible;

    // Un ajuste tiene Cambios (y se puede deshacer); una acción tiene Accion.
    public Cambio[] Cambios;
    public Func<string> Accion;
    public Func<long> Medida;
    public string Paquete;

    public event PropertyChangedEventHandler PropertyChanged;
    void Avisar(string p) { if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs(p)); }

    bool marcada, activa, deshacible, hechaYa;
    string tamano = "";
    Resultado resultado;
    string detalle = "";

    public bool Marcada
    {
        get { return marcada; }
        set { value = value && PuedeMarcar; if (value != marcada) { marcada = value; Avisar("Marcada"); } }
    }
    public bool EsAjuste { get { return Cambios != null; } }
    public bool Activa { get { return activa; } }
    public bool Deshacible { get { return deshacible; } }
    public bool FaltaAdmin { get { return Admin && !Entorno.Admin; } }
    public bool PuedeMarcar { get { return !activa && !FaltaAdmin && !hechaYa; } }

    public string Estado
    {
        get
        {
            if (deshacible) return "Activado";
            if (activa) return "Ya estaba así";
            if (hechaYa) return "Desinstalada";
            if (FaltaAdmin) return "Necesita administrador";
            return tamano;
        }
    }

    public string Etiquetas
    {
        get
        {
            List<string> t = new List<string>();
            if (Reiniciar) t.Add("Se nota al reiniciar");
            if (!string.IsNullOrEmpty(Nota)) t.Add(Nota);
            return string.Join("  ·  ", t);
        }
    }

    public Resultado Resultado { get { return resultado; } }
    public string Detalle { get { return detalle; } }
    public void PonerResultado(Resultado r, string d) { resultado = r; detalle = d; Avisar("Resultado"); Avisar("Detalle"); }

    public void Leer()
    {
        if (EsAjuste)
        {
            activa = Cambios.All(c => c.Activo());
            deshacible = Copia.Buscar(Id) != null;
        }
        Publicar();
    }

    public void Medir()
    {
        if (Medida == null) return;
        long n = Medida();
        tamano = n == 0 ? "Nada que borrar" : Entorno.Tamano(n);
        Avisar("Estado");
    }

    void Publicar()
    {
        if (!PuedeMarcar && marcada) { marcada = false; Avisar("Marcada"); }
        Avisar("Activa"); Avisar("Deshacible"); Avisar("PuedeMarcar"); Avisar("Estado");
    }

    /// Aplica el ajuste o ejecuta la acción. Devuelve qué ha pasado.
    public string Ejecutar()
    {
        if (!EsAjuste)
        {
            string r = Entorno.Simulado && Medida == null ? "Simulado" : Accion();
            if (Paquete != null) { hechaYa = true; Publicar(); }
            return r;
        }
        bool nueva = Copia.Buscar(Id) == null;
        if (nueva) Copia.Poner(Id, Cambios.Select(c => c.Guardar()).ToArray());
        try
        {
            foreach (Cambio c in Cambios) c.Aplicar();
            if (!Cambios.All(c => c.Activo())) throw new Exception("Windows no ha aceptado el cambio.");
        }
        catch (Exception)
        {
            // A medias no se queda: se vuelve a como estaba.
            if (nueva) try { Deshacer(); } catch (Exception) { }
            throw;
        }
        Avisos.Difundir(Id);
        return Reiniciar ? "Activado. Se notará al reiniciar" : "Activado";
    }

    public void Deshacer()
    {
        XElement copia = Copia.Buscar(Id);
        if (copia == null) return;
        XElement[] valores = copia.Elements().ToArray();
        if (valores.Length != Cambios.Length) throw new Exception("La copia no corresponde a este ajuste.");
        Exception fallo = null;
        for (int i = 0; i < valores.Length; i++)
            try { Cambios[i].Restaurar(valores[i]); } catch (Exception e) { fallo = e; }
        if (fallo != null) throw fallo;
        Copia.Quitar(Id);
        Avisos.Difundir(Id);
    }
}

/// Avisa a Windows de que hay ajustes nuevos, para que se vean sin reiniciar cuando es posible.
static class Avisos
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SendMessageTimeout(IntPtr v, uint msg, IntPtr w, string l, uint op, uint ms, out IntPtr r);
    [DllImport("user32.dll")]
    static extern bool SystemParametersInfo(uint accion, uint p, int[] datos, uint op);

    public static void Difundir(string id)
    {
        if (Entorno.Simulado || Reg.Prefijo != null) return;
        IntPtr r;
        foreach (string s in new[] { "ImmersiveColorSet", "TraySettings", "Policy" })
            SendMessageTimeout(new IntPtr(0xffff), 0x1A, IntPtr.Zero, s, 2, 300, out r);
        if (id != "raton") return;
        int[] m = new[] { "MouseThreshold1", "MouseThreshold2", "MouseSpeed" }
            .Select(n => { int x; int.TryParse(Convert.ToString(Reg.Leer("HKCU", @"Control Panel\Mouse", n)), out x); return x; }).ToArray();
        SystemParametersInfo(4, 0, m, 2);
    }
}

// ---------- Programas que se abren con Windows ----------

class ProgramaInicio : INotifyPropertyChanged
{
    public string Nombre { get; set; }
    public string Orden { get; set; }
    public string Raiz, ClaveAprobado, Valor;
    public event PropertyChangedEventHandler PropertyChanged;

    public bool PuedeCambiar { get { return Raiz == "HKCU" || Entorno.Admin; } }
    public string Quien { get { return Raiz == "HKCU" ? "Solo tu usuario" : "Todos los usuarios"; } }

    public bool Encendido
    {
        // Es el mismo interruptor que usa el Administrador de tareas.
        get { byte[] b = Reg.Leer(Raiz, ClaveAprobado, Valor) as byte[]; return b == null || b.Length == 0 || (b[0] & 1) == 0; }
        set
        {
            byte[] b = new byte[12];
            b[0] = (byte)(value ? 2 : 3);
            if (!value) BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(b, 4);
            Reg.Escribir(Raiz, ClaveAprobado, Valor, b, RegistryValueKind.Binary);
            if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs("Encendido"));
        }
    }

    public static List<ProgramaInicio> Leer()
    {
        const string cv = @"Software\Microsoft\Windows\CurrentVersion\";
        const string ap = cv + @"Explorer\StartupApproved\";
        List<ProgramaInicio> l = new List<ProgramaInicio>();
        Action<string, string, string> claves = delegate(string raiz, string clave, string aprobado)
        {
            foreach (string n in Reg.Nombres(raiz, clave))
            {
                string orden = Convert.ToString(Reg.Leer(raiz, clave, n));
                if (n == "" || orden == "") continue;
                l.Add(new ProgramaInicio { Nombre = n, Orden = orden, Raiz = raiz, ClaveAprobado = ap + aprobado, Valor = n });
            }
        };
        claves("HKCU", cv + "Run", "Run");
        claves("HKLM", cv + "Run", "Run");
        claves("HKLM", @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", "Run32");
        Action<string, Environment.SpecialFolder> carpeta = delegate(string raiz, Environment.SpecialFolder c)
        {
            string ruta = Environment.GetFolderPath(c);
            if (!Directory.Exists(ruta)) return;
            foreach (string f in Directory.GetFiles(ruta))
                if (!f.EndsWith("desktop.ini", StringComparison.OrdinalIgnoreCase))
                    l.Add(new ProgramaInicio { Nombre = Path.GetFileNameWithoutExtension(f), Orden = f, Raiz = raiz, ClaveAprobado = ap + "StartupFolder", Valor = Path.GetFileName(f) });
        };
        carpeta("HKCU", Environment.SpecialFolder.Startup);
        carpeta("HKLM", Environment.SpecialFolder.CommonStartup);
        return l.OrderBy(p => p.Nombre, StringComparer.CurrentCultureIgnoreCase).ToList();
    }
}
