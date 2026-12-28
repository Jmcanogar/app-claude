// Cuenta los fotogramas que cada programa manda a la pantalla, escuchando el registro de Windows (ETW).
// No entra en los juegos. Windows pide permiso de administrador, así que lo hace un proceso aparte.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

class Contador : IDisposable
{
    const string Sesion = "MonitorEnPantallaFps";
    static readonly Guid Dxgi = new Guid("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9"), D3d9 = new Guid("783ACA0A-790E-4D7F-8451-AA850511C6B9"), Nucleo = new Guid("802EC45A-1E99-4B83-9920-87C98277BA9D");

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] static extern int StartTrace(out long h, string n, IntPtr p);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] static extern int ControlTrace(long h, string n, IntPtr p, int que);
    [DllImport("advapi32.dll")] static extern int EnableTraceEx2(long h, ref Guid g, int que, byte nivel, ulong alguna, ulong todas, int espera, IntPtr p);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "OpenTraceW")] static extern ulong OpenTrace(IntPtr l);
    [DllImport("advapi32.dll")] static extern int ProcessTrace(ulong[] h, int n, IntPtr a, IntPtr b);
    [DllImport("advapi32.dll")] static extern int CloseTrace(ulong h);
    delegate void AlLlegar(IntPtr e);

    readonly AlLlegar alLlegar;   // se guarda para que no se libere mientras Windows la usa
    readonly object llave = new object();
    // Dos cuentas por programa: la de DirectX y la del núcleo, que vale para Vulkan y OpenGL.
    readonly Dictionary<int, Queue<long>>[] cuentas = { new Dictionary<int, Queue<long>>(), new Dictionary<int, Queue<long>>() };
    long sesion;
    ulong lectura;

    static IntPtr Vacio(int n) { IntPtr p = Marshal.AllocHGlobal(n); for (int i = 0; i < n; i++) Marshal.WriteByte(p, i, 0); return p; }

    static IntPtr Propiedades()
    {
        const int n = 120 + 512;
        IntPtr p = Vacio(n);
        Marshal.WriteInt32(p, 0, n); Marshal.WriteInt32(p, 40, 1); Marshal.WriteInt32(p, 44, 0x20000);
        Marshal.WriteInt32(p, 48, 64); Marshal.WriteInt32(p, 64, 0x100); Marshal.WriteInt32(p, 68, 1); Marshal.WriteInt32(p, 116, 120);
        return p;
    }

    static int Orden(long h, int que) { IntPtr p = Propiedades(); try { return ControlTrace(h, Sesion, p, que); } finally { Marshal.FreeHGlobal(p); } }

    public Contador()
    {
        alLlegar = Llega;
        Orden(0, 1);   // por si quedó abierta de otra vez
        IntPtr p = Propiedades();
        int r = StartTrace(out sesion, Sesion, p);
        Marshal.FreeHGlobal(p);
        if (r != 0) throw new Win32Exception(r);
        try
        {
            Activar(Dxgi, 0, 42, 55); Activar(D3d9, 0, 1); Activar(Nucleo, 0x8000001, 184);
            IntPtr l = Vacio(448), n = Marshal.StringToHGlobalUni(Sesion);
            Marshal.WriteIntPtr(l, 8, n); Marshal.WriteInt32(l, 28, 0x10000100);
            Marshal.WriteIntPtr(l, 424, Marshal.GetFunctionPointerForDelegate(alLlegar));
            lectura = OpenTrace(l);
            int error = Marshal.GetLastWin32Error();
            Marshal.FreeHGlobal(l); Marshal.FreeHGlobal(n);
            if (lectura == ulong.MaxValue) throw new Win32Exception(error);
        }
        catch { Orden(sesion, 1); throw; }
        new Thread(() => ProcessTrace(new[] { lectura }, 1, IntPtr.Zero, IntPtr.Zero)) { IsBackground = true }.Start();
    }

    /// Solo se piden los avisos de "fotograma enviado", para no gastar.
    void Activar(Guid g, ulong clave, params short[] ids)
    {
        IntPtr f = Vacio(4 + 2 * ids.Length), d = Vacio(16), p = Vacio(48);
        Marshal.WriteByte(f, 0, 1); Marshal.WriteInt16(f, 2, (short)ids.Length);
        for (int i = 0; i < ids.Length; i++) Marshal.WriteInt16(f, 4 + 2 * i, ids[i]);
        Marshal.WriteInt64(d, 0, f.ToInt64()); Marshal.WriteInt32(d, 8, 4 + 2 * ids.Length); Marshal.WriteInt32(d, 12, unchecked((int)0x80000200));
        Marshal.WriteInt32(p, 0, 2); Marshal.WriteIntPtr(p, 32, d); Marshal.WriteInt32(p, 40, 1);
        int r = EnableTraceEx2(sesion, ref g, 1, 5, clave, 0, 0, p);
        Marshal.FreeHGlobal(p); Marshal.FreeHGlobal(d); Marshal.FreeHGlobal(f);
        if (r != 0) throw new Win32Exception(r);
    }

    void Llega(IntPtr e)
    {
        int pid = Marshal.ReadInt32(e, 12), id = Marshal.ReadInt16(e, 40);
        bool nucleo = Marshal.ReadInt32(e, 24) == unchecked((int)0x802EC45A);
        if (!nucleo && id == 42 && Marshal.ReadInt16(e, 86) >= 12 && (Marshal.ReadInt32(Marshal.ReadIntPtr(e, 96), 8) & 1) != 0) return;   // solo tantea, no dibuja
        if (!nucleo && id != 42 && id != 55 && id != 1 || nucleo && id != 184) return;
        Anotar(nucleo ? 1 : 0, pid, Marshal.ReadInt64(e, 16));
    }

    void Anotar(int cual, int pid, long t)
    {
        lock (llave)
        {
            Queue<long> q;
            if (!cuentas[cual].TryGetValue(pid, out q)) cuentas[cual][pid] = q = new Queue<long>();
            q.Enqueue(t);
            while (q.Count > 0 && t - q.Peek() > 100000000) q.Dequeue();   // diez segundos, para los tirones
        }
    }

    /// Fotogramas por segundo del último segundo. "tiempos" va en décimas de microsegundo.
    public static int Calcular(IEnumerable<long> tiempos, long ahora)
    {
        List<long> l = tiempos.ToList();
        if (l.Count == 0) return 0;
        l.Sort();
        long fin = l[l.Count - 1];
        l.RemoveAll(x => fin - x > 10000000);
        if (l.Count < 2) return 0;
        if (ahora - l[l.Count - 1] > 15000000 || l[l.Count - 1] == l[0]) return 0;
        return (int)Math.Round((l.Count - 1) * 1e7 / (l[l.Count - 1] - l[0]));
    }

    /// FPS del 1 % de fotogramas más lentos de los últimos diez segundos: donde se notan los tirones.
    public static int Bajos(IEnumerable<long> tiempos)
    {
        List<long> l = tiempos.ToList();
        if (l.Count < 100) return 0;
        l.Sort();
        List<long> huecos = l.Skip(1).Zip(l, (x, y) => x - y).OrderByDescending(x => x).ToList();
        double lento = huecos.Take(Math.Max(1, huecos.Count / 100)).Average();
        return lento <= 0 ? 0 : (int)Math.Round(1e7 / lento);
    }

    public int De(int pid, out int bajos)
    {
        bajos = 0;
        Orden(sesion, 3);   // que Windows entregue ya lo que tenga guardado
        long ahora = DateTime.UtcNow.ToFileTimeUtc();
        lock (llave)
            foreach (Dictionary<int, Queue<long>> c in cuentas)
            {
                foreach (int viejo in c.Where(x => x.Value.Count == 0 || ahora - x.Value.Last() > 50000000).Select(x => x.Key).ToList()) c.Remove(viejo);
                Queue<long> q;
                int f = c.TryGetValue(pid, out q) ? Calcular(q, ahora) : 0;
                if (f > 0) { bajos = Bajos(q); return f; }
            }
        return 0;
    }

    /// Lo que cuenta cada programa por DirectX y por el núcleo. Solo para las pruebas.
    string Resumen()
    {
        long ahora = DateTime.UtcNow.ToFileTimeUtc();
        lock (llave) return string.Join(" | ", cuentas.Select((c, i) => (i == 0 ? "DirectX: " : "núcleo: ") + string.Join(", ", c.Select(x => x.Key + "=" + Calcular(x.Value, ahora)))));
    }

    public void Dispose() { Orden(sesion, 1); CloseTrace(lectura); }

    /// Proceso con permiso: manda los FPS del programa de delante hasta que la app se cierre.
    public static int Ayudante(string tubo, int fijo)
    {
        using (NamedPipeClientStream p = new NamedPipeClientStream(".", tubo, PipeDirection.Out))
        {
            p.Connect(10000);
            Contador c;
            try { c = new Contador(); } catch (Win32Exception) { return 5; }
            using (c)
            using (StreamWriter w = new StreamWriter(p) { AutoFlush = true })
                try { while (true) { Thread.Sleep(500); int b, f = c.De(fijo != 0 ? fijo : Delante.Pid(), out b); w.WriteLine(f + " " + b); if (fijo != 0) w.WriteLine("#" + c.Resumen()); } }
                catch (IOException) { return 0; }
        }
    }
}

/// El lado de la app: abre el proceso con permiso y recibe sus datos.
class Fps : IDisposable
{
    NamedPipeServerStream tubo;
    volatile int valor, bajos;
    volatile bool activo;
    public bool Activo { get { return activo; } }
    /// Para las pruebas: contar siempre este programa, esté o no delante.
    public int Fijo;
    public string Detalle = "";
    public int Valor { get { return valor; } }
    public int Bajos { get { return bajos; } }
    public event Action Cambia;

    void Avisar(bool si) { activo = si; valor = bajos = 0; if (Cambia != null) Cambia(); }

    volatile bool conectado, falla;
    /// Con el permiso guardado no hay que preguntar. Si aun así no funcionase, se vuelve a pedir como siempre.
    public bool Libre { get { return !falla && Permiso.EnSesion; } }

    /// Devuelve false si no se da permiso.
    public bool Empezar()
    {
        if (tubo != null) return true;
        string n = "MonitorEnPantalla-" + Guid.NewGuid().ToString("N");
        NamedPipeServerStream t = new NamedPipeServerStream(n, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        bool libre = Libre;
        ProcessStartInfo i = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, "--fps " + n + " " + Fijo) { UseShellExecute = !libre, WindowStyle = ProcessWindowStyle.Hidden };
        if (!libre) i.Verb = "runas";
        try { using (Process.Start(i)) { } }
        catch (Win32Exception) { t.Dispose(); return false; }
        tubo = t;
        new Thread(() =>
        {
            try
            {
                conectado = false;
                IAsyncResult r = t.BeginWaitForConnection(null, null);
                if (!r.AsyncWaitHandle.WaitOne(15000)) return;
                t.EndWaitForConnection(r);
                using (StreamReader s = new StreamReader(t))
                {
                    string l;
                    while ((l = s.ReadLine()) != null) { conectado = true; if (!activo) Avisar(true); if (l.StartsWith("#")) { Detalle = l; continue; } string[] p = l.Split(' '); valor = int.Parse(p[0]); bajos = int.Parse(p[1]); }
                }
            }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
            finally { t.Dispose(); if (libre && !conectado) falla = true; if (tubo == t) tubo = null; Avisar(false); }
        }) { IsBackground = true }.Start();
        return true;
    }

    public void Dispose() { NamedPipeServerStream t = tubo; tubo = null; if (t != null) t.Dispose(); }
}
