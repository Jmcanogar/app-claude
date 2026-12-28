// Pruebas con archivos creados en una carpeta temporal. Además acepta archivos reales (solo los lee):
//   --probar informe.txt video.mkv documento.pdf https://enlace
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Data.Pdf;
using Windows.Storage;
using Windows.Storage.Streams;

static class Pruebas
{
    static readonly StringBuilder informe = new StringBuilder();
    static int fallos;
    static void Comprobar(bool bien, string que) { if (!bien) fallos++; informe.AppendLine((bien ? "bien   " : "FALLO  ") + que); }
    static readonly Action<double> Nada = v => { };

    static string Error(Action a) { try { a(); return ""; } catch (AggregateException e) { return e.GetBaseException().Message; } catch (Exception e) { return e.Message; } }

    static string Foto(string ruta, int an, int al, Color izquierda, Color derecha, int giro)
    {
        byte[] px = new byte[an * al * 4];
        for (int y = 0; y < al; y++) for (int x = 0; x < an; x++) { Color c = x < an / 2 ? izquierda : derecha; int i = (y * an + x) * 4; px[i] = c.B; px[i + 1] = c.G; px[i + 2] = c.R; px[i + 3] = c.A; }
        BitmapSource b = BitmapSource.Create(an, al, 96, 96, PixelFormats.Bgra32, null, px, an * 4);
        BitmapEncoder e = ruta.EndsWith("png") ? (BitmapEncoder)new PngBitmapEncoder() : new JpegBitmapEncoder { QualityLevel = 100 };
        BitmapMetadata m = null;
        if (giro > 0) { m = new BitmapMetadata("jpg"); m.SetQuery("/app1/ifd/{ushort=274}", (ushort)giro); }
        e.Frames.Add(BitmapFrame.Create(b, null, m, null));
        using (FileStream f = File.Create(ruta)) e.Save(f);
        return ruta;
    }

    static Color Pixel(string ruta, double fx, double fy, out int an, out int al)
    {
        using (FileStream f = File.OpenRead(ruta))
        {
            FormatConvertedBitmap b = new FormatConvertedBitmap(BitmapDecoder.Create(f, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0], PixelFormats.Bgra32, null, 0);
            an = b.PixelWidth; al = b.PixelHeight;
            byte[] p = new byte[4];
            b.CopyPixels(new System.Windows.Int32Rect((int)(an * fx), (int)(al * fy), 1, 1), p, 4, 0);
            return Color.FromArgb(p[3], p[2], p[1], p[0]);
        }
    }
    static bool Es(Color a, Color b) { return Math.Abs(a.R - b.R) < 12 && Math.Abs(a.G - b.G) < 12 && Math.Abs(a.B - b.B) < 12; }

    static async Task<List<byte[]>> Dibujar(string pdf)
    {
        PdfDocument d = await PdfDocument.LoadFromFileAsync(await StorageFile.GetFileFromPathAsync(pdf).Tarea()).Tarea();
        List<byte[]> l = new List<byte[]>();
        for (uint i = 0; i < d.PageCount; i++)
            using (PdfPage p = d.GetPage(i))
            using (InMemoryRandomAccessStream s = new InMemoryRandomAccessStream())
            {
                await p.RenderToStreamAsync(s, new PdfPageRenderOptions { DestinationWidth = 500 }).Tarea();
                DataReader r = new DataReader(s.GetInputStreamAt(0));
                TaskCompletionSource<int> t = new TaskCompletionSource<int>();
                DataReaderLoadOperation op = r.LoadAsync((uint)s.Size); op.Completed = (x, e) => t.TrySetResult(0); await t.Task;
                byte[] b = new byte[s.Size]; r.ReadBytes(b);
                FormatConvertedBitmap f = new FormatConvertedBitmap(BitmapDecoder.Create(new MemoryStream(b), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0], PixelFormats.Gray8, null, 0);
                byte[] px = new byte[f.PixelWidth * f.PixelHeight]; f.CopyPixels(px, f.PixelWidth, 0); l.Add(px);
            }
        return l;
    }
    static List<byte[]> Ver(string pdf) { return Task.Run(() => Dibujar(pdf)).Result; }
    // Windows suaviza las letras de forma algo distinta cada vez, incluso con el mismo PDF.
    class Parecidas : IEqualityComparer<byte[]>
    {
        public bool Equals(byte[] a, byte[] b) { return a.Length == b.Length && a.Zip(b, (x, y) => Math.Abs(x - y)).Max() < 40; }
        public int GetHashCode(byte[] a) { return a.Length; }
    }
    static readonly Parecidas P = new Parecidas();

    static string PdfAMano(string ruta, bool indiceMal)
    {
        // Propiedades heredadas del nodo padre, longitud indirecta y texto con paréntesis.
        string[] o = { "<</Type/Catalog/Pages 2 0 R>>", "<</Type/Pages/Kids[3 0 R 6 0 R]/Count 2/MediaBox[0 0 300 200]/Resources<</Font<</F1 5 0 R>>>>>>",
            "<</Type/Page/Parent 2 0 R/Contents 4 0 R>>", "<</Length 7 0 R>>\nstream\nBT /F1 24 Tf 20 100 Td (Hola \\(uno\\)) Tj ET\nendstream",
            "<</Type/Font/Subtype/Type1/BaseFont/Helvetica>>", "<</Type/Page/Parent 2 0 R/Rotate 90/Contents 8 0 R>>", "44", "<</Length 38>>\nstream\nBT /F1 24 Tf 20 100 Td (Segunda) Tj ET  \nendstream" };
        StringBuilder s = new StringBuilder("%PDF-1.4\n");
        List<int> pos = new List<int>();
        for (int i = 0; i < o.Length; i++) { pos.Add(s.Length); s.Append((i + 1) + " 0 obj\n" + o[i] + "\nendobj\n"); }
        int x = s.Length;
        s.Append("xref\n0 9\n0000000000 65535 f \n" + string.Concat(pos.Select(p => (p + (indiceMal ? 7 : 0)).ToString("D10") + " 00000 n \n")) + "trailer\n<</Size 9/Root 1 0 R>>\nstartxref\n" + x + "\n%%EOF");
        File.WriteAllBytes(ruta, LectorPdf.Latin.GetBytes(s.ToString()));
        return ruta;
    }

    public static int Todas(string archivo, List<string> reales)
    {
        string c = Path.Combine(Path.GetTempPath(), "ConversorPrueba-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(c);
        Func<string, string> en = n => Path.Combine(c, n);
        try
        {
            int an, al;
            string tumbada = Foto(en("móvil ñ.jpg"), 400, 200, Colors.Red, Colors.Blue, 6), clara = Foto(en("logo.png"), 100, 50, Colors.Transparent, Colors.Green, 0);
            string s = Motor.FotoPng(tumbada);
            Comprobar(Es(Pixel(s, .5, .2, out an, out al), Colors.Red) && an == 200 && al == 400, "foto de móvil: sale derecha");
            s = Motor.FotoJpg(clara);
            Comprobar(Es(Pixel(s, .2, .5, out an, out al), Colors.White) && Es(Pixel(s, .8, .5, out an, out al), Colors.Green), "transparencia a JPG: fondo blanco");
            s = Motor.FotoJpg(tumbada);
            Comprobar(s == en("móvil ñ (2).jpg") && File.Exists(tumbada), "no pisa el original");
            string gorda = en("gorda.png"); Random az = new Random(1); byte[] ruido = new byte[3000 * 2000 * 3]; az.NextBytes(ruido);
            PngBitmapEncoder pe = new PngBitmapEncoder(); pe.Frames.Add(BitmapFrame.Create(BitmapSource.Create(3000, 2000, 96, 96, PixelFormats.Bgr24, null, ruido, 9000)));
            using (FileStream f = File.Create(gorda)) pe.Save(f);
            s = Motor.FotoReducir(gorda); Pixel(s, 0, 0, out an, out al);
            Comprobar(an == 2560 && al == 1707 && new FileInfo(s).Length < new FileInfo(gorda).Length / 2, "reducir foto");
            Comprobar(Error(() => Motor.FotoReducir(clara)) == "Ya pesaba poco", "no agranda fotos pequeñas");
            File.WriteAllText(en("falsa.jpg"), "no soy una foto");
            Comprobar(Error(() => Motor.FotoJpg(en("falsa.jpg"))).StartsWith("La foto está dañada"), "foto dañada: avisa");

            string fotos = Motor.FotosPdf(new List<string> { tumbada, clara, gorda }, Nada, CancellationToken.None);
            Comprobar(Ver(fotos).Distinct(P).Count() == 3, "fotos a PDF: tres páginas");
            string mano = PdfAMano(en("mano.pdf"), false), mal = PdfAMano(en("mal.pdf"), true);
            Comprobar(Ver(mano).Distinct(P).Count() == 2, "PDF de ejemplo válido");
            s = Motor.PdfUnir(new List<string> { mano, fotos, mal });
            Comprobar(Ver(s).SequenceEqual(Ver(mano).Concat(Ver(fotos)).Concat(Ver(mano)), P), "unir PDF: cada página idéntica, incluso con el índice roto");
            s = Motor.PdfPaginas(s, "4-5, 1");
            Comprobar(Ver(s).SequenceEqual(new[] { Ver(fotos)[1], Ver(fotos)[2], Ver(mano)[0] }, P), "sacar páginas en el orden pedido");
            Comprobar(Error(() => Motor.PdfPaginas(mano, "9")).Contains("tiene 2 páginas") && Error(() => Motor.PdfPaginas(mano, "a")).StartsWith("No entiendo"), "páginas mal escritas: avisa");
            s = Task.Run(() => Motor.PdfFotos(mano, Nada, CancellationToken.None)).Result;
            Comprobar(Directory.GetFiles(s).Length == 2 && new FileInfo(Path.Combine(s, "página 1.jpg")).Length > 1000, "PDF a fotos");

            string wav = en("tono.wav");
            using (BinaryWriter w = new BinaryWriter(File.Create(wav)))
            {
                int n = 44100 * 3; w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + n * 2); w.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(44100); w.Write(88200); w.Write((short)2); w.Write((short)16);
                w.Write(Encoding.ASCII.GetBytes("data")); w.Write(n * 2); for (int i = 0; i < n; i++) w.Write((short)(8000 * Math.Sin(i * .0627)));
            }
            s = Task.Run(() => Motor.Audio(wav, false, null, Nada, CancellationToken.None)).Result;
            Comprobar(Duracion(s) > 2.8 && Duracion(s) < 3.3, "audio a MP3");
            File.WriteAllText(en("falso.mp4"), "no soy un vídeo");
            Comprobar(Error(() => Task.Run(() => Motor.VideoMp4(en("falso.mp4"), Nada, CancellationToken.None)).Wait()).StartsWith("Windows no sabe leer") && !File.Exists(en("falso (2).mp4")), "vídeo dañado: avisa y no deja restos");
            Comprobar(Enlace.Validar("https://youtu.be/abc") != null && Enlace.Validar("file:///c:/x") == null && Enlace.Validar("--exec calc") == null && Enlace.Validar("https://a.b/\" --exec x") == null, "enlaces: solo webs");

            foreach (string r in reales) Real(r, c);
        }
        catch (Exception e) { fallos++; informe.AppendLine("FALLO  " + e); }
        finally
        {
            for (int i = 0; ; i++)
            {
                Motor.Soltar();
                try { Directory.Delete(c, true); if (i > 0) informe.AppendLine("       archivos libres tras " + i / 2.0 + " s"); break; }
                catch (IOException e) { if (i == 60) { Comprobar(false, "archivo bloqueado: " + e.Message); break; } Thread.Sleep(500); }
            }
        }
        informe.AppendLine(fallos == 0 ? "TODO BIEN" : fallos + " FALLOS");
        File.WriteAllText(archivo, informe.ToString(), Encoding.UTF8);
        return fallos == 0 ? 0 : 1;
    }

    static double Duracion(string r) { return Task.Run(async () => (await (await StorageFile.GetFileFromPathAsync(r).Tarea()).Properties.GetMusicPropertiesAsync().Tarea()).Duration.TotalSeconds).Result; }

    static void Real(string r, string c)
    {
        string n = r.StartsWith("http") ? r : Path.GetFileName(r);
        try
        {
            if (r.StartsWith("http"))
            {
                string s = Task.Run(() => Enlace.Mp3(r, c, (t, v) => { }, CancellationToken.None)).Result;
                Comprobar(Duracion(s) > 1, n + ": " + Path.GetFileName(s) + " " + Base.Tamano(new FileInfo(s).Length) + ", " + (int)Duracion(s) + " s");
                return;
            }
            string copia = Path.Combine(c, n); File.Copy(r, copia, true);
            if (Elemento.DeRuta(r) == Clase.Pdf)
            {
                string s = Motor.PdfUnir(new List<string> { copia, copia });
                List<byte[]> a = Ver(copia), b = Ver(s);
                int distintas = Enumerable.Range(0, Math.Min(a.Count * 2, b.Count)).Count(i => !P.Equals(a[i % a.Count], b[i]));
                Comprobar(b.Count == a.Count * 2 && distintas == 0, n + ": unido, " + b.Count + " páginas, " + distintas + " distintas");
            }
            else
            {
                string s = Task.Run(() => Motor.VideoMp4(copia, Nada, CancellationToken.None)).Result;
                informe.AppendLine("       " + n + " a MP4: " + Base.Tamano(new FileInfo(s).Length));
                s = Task.Run(() => Motor.Audio(copia, false, null, Nada, CancellationToken.None)).Result;
                informe.AppendLine("       " + n + " a MP3: " + (int)Duracion(s) + " s");
                foreach (int mb in new[] { 1, 10 })
                    try { s = Task.Run(() => Motor.VideoPeso(copia, mb, Nada, CancellationToken.None)).Result; Comprobar(new FileInfo(s).Length <= mb * 1000000L, n + " en " + mb + " MB: " + new FileInfo(s).Length / 1000 + " KB"); }
                    catch (AggregateException e) { informe.AppendLine("       " + n + " en " + mb + " MB: " + e.GetBaseException().Message); }
                CancellationTokenSource corte = new CancellationTokenSource();
                corte.CancelAfter(250);
                int antes = Directory.GetFiles(c).Length;
                string er = Error(() => Task.Run(() => Motor.VideoMp4(copia, Nada, corte.Token)).Wait());
                informe.AppendLine("       parar: " + (er == "" ? "acabó antes" : "parado")); if (er != "") Comprobar(Directory.GetFiles(c).Length == antes, n + ": al parar no deja restos");
            }
        }
        catch (Exception e) { Comprobar(false, n + ": " + e.GetBaseException().Message); }
    }
}
