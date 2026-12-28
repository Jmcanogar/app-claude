// Apagado programado: apaga, reinicia o suspende el PC a una hora o tras un tiempo.
// Se compila con compilar.ps1 (usa el compilador de C# que ya trae Windows).
//
// Prueba sin apagar nada:  "Apagado programado.exe" --simular registro.txt
// En ese modo cada minuto dura 5 segundos y la acción solo se anota en el archivo.
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("Apagado programado")]
[assembly: AssemblyProduct("Apagado programado")]
[assembly: AssemblyVersion("1.0.0.0")]

static class Programa
{
    public static string ArchivoSimulacion;

    [DllImport("user32.dll")]
    static extern bool SetProcessDPIAware();

    [STAThread]
    static void Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--simular") ArchivoSimulacion = args[1];
        string id = ArchivoSimulacion == null ? "ApagadoProgramado" : "ApagadoProgramadoSimulado";

        bool primera;
        using (EventWaitHandle mostrar = new EventWaitHandle(false, EventResetMode.AutoReset, id, out primera))
        {
            // Si ya está abierta, se muestra esa ventana en vez de abrir otra.
            if (!primera) { mostrar.Set(); return; }

            SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new Ventana(mostrar));
        }
    }
}

static class Estilo
{
    public static readonly Color Fondo = Color.FromArgb(24, 26, 32);
    public static readonly Color Panel = Color.FromArgb(38, 41, 50);
    public static readonly Color Texto = Color.FromArgb(240, 242, 246);
    public static readonly Color Suave = Color.FromArgb(168, 174, 188);
    public static readonly Color Acento = Color.FromArgb(37, 99, 235);
    public static readonly Color Peligro = Color.FromArgb(200, 45, 45);

    public static Button Boton(string texto, Color fondo, int x, int y, int ancho, int alto)
    {
        Button b = new Button();
        b.Text = texto;
        b.SetBounds(x, y, ancho, alto);
        Aplanar(b, fondo);
        return b;
    }

    public static RadioButton Opcion(string texto, int x, int y, int ancho)
    {
        RadioButton r = new RadioButton();
        r.Appearance = Appearance.Button;
        r.TextAlign = ContentAlignment.MiddleCenter;
        r.Text = texto;
        r.SetBounds(x, y, ancho, 36);
        Aplanar(r, Panel);
        r.FlatAppearance.CheckedBackColor = Acento;
        r.CheckedChanged += delegate { r.BackColor = r.Checked ? Acento : Panel; };
        return r;
    }

    static void Aplanar(ButtonBase b, Color fondo)
    {
        b.FlatStyle = FlatStyle.Flat;
        b.FlatAppearance.BorderSize = 0;
        b.BackColor = fondo;
        b.ForeColor = Texto;
        b.Cursor = Cursors.Hand;
    }

    public static Label Etiqueta(string texto, int x, int y, int ancho, int alto, Color color)
    {
        Label l = new Label();
        l.Text = texto;
        l.SetBounds(x, y, ancho, alto);
        l.ForeColor = color;
        l.TextAlign = ContentAlignment.MiddleLeft;
        return l;
    }
}

class Ventana : Form
{
    const int SegundosAviso = 60;
    const int RetrasoMaximo = 60;
    static readonly string[] Acciones = { "Apagar", "Reiniciar", "Suspender" };
    static readonly string[] Futuro = { "se apagará", "se reiniciará", "se suspenderá" };

    static readonly string[] Negacion = { "No apagar el PC", "No reiniciar el PC", "No suspender el PC" };

    [DllImport("kernel32.dll")]
    static extern uint SetThreadExecutionState(uint estado);
    const uint Continuo = 0x80000000, SistemaNecesario = 0x00000001;

    readonly System.Windows.Forms.Timer reloj = new System.Windows.Forms.Timer();
    readonly NotifyIcon bandeja = new NotifyIcon();
    readonly Aviso aviso;
    readonly Label cuenta, detalle;
    readonly RadioButton[] botonesAccion = new RadioButton[3];
    readonly RadioButton modoTiempo, modoHora;
    readonly Panel opciones, panelTiempo, panelHora;
    readonly NumericUpDown horas, minutos;
    readonly DateTimePicker hora;
    readonly Reloj esfera;
    readonly RadioButton ponerHora, ponerMinutos;
    bool ampliada;
    readonly CheckBox forzar;
    readonly Button programar, masTiempo, cancelar;
    readonly RegisteredWaitHandle esperaMostrar;

    DateTime? limite;   // en UTC
    int accion;
    bool forzarCierre;
    bool avisoBandejaDado;
    string mensaje;     // sustituye al texto de debajo del reloj hasta que se programe algo

    public Ventana(EventWaitHandle mostrar)
    {
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(420, 494);
        Font = new Font("Segoe UI", 10F);
        Text = Programa.ArchivoSimulacion == null ? "Apagado programado" : "Apagado programado (simulación)";
        BackColor = Estilo.Fondo;
        ForeColor = Estilo.Texto;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);

        cuenta = Estilo.Etiqueta("", 20, 16, 380, 66, Estilo.Texto);
        cuenta.Font = new Font("Segoe UI Semibold", 34F);
        cuenta.TextAlign = ContentAlignment.MiddleCenter;
        detalle = Estilo.Etiqueta("", 20, 84, 380, 28, Estilo.Suave);
        detalle.TextAlign = ContentAlignment.MiddleCenter;

        opciones = new Panel();
        opciones.SetBounds(20, 124, 380, 296);

        opciones.Controls.Add(Estilo.Etiqueta("Qué hacer", 0, 0, 380, 24, Estilo.Suave));
        Panel grupoAccion = new Panel();
        grupoAccion.SetBounds(0, 26, 380, 36);
        for (int i = 0; i < 3; i++)
        {
            botonesAccion[i] = Estilo.Opcion(Acciones[i], i * 128, 0, 124);
            botonesAccion[i].CheckedChanged += delegate { Refrescar(); };
            grupoAccion.Controls.Add(botonesAccion[i]);
        }
        opciones.Controls.Add(grupoAccion);

        opciones.Controls.Add(Estilo.Etiqueta("Cuándo", 0, 74, 380, 24, Estilo.Suave));
        Panel grupoModo = new Panel();
        grupoModo.SetBounds(0, 100, 380, 36);
        modoTiempo = Estilo.Opcion("Dentro de un tiempo", 0, 0, 188);
        modoHora = Estilo.Opcion("A una hora", 192, 0, 188);
        modoTiempo.CheckedChanged += delegate { Refrescar(); };
        grupoModo.Controls.Add(modoTiempo);
        grupoModo.Controls.Add(modoHora);
        opciones.Controls.Add(grupoModo);

        panelTiempo = new Panel();
        panelTiempo.SetBounds(0, 150, 380, 94);
        horas = Numero("Horas", 0, 99, 1);
        minutos = Numero("Minutos", 130, 59, 0);
        panelTiempo.Controls.Add(horas);
        panelTiempo.Controls.Add(Estilo.Etiqueta("h", 76, 0, 30, 32, Estilo.Suave));
        panelTiempo.Controls.Add(minutos);
        panelTiempo.Controls.Add(Estilo.Etiqueta("min", 206, 0, 50, 32, Estilo.Suave));
        int[] rapidos = { 15, 30, 60, 120 };
        string[] nombres = { "15 min", "30 min", "1 hora", "2 horas" };
        for (int i = 0; i < rapidos.Length; i++)
        {
            int total = rapidos[i];
            Button b = Estilo.Boton(nombres[i], Estilo.Panel, i * 96, 50, 92, 34);
            b.Click += delegate { horas.Value = total / 60; minutos.Value = total % 60; };
            panelTiempo.Controls.Add(b);
        }
        opciones.Controls.Add(panelTiempo);

        panelHora = new Panel();
        panelHora.SetBounds(0, 150, 380, 226);
        hora = new DateTimePicker();
        hora.AccessibleName = "Hora";
        hora.Format = DateTimePickerFormat.Custom;
        hora.CustomFormat = "HH:mm";
        hora.ShowUpDown = true;
        hora.Font = new Font("Segoe UI", 14F);
        hora.SetBounds(236, 4, 144, 32);
        DateTime enUnaHora = DateTime.Now.AddHours(1);
        hora.Value = enUnaHora.Date.AddHours(enUnaHora.Hour).AddMinutes(enUnaHora.Minute);
        panelHora.Controls.Add(hora);

        esfera = new Reloj();
        esfera.SetBounds(0, 0, 220, 220);
        esfera.Poner(hora.Value.Hour, hora.Value.Minute);
        panelHora.Controls.Add(esfera);
        ponerHora = Estilo.Opcion("Hora", 236, 50, 70);
        ponerMinutos = Estilo.Opcion("Minutos", 310, 50, 70);
        ponerHora.Checked = true;
        panelHora.Controls.Add(ponerHora);
        panelHora.Controls.Add(ponerMinutos);
        panelHora.Controls.Add(Estilo.Etiqueta("Pulsa en el reloj la hora y luego los minutos.\n\nSi esa hora ya ha pasado, será mañana.", 236, 94, 144, 126, Estilo.Suave));

        // El valor bueno es siempre el de "hora"; la esfera lo enseña y lo cambia.
        hora.ValueChanged += delegate { esfera.Poner(hora.Value.Hour, hora.Value.Minute); Refrescar(); };
        esfera.Cambiada += delegate { hora.Value = hora.Value.Date.AddHours(esfera.Hora).AddMinutes(esfera.Minuto); };
        esfera.HoraElegida += delegate { ponerMinutos.Checked = true; };
        ponerMinutos.CheckedChanged += delegate { esfera.EnMinutos = ponerMinutos.Checked; };
        opciones.Controls.Add(panelHora);

        forzar = new CheckBox();
        forzar.Text = "Cerrar los programas a la fuerza (pierdes lo no guardado)";
        forzar.SetBounds(0, 256, 380, 30);
        forzar.Cursor = Cursors.Hand;
        opciones.Controls.Add(forzar);

        programar = Estilo.Boton("Programar", Estilo.Acento, 20, 430, 380, 46);
        programar.Click += delegate { Programar(); };
        masTiempo = Estilo.Boton("+10 min", Estilo.Panel, 20, 430, 120, 46);
        masTiempo.Click += delegate { Aplazar(); };
        cancelar = Estilo.Boton("Cancelar", Estilo.Peligro, 146, 430, 254, 46);
        cancelar.Click += delegate { Cancelar(); };

        Controls.AddRange(new Control[] { cuenta, detalle, opciones, programar, masTiempo, cancelar });
        ResumeLayout(false);

        botonesAccion[0].Checked = true;
        modoHora.Checked = true;

        aviso = new Aviso(Aplazar, Cancelar);

        ContextMenuStrip menu = new ContextMenuStrip();
        menu.Items.Add("Abrir", null, delegate { Mostrar(); });
        menu.Items.Add("", null, delegate { CancelarDesdeIcono(); });
        menu.Items.Add("Salir", null, delegate { Cancelar(); Close(); });
        menu.Opening += delegate
        {
            menu.Items[1].Enabled = limite != null;
            menu.Items[1].Text = limite == null ? "No hay nada programado"
                : Negacion[accion] + " (" + limite.Value.ToLocalTime().ToString("HH:mm") + ")";
        };
        bandeja.Icon = Icon;
        bandeja.ContextMenuStrip = menu;
        bandeja.DoubleClick += delegate { Mostrar(); };

        reloj.Interval = 250;
        reloj.Tick += delegate { Tic(); };

        IntPtr forzarCreacion = Handle;
        esperaMostrar = ThreadPool.RegisterWaitForSingleObject(mostrar, delegate
        {
            try { BeginInvoke(new MethodInvoker(Mostrar)); }
            catch (InvalidOperationException) { }   // la ventana se está cerrando
        }, null, Timeout.Infinite, false);

        reloj.Start();
        Refrescar();
    }

    NumericUpDown Numero(string nombre, int x, int maximo, int valor)
    {
        NumericUpDown n = new NumericUpDown();
        n.AccessibleName = nombre;
        n.Font = new Font("Segoe UI", 14F);
        n.SetBounds(x, 0, 72, 32);
        n.Maximum = maximo;
        n.Value = valor;
        n.ValueChanged += delegate { Refrescar(); };
        return n;
    }

    static TimeSpan Minutos(int cuantos)
    {
        return TimeSpan.FromSeconds(cuantos * (Programa.ArchivoSimulacion == null ? 60 : 5));
    }

    DateTime CalcularLimite()
    {
        if (modoTiempo.Checked)
            return DateTime.UtcNow + Minutos((int)horas.Value * 60 + (int)minutos.Value);

        DateTime elegida = DateTime.Today + new TimeSpan(hora.Value.Hour, hora.Value.Minute, 0);
        if (elegida <= DateTime.Now) elegida = elegida.AddDays(1);
        return elegida.ToUniversalTime();
    }

    void Programar()
    {
        accion = ElegidaAhora();
        forzarCierre = forzar.Checked;
        limite = CalcularLimite();
        // Evita que el PC se duerma solo antes de tiempo (la pantalla sí puede apagarse).
        SetThreadExecutionState(Continuo | SistemaNecesario);
        bandeja.Visible = true;
        mensaje = null;
        Refrescar();
    }

    void Aplazar()
    {
        if (limite == null) return;
        limite = limite.Value + Minutos(10);
        Refrescar();
    }

    void Cancelar()
    {
        limite = null;
        SetThreadExecutionState(Continuo);
        // Si la ventana está oculta, el icono es la única forma de volver a ella.
        bandeja.Visible = !Visible;
        Refrescar();
    }

    void CancelarDesdeIcono()
    {
        if (limite == null) return;
        Cancelar();
        bandeja.Text = "Apagado programado";
        if (!Visible)
            bandeja.ShowBalloonTip(4000, "Cancelado", "El PC ya no " + Futuro[accion] + ".", ToolTipIcon.Info);
    }

    void Tic()
    {
        if (limite == null) { if (Visible) Refrescar(); return; }
        double quedan = (limite.Value - DateTime.UtcNow).TotalSeconds;
        if (quedan > 0) { Refrescar(); return; }

        Cancelar();
        if (quedan < -RetrasoMaximo)
        {
            // El PC estaba suspendido a la hora elegida: no apagarlo de golpe al despertar.
            Mostrar();
            mensaje = "La hora pasó con el PC suspendido; no se ha hecho nada.";
            return;
        }
        Ejecutar();
    }

    void Ejecutar()
    {
        if (Programa.ArchivoSimulacion != null)
        {
            File.AppendAllText(Programa.ArchivoSimulacion, Acciones[accion] + (forzarCierre ? " forzado" : "") + Environment.NewLine);
            return;
        }
        try
        {
            if (accion == 2)
            {
                if (!Application.SetSuspendState(PowerState.Suspend, false, false))
                    throw new Exception("Windows no ha permitido suspender el equipo.");
                return;
            }
            string orden = (accion == 0 ? "/s" : "/r") + (forzarCierre ? " /f" : "") + " /t 0";
            ProcessStartInfo info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "shutdown.exe"), orden);
            info.UseShellExecute = false;
            info.CreateNoWindow = true;
            using (Process p = Process.Start(info))
            {
                if (p.WaitForExit(5000) && p.ExitCode != 0)
                    throw new Exception("shutdown.exe ha devuelto el error " + p.ExitCode + ".");
            }
        }
        catch (Exception e)
        {
            Mostrar();
            MessageBox.Show(this, "No se ha podido " + Acciones[accion].ToLower() + " el PC.\n\n" + e.Message, Text,
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // La ventana crece para que quepa el reloj y encoge al elegir "Dentro de un tiempo".
    void AjustarAltura()
    {
        if (ampliada == modoHora.Checked) return;
        ampliada = modoHora.Checked;
        int cambio = (panelHora.Height - panelTiempo.Height) * (ampliada ? 1 : -1);
        opciones.Height += cambio;
        foreach (Control c in new Control[] { forzar, programar, masTiempo, cancelar }) c.Top += cambio;
        ClientSize = new Size(ClientSize.Width, ClientSize.Height + cambio);
        if (Visible)
        {
            Rectangle zona = Screen.FromControl(this).WorkingArea;
            if (Bottom > zona.Bottom) Top = Math.Max(zona.Top, zona.Bottom - Height);
        }
    }

    int ElegidaAhora()
    {
        return botonesAccion[2].Checked ? 2 : botonesAccion[1].Checked ? 1 : 0;
    }

    static string CuandoSera(DateTime utc, int que)
    {
        DateTime local = utc.ToLocalTime();
        int dias = (local.Date - DateTime.Today).Days;
        string dia = dias == 0 ? "hoy" : dias == 1 ? "mañana" : "el " + local.ToString("dd/MM");
        return Futuro[que] + " " + dia + " a las " + local.ToString("HH:mm");
    }

    void Refrescar()
    {
        if (aviso == null) return;   // todavía se está construyendo la ventana
        bool activo = limite != null;

        AjustarAltura();
        opciones.Enabled = !activo;
        panelTiempo.Visible = modoTiempo.Checked;
        panelHora.Visible = !modoTiempo.Checked;
        forzar.Visible = !botonesAccion[2].Checked;
        programar.Visible = !activo;
        programar.Enabled = !modoTiempo.Checked || horas.Value + minutos.Value > 0;
        masTiempo.Visible = cancelar.Visible = activo;

        if (!activo)
        {
            cuenta.Text = "Son las " + DateTime.Now.ToString("HH:mm");
            detalle.Text = mensaje ?? (programar.Enabled
                ? "Si lo programas, " + CuandoSera(CalcularLimite(), ElegidaAhora())
                : "Elige cuánto tiempo falta");
            aviso.Hide();
            return;
        }

        int s = Math.Max(0, (int)Math.Ceiling((limite.Value - DateTime.UtcNow).TotalSeconds));
        string resto = string.Format("{0:00}:{1:00}:{2:00}", s / 3600, s / 60 % 60, s % 60);
        cuenta.Text = resto;
        detalle.Text = "Son las " + DateTime.Now.ToString("HH:mm") + ". El PC " + CuandoSera(limite.Value, accion);
        bandeja.Text = "El PC " + Futuro[accion] + " en " + resto;

        if (s <= SegundosAviso) aviso.Mostrar("El PC " + Futuro[accion] + " en " + s + " s");
        else aviso.Hide();
    }

    void Mostrar()
    {
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        bandeja.Visible = limite != null;
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // Con algo programado, la X solo esconde la ventana junto al reloj.
        if (e.CloseReason == CloseReason.UserClosing && limite != null)
        {
            e.Cancel = true;
            Hide();
            if (!avisoBandejaDado)
            {
                avisoBandejaDado = true;
                bandeja.ShowBalloonTip(4000, "Sigue programado", "Para cancelarlo, clic derecho en este icono.", ToolTipIcon.Info);
            }
        }
        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        esperaMostrar.Unregister(null);
        bandeja.Visible = false;
        bandeja.Dispose();
        base.OnFormClosed(e);
    }
}

// Reloj para elegir la hora pulsando: fuera 1-12, dentro 13-00, y después los minutos.
class Reloj : Control
{
    const double RadioFuera = 0.85, RadioDentro = 0.56;
    public int Hora, Minuto;
    public event EventHandler Cambiada, HoraElegida;
    bool enMinutos, arrastrando;
    Point pulsado;

    public Reloj()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw, true);
        AccessibleName = "Reloj";
        Cursor = Cursors.Hand;
    }

    public bool EnMinutos
    {
        get { return enMinutos; }
        set { enMinutos = value; Invalidate(); }
    }

    public void Poner(int h, int m)
    {
        Hora = h;
        Minuto = m;
        Invalidate();
    }

    void Elegir(Point p, bool fino)
    {
        double x = p.X - Width / 2.0, y = p.Y - Height / 2.0;
        double vuelta = Math.Atan2(x, -y) / (2 * Math.PI);
        if (vuelta < 0) vuelta += 1;
        int h = Hora, m = Minuto;
        if (enMinutos)
        {
            // Al pulsar va de 5 en 5; al arrastrar, de minuto en minuto.
            m = fino ? (int)Math.Round(vuelta * 60) % 60 : (int)Math.Round(vuelta * 12) % 12 * 5;
        }
        else
        {
            int n = (int)Math.Round(vuelta * 12) % 12;
            bool dentro = Math.Sqrt(x * x + y * y) < Width / 2.0 * (RadioFuera + RadioDentro) / 2;
            h = dentro ? (n == 0 ? 0 : n + 12) : (n == 0 ? 12 : n);
        }
        if (h == Hora && m == Minuto) return;
        Poner(h, m);
        if (Cambiada != null) Cambiada(this, EventArgs.Empty);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        pulsado = e.Location;
        arrastrando = false;
        Elegir(e.Location, false);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (e.Button != MouseButtons.Left) return;
        if (Math.Abs(e.X - pulsado.X) + Math.Abs(e.Y - pulsado.Y) > 6) arrastrando = true;
        if (arrastrando) Elegir(e.Location, true);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left && !enMinutos && HoraElegida != null) HoraElegida(this, EventArgs.Empty);
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        Invalidate();
    }

    PointF Punto(double vuelta, double radio)
    {
        double a = vuelta * 2 * Math.PI, r = Width / 2.0 * radio;
        return new PointF((float)(Width / 2.0 + Math.Sin(a) * r), (float)(Height / 2.0 - Math.Cos(a) * r));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Color acento = Enabled ? Estilo.Acento : Color.FromArgb(60, 70, 95);
        Color texto = Enabled ? Estilo.Texto : Color.FromArgb(110, 115, 128);
        Color suave = Enabled ? Estilo.Suave : Color.FromArgb(90, 95, 108);
        float bola = Width * 0.068f;

        bool horaDentro = Hora == 0 || Hora > 12;
        PointF centro = new PointF(Width / 2f, Height / 2f);
        PointF punta = enMinutos ? Punto(Minuto / 60.0, RadioFuera) : Punto(Hora % 12 / 12.0, horaDentro ? RadioDentro : RadioFuera);
        using (SolidBrush fondo = new SolidBrush(Estilo.Panel)) g.FillEllipse(fondo, 0, 0, Width - 1, Height - 1);
        using (SolidBrush b = new SolidBrush(acento))
        using (Pen aguja = new Pen(acento, Width * 0.012f))
        {
            g.DrawLine(aguja, centro, punta);
            g.FillEllipse(b, centro.X - bola / 4, centro.Y - bola / 4, bola / 2, bola / 2);
            g.FillEllipse(b, punta.X - bola, punta.Y - bola, bola * 2, bola * 2);
        }
        for (int i = 0; i < 12; i++)
        {
            if (enMinutos)
            {
                Numero(g, (i * 5).ToString("00"), Punto(i / 12.0, RadioFuera), texto);
                continue;
            }
            int fuera = i == 0 ? 12 : i, dentro = i == 0 ? 0 : i + 12;
            Numero(g, fuera.ToString(), Punto(i / 12.0, RadioFuera), texto);
            Numero(g, dentro.ToString("00"), Punto(i / 12.0, RadioDentro), Hora == dentro ? texto : suave);
        }
    }

    void Numero(Graphics g, string n, PointF p, Color color)
    {
        using (StringFormat f = new StringFormat())
        using (SolidBrush b = new SolidBrush(color))
        {
            f.Alignment = f.LineAlignment = StringAlignment.Center;
            g.DrawString(n, Font, b, p, f);
        }
    }
}

// Aviso del último minuto: sale encima de todo, pero sin quitar el foco a lo que estés usando.
class Aviso : Form
{
    readonly Label texto;

    public Aviso(MethodInvoker aplazar, MethodInvoker cancelar)
    {
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(340, 116);
        Font = new Font("Segoe UI", 10F);
        Text = "Aviso de apagado programado";
        BackColor = Estilo.Panel;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;

        texto = Estilo.Etiqueta("", 16, 10, 308, 40, Estilo.Texto);
        texto.Font = new Font("Segoe UI Semibold", 12F);
        Button mas = Estilo.Boton("+10 min", Estilo.Acento, 16, 62, 150, 38);
        mas.Click += delegate { aplazar(); };
        Button no = Estilo.Boton("Cancelar", Estilo.Peligro, 174, 62, 150, 38);
        no.Click += delegate { cancelar(); };
        Controls.AddRange(new Control[] { texto, mas, no });
        ResumeLayout(false);
    }

    protected override bool ShowWithoutActivation { get { return true; } }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams p = base.CreateParams;
            p.ExStyle |= 0x00000008 | 0x08000000;   // siempre encima, sin activarse
            return p;
        }
    }

    public void Mostrar(string mensaje)
    {
        texto.Text = mensaje;
        if (Visible) return;
        Rectangle zona = Screen.PrimaryScreen.WorkingArea;
        Location = new Point(zona.Right - Width - 16, zona.Bottom - Height - 16);
        Show();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); }
        base.OnFormClosing(e);
    }
}
