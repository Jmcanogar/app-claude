// Pruebas con archivos creados para la ocasión en una carpeta temporal.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

static class Pruebas
{
    static readonly StringBuilder informe = new StringBuilder();
    static int fallos;
    static void Comprobar(bool bien, string que) { if (!bien) fallos++; informe.AppendLine((bien ? "bien   " : "FALLO  ") + que); }

    static void Crear(string ruta, string texto) { Directory.CreateDirectory(Path.GetDirectoryName(ruta)); File.WriteAllText(ruta, texto); }

    static string Foto(string c) { return string.Join("\n", Directory.GetFiles(c, "*", SearchOption.AllDirectories).OrderBy(x => x).Select(f => f.Substring(c.Length) + "=" + new FileInfo(f).Length)) + string.Join("\n", Directory.GetDirectories(c, "*", SearchOption.AllDirectories).OrderBy(x => x)); }

    public static int Todas(string archivo)
    {
        string raiz = Path.Combine(Path.GetTempPath(), "OrganizadorPrueba-" + Guid.NewGuid().ToString("N")), c = Path.Combine(raiz, "Descargas"), papelera = Path.Combine(raiz, "papelera");
        Historial.Archivo = Path.Combine(raiz, "historial.xml");
        try
        {
            foreach (string f in new[] { "foto.JPG", "foto (1).jpg", "vídeo ñ.mp4", "tema.mp3", "apuntes.pdf", "cosas.zip", "instala.exe", "raro.xyz", "bajando.crdownload", "medio.pdf", "medio.pdf.part", @"Mi carpeta\dentro.jpg", @"Fotos\foto.JPG" })
                Crear(Path.Combine(c, f), f.StartsWith("foto") ? "igual" : f);
            Crear(Path.Combine(c, "oculto.pdf"), "x"); File.SetAttributes(Path.Combine(c, "oculto.pdf"), FileAttributes.Hidden);
            string antes = Foto(c);
            int sinTipo, n; List<string> mal;
            Func<string, bool> hay = f => File.Exists(Path.Combine(c, f));

            List<Grupo> g = Motor.Clasificar(c, out sinTipo);
            Comprobar(g.Count == 6 && g.Sum(x => x.Archivos.Count) == 7 && sinTipo == 1, "clasifica por tipo y deja los desconocidos");
            using (File.Open(Path.Combine(c, "tema.mp3"), FileMode.Open, FileAccess.Read, FileShare.None)) Motor.Mover(g, out n, out mal);
            Comprobar(n == 6 && mal.SequenceEqual(new[] { "tema.mp3" }) && hay("tema.mp3"), "un archivo abierto se queda y se avisa");
            Comprobar(hay(@"Fotos\foto (2).JPG") && File.ReadAllText(Path.Combine(c, @"Fotos\foto.JPG")) == @"Fotos\foto.JPG", "no pisa un archivo con el mismo nombre");
            Comprobar(hay(@"Vídeos\vídeo ñ.mp4") && hay(@"Documentos\apuntes.pdf") && hay(@"Instaladores\instala.exe") && hay(@"Comprimidos\cosas.zip"), "cada uno a su carpeta");
            Comprobar(hay("bajando.crdownload") && hay("medio.pdf") && hay("oculto.pdf") && hay("raro.xyz") && hay(@"Mi carpeta\dentro.jpg"), "no toca descargas a medias, ocultos ni tus carpetas");
            n = Motor.Deshacer(Historial.Leer()[0], out mal);
            if (Directory.Exists(Path.Combine(c, "Música"))) Comprobar(false, "carpeta vacía sin quitar");
            Comprobar(n == 6 && mal.Count == 0 && Foto(c) == antes && Historial.Leer().Count == 0, "deshacer deja todo exactamente igual");

            // Deshacer cuando el sitio original se ha ocupado y falta uno de los archivos.
            g = Motor.Clasificar(c, out sinTipo); Motor.Mover(g, out n, out mal);
            Crear(Path.Combine(c, "apuntes.pdf"), "nuevo"); File.Delete(Path.Combine(c, @"Comprimidos\cosas.zip"));
            Motor.Deshacer(Historial.Leer()[0], out mal);
            Comprobar(File.ReadAllText(Path.Combine(c, "apuntes.pdf")) == "nuevo" && hay("apuntes (2).pdf") && mal.Count == 0, "deshacer no pisa archivos nuevos");

            // Repetidos: mismo tamaño y distinto contenido no cuenta.
            Crear(Path.Combine(c, "a.txt"), "12345"); Crear(Path.Combine(c, "otra copia.jpg"), "igual");
            Directory.CreateDirectory(papelera);
            Motor.Papelera = r => File.Move(r, Path.Combine(papelera, Path.GetFileName(r)));
            g = Motor.Repetidos(c, t => { });
            Comprobar(g.Count == 1 && g[0].Archivos.Count == 3 && g[0].Archivos[0].Nombre == "foto.JPG" && g[0].Archivos[0].SeQueda && g[0].Archivos.Count(a => a.Marcado) == 2, "encuentra repetidos y se queda el original");
            g[0].Marcado = true; g[0].Archivos[0].Marcado = true;
            Comprobar(!g[0].Archivos[0].Marcado, "el original no se puede marcar");
            Crear(Path.Combine(c, "otra copia.jpg"), "camb!");
            Motor.Tirar(g, out n, out mal);
            Comprobar(n == 1 && hay("foto.JPG") && !hay("foto (1).jpg") && hay("otra copia.jpg") && mal.Count == 1, "si una copia ha cambiado, no la tira");

            using (FileStream f = File.Create(Path.Combine(c, "grande.iso"))) f.SetLength(Motor.Grande);
            g = Motor.Grandes(c);
            Comprobar(g.Count == 1 && g[0].Archivos.Count == 1 && g[0].Marcado == false, "grandes: los lista sin marcar");
            Crear(Path.Combine(c, "lib.dll"), "x");
            Comprobar(Motor.Clasificar(c, out sinTipo).First(x => x.Titulo == "Instaladores").Marcado == false, "no separa un programa de sus .dll");

            Comprobar(Motor.Pega(@"C:\") != null && Motor.Pega(Environment.GetFolderPath(Environment.SpecialFolder.Windows)) != null && Motor.Pega(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) + @"\Common Files") != null
                && Motor.Pega(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)) != null && Motor.Pega(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)) != null && Motor.Pega(c) == null, "rechaza carpetas de Windows y programas");
        }
        catch (Exception e) { fallos++; informe.AppendLine("FALLO  " + e); }
        finally { if (Directory.Exists(raiz)) Directory.Delete(raiz, true); }
        informe.AppendLine(fallos == 0 ? "TODO BIEN" : fallos + " FALLOS");
        File.WriteAllText(archivo, informe.ToString(), Encoding.UTF8);
        return fallos == 0 ? 0 : 1;
    }

    /// Carpeta de ejemplo para las capturas.
    public static string Ejemplo(string destino)
    {
        Directory.CreateDirectory(destino);
        Historial.Archivo = Path.Combine(destino, "historial.xml");
        string c = Path.Combine(destino, "Descargas");
        Action<string, double, int> nuevo = (n, mb, dias) =>
        {
            string r = Path.Combine(c, n);
            Directory.CreateDirectory(c);
            using (FileStream f = File.Create(r)) { f.SetLength((long)(mb * 1048576)); f.WriteByte((byte)mb); }
            File.SetCreationTime(r, DateTime.Now.AddDays(-dias)); File.SetLastWriteTime(r, DateTime.Now.AddDays(-dias));
        };
        nuevo("playa.jpg", 3.4, 40); nuevo("playa (1).jpg", 3.4, 39); nuevo("cumpleaños.png", 5.1, 12); nuevo("captura de pantalla.png", .8, 3);
        nuevo("tráiler.mp4", 212, 75); nuevo("clase de redes.mp4", 640, 130); nuevo("podcast.mp3", 48, 20);
        nuevo("apuntes tema 4.pdf", 2.2, 8); nuevo("apuntes tema 4 (1).pdf", 2.2, 7); nuevo("factura.pdf", .2, 65); nuevo("trabajo final.docx", 1.3, 2);
        nuevo("recursos.zip", 96, 50); nuevo("instalador del juego.exe", 310, 400); nuevo("notas.xyz", .1, 5);
        return c;
    }
}
