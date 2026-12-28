// Encuentra los juegos instalados mirando las tiendas y la lista que lleva el propio Windows. Solo lee.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

class Juego
{
    /// Trozo de la ruta del programa, en minúsculas: su carpeta o el nombre de su .exe.
    public string Clave, Nombre, Origen;
    public bool Puesto = true, AMano;
    public bool Es(string ruta) { return ruta != null && ruta.ToLowerInvariant().Contains(Clave); }
}

static class Juegos
{
    static string Carpeta(string r) { return Path.GetFullPath(r.Replace('/', '\\')).TrimEnd('\\').ToLowerInvariant() + "\\"; }
    static string Sin(string r) { return r.Replace(@"\\", @"\"); }

    /// Una tienda con datos raros no debe dejar sin lista a las demás.
    static void Probar(Action a)
    {
        try { a(); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (System.Security.SecurityException) { }
        catch (ArgumentException) { }
        catch (NotSupportedException) { }
    }

    public static List<Juego> DeSteam(string steam)
    {
        List<Juego> l = new List<Juego>();
        List<string> sitios = new List<string> { steam };
        string f = Path.Combine(steam, @"steamapps\libraryfolders.vdf");
        if (File.Exists(f)) foreach (Match m in Regex.Matches(File.ReadAllText(f), "\"path\"\\s+\"([^\"]+)\"")) sitios.Add(Sin(m.Groups[1].Value));
        foreach (string s in sitios.Select(x => Path.Combine(x, "steamapps")).Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase))
            foreach (string a in Directory.GetFiles(s, "appmanifest_*.acf"))
                Probar(() =>
                {
                    string t = File.ReadAllText(a), n = Regex.Match(t, "\"name\"\\s+\"([^\"]+)\"").Groups[1].Value, c = Regex.Match(t, "\"installdir\"\\s+\"([^\"]+)\"").Groups[1].Value;
                    if (n == "" || c == "" || Regex.IsMatch(n, "^(Steamworks|Proton|Steam Linux|SteamVR|Wallpaper Engine)|Dedicated Server|Redistributable")) return;
                    string d = Path.Combine(s, "common", Sin(c));
                    if (Directory.Exists(d)) l.Add(new Juego { Nombre = n, Origen = "Steam", Clave = Carpeta(d) });
                });
        return l;
    }

    public static List<Juego> DeEpic(string manifiestos)
    {
        List<Juego> l = new List<Juego>();
        if (Directory.Exists(manifiestos))
            foreach (string a in Directory.GetFiles(manifiestos, "*.item"))
                Probar(() =>
                {
                    string t = File.ReadAllText(a), n = Regex.Match(t, "\"DisplayName\"\\s*:\\s*\"([^\"]+)\"").Groups[1].Value, d = Sin(Regex.Match(t, "\"InstallLocation\"\\s*:\\s*\"([^\"]+)\"").Groups[1].Value);
                    if (n != "" && d != "" && Directory.Exists(d) && !Regex.IsMatch(n, "^Unreal Engine")) l.Add(new Juego { Nombre = n, Origen = "Epic", Clave = Carpeta(d) });
                });
        return l;
    }

    static IEnumerable<RegistryKey> Hijas(RegistryKey raiz, string ruta)
    {
        using (RegistryKey k = raiz.OpenSubKey(ruta))
            if (k != null) foreach (string n in k.GetSubKeyNames()) using (RegistryKey h = k.OpenSubKey(n)) if (h != null) yield return h;
    }

    public static string NombreDe(string exe)
    {
        try
        {
            FileVersionInfo v = FileVersionInfo.GetVersionInfo(exe);
            foreach (string s in new[] { v.ProductName, v.FileDescription }) if (!string.IsNullOrWhiteSpace(s) && s.Trim().Length > 2 && !Regex.IsMatch(s, "^(BootstrapPackagedGame|Unreal|UE4|Unity|Java|OpenJDK|Electron)", RegexOptions.IgnoreCase)) return Regex.IsMatch(s, "Win64|Shipping") ? Limpio(s.Trim()) : s.Trim();
        }
        catch (FileNotFoundException) { }
        return Limpio(Path.GetFileNameWithoutExtension(exe));
    }

    /// "FortniteClient-Win64-Shipping" → "Fortnite", "GenshinImpact" → "Genshin Impact"
    public static string Limpio(string n)
    {
        string s = Regex.Replace(n, @"(Client)?[-_]?(Win64|WinGDK|Win32|x64)?[-_]?(Shipping)?$", "", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, "(?<=[a-z])(?=[A-Z][a-z])", " ").Replace('_', ' ').Trim();
        return s.Length > 1 ? s : n;
    }

    public static List<Juego> Buscar()
    {
        List<Juego> l = new List<Juego>();
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), comun = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        Probar(() => { string s = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string; if (s != null) l.AddRange(DeSteam(s.Replace('/', '\\'))); });
        Probar(() => l.AddRange(DeEpic(Path.Combine(comun, @"Epic\EpicGamesLauncher\Data\Manifests"))));
        Probar(() => { foreach (RegistryKey k in Hijas(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\GOG.com\Games")) { string n = k.GetValue("gameName") as string, d = k.GetValue("path") as string; if (n != null && d != null && Directory.Exists(d)) l.Add(new Juego { Nombre = n, Origen = "GOG", Clave = Carpeta(d) }); } });
        Probar(() => { foreach (RegistryKey k in Hijas(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Ubisoft\Launcher\Installs")) { string d = k.GetValue("InstallDir") as string; if (d != null && Directory.Exists(d)) l.Add(new Juego { Nombre = Path.GetFileName(Path.GetFullPath(d).TrimEnd('\\')), Origen = "Ubisoft", Clave = Carpeta(d) }); } });
        Probar(() =>
        {
            string m = Path.Combine(comun, @"Riot Games\Metadata");
            if (Directory.Exists(m)) foreach (string f in Directory.GetFiles(m, "*.product_settings.yaml", SearchOption.AllDirectories))
            {
                string d = Regex.Match(File.ReadAllText(f), "product_install_full_path:\\s*\"?([^\"\\r\\n]+)").Groups[1].Value.Trim();
                string n = Path.GetFileName(f).StartsWith("valorant") ? "VALORANT" : Path.GetFileName(f).StartsWith("league") ? "League of Legends" : null;
                if (n != null && d != "" && Directory.Exists(d)) l.Add(new Juego { Nombre = n, Origen = "Riot", Clave = Carpeta(d) });
            }
        });
        Probar(() => { foreach (DriveInfo u in DriveInfo.GetDrives().Where(x => x.DriveType == DriveType.Fixed && x.IsReady)) { string x = Path.Combine(u.Name, "XboxGames"); if (Directory.Exists(x)) foreach (string d in Directory.GetDirectories(x)) if (Directory.Exists(Path.Combine(d, "Content")) && Path.GetFileName(d) != "GameSave" && Path.GetFileName(d) != "Minecraft Launcher") l.Add(new Juego { Nombre = Path.GetFileName(d), Origen = "Xbox", Clave = Carpeta(d) }); } });
        // Su carpeta cambia con cada actualización, así que se reconoce por el nombre del programa.
        if (Directory.Exists(Path.Combine(local, @"Roblox\Versions")) || Registry.CurrentUser.OpenSubKey(@"Software\Roblox") != null) l.Add(new Juego { Nombre = "Roblox", Origen = "Roblox", Clave = "\\robloxplayerbeta.exe" });
        if (Directory.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ".minecraft"))) l.Add(new Juego { Nombre = "Minecraft Java", Origen = "Minecraft", Clave = "\\java-runtime-" });
        // Lo que Windows ya ha reconocido como juego alguna vez.
        Probar(() =>
        {
            foreach (RegistryKey k in Hijas(Registry.CurrentUser, @"System\GameConfigStore\Children"))
            {
                string e = k.GetValue("MatchedExeFullPath") as string;
                if (string.IsNullOrEmpty(e) || !File.Exists(e) || l.Any(j => j.Es(e)) || Regex.IsMatch(e, @"\\(windowsapps\\(?!.*minecraft)|windows\\)|(discord|chrome|msedge|firefox|opera|brave|steam|obs64|javaw?|robloxstudiobeta)\.exe$", RegexOptions.IgnoreCase)) continue;
                l.Add(new Juego { Nombre = NombreDe(e), Origen = "Windows", Clave = "\\" + Path.GetFileName(e).ToLowerInvariant() });
            }
        });
        return l.GroupBy(j => j.Clave).Select(g => g.OrderBy(j => j.Nombre.Length).First()).OrderBy(j => j.Nombre, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    // ----- Programas abiertos -----
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(int a, bool h, int pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr h, int f, StringBuilder s, ref int n);

    /// Pide solo el permiso mínimo: la ruta. Los antitrampas lo permiten a cualquier programa.
    public static string Ruta(int pid)
    {
        IntPtr h = OpenProcess(0x1000, false, pid);
        if (h == IntPtr.Zero) return null;
        try { int n = 1024; StringBuilder s = new StringBuilder(n); return QueryFullProcessImageName(h, 0, s, ref n) ? s.ToString() : null; }
        finally { CloseHandle(h); }
    }

    /// Rutas de los programas con ventana, para añadirlos a mano.
    public static List<string> Abiertos()
    {
        List<string> l = new List<string>();
        int yo = Process.GetCurrentProcess().Id;
        string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        foreach (Process p in Process.GetProcesses())
            using (p)
            {
                if (p.Id == yo || p.MainWindowHandle == IntPtr.Zero) continue;
                string r = Ruta(p.Id);
                if (r != null && !r.StartsWith(win, StringComparison.OrdinalIgnoreCase)) l.Add(r);
            }
        return l.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }
}
