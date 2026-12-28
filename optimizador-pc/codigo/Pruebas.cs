// Pruebas del motor real, sin tocar los ajustes de Windows: el registro se redirige a una clave
// propia de HKCU y la limpieza trabaja en una carpeta creada para la ocasión.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Win32;

static class Pruebas
{
    const string Clave = @"Software\OptimizadorPCPrueba";
    static readonly StringBuilder informe = new StringBuilder();
    static int fallos;

    static void Comprobar(bool bien, string que)
    {
        if (!bien) fallos++;
        informe.AppendLine((bien ? "bien   " : "FALLO  ") + que);
    }

    static string Foto(RegistryKey k, string sangria = "")
    {
        StringBuilder sb = new StringBuilder();
        foreach (string n in k.GetValueNames().OrderBy(x => x)) sb.AppendLine(sangria + n + "=" + k.GetValueKind(n) + ":" + Reg.ATexto(k.GetValue(n, null, RegistryValueOptions.DoNotExpandEnvironmentNames)));
        foreach (string n in k.GetSubKeyNames().OrderBy(x => x)) using (RegistryKey h = k.OpenSubKey(n)) sb.AppendLine(sangria + "[" + n + "]").Append(Foto(h, sangria + " "));
        return sb.ToString();
    }

    static string Foto() { using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Clave)) return Foto(k); }

    public static int Todas(string archivo)
    {
        string carpeta = Path.Combine(Path.GetTempPath(), "OptimizadorPCPrueba-" + Guid.NewGuid().ToString("N"));
        try
        {
            List<Opcion> todas = Catalogo.Crear();
            Comprobar(todas.Select(o => o.Id).Distinct().Count() == todas.Count, "identificadores sin repetir (" + todas.Count + " opciones)");
            Comprobar(todas.All(o => Catalogo.Paginas.Any(p => p.Id == o.Pagina)), "todas tienen apartado");

            Reg.Prefijo = Clave;
            string resto = Clave + @"\HKLM\SOFTWARE\Policies\Microsoft\Windows\AppPrivacy";
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(resto)) if (k != null) Prohibir(resto, false);
            Copia.Archivo = Path.Combine(carpeta, "cambios.xml");
            Registry.CurrentUser.DeleteSubKeyTree(Clave, false);
            Registry.CurrentUser.CreateSubKey(Clave + @"\HKCU").Dispose();
            foreach (string s in new[] { "WSearch", "SysMain", "Spooler", "DiagTrack" })
                Reg.Escribir("HKLM", @"SYSTEM\CurrentControlSet\Services\" + s, "Start", 2, RegistryValueKind.DWord);
            Reg.Escribir("HKLM", @"SYSTEM\CurrentControlSet\Control\Power", "HibernateEnabled", 1, RegistryValueKind.DWord);
            Reg.Escribir("HKLM", @"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes", "ActivePowerScheme", "381b4222-f694-41f0-9685-ff5bb260df2e", RegistryValueKind.String);

            foreach (Opcion o in todas.Where(x => x.EsAjuste)) Ciclo(o, "sin valores previos");

            // Con otros valores ya puestos, y de otro tipo, también deben volver tal cual.
            Reg.Escribir("HKCU", @"Control Panel\Mouse", "MouseSpeed", "1", RegistryValueKind.String);
            Reg.Escribir("HKCU", @"Control Panel\Desktop", "MenuShowDelay", "%X%400ñ", RegistryValueKind.ExpandString);
            Reg.Escribir("HKCU", @"Software\Microsoft\GameBar", "AutoGameModeEnabled", 0, RegistryValueKind.DWord);
            Reg.Escribir("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "HideFileExt", -1, RegistryValueKind.DWord);
            Reg.Escribir("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "LaunchTo", new byte[] { 1, 2 }, RegistryValueKind.Binary);
            foreach (string id in new[] { "raton", "menus", "modo-juego", "extensiones", "este-equipo" }) Ciclo(todas.First(o => o.Id == id), "con valores previos");

            // Todo a la vez y deshacer en el mismo orden.
            string antes = Foto();
            List<Opcion> aj = todas.Where(x => x.EsAjuste).ToList();
            aj.ForEach(o => o.Leer());
            aj = aj.Where(o => !o.Activa).ToList();
            aj.ForEach(o => o.Ejecutar());
            Copia.Olvidar();
            aj.ForEach(o => o.Leer());
            Comprobar(aj.All(o => o.Activa && o.Deshacible), "todos a la vez: activados y recordados al volver a abrir");
            aj.ForEach(o => o.Deshacer());
            string[] sobran = Foto().Split('\n').Except(antes.Split('\n')).Where(x => x.Contains("=")).ToArray();
            string[] faltan = antes.Split('\n').Except(Foto().Split('\n')).ToArray();
            Comprobar(sobran.Length == 0 && faltan.Length == 0, "todos a la vez: valores originales recuperados");

            Rechazo(todas.First(o => o.Id == "segundo-plano"));
            Limpiar(carpeta);
        }
        catch (Exception e) { fallos++; informe.AppendLine("FALLO  " + e); }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(Clave, false);
            if (Directory.Exists(carpeta)) Directory.Delete(carpeta, true);
        }
        informe.AppendLine(fallos == 0 ? "TODO BIEN" : fallos + " FALLOS");
        File.WriteAllText(archivo, informe.ToString(), Encoding.UTF8);
        return fallos == 0 ? 0 : 1;
    }

    static void Ciclo(Opcion o, string caso)
    {
        string antes = Foto();
        o.Leer();
        if (o.Activa) { informe.AppendLine("bien   " + o.Id + ": ya activo por defecto"); return; }
        o.Ejecutar(); o.Leer();
        bool activo = o.Activa && o.Deshacible;
        Copia.Olvidar();
        o.Deshacer(); o.Leer();
        Comprobar(activo && !o.Activa && !o.Deshacible && Foto() == antes, o.Id + ": activar y deshacer, " + caso);
    }

    static void Prohibir(string clave, bool si)
    {
        using (RegistryKey k = Registry.CurrentUser.OpenSubKey(clave, RegistryKeyPermissionCheck.ReadWriteSubTree,
            System.Security.AccessControl.RegistryRights.ReadKey | System.Security.AccessControl.RegistryRights.ChangePermissions))
        {
            System.Security.AccessControl.RegistrySecurity s = k.GetAccessControl();
            System.Security.AccessControl.RegistryAccessRule regla = new System.Security.AccessControl.RegistryAccessRule(
                System.Security.Principal.WindowsIdentity.GetCurrent().User, System.Security.AccessControl.RegistryRights.SetValue, System.Security.AccessControl.AccessControlType.Deny);
            if (si) s.AddAccessRule(regla); else s.RemoveAccessRuleSpecific(regla);
            k.SetAccessControl(s);
        }
    }

    /// Windows no deja escribir: debe avisar, no cambiar nada y no quedar apuntado como activado.
    static void Rechazo(Opcion o)
    {
        const string clave = Clave + @"\HKLM\SOFTWARE\Policies\Microsoft\Windows\AppPrivacy";
        Registry.CurrentUser.CreateSubKey(clave).Dispose();
        Prohibir(clave, true);
        string antes = Foto(), mensaje = "";
        try { o.Ejecutar(); } catch (Exception e) { mensaje = e.Message; }
        o.Leer();
        Prohibir(clave, false);
        Comprobar(mensaje.StartsWith("Windows protege") && !o.Activa && !o.Deshacible && Foto() == antes, "ajuste protegido por Windows: avisa y no deja restos");
    }

    static void Limpiar(string raiz)
    {
        string temp = Path.Combine(raiz, "temp"), fuera = Path.Combine(raiz, "fuera");
        DateTime viejo = DateTime.Now.AddDays(-3);
        Action<string> crear = delegate(string f)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(f));
            File.WriteAllText(f, "0123456789");
            File.SetCreationTime(f, viejo); File.SetLastWriteTime(f, viejo);
        };
        crear(Path.Combine(fuera, "importante.txt"));
        foreach (string f in new[] { "viejo.txt", @"vieja\a.txt", @"vieja\sub\b.txt", @"mixta\viejo.txt", @"mixta\nuevo.txt", @"enuso\libre.txt", @"enuso\abierto.txt", "sololectura.txt" }) crear(Path.Combine(temp, f));
        File.WriteAllText(Path.Combine(temp, @"mixta\nuevo.txt"), "x");
        File.WriteAllText(Path.Combine(temp, "nuevo.txt"), "x");
        File.SetAttributes(Path.Combine(temp, "sololectura.txt"), FileAttributes.ReadOnly);
        string nada;
        Proceso.Ejecutar(Entorno.Sistema32("cmd.exe"), "/c mklink /J \"" + Path.Combine(temp, "enlace") + "\" \"" + fuera + "\"", out nada);
        Proceso.Ejecutar(Entorno.Sistema32("cmd.exe"), "/c mklink /J \"" + Path.Combine(temp, @"vieja\enlace") + "\" \"" + fuera + "\"", out nada);
        foreach (string d in new[] { "vieja", @"vieja\sub", "mixta", "enuso" })
        {
            Directory.SetCreationTime(Path.Combine(temp, d), viejo); Directory.SetLastWriteTime(Path.Combine(temp, d), viejo);
        }
        Carpeta[] c = { new Carpeta(temp, true) };
        long medido = Limpieza.Medir(c), borrado;
        using (File.Open(Path.Combine(temp, @"enuso\abierto.txt"), FileMode.Open, FileAccess.Read, FileShare.Read)) borrado = Limpieza.Vaciar(c);
        Func<string, bool> hay = f => File.Exists(Path.Combine(temp, f));
        Comprobar(medido == 60 && borrado == 40, "limpieza: tamaños (" + medido + ", " + borrado + ")");
        Comprobar(!hay("viejo.txt") && !hay(@"vieja\a.txt") && !hay(@"vieja\sub\b.txt") && !hay("sololectura.txt"), "limpieza: borra lo viejo");
        Comprobar(hay("nuevo.txt") && hay(@"mixta\nuevo.txt") && hay(@"mixta\viejo.txt"), "limpieza: conserva carpetas con algo reciente");
        Comprobar(hay(@"enuso\libre.txt") && hay(@"enuso\abierto.txt"), "limpieza: conserva carpetas en uso");
        Comprobar(File.Exists(Path.Combine(fuera, "importante.txt")), "limpieza: no sigue enlaces a otras carpetas");
        Comprobar(Limpieza.Medir(new[] { new Carpeta(Path.Combine(temp, "enlace")) }) == 0, "limpieza: no entra en una carpeta enlazada");
        foreach (string e in new[] { "enlace", @"vieja\enlace" }) if (Directory.Exists(Path.Combine(temp, e))) Directory.Delete(Path.Combine(temp, e));
    }
}
