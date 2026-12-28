// Motor: convierte con lo que ya trae Windows (imágenes, vídeo, audio y PDF). El original nunca se toca.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Data.Pdf;
using Windows.Foundation;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;
using Windows.Storage.Streams;

enum Clase { Foto, Video, Audio, Pdf, Otro }

/// No hacía falta convertir: se cuenta aparte de los errores.
class SinCambiosException : Exception { public SinCambiosException(string m) : base(m) { } }

class Elemento : INotifyPropertyChanged
{
    public string Ruta { get; set; }
    public string Nombre { get { return Path.GetFileName(Ruta); } }
    public Clase Clase;
    public string Icono { get { return new[] { "\uEB9F", "\uE714", "\uE8D6", "\uEA90", "\uE7C3" }[(int)Clase]; } }
    string estado = "", tono = "";
    public string Estado { get { return estado; } }
    public string Tono { get { return tono; } }
    public void Poner(string e, string t) { estado = e; tono = t; if (PropertyChanged != null) { PropertyChanged(this, new PropertyChangedEventArgs("Estado")); PropertyChanged(this, new PropertyChangedEventArgs("Tono")); } }
    public event PropertyChangedEventHandler PropertyChanged;

    static readonly string[][] Ext =
    {
        "jpg jpeg jfif png bmp gif tif tiff webp heic heif avif".Split(' '), "mp4 mov mkv avi wmv webm m4v mpg mpeg 3gp ts".Split(' '),
        "mp3 m4a wav flac wma aac ogg opus".Split(' '), new[] { "pdf" }
    };
    public static Clase DeRuta(string r)
    {
        string e = Path.GetExtension(r).TrimStart('.').ToLowerInvariant();
        int i = Array.FindIndex(Ext, x => x.Contains(e));
        return i < 0 ? Clase.Otro : (Clase)i;
    }
    public static string Filtro { get { return "Fotos, vídeos, audio y PDF|" + string.Join(";", Ext.SelectMany(x => x).Select(x => "*." + x)); } }
}

static class Puente
{
    static void Fin<T>(TaskCompletionSource<T> t, AsyncStatus s, Exception e, Func<T> r)
    {
        if (s == AsyncStatus.Completed) try { t.TrySetResult(r()); } catch (Exception x) { t.TrySetException(x); }
        else if (s == AsyncStatus.Canceled) t.TrySetCanceled(); else t.TrySetException(e);
    }
    public static Task<T> Tarea<T>(this IAsyncOperation<T> o) { TaskCompletionSource<T> t = new TaskCompletionSource<T>(); o.Completed = (x, s) => Fin(t, s, x.ErrorCode, () => x.GetResults()); return t.Task; }
    public static Task Tarea(this IAsyncAction o) { TaskCompletionSource<int> t = new TaskCompletionSource<int>(); o.Completed = (x, s) => Fin(t, s, x.ErrorCode, () => 0); return t.Task; }
    public static async Task Tarea(this IAsyncActionWithProgress<double> o, Action<double> avance, CancellationToken c)
    {
        TaskCompletionSource<int> t = new TaskCompletionSource<int>();
        o.Progress = (x, v) => avance(v / 100);
        o.Completed = (x, s) => Fin(t, s, x.ErrorCode, () => 0);
        using (c.Register(() => o.Cancel())) await t.Task;
    }
}

static class Motor
{
    static string Junto(string ruta, string anadido, string ext) { return Base.Libre(Path.Combine(Path.GetDirectoryName(ruta), Path.GetFileNameWithoutExtension(ruta) + anadido + ext)); }

    // ----- Fotos -----

    static BitmapSource Abrir(string ruta)
    {
        BitmapFrame f;
        try { using (FileStream s = File.OpenRead(ruta)) f = BitmapDecoder.Create(s, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames[0]; }
        catch (Exception e)
        {
            if (!(e is NotSupportedException || e is FileFormatException || e is System.Runtime.InteropServices.COMException)) throw;
            string x = Path.GetExtension(ruta).ToLowerInvariant();
            throw new Exception(x == ".heic" || x == ".heif" || x == ".avif" || x == ".webp" ? "Windows necesita una extensión gratuita de Microsoft Store para abrir fotos " + x + "." : "La foto está dañada o tiene un formato que Windows no conoce.");
        }
        BitmapSource b = f;
        int giro = 1;
        // Los móviles guardan la foto tumbada y apuntan aparte cómo girarla.
        try { BitmapMetadata m = f.Metadata as BitmapMetadata; object o = m == null ? null : m.GetQuery("/app1/ifd/{ushort=274}"); if (o != null) giro = Convert.ToInt32(o); }
        catch (Exception e) { if (!(e is NotSupportedException || e is InvalidOperationException || e is ArgumentException || e is IOException)) throw; }
        int grados = giro == 3 || giro == 4 ? 180 : giro == 6 || giro == 5 ? 90 : giro == 8 || giro == 7 ? 270 : 0;
        if (giro == 2 || giro == 4 || giro == 5 || giro == 7) b = new TransformedBitmap(b, new ScaleTransform(-1, 1));
        if (grados != 0) b = new TransformedBitmap(b, new RotateTransform(grados));
        b.Freeze();
        return b;
    }

    static BitmapSource Ajustar(BitmapSource b, int lado)
    {
        double e = (double)lado / Math.Max(b.PixelWidth, b.PixelHeight);
        if (e >= 1) return b;
        TransformedBitmap t = new TransformedBitmap(new FormatConvertedBitmap(b, PixelFormats.Pbgra32, null, 0), new ScaleTransform(e, e));
        t.Freeze();
        return t;
    }

    /// JPG no admite transparencia: lo transparente pasa a blanco en vez de a negro.
    static byte[] Jpg(BitmapSource b, int calidad)
    {
        FormatConvertedBitmap c = new FormatConvertedBitmap(b, PixelFormats.Pbgra32, null, 0);
        int an = c.PixelWidth, al = c.PixelHeight, paso = an * 4;
        byte[] px = new byte[paso * al];
        c.CopyPixels(px, paso, 0);
        for (int i = 0; i < px.Length; i += 4) { int a = 255 - px[i + 3]; if (a == 0) continue; px[i] = (byte)Math.Min(255, px[i] + a); px[i + 1] = (byte)Math.Min(255, px[i + 1] + a); px[i + 2] = (byte)Math.Min(255, px[i + 2] + a); }
        JpegBitmapEncoder e = new JpegBitmapEncoder { QualityLevel = calidad };
        e.Frames.Add(BitmapFrame.Create(BitmapSource.Create(an, al, 96, 96, PixelFormats.Bgr32, null, px, paso)));
        using (MemoryStream s = new MemoryStream()) { e.Save(s); return s.ToArray(); }
    }

    public static string FotoJpg(string r) { byte[] b = Jpg(Abrir(r), 92); string s = Junto(r, "", ".jpg"); File.WriteAllBytes(s, b); return s; }

    public static string FotoPng(string r)
    {
        PngBitmapEncoder e = new PngBitmapEncoder();
        e.Frames.Add(BitmapFrame.Create(Abrir(r)));
        using (MemoryStream m = new MemoryStream()) { e.Save(m); string s = Junto(r, "", ".png"); File.WriteAllBytes(s, m.ToArray()); return s; }
    }

    public static string FotoReducir(string r)
    {
        byte[] b = Jpg(Ajustar(Abrir(r), 2560), 80);
        if (b.Length >= new FileInfo(r).Length) throw new SinCambiosException("Ya pesaba poco");
        string s = Junto(r, " (reducida)", ".jpg");
        File.WriteAllBytes(s, b);
        return s;
    }

    public static string FotosPdf(List<string> rs, Action<double> avance, CancellationToken c)
    {
        List<Tuple<byte[], int, int>> l = new List<Tuple<byte[], int, int>>();
        foreach (string r in rs) { c.ThrowIfCancellationRequested(); BitmapSource b = Ajustar(Abrir(r), 3000); l.Add(Tuple.Create(Jpg(b, 88), b.PixelWidth, b.PixelHeight)); avance((double)l.Count / rs.Count); }
        string s = Junto(rs[0], rs.Count == 1 ? "" : " y " + (rs.Count - 1) + " más", ".pdf");
        File.WriteAllBytes(s, Pdf.DeFotos(l));
        return s;
    }

    // ----- PDF -----

    public static string PdfUnir(List<string> rs)
    {
        if (rs.Count < 2) throw new Exception("Añade al menos dos PDF para unirlos.");
        List<PaginaPdf> p = new List<PaginaPdf>();
        foreach (string r in rs)
            try { p.AddRange(new LectorPdf(File.ReadAllBytes(r)).Paginas); }
            catch (Exception e) { throw new Exception(Path.GetFileName(r) + ": " + e.Message); }
        string s = Junto(rs[0], " (unido)", ".pdf");
        File.WriteAllBytes(s, Pdf.Juntar(p));
        return s;
    }

    public static string PdfPaginas(string r, string cuales)
    {
        List<PaginaPdf> p = new LectorPdf(File.ReadAllBytes(r)).Paginas;
        byte[] b = Pdf.Juntar(Pdf.Rango(cuales, p.Count).Select(i => p[i - 1]).ToList());
        string s = Junto(r, " (páginas " + Regex.Replace(cuales.Trim(), @"[^\d,\- ]", "") + ")", ".pdf");
        File.WriteAllBytes(s, b);
        return s;
    }

    public static async Task<string> PdfFotos(string r, Action<double> avance, CancellationToken c)
    {
        PdfDocument d;
        try { d = await PdfDocument.LoadFromFileAsync(await StorageFile.GetFileFromPathAsync(r).Tarea()).Tarea(); }
        catch (Exception) { throw new Exception("El PDF está dañado o tiene contraseña."); }
        string carpeta = Junto(r, " (fotos)", "");
        Directory.CreateDirectory(carpeta);
        StorageFolder f = await StorageFolder.GetFolderFromPathAsync(carpeta).Tarea();
        for (uint i = 0; i < d.PageCount; i++)
        {
            c.ThrowIfCancellationRequested();
            using (PdfPage p = d.GetPage(i))
            using (IRandomAccessStream s = await (await f.CreateFileAsync("página " + (i + 1).ToString("D" + d.PageCount.ToString().Length) + ".jpg").Tarea()).OpenAsync(FileAccessMode.ReadWrite).Tarea())
                // 200 puntos por pulgada: se lee bien y se puede imprimir.
                await p.RenderToStreamAsync(s, new PdfPageRenderOptions { DestinationWidth = (uint)Math.Min(6000, Math.Max(1, p.Size.Width * 200 / 96)), BitmapEncoderId = Windows.Graphics.Imaging.BitmapEncoder.JpegEncoderId }).Tarea();
            avance((i + 1.0) / d.PageCount);
        }
        return carpeta;
    }

    // ----- Vídeo y audio -----

    /// Windows no suelta los archivos de vídeo hasta que se limpia la memoria.
    public static void Soltar() { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }

    static void Borrar(string r)
    {
        for (int i = 0; File.Exists(r); i++)
            try { File.Delete(r); }
            catch (IOException) { if (i == 10) return; Soltar(); Thread.Sleep(100); }
    }

    static async Task Pasar(string de, string a, MediaEncodingProfile perfil, Action<double> avance, CancellationToken c)
    {
        bool bien = false;
        try
        {
            StorageFile f = await StorageFile.GetFileFromPathAsync(de).Tarea();
            StorageFolder d = await StorageFolder.GetFolderFromPathAsync(Path.GetDirectoryName(a)).Tarea();
            StorageFile s = await d.CreateFileAsync(Path.GetFileName(a), CreationCollisionOption.ReplaceExisting).Tarea();
            PrepareTranscodeResult r = await new MediaTranscoder().PrepareFileTranscodeAsync(f, s, perfil).Tarea();
            if (!r.CanTranscode) throw new Exception(NoSe);
            await r.TranscodeAsync().Tarea(avance, c);
            if (new FileInfo(a).Length == 0) throw new Exception(NoSe);
            bien = true;
        }
        catch (System.Runtime.InteropServices.COMException) { throw new Exception(NoSe); }
        finally { if (!bien) Borrar(a); }
    }

    const string NoSe = "Windows no sabe leer este archivo. Puede estar dañado o usar un formato que no trae.";

    static async Task<MediaEncodingProfile> Origen(string r)
    {
        try { return await MediaEncodingProfile.CreateFromFileAsync(await StorageFile.GetFileFromPathAsync(r).Tarea()).Tarea(); }
        catch (Exception) { throw new Exception(NoSe); }
    }

    public static async Task<string> Audio(string r, bool wav, string salida, Action<double> avance, CancellationToken c)
    {
        MediaEncodingProfile o = await Origen(r);
        if (o.Audio == null) throw new Exception("Este vídeo no tiene sonido.");
        string s = salida ?? Junto(r, "", wav ? ".wav" : ".mp3");
        await Pasar(r, s, wav ? MediaEncodingProfile.CreateWav(AudioEncodingQuality.High) : MediaEncodingProfile.CreateMp3(AudioEncodingQuality.High), avance, c);
        return s;
    }

    static MediaEncodingProfile Perfil(MediaEncodingProfile o, int alto, double bits, uint audio)
    {
        MediaEncodingProfile p = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD1080p);
        double an = o.Video.Width, al = o.Video.Height, e = Math.Min(1, alto / Math.Min(an, al));
        e = Math.Min(e, 3840 / Math.Max(an, al));
        p.Video.Width = (uint)(Math.Round(an * e / 2) * 2);
        p.Video.Height = (uint)(Math.Round(al * e / 2) * 2);
        double fps = Fps(o);
        p.Video.FrameRate.Numerator = (uint)Math.Round(fps * 1000); p.Video.FrameRate.Denominator = 1000;
        p.Video.Bitrate = (uint)bits;
        if (o.Audio == null) p.Audio = null; else p.Audio.Bitrate = audio;
        return p;
    }

    // En MKV y WEBM Windows a veces da un valor sin sentido; entonces se usan 30.
    static double Fps(MediaEncodingProfile o)
    {
        double f = o.Video.FrameRate.Denominator == 0 ? 0 : (double)o.Video.FrameRate.Numerator / o.Video.FrameRate.Denominator;
        return f < 20 || f > 61 ? 30 : f;
    }

    public static async Task<string> VideoMp4(string r, Action<double> avance, CancellationToken c)
    {
        MediaEncodingProfile o = await Origen(r);
        if (o.Video == null || o.Video.Width == 0) throw new Exception("Este archivo no tiene imagen.");
        string s = Junto(r, "", ".mp4");
        double bits = Math.Max(1.5e6, Math.Min(40e6, (double)o.Video.Width * o.Video.Height * Fps(o) * .12));
        await Pasar(r, s, Perfil(o, 2160, bits, 192000), avance, c);
        return s;
    }

    public static async Task<string> VideoPeso(string r, int mb, Action<double> avance, CancellationToken c)
    {
        long meta = mb * 1000L * 1000;
        if (new FileInfo(r).Length <= meta) throw new SinCambiosException("Ya cabía en " + mb + " MB");
        MediaEncodingProfile o = await Origen(r);
        if (o.Video == null || o.Video.Width == 0) throw new Exception("Este archivo no tiene imagen.");
        double seg = (await (await StorageFile.GetFileFromPathAsync(r).Tarea()).Properties.GetVideoPropertiesAsync().Tarea()).Duration.TotalSeconds;
        if (seg <= 0) throw new Exception(NoSe);
        string s = Junto(r, " (" + mb + " MB)", ".mp4");
        double margen = .94;
        for (int intento = 0; intento < 4; intento++)
        {
            double total = meta * 8 * margen / seg;
            uint audio = o.Audio == null ? 0u : total > 1.2e6 ? 128000u : 96000u;
            double video = Math.Min(total - audio, 30e6);
            if (video < 120000) throw new Exception("Dura demasiado para caber en " + mb + " MB con una calidad aceptable. Prueba con un tamaño mayor.");
            double q = Fps(o) > 40 ? 1.5 : 1;
            int alto = video > 4e6 * q ? 1080 : video > 1.5e6 * q ? 720 : video > 6e5 * q ? 480 : 360;
            await Pasar(r, s, Perfil(o, alto, video, audio), avance, c);
            long sale = new FileInfo(s).Length;
            if (sale <= meta) return s;
            Borrar(s);
            margen *= .96 * meta / sale;
        }
        throw new Exception("No he conseguido que quepa en " + mb + " MB. Prueba con un tamaño mayor.");
    }
}

/// Audio de un enlace. Lo descarga yt-dlp, un programa libre que se guarda junto a la app.
static class Enlace
{
    const string Sitio = "https://github.com/yt-dlp/yt-dlp/releases/latest/download/";
    public static string Exe = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "yt-dlp.exe");
    public static bool Listo { get { return File.Exists(Exe); } }

    public static async Task Instalar(Action<double> avance, CancellationToken c)
    {
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        string nuevo = Exe + ".nuevo";
        try
        {
            using (WebClient w = new WebClient())
            using (c.Register(() => w.CancelAsync()))
            {
                w.DownloadProgressChanged += (s, e) => avance(e.ProgressPercentage / 100.0);
                string sumas = await w.DownloadStringTaskAsync(Sitio + "SHA2-256SUMS");
                Match m = Regex.Match(sumas, @"^([0-9a-f]{64})\s+yt-dlp\.exe\s*$", RegexOptions.Multiline);
                await w.DownloadFileTaskAsync(Sitio + "yt-dlp.exe", nuevo);
                string suma;
                using (SHA256 h = SHA256.Create()) using (FileStream f = File.OpenRead(nuevo)) suma = BitConverter.ToString(h.ComputeHash(f)).Replace("-", "").ToLowerInvariant();
                if (!m.Success || m.Groups[1].Value != suma) throw new Exception("La descarga de yt-dlp no coincide con la original. No se ha instalado.");
            }
            if (File.Exists(Exe)) File.Delete(Exe);
            File.Move(nuevo, Exe);
        }
        catch (WebException) { c.ThrowIfCancellationRequested(); throw new Exception("No se ha podido descargar yt-dlp. Revisa tu conexión."); }
        catch (UnauthorizedAccessException) { throw new Exception("No puedo escribir en la carpeta de la app. Muévela, por ejemplo, a Documentos."); }
        finally { if (File.Exists(nuevo)) File.Delete(nuevo); }
    }

    /// Devuelve la dirección si es una web válida; si no, null.
    public static string Validar(string t)
    {
        Uri u;
        t = t.Trim();
        return Uri.TryCreate(t, UriKind.Absolute, out u) && (u.Scheme == "http" || u.Scheme == "https") && !t.Contains("\"") ? u.AbsoluteUri : null;
    }

    public static async Task<string> Mp3(string url, string destino, Action<string, double> avance, CancellationToken c)
    {
        string tmp = Path.Combine(Path.GetTempPath(), "Conversor-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try
        {
            string error = await Task.Run(() => Bajar(url, tmp, v => avance("Descargando el audio…", v * .7), c));
            if (error != null && File.GetLastWriteTime(Exe) < DateTime.Now.AddDays(-1))
            {
                // Las webs cambian a menudo y yt-dlp se actualiza para seguirles el paso.
                avance("Actualizando yt-dlp…", 0);
                await Instalar(v => { }, c);
                error = await Task.Run(() => Bajar(url, tmp, v => avance("Descargando el audio…", v * .7), c));
            }
            string f = Directory.GetFiles(tmp).Where(x => !x.EndsWith(".part")).OrderByDescending(x => new FileInfo(x).Length).FirstOrDefault();
            if (error != null || f == null) throw new Exception(error ?? "Ese enlace no tiene un vídeo que se pueda descargar. Los directos no valen.");
            avance("Pasando a MP3…", .7);
            return await Motor.Audio(f, false, Base.Libre(Path.Combine(destino, Path.GetFileNameWithoutExtension(f) + ".mp3")), v => avance("Pasando a MP3…", .7 + v * .3), c);
        }
        finally { try { Directory.Delete(tmp, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }

    static string Bajar(string url, string tmp, Action<double> avance, CancellationToken c)
    {
        ProcessStartInfo i = new ProcessStartInfo(Exe, "--ignore-config --no-playlist --no-mtime --newline --js-runtimes node --fixup never --windows-filenames --match-filter \"!is_live\" "
            + "-f \"bestaudio[ext=m4a][audio_channels<=2]/bestaudio[ext=m4a]/bestaudio/best\" --progress-template \"download:AVANCE %(progress._percent_str)s\" -o \"%(title).120B.%(ext)s\" -- \"" + url + "\"");
        i.WorkingDirectory = tmp; i.UseShellExecute = false; i.CreateNoWindow = true; i.RedirectStandardOutput = true; i.RedirectStandardError = true;
        string error = null;
        using (Process p = new Process { StartInfo = i })
        {
            p.OutputDataReceived += (s, e) =>
            {
                Match m = Regex.Match(e.Data ?? "", @"AVANCE\s+([\d.]+)%");
                if (m.Success) avance(double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) / 100);
            };
            p.ErrorDataReceived += (s, e) => { if ((e.Data ?? "").StartsWith("ERROR")) error = e.Data; };
            p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine();
            while (!p.WaitForExit(200))
                if (c.IsCancellationRequested)
                {
                    // Cierra también el proceso hijo que abre yt-dlp.
                    using (Process k = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "taskkill.exe"), "/T /F /PID " + p.Id) { UseShellExecute = false, CreateNoWindow = true })) k.WaitForExit();
                    p.WaitForExit();
                    c.ThrowIfCancellationRequested();
                }
            p.WaitForExit();
            if (p.ExitCode == 0) return null;
        }
        error = error ?? "";
        if (Regex.IsMatch(error, "unavailable|removed|not exist|404", RegexOptions.IgnoreCase)) return "El vídeo no existe o ya no está disponible.";
        if (Regex.IsMatch(error, "private|sign in|log in|login|members", RegexOptions.IgnoreCase)) return "Ese vídeo es privado o pide iniciar sesión.";
        if (error.Contains("Unsupported URL")) return "No sé sacar vídeos de esa web.";
        if (Regex.IsMatch(error, "resolve|timed out|connection", RegexOptions.IgnoreCase)) return "No hay conexión con esa web.";
        return "No se ha podido descargar. Prueba más tarde o con otro enlace.";
    }
}
