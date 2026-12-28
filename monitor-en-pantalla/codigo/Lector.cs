// Lee los datos del PC con lo que ya da Windows: ni controladores ni nada dentro de los juegos.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

/// Nivel: 0 normal, 1 alto, 2 demasiado alto.
class Dato { public string Texto; public int Nivel; public Dato(string t, int n) { Texto = t; Nivel = n; } }

class Tipo
{
    public string Id, Nombre, Corto, Ancho;
    public static readonly Tipo[] Todos =
    {
        N("fps", "FPS", "FPS", "000"),
        N("bajos", "FPS en los tirones (1 % más bajo)", "1 % bajo", "000"),
        N("gpu", "Uso de la gráfica", "Gráfica", "100 %"),
        N("gputemp", "Temperatura de la gráfica", "Temp. gráfica", "100 °C"),
        N("vram", "Memoria de la gráfica", "Mem. gráfica", "00,0 / 00 GB"),
        N("gpuv", "Velocidad de la gráfica", "Vel. gráfica", "0,0 GHz"),
        N("gpuw", "Consumo de la gráfica", "Consumo", "000 W"),
        N("gpufan", "Ventilador de la gráfica", "Ventilador", "100 %"),
        N("cpu", "Uso del procesador", "Procesador", "100 %"),
        N("cpuv", "Velocidad del procesador", "Velocidad", "0,0 GHz"),
        N("ram", "Memoria RAM", "RAM", "00,0 / 00 GB"),
        N("ping", "Ping (retraso de internet)", "Ping", "000 ms"),
        N("red", "Descarga de internet", "Descarga", "000,0 MB/s"),
        N("subida", "Subida a internet", "Subida", "000,0 MB/s"),
        N("disco", "Uso del disco", "Disco", "100 %"),
        N("libre", "Espacio libre en C:", "Libre en C:", "0000 GB"),
        N("tiempo", "Tiempo jugando", "Jugando", "0 h 00 min"),
        N("hora", "Hora", "Hora", "00:00"),
        N("fecha", "Fecha", "Fecha", "mié 00 sept"),
        N("encendido", "Tiempo con el PC encendido", "Encendido", "00 h 00 min"),
        N("bateria", "Batería", "Batería", "100 %")
    };
    static Tipo N(string i, string n, string c, string a) { return new Tipo { Id = i, Nombre = n, Corto = c, Ancho = a }; }
}

class Lector : IDisposable
{
    // ----- Contadores de Windows -----
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhOpenQuery(string f, IntPtr u, out IntPtr q);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhAddEnglishCounter(IntPtr q, string c, IntPtr u, out IntPtr h);
    [DllImport("pdh.dll")] static extern int PdhCollectQueryData(IntPtr q);
    [DllImport("pdh.dll")] static extern int PdhCloseQuery(IntPtr q);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhGetFormattedCounterArray(IntPtr c, int formato, ref int bytes, out int n, IntPtr b);

    static List<KeyValuePair<string, double>> Valores(IntPtr c)
    {
        List<KeyValuePair<string, double>> l = new List<KeyValuePair<string, double>>();
        int bytes = 0, n;
        if (c == IntPtr.Zero) return l;
        PdhGetFormattedCounterArray(c, 0x8200, ref bytes, out n, IntPtr.Zero);   // decimales, sin recortar a 100
        if (bytes == 0) return l;
        IntPtr b = Marshal.AllocHGlobal(bytes);
        try
        {
            if (PdhGetFormattedCounterArray(c, 0x8200, ref bytes, out n, b) != 0) return l;
            for (int i = 0; i < n; i++)
            {
                IntPtr e = b + i * 24;
                if (Marshal.ReadInt32(e, 8) <= 1) l.Add(new KeyValuePair<string, double>(Marshal.PtrToStringUni(Marshal.ReadIntPtr(e)), BitConverter.Int64BitsToDouble(Marshal.ReadInt64(e, 16))));
            }
        }
        finally { Marshal.FreeHGlobal(b); }
        return l;
    }

    // ----- Gráfica -----
    [StructLayout(LayoutKind.Sequential)] struct Enumerar { public int N; public IntPtr P; }
    [StructLayout(LayoutKind.Sequential)] struct Pregunta { public uint H; public int Tipo; public IntPtr P; public int Bytes; }
    [DllImport("gdi32.dll")] static extern int D3DKMTEnumAdapters2(ref Enumerar e);
    [DllImport("gdi32.dll")] static extern int D3DKMTQueryAdapterInfo(ref Pregunta p);
    [DllImport("gdi32.dll")] static extern int D3DKMTCloseAdapter(ref uint h);

    static bool Preguntar(uint h, int tipo, int bytes, Action<IntPtr> leer)
    {
        IntPtr p = Marshal.AllocHGlobal(bytes);
        try
        {
            for (int i = 0; i < bytes; i++) Marshal.WriteByte(p, i, 0);
            Pregunta q = new Pregunta { H = h, Tipo = tipo, P = p, Bytes = bytes };
            if (D3DKMTQueryAdapterInfo(ref q) != 0) return false;
            leer(p);
            return true;
        }
        finally { Marshal.FreeHGlobal(p); }
    }

    uint grafica;
    long memoriaGrafica;
    string luid;
    public string NombreGrafica = "";

    /// Con varias gráficas se mira la que más memoria propia tiene, que es la de los juegos.
    void BuscarGrafica()
    {
        IntPtr p = Marshal.AllocHGlobal(20 * 32);
        try
        {
            Enumerar e = new Enumerar { N = 32, P = p };
            if (D3DKMTEnumAdapters2(ref e) != 0) return;
            for (int i = 0; i < e.N; i++)
            {
                uint h = (uint)Marshal.ReadInt32(p, i * 20);
                long m = 0;
                Preguntar(h, 3, 24, x => m = Marshal.ReadInt64(x));
                if (m > memoriaGrafica)
                {
                    if (grafica != 0) D3DKMTCloseAdapter(ref grafica);
                    grafica = h; memoriaGrafica = m;
                    luid = string.Format("luid_0x{0:X8}_0x{1:X8}", Marshal.ReadInt32(p, i * 20 + 8), Marshal.ReadInt32(p, i * 20 + 4));
                }
                else D3DKMTCloseAdapter(ref h);
            }
            if (grafica != 0) Preguntar(grafica, 8, 2080, x => NombreGrafica = Marshal.PtrToStringUni(x));
        }
        finally { Marshal.FreeHGlobal(p); }
    }

    // ----- NVIDIA: consumo, ventilador y velocidad, que Windows no da -----
    [DllImport("nvml.dll")] static extern int nvmlInit_v2();
    [DllImport("nvml.dll")] static extern int nvmlShutdown();
    [DllImport("nvml.dll")] static extern int nvmlDeviceGetHandleByIndex_v2(int i, out IntPtr d);
    [DllImport("nvml.dll")] static extern int nvmlDeviceGetPowerUsage(IntPtr d, out int mw);
    [DllImport("nvml.dll")] static extern int nvmlDeviceGetFanSpeed(IntPtr d, out int p);
    [DllImport("nvml.dll")] static extern int nvmlDeviceGetClockInfo(IntPtr d, int cual, out int mhz);
    IntPtr nvidia;

    void BuscarNvidia()
    {
        if (NombreGrafica.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) < 0) return;
        try { if (nvmlInit_v2() == 0 && nvmlDeviceGetHandleByIndex_v2(0, out nvidia) != 0) nvidia = IntPtr.Zero; }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
    }

    // ----- Memoria -----
    [StructLayout(LayoutKind.Sequential)] struct Memoria { public int Largo, Uso; public long Total, Libre, a, b, c, d, e; }
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref Memoria m);

    /// La que tiene puesta el PC; Windows reserva un poco y si no saldrían 15 en vez de 16.
    [DllImport("kernel32.dll")] static extern bool GetPhysicallyInstalledSystemMemory(out long kb);
    long instalada;

    readonly IntPtr consulta, cGpu, cVram, cCpu, cPerf, cBase, cDisco;
    long bajados = -1, subidos;
    DateTime cuando;
    volatile int ping = -1;
    volatile bool pidiendo;

    public Lector()
    {
        BuscarGrafica();
        BuscarNvidia();
        GetPhysicallyInstalledSystemMemory(out instalada);
        PdhOpenQuery(null, IntPtr.Zero, out consulta);
        if (luid != null)
        {
            PdhAddEnglishCounter(consulta, @"\GPU Engine(*)\Utilization Percentage", IntPtr.Zero, out cGpu);
            PdhAddEnglishCounter(consulta, @"\GPU Adapter Memory(*)\Dedicated Usage", IntPtr.Zero, out cVram);
        }
        PdhAddEnglishCounter(consulta, @"\Processor Information(_Total)\% Processor Utility", IntPtr.Zero, out cCpu);
        PdhAddEnglishCounter(consulta, @"\Processor Information(_Total)\% Processor Performance", IntPtr.Zero, out cPerf);
        PdhAddEnglishCounter(consulta, @"\Processor Information(_Total)\Processor Frequency", IntPtr.Zero, out cBase);
        PdhAddEnglishCounter(consulta, @"\PhysicalDisk(_Total)\% Idle Time", IntPtr.Zero, out cDisco);
        PdhCollectQueryData(consulta);
    }

    static string Gb(double bytes) { return (bytes / 1073741824).ToString("0.0", Base.Es); }
    static Dato Porciento(double v, int alto, int mucho) { int n = (int)Math.Round(Math.Max(0, Math.Min(100, v))); return new Dato(n + " %", n >= mucho ? 2 : n >= alto ? 1 : 0); }
    static double? Uno(IntPtr c) { List<KeyValuePair<string, double>> l = Valores(c); return l.Count == 0 ? (double?)null : l[0].Value; }

    /// Los datos que no se pueden leer en este PC no salen.
    public Dictionary<string, Dato> Leer(bool conPing)
    {
        Dictionary<string, Dato> d = new Dictionary<string, Dato>();
        PdhCollectQueryData(consulta);
        if (luid != null)
        {
            // Cada programa cuenta por su lado: se suman por motor y manda el motor más cargado, como en el Administrador de tareas.
            Dictionary<string, double> motores = new Dictionary<string, double>();
            foreach (KeyValuePair<string, double> v in Valores(cGpu))
            {
                if (v.Key.IndexOf(luid, StringComparison.OrdinalIgnoreCase) < 0) continue;
                string m = Regex.Match(v.Key, @"phys_\d+_eng_\d+").Value;
                double s; motores.TryGetValue(m, out s); motores[m] = s + v.Value;
            }
            if (motores.Count > 0) d["gpu"] = Porciento(motores.Values.Max(), 101, 101);
            List<KeyValuePair<string, double>> usada = Valores(cVram).Where(v => v.Key.IndexOf(luid, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            if (usada.Count > 0 && memoriaGrafica > 1L << 29)
            {
                double u = usada.Sum(v => v.Value);
                d["vram"] = new Dato(Gb(u) + " / " + Math.Round(memoriaGrafica / 1073741824.0) + " GB", u > memoriaGrafica * .97 ? 2 : u > memoriaGrafica * .9 ? 1 : 0);
            }
            int t = 0;
            Preguntar(grafica, 62, 64, x => t = Marshal.ReadInt32(x, 56));
            if (t > 0 && t < 1500) { int g = (int)Math.Round(t / 10.0); d["gputemp"] = new Dato(g + " °C", g >= 87 ? 2 : g >= 80 ? 1 : 0); }
        }
        if (nvidia != IntPtr.Zero)
        {
            int n;
            if (nvmlDeviceGetPowerUsage(nvidia, out n) == 0) d["gpuw"] = new Dato(Math.Round(n / 1000.0) + " W", 0);
            if (nvmlDeviceGetFanSpeed(nvidia, out n) == 0) d["gpufan"] = new Dato(n + " %", 0);
            if (nvmlDeviceGetClockInfo(nvidia, 0, out n) == 0) d["gpuv"] = new Dato((n / 1000.0).ToString("0.0", Base.Es) + " GHz", 0);
        }
        double? quieto = Uno(cDisco);
        if (quieto != null) d["disco"] = Porciento(100 - quieto.Value, 90, 101);
        try { long l = new System.IO.DriveInfo("C").AvailableFreeSpace; d["libre"] = new Dato(Math.Round(l / 1073741824.0) + " GB", l < 5L << 30 ? 2 : l < 15L << 30 ? 1 : 0); }
        catch (System.IO.IOException) { }
        double? cpu = Uno(cCpu), perf = Uno(cPerf), ba = Uno(cBase);
        if (cpu != null) d["cpu"] = Porciento(cpu.Value, 85, 95);
        if (perf != null && ba != null && ba > 0) d["cpuv"] = new Dato((perf.Value * ba.Value / 100000).ToString("0.0", Base.Es) + " GHz", 0);

        Memoria r = new Memoria { Largo = 64 };
        if (GlobalMemoryStatusEx(ref r)) d["ram"] = new Dato(Gb(r.Total - r.Libre) + " / " + Math.Round(instalada > 0 ? instalada / 1048576.0 : r.Total / 1073741824.0) + " GB", r.Uso >= 95 ? 2 : r.Uso >= 88 ? 1 : 0);

        long b = 0, su = 0;
        foreach (NetworkInterface i in NetworkInterface.GetAllNetworkInterfaces())
            // Solo tarjetas con salida a internet: las virtuales repetirían la cuenta.
            if (i.OperationalStatus == OperationalStatus.Up && i.NetworkInterfaceType != NetworkInterfaceType.Loopback && i.NetworkInterfaceType != NetworkInterfaceType.Tunnel
                && i.GetIPProperties().GatewayAddresses.Any(g => g.Address.ToString() != "0.0.0.0" && g.Address.ToString() != "::")) { IPInterfaceStatistics x = i.GetIPStatistics(); b += x.BytesReceived; su += x.BytesSent; }
        DateTime ahora = DateTime.UtcNow;
        if (bajados >= 0 && b >= bajados && su >= subidos && ahora > cuando)
        {
            double s = (ahora - cuando).TotalSeconds * 1e6;
            d["red"] = new Dato(((b - bajados) / s).ToString("0.0", Base.Es) + " MB/s", 0); d["subida"] = new Dato(((su - subidos) / s).ToString("0.0", Base.Es) + " MB/s", 0);
        }
        bajados = b; subidos = su; cuando = ahora;

        if (conPing)
        {
            if (ping >= 0) d["ping"] = new Dato(ping + " ms", ping >= 150 ? 2 : ping >= 80 ? 1 : 0);
            else if (ping == -2) d["ping"] = new Dato("sin red", 2);
            Pedir();
        }
        else ping = -1;
        d["hora"] = new Dato(DateTime.Now.ToString("HH:mm"), 0);
        d["fecha"] = new Dato(DateTime.Now.ToString("ddd d MMM", Base.Es).Replace(".", ""), 0);
        d["encendido"] = new Dato(Duracion(TimeSpan.FromMilliseconds(GetTickCount64())), 0);
        System.Windows.Forms.PowerStatus e = System.Windows.Forms.SystemInformation.PowerStatus;
        if ((e.BatteryChargeStatus & (System.Windows.Forms.BatteryChargeStatus.NoSystemBattery | System.Windows.Forms.BatteryChargeStatus.Unknown)) == 0 && e.BatteryLifePercent <= 1)
        {
            int v = (int)Math.Round(e.BatteryLifePercent * 100);
            d["bateria"] = new Dato(v + " %", e.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online ? 0 : v <= 10 ? 2 : v <= 20 ? 1 : 0);
        }
        return d;
    }

    [DllImport("kernel32.dll")] static extern ulong GetTickCount64();
    public static string Duracion(TimeSpan t) { return t.TotalHours >= 1 ? (int)t.TotalHours + " h " + t.Minutes.ToString("00") + " min" : t.Minutes + " min"; }

    void Pedir()
    {
        if (pidiendo) return;
        pidiendo = true;
        Ping p = new Ping();
        p.PingCompleted += (s, e) => { ping = e.Error == null && e.Reply != null && e.Reply.Status == IPStatus.Success ? (int)e.Reply.RoundtripTime : -2; pidiendo = false; p.Dispose(); };
        // 8.8.8.8 y no 1.1.1.1: algunos routers contestan ellos mismos a esa y saldría siempre 0.
        try { p.SendAsync("8.8.8.8", 2000, null); }
        catch (Exception x) { if (!(x is PingException || x is InvalidOperationException)) throw; ping = -2; pidiendo = false; p.Dispose(); }
    }

    public void Dispose() { PdhCloseQuery(consulta); if (nvidia != IntPtr.Zero) nvmlShutdown(); if (grafica != 0) D3DKMTCloseAdapter(ref grafica); }
}

/// Qué hay delante: sirve para saber si se está jugando y en qué pantalla.
static class Delante
{
    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int X, Y, X2, Y2; }
    [StructLayout(LayoutKind.Sequential)] struct Pantalla { public int Largo; public Rect Todo, Util; public int F; }
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr v, out Rect r);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr v, int f);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr m, ref Pantalla p);
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr v, out int pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr v, StringBuilder s, int n);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr Estilo(IntPtr v, int i);
    /// Una ventana normal maximizada también tapa la pantalla si la barra de tareas se esconde: tiene título y los juegos no.
    static bool Maximizada(IntPtr v) { long e = Estilo(v, -16).ToInt64(); return (e & 0x1000000) != 0 && (e & 0xC00000) == 0xC00000; }

    public static int Pid() { int p; GetWindowThreadProcessId(GetForegroundWindow(), out p); return p; }

    static Pantalla De(IntPtr v) { Pantalla p = new Pantalla { Largo = 40 }; GetMonitorInfo(MonitorFromWindow(v, 1), ref p); return p; }

    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr h, IntPtr r, CadaPantalla f, IntPtr d);
    delegate bool CadaPantalla(IntPtr m, IntPtr h, IntPtr r, IntPtr d);

    /// La primera pantalla distinta de esa zona, o la misma si solo hay una.
    public static Rect Otra(Rect zona)
    {
        Rect s = zona;
        bool hay = false;
        CadaPantalla f = (m, h, r, d) =>
        {
            Pantalla p = new Pantalla { Largo = 40 };
            if (!hay && GetMonitorInfo(m, ref p) && (zona.X < p.Todo.X || zona.X >= p.Todo.X2 || zona.Y < p.Todo.Y || zona.Y >= p.Todo.Y2)) { s = p.Util; hay = true; }
            return true;
        };
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, f, IntPtr.Zero);
        return s;
    }

    /// Zona útil de la pantalla en la que está la ventana de delante.
    public static Rect Zona() { return De(GetForegroundWindow()).Util; }

    /// Devuelve el pid si la ventana de delante ocupa toda la pantalla, o 0. "zona" es donde va el panel.
    public static int Completa(out Rect zona)
    {
        IntPtr v = GetForegroundWindow();
        Rect r;
        int pid;
        if (v != IntPtr.Zero && GetWindowRect(v, out r))
        {
            GetWindowThreadProcessId(v, out pid);
            StringBuilder c = new StringBuilder(64);
            GetClassName(v, c, 64);
            Pantalla p = De(v);
            string n = c.ToString();
            if (!Maximizada(v) && r.X <= p.Todo.X && r.Y <= p.Todo.Y && r.X2 >= p.Todo.X2 && r.Y2 >= p.Todo.Y2 && n != "Progman" && n != "WorkerW" && !n.StartsWith("Windows.UI.Core") && n != "XamlExplorerHostIslandWindow")
            { zona = p.Todo; return pid; }
        }
        zona = De(IntPtr.Zero).Util;
        return 0;
    }
}
