// Permiso para contar FPS sin que Windows pregunte cada vez: mete al usuario en el grupo de Windows
// "Usuarios del registro de rendimiento", pensado para esto. Hace falta ser administrador una vez, y volver a iniciar sesión.
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;

static class Permiso
{
    static readonly SecurityIdentifier Grupo = new SecurityIdentifier("S-1-5-32-559");

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)] static extern int NetLocalGroupAddMembers(string s, string g, int nivel, ref IntPtr sid, int n);
    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)] static extern int NetLocalGroupDelMembers(string s, string g, int nivel, ref IntPtr sid, int n);
    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)] static extern int NetLocalGroupGetMembers(string s, string g, int nivel, out IntPtr b, int max, out int n, out int total, IntPtr sigue);
    [DllImport("netapi32.dll")] static extern int NetApiBufferFree(IntPtr b);

    /// El nombre del grupo cambia con el idioma de Windows.
    public static string Nombre { get { string n = Grupo.Translate(typeof(NTAccount)).Value; return n.Substring(n.IndexOf('\\') + 1); } }

    /// Si ya vale en esta sesión de Windows.
    public static bool EnSesion { get { using (WindowsIdentity i = WindowsIdentity.GetCurrent()) return i.Groups != null && i.Groups.Contains(Grupo); } }

    /// Si está dado, aunque falte volver a iniciar sesión.
    public static bool Dado
    {
        get
        {
            IntPtr b;
            int n, t;
            if (NetLocalGroupGetMembers(null, Nombre, 0, out b, -1, out n, out t, IntPtr.Zero) != 0) return EnSesion;
            try { using (WindowsIdentity yo = WindowsIdentity.GetCurrent()) return Enumerable.Range(0, n).Any(i => new SecurityIdentifier(Marshal.ReadIntPtr(b, i * IntPtr.Size)).Equals(yo.User)); }
            finally { NetApiBufferFree(b); }
        }
    }

    /// Se ejecuta con permiso de administrador. El usuario va por parámetro: quien da el permiso puede ser otro.
    public static int Cambiar(bool poner, string sid)
    {
        byte[] s = new byte[SecurityIdentifier.MaxBinaryLength];
        new SecurityIdentifier(sid).GetBinaryForm(s, 0);
        GCHandle h = GCHandle.Alloc(s, GCHandleType.Pinned);
        try
        {
            IntPtr p = h.AddrOfPinnedObject();
            int r = poner ? NetLocalGroupAddMembers(null, Nombre, 0, ref p, 1) : NetLocalGroupDelMembers(null, Nombre, 0, ref p, 1);
            return r == 1378 || r == 1377 ? 0 : r;   // ya estaba, o ya no estaba
        }
        finally { h.Free(); }
    }

    /// Pide permiso de administrador y hace el cambio. Devuelve false si se rechaza o falla.
    public static bool Pedir(bool poner)
    {
        string sid;
        using (WindowsIdentity i = WindowsIdentity.GetCurrent()) sid = i.User.Value;
        try
        {
            using (Process p = Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, "--permiso " + (poner ? "poner " : "quitar ") + sid) { Verb = "runas", UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden }))
            { p.WaitForExit(); return p.ExitCode == 0; }
        }
        catch (Win32Exception) { return false; }
    }
}
