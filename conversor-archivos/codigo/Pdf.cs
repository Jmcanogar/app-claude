// Unir PDF y sacar páginas sin perder calidad ni texto: se copian los objetos tal cual y solo se renumeran.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

class Nombre { public string V; public Nombre(string v) { V = v; } }
class Ref { public int N; public Ref(int n) { N = n; } }
/// Números, textos y palabras: se conservan byte a byte.
class Crudo { public byte[] B; public Crudo(byte[] b) { B = b; } }
class Flujo { public Dictionary<string, object> D; public byte[] Datos; }
class PaginaPdf { public LectorPdf Doc; public int N; public Dictionary<string, object> D; }

class LectorPdf
{
    public static readonly Encoding Latin = Encoding.GetEncoding(28591);
    readonly byte[] d;
    struct Sitio { public int Clase, A, B; }
    readonly Dictionary<int, Sitio> tabla = new Dictionary<int, Sitio>();
    readonly Dictionary<int, object> cache = new Dictionary<int, object>();
    readonly Dictionary<int, object[]> paquetes = new Dictionary<int, object[]>();
    Dictionary<string, object> final = new Dictionary<string, object>();
    bool reconstruido;
    public readonly List<PaginaPdf> Paginas = new List<PaginaPdf>();
    /// Nodos del árbol de páginas: no se copian, porque el PDF nuevo tiene el suyo.
    public readonly HashSet<int> Nodos = new HashSet<int>();

    public LectorPdf(byte[] datos)
    {
        d = datos;
        try { LeerTabla(); }
        catch (Exception e) { if (!Roto(e)) throw; Reconstruir(); }
        if (Cargar() == 0 && !reconstruido) { Reconstruir(); Cargar(); }
        if (Paginas.Count == 0) throw new Exception("El PDF está dañado o no tiene páginas.");
    }

    static bool Roto(Exception e) { return e is FormatException || e is IndexOutOfRangeException || e is InvalidCastException || e is KeyNotFoundException || e is InvalidDataException || e is ArgumentException || e is OverflowException; }

    int Cargar()
    {
        if (final.ContainsKey("Encrypt") && Ver(final["Encrypt"]) != null) throw new Exception("El PDF está protegido. Quítale antes la contraseña.");
        Paginas.Clear(); Nodos.Clear();
        try
        {
            Dictionary<string, object> raiz = Dic(Get(final, "Root"));
            if (raiz == null || !raiz.ContainsKey("Pages")) return 0;
            Andar(raiz["Pages"], new Dictionary<string, object>());
        }
        catch (Exception e) { if (!Roto(e) || reconstruido) throw; Paginas.Clear(); }
        return Paginas.Count;
    }

    static readonly string[] Heredables = { "Resources", "MediaBox", "CropBox", "Rotate" };

    void Andar(object nodo, Dictionary<string, object> heredado)
    {
        Ref r = nodo as Ref;
        if (r != null && !Nodos.Add(r.N)) return;
        Dictionary<string, object> x = Dic(nodo);
        if (x == null) return;
        Dictionary<string, object> h = new Dictionary<string, object>(heredado);
        foreach (string k in Heredables) if (x.ContainsKey(k)) h[k] = x[k];
        object hijos = Get(x, "Kids");
        if (hijos is List<object>) { foreach (object o in (List<object>)hijos) Andar(o, h); return; }
        Dictionary<string, object> pag = new Dictionary<string, object>(x);
        foreach (KeyValuePair<string, object> kv in h) pag[kv.Key] = kv.Value;
        Paginas.Add(new PaginaPdf { Doc = this, N = r == null ? -1 : r.N, D = pag });
    }

    // ----- Acceso -----

    public object Ver(object o) { for (int i = 0; o is Ref && i < 50; i++) o = Objeto(((Ref)o).N); return o; }
    object Get(Dictionary<string, object> x, string k) { object v; return x.TryGetValue(k, out v) ? Ver(v) : null; }
    Dictionary<string, object> Dic(object o) { o = Ver(o); Flujo f = o as Flujo; return f != null ? f.D : o as Dictionary<string, object>; }
    static int Entero(object o) { return (int)double.Parse(Latin.GetString(((Crudo)o).B), System.Globalization.CultureInfo.InvariantCulture); }

    public object Objeto(int n)
    {
        object o;
        if (cache.TryGetValue(n, out o)) return o;
        cache[n] = null;
        Sitio s;
        if (!tabla.TryGetValue(n, out s) || s.Clase == 0) return null;
        if (s.Clase == 2) o = DePaquete(s.A, n);
        else
        {
            int num;
            try { o = LeerObjeto(s.A, out num); } catch (Exception e) { if (!Roto(e)) throw; num = -1; o = null; }
            if (num != n)
            {
                if (reconstruido) return null;
                Reconstruir();
                return Objeto(n);
            }
        }
        cache[n] = o;
        return o;
    }

    object DePaquete(int paquete, int n)
    {
        object[] c;
        if (!paquetes.TryGetValue(paquete, out c))
        {
            Flujo f = (Flujo)Objeto(paquete);
            int cuantos = Entero(Get(f.D, "N")), primero = Entero(Get(f.D, "First"));
            LectorTrozo t = new LectorTrozo(Abrir(f));
            List<int> nums = new List<int>(), pos = new List<int>();
            for (int i = 0; i < cuantos; i++) { nums.Add(Entero(t.Leer())); pos.Add(Entero(t.Leer())); }
            Dictionary<int, object> m = new Dictionary<int, object>();
            for (int i = 0; i < cuantos; i++) { t.P = primero + pos[i]; m[nums[i]] = t.Leer(); }
            paquetes[paquete] = c = new object[] { m };
        }
        object o;
        return ((Dictionary<int, object>)c[0]).TryGetValue(n, out o) ? o : null;
    }

    object LeerObjeto(int desde, out int num)
    {
        LectorTrozo t = new LectorTrozo(d) { P = desde };
        num = Entero(t.Leer()); t.Leer();
        if (t.Palabra() != "obj") throw new FormatException();
        object o = t.Leer();
        Dictionary<string, object> x = o as Dictionary<string, object>;
        if (x == null) return o;
        t.Saltar();
        if (!Empieza(t.P, "stream")) return o;
        int a = t.P + 6;
        if (d[a] == 13) a++;
        if (d[a] == 10) a++;
        int largo = -1;
        object l = x.ContainsKey("Length") ? Ver(x["Length"]) : null;
        if (l is Crudo) largo = Entero(l);
        if (largo < 0 || a + largo > d.Length || !TrasBlancos(a + largo, "endstream"))
        {
            int f = Buscar("endstream", a);
            if (f < 0) throw new FormatException();
            if (f > a && d[f - 1] == 10) f--;
            if (f > a && d[f - 1] == 13) f--;
            largo = f - a;
        }
        byte[] b = new byte[largo];
        Array.Copy(d, a, b, 0, largo);
        return new Flujo { D = x, Datos = b };
    }

    bool Empieza(int i, string s) { if (i < 0 || i + s.Length > d.Length) return false; for (int k = 0; k < s.Length; k++) if (d[i + k] != s[k]) return false; return true; }
    bool TrasBlancos(int i, string s) { while (i < d.Length && d[i] <= 32) i++; return Empieza(i, s); }
    int Buscar(string s, int desde) { for (int i = desde; i <= d.Length - s.Length; i++) if (d[i] == s[0] && Empieza(i, s)) return i; return -1; }

    // ----- Índice de objetos -----

    void LeerTabla()
    {
        int i = -1;
        for (int k = d.Length - 9; k >= 0 && k > d.Length - 4096; k--) if (Empieza(k, "startxref")) { i = k; break; }
        if (i < 0) throw new FormatException();
        LectorTrozo t = new LectorTrozo(d) { P = i + 9 };
        int sitio = Entero(t.Leer());
        HashSet<int> vistos = new HashSet<int>();
        bool primera = true;
        Queue<int> cola = new Queue<int>();
        cola.Enqueue(sitio);
        while (cola.Count > 0)
        {
            sitio = cola.Dequeue();
            if (!vistos.Add(sitio)) continue;
            Dictionary<string, object> x = LeerSeccion(sitio);
            if (primera) { final = x; primera = false; }
            if (x.ContainsKey("XRefStm")) { int s = Entero(x["XRefStm"]); if (vistos.Add(s)) LeerSeccion(s); }
            if (x.ContainsKey("Prev")) cola.Enqueue(Entero(Ver(x["Prev"])));
        }
    }

    void Apuntar(int n, int clase, int a, int b) { if (!tabla.ContainsKey(n)) tabla[n] = new Sitio { Clase = clase, A = a, B = b }; }

    Dictionary<string, object> LeerSeccion(int sitio)
    {
        LectorTrozo t = new LectorTrozo(d) { P = sitio };
        t.Saltar();
        if (Empieza(t.P, "xref"))
        {
            t.P += 4;
            while (true)
            {
                t.Saltar();
                if (Empieza(t.P, "trailer")) { t.P += 7; return (Dictionary<string, object>)t.Leer(); }
                int n = Entero(t.Leer()), c = Entero(t.Leer());
                for (int i = 0; i < c; i++)
                {
                    int a = Entero(t.Leer()), g = Entero(t.Leer());
                    string que = t.Palabra();
                    if (que == "n") Apuntar(n + i, 1, a, g); else if (que == "f") Apuntar(n + i, 0, 0, 0); else throw new FormatException();
                }
            }
        }
        int num;
        Flujo f = (Flujo)LeerObjeto(sitio, out num);
        byte[] b = Abrir(f);
        int[] w = ((List<object>)f.D["W"]).Select(Entero).ToArray();
        List<int> ind = f.D.ContainsKey("Index") ? ((List<object>)Ver(f.D["Index"])).Select(Entero).ToList() : new List<int> { 0, Entero(f.D["Size"]) };
        int q = 0;
        for (int k = 0; k + 1 < ind.Count; k += 2)
            for (int i = 0; i < ind[k + 1] && q + w.Sum() <= b.Length; i++)
            {
                int[] v = new int[3];
                for (int j = 0; j < 3; j++) for (int m = 0; m < w[j]; m++) v[j] = (v[j] << 8) | b[q++];
                Apuntar(ind[k] + i, w[0] == 0 ? 1 : v[0], v[1], v[2]);
            }
        return f.D;
    }

    /// El índice está mal: se buscan los objetos uno a uno por todo el archivo.
    void Reconstruir()
    {
        reconstruido = true;
        tabla.Clear(); cache.Clear(); paquetes.Clear();
        string s = Latin.GetString(d);
        foreach (Match m in Regex.Matches(s, @"(?<!\d)(\d{1,9})\s+\d{1,5}\s+obj\b")) tabla[int.Parse(m.Groups[1].Value)] = new Sitio { Clase = 1, A = m.Index };
        Dictionary<string, object> nuevo = new Dictionary<string, object>();
        foreach (Match m in Regex.Matches(s, @"\btrailer\b"))
            try { Dictionary<string, object> x = new LectorTrozo(d) { P = m.Index + 7 }.Leer() as Dictionary<string, object>; if (x != null) foreach (KeyValuePair<string, object> kv in x) nuevo[kv.Key] = kv.Value; }
            catch (Exception e) { if (!Roto(e)) throw; }
        foreach (int n in tabla.Keys.ToList())
        {
            object o = Objeto(n);
            Flujo f = o as Flujo;
            Dictionary<string, object> x = f != null ? f.D : o as Dictionary<string, object>;
            Nombre tipo = x != null && x.ContainsKey("Type") ? x["Type"] as Nombre : null;
            if (tipo == null) continue;
            if (tipo.V == "XRef") foreach (string k in new[] { "Root", "Encrypt" }) if (x.ContainsKey(k)) nuevo[k] = x[k];
            if (tipo.V == "Catalog" && !nuevo.ContainsKey("Root")) nuevo["Root"] = new Ref(n);
            if (tipo.V == "ObjStm" && f != null)
                try
                {
                    LectorTrozo t = new LectorTrozo(Abrir(f));
                    for (int i = Entero(Get(x, "N")); i > 0; i--) { int k = Entero(t.Leer()); t.Leer(); if (!tabla.ContainsKey(k)) { tabla[k] = new Sitio { Clase = 2, A = n }; cache.Remove(k); } }
                }
                catch (Exception e) { if (!Roto(e)) throw; }
        }
        if (!nuevo.ContainsKey("Root"))
            foreach (int n in tabla.Keys.ToList()) { Dictionary<string, object> x = Objeto(n) as Dictionary<string, object>; if (x != null && x.ContainsKey("Pages") && x.ContainsKey("Type")) nuevo["Root"] = new Ref(n); }
        final = nuevo;
    }

    byte[] Abrir(Flujo f)
    {
        object fil = Get(f.D, "Filter"), par = Get(f.D, "DecodeParms");
        List<object> fs = fil == null ? new List<object>() : fil as List<object> ?? new List<object> { fil };
        byte[] b = f.Datos;
        for (int i = 0; i < fs.Count; i++)
        {
            string n = ((Nombre)Ver(fs[i])).V;
            if (n != "FlateDecode" && n != "Fl") throw new Exception("Este PDF usa un formato interno poco común que no sé unir.");
            using (MemoryStream sal = new MemoryStream())
            {
                using (DeflateStream z = new DeflateStream(new MemoryStream(b, 2, b.Length - 2), CompressionMode.Decompress)) z.CopyTo(sal);
                b = sal.ToArray();
            }
            Dictionary<string, object> q = Dic(par is List<object> ? ((List<object>)par)[i] : par);
            int pred = q != null && q.ContainsKey("Predictor") ? Entero(Get(q, "Predictor")) : 1;
            if (pred >= 10) b = SinPredictor(b, q);
            else if (pred != 1) throw new Exception("Este PDF usa un formato interno poco común que no sé unir.");
        }
        return b;
    }

    byte[] SinPredictor(byte[] b, Dictionary<string, object> q)
    {
        Func<string, int, int> v = (k, def) => q.ContainsKey(k) ? Entero(Get(q, k)) : def;
        int bpp = Math.Max(1, v("Colors", 1) * v("BitsPerComponent", 8) / 8), fila = (v("Columns", 1) * v("Colors", 1) * v("BitsPerComponent", 8) + 7) / 8;
        int filas = b.Length / (fila + 1);
        byte[] s = new byte[filas * fila];
        for (int y = 0; y < filas; y++)
        {
            int t = b[y * (fila + 1)];
            for (int x = 0; x < fila; x++)
            {
                int iz = x >= bpp ? s[y * fila + x - bpp] : 0, ar = y > 0 ? s[(y - 1) * fila + x] : 0, di = x >= bpp && y > 0 ? s[(y - 1) * fila + x - bpp] : 0;
                int suma = 0;
                if (t == 1) suma = iz; else if (t == 2) suma = ar; else if (t == 3) suma = (iz + ar) / 2;
                else if (t == 4) { int e = iz + ar - di, a1 = Math.Abs(e - iz), a2 = Math.Abs(e - ar), a3 = Math.Abs(e - di); suma = a1 <= a2 && a1 <= a3 ? iz : a2 <= a3 ? ar : di; }
                s[y * fila + x] = (byte)(b[y * (fila + 1) + 1 + x] + suma);
            }
        }
        return s;
    }
}

/// Lee la sintaxis de PDF desde una posición.
class LectorTrozo
{
    readonly byte[] d;
    public int P;
    public LectorTrozo(byte[] datos) { d = datos; }

    static bool Blanco(byte c) { return c == 0 || c == 9 || c == 10 || c == 12 || c == 13 || c == 32; }
    static bool Limite(byte c) { return Blanco(c) || c == '(' || c == ')' || c == '<' || c == '>' || c == '[' || c == ']' || c == '{' || c == '}' || c == '/' || c == '%'; }

    public void Saltar()
    {
        while (P < d.Length)
            if (Blanco(d[P])) P++;
            else if (d[P] == '%') while (P < d.Length && d[P] != 10 && d[P] != 13) P++;
            else return;
    }

    public string Palabra()
    {
        Saltar();
        int a = P;
        while (P < d.Length && !Limite(d[P])) P++;
        return LectorPdf.Latin.GetString(d, a, P - a);
    }

    Crudo Trozo(int a) { byte[] b = new byte[P - a]; Array.Copy(d, a, b, 0, b.Length); return new Crudo(b); }

    public object Leer()
    {
        Saltar();
        int a = P;
        byte c = d[P];
        if (c == '/') { P++; int n = P; while (P < d.Length && !Limite(d[P])) P++; return new Nombre(LectorPdf.Latin.GetString(d, n, P - n)); }
        if (c == '(')
        {
            int hondo = 0;
            do { if (d[P] == '\\') P++; else if (d[P] == '(') hondo++; else if (d[P] == ')') hondo--; P++; } while (hondo > 0);
            return Trozo(a);
        }
        if (c == '<' && d[P + 1] == '<')
        {
            P += 2;
            Dictionary<string, object> x = new Dictionary<string, object>();
            while (true)
            {
                Saltar();
                if (d[P] == '>' && d[P + 1] == '>') { P += 2; return x; }
                Nombre k = Leer() as Nombre;
                if (k == null) throw new FormatException();
                object v = Leer();
                if (v != null) x[k.V] = v;
            }
        }
        if (c == '<') { while (d[P] != '>') P++; P++; return Trozo(a); }
        if (c == '[')
        {
            P++;
            List<object> l = new List<object>();
            while (true) { Saltar(); if (d[P] == ']') { P++; return l; } l.Add(Leer()); }
        }
        string s = Palabra();
        if (s == "") throw new FormatException();
        if (s == "null") return null;
        int num;
        if (int.TryParse(s, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out num))
        {
            // "12 0 R" es una referencia; "12 0" a secas son dos números.
            int vuelta = P, g;
            string s2 = Palabra();
            if (s2.Length > 0 && s2.Length < 6 && int.TryParse(s2, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out g) && Palabra() == "R") return new Ref(num);
            P = vuelta;
        }
        return new Crudo(LectorPdf.Latin.GetBytes(s));
    }
}

class EscritorPdf
{
    readonly MemoryStream s = new MemoryStream();
    readonly Dictionary<int, long> sitios = new Dictionary<int, long>();
    int ultimo = 2;

    public EscritorPdf() { T("%PDF-1.7\n%\u00e2\u00e3\u00cf\u00d3\n"); }
    void T(string t) { byte[] b = LectorPdf.Latin.GetBytes(t); s.Write(b, 0, b.Length); }
    public int Nuevo() { return ++ultimo; }

    void Valor(object o, Func<Ref, int> donde)
    {
        if (o == null) T("null");
        else if (o is Crudo) { byte[] b = ((Crudo)o).B; s.Write(b, 0, b.Length); }
        else if (o is Nombre) T("/" + ((Nombre)o).V);
        else if (o is Ref) { int n = donde((Ref)o); T(n == 0 ? "null" : n + " 0 R"); }
        else if (o is List<object>) { T("["); foreach (object x in (List<object>)o) { Valor(x, donde); T(" "); } T("]"); }
        else { T("<<"); foreach (KeyValuePair<string, object> kv in (Dictionary<string, object>)o) { T("/" + kv.Key + " "); Valor(kv.Value, donde); T("\n"); } T(">>"); }
    }

    public void Poner(int n, object o, Func<Ref, int> donde)
    {
        sitios[n] = s.Position;
        T(n + " 0 obj\n");
        Flujo f = o as Flujo;
        if (f == null) Valor(o, donde);
        else
        {
            Dictionary<string, object> x = new Dictionary<string, object>(f.D);
            x["Length"] = new Crudo(LectorPdf.Latin.GetBytes(f.Datos.Length.ToString()));
            Valor(x, donde); T("\nstream\n"); s.Write(f.Datos, 0, f.Datos.Length); T("\nendstream");
        }
        T("\nendobj\n");
    }

    public byte[] Cerrar(List<int> paginas)
    {
        sitios[1] = s.Position; T("1 0 obj\n<</Type/Catalog/Pages 2 0 R>>\nendobj\n");
        sitios[2] = s.Position; T("2 0 obj\n<</Type/Pages/Count " + paginas.Count + "/Kids[" + string.Join(" ", paginas.Select(n => n + " 0 R")) + "]>>\nendobj\n");
        long x = s.Position;
        T("xref\n0 " + (ultimo + 1) + "\n0000000000 65535 f \n");
        for (int i = 1; i <= ultimo; i++) T(sitios.ContainsKey(i) ? sitios[i].ToString("D10") + " 00000 n \n" : "0000000000 00000 f \n");
        T("trailer\n<</Size " + (ultimo + 1) + "/Root 1 0 R>>\nstartxref\n" + x + "\n%%EOF\n");
        return s.ToArray();
    }
}

static class Pdf
{
    public static byte[] Juntar(List<PaginaPdf> paginas)
    {
        EscritorPdf w = new EscritorPdf();
        List<int> nums = paginas.Select(x => w.Nuevo()).ToList();
        Dictionary<LectorPdf, Dictionary<int, int>> mapas = new Dictionary<LectorPdf, Dictionary<int, int>>();
        Queue<Tuple<LectorPdf, int, int>> cola = new Queue<Tuple<LectorPdf, int, int>>();
        for (int i = 0; i < paginas.Count; i++)
        {
            if (!mapas.ContainsKey(paginas[i].Doc)) mapas[paginas[i].Doc] = new Dictionary<int, int>();
            if (paginas[i].N >= 0 && !mapas[paginas[i].Doc].ContainsKey(paginas[i].N)) mapas[paginas[i].Doc][paginas[i].N] = nums[i];
        }
        Func<LectorPdf, Func<Ref, int>> donde = doc => r =>
        {
            int n;
            if (mapas[doc].TryGetValue(r.N, out n)) return n;
            if (doc.Nodos.Contains(r.N)) return 0;
            mapas[doc][r.N] = n = w.Nuevo();
            cola.Enqueue(Tuple.Create(doc, r.N, n));
            return n;
        };
        for (int i = 0; i < paginas.Count; i++)
        {
            Dictionary<string, object> x = new Dictionary<string, object>(paginas[i].D);
            foreach (string k in new[] { "Parent", "StructParents", "B" }) x.Remove(k);
            x["Type"] = new Nombre("Page");
            x["Parent"] = new Crudo(LectorPdf.Latin.GetBytes("2 0 R"));
            w.Poner(nums[i], x, donde(paginas[i].Doc));
            while (cola.Count > 0) { Tuple<LectorPdf, int, int> t = cola.Dequeue(); w.Poner(t.Item3, t.Item1.Objeto(t.Item2), donde(t.Item1)); }
        }
        return w.Cerrar(nums);
    }

    /// "1-3, 5" → 1 2 3 5
    public static List<int> Rango(string texto, int total)
    {
        List<int> l = new List<int>();
        foreach (string t in texto.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
        {
            Match m = Regex.Match(t, @"^\s*(\d{1,6})\s*(?:-\s*(\d{1,6})\s*)?$");
            if (!m.Success) throw new Exception("No entiendo «" + t.Trim() + "». Escribe las páginas así: 1-3, 5");
            int a = int.Parse(m.Groups[1].Value), b = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : a;
            if (a < 1 || b < a || b > total) throw new Exception("El PDF tiene " + total + " páginas y has pedido «" + t.Trim() + "».");
            for (int i = a; i <= b; i++) l.Add(i);
        }
        if (l.Count == 0) throw new Exception("Escribe qué páginas quieres, por ejemplo: 1-3, 5");
        return l;
    }

    /// Una foto por página A4, vertical u horizontal según la foto.
    public static byte[] DeFotos(IEnumerable<Tuple<byte[], int, int>> jpgs)
    {
        EscritorPdf w = new EscritorPdf();
        List<int> pags = new List<int>();
        foreach (Tuple<byte[], int, int> j in jpgs)
        {
            double an = j.Item2 > j.Item3 ? 842 : 595, al = j.Item2 > j.Item3 ? 595 : 842, e = Math.Min((an - 40) / j.Item2, (al - 40) / j.Item3);
            double x = j.Item2 * e, y = j.Item3 * e;
            Func<string, object> leer = t => new LectorTrozo(LectorPdf.Latin.GetBytes(t + " ")).Leer();
            int foto = w.Nuevo(), dibujo = w.Nuevo(), pag = w.Nuevo();
            w.Poner(foto, new Flujo { Datos = j.Item1, D = (Dictionary<string, object>)leer("<</Type/XObject/Subtype/Image/Width " + j.Item2 + "/Height " + j.Item3 + "/ColorSpace/DeviceRGB/BitsPerComponent 8/Filter/DCTDecode>>") }, null);
            w.Poner(dibujo, new Flujo { D = new Dictionary<string, object>(), Datos = LectorPdf.Latin.GetBytes(string.Format(System.Globalization.CultureInfo.InvariantCulture, "q {0:0.##} 0 0 {1:0.##} {2:0.##} {3:0.##} cm /F Do Q", x, y, (an - x) / 2, (al - y) / 2)) }, null);
            w.Poner(pag, leer("<</Type/Page/Parent 2 0 R/MediaBox[0 0 " + an + " " + al + "]/Contents " + dibujo + " 0 R/Resources<</XObject<</F " + foto + " 0 R>>>>>>"), r => r.N);
            pags.Add(pag);
        }
        return w.Cerrar(pags);
    }
}
