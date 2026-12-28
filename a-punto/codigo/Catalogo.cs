// Catálogo: todas las opciones que se ofrecen, con su explicación.
// Para añadir un ajuste basta con otra línea Ajuste(...) o Tarea(...).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

class Pagina
{
    public string Id { get; set; }
    public string Nombre { get; set; }
    public string Icono { get; set; }
    public string Subtitulo { get; set; }
}

static class Catalogo
{
    public static readonly Pagina[] Paginas =
    {
        P("inicio", "Inicio", "\uE80F", "Elige un punto de partida o entra en cada apartado y decide tú."),
        P("limpieza", "Limpieza", "\uE74D", "Libera espacio borrando archivos que ya no hacen falta."),
        P("rendimiento", "Rendimiento", "\uE9D9", "Quita trabajo de fondo para que Windows responda antes."),
        P("arranque", "Arranque", "\uE7E8", "Programas que se abren solos al encender. Apaga los que no uses a diario; el programa sigue instalado."),
        P("juegos", "Juegos", "\uE7FC", "Menos interrupciones y más control mientras juegas."),
        P("energia", "Energía", "\uE945", "Cómo gasta energía el equipo y cómo se apaga."),
        P("privacidad", "Privacidad", "\uE72E", "Menos anuncios y menos datos enviados a Microsoft."),
        P("escritorio", "Escritorio", "\uE7F4", "Barra de tareas, menús y Explorador más cómodos."),
        P("red", "Red", "\uE968", "Descargas y problemas de conexión."),
        P("apps", "Apps de Windows", "\uE71D", "Apps que venían instaladas. Puedes recuperarlas gratis en Microsoft Store."),
        P("mantenimiento", "Mantenimiento", "\uE90F", "Revisa y repara Windows y el disco."),
        P("cambios", "Cambios hechos", "\uE7A7", "Ajustes que has activado con A Punto. Al deshacer vuelve el valor que tenías antes."),
    };

    static Pagina P(string id, string n, string i, string s) { return new Pagina { Id = id, Nombre = n, Icono = i, Subtitulo = s }; }

    const string Actual = @"Software\Microsoft\Windows\CurrentVersion\";
    const string Avanzado = Actual + @"Explorer\Advanced";
    const string Entrega = Actual + "ContentDeliveryManager";
    const string Directivas = @"SOFTWARE\Policies\Microsoft\";

    static Cambio U(string clave, string nombre, object valor, object siFalta = null) { return new CambioRegistro("HKCU", clave, nombre, valor, siFalta); }
    static Cambio M(string clave, string nombre, object valor, object siFalta = null) { return new CambioRegistro("HKLM", clave, nombre, valor, siFalta); }

    static List<Opcion> lista;
    static string pagina;

    static Opcion Ajuste(string id, string titulo, string que, string ojo, params Cambio[] cambios)
    {
        Opcion o = new Opcion { Id = id, Pagina = pagina, Titulo = titulo, Que = que, Ojo = ojo, Cambios = cambios };
        o.Admin = cambios.Any(c => !(c is CambioRegistro) || ((CambioRegistro)c).Maquina);
        lista.Add(o);
        return o;
    }

    static Opcion Tarea(string id, string titulo, string que, string ojo, bool admin, Func<string> accion)
    {
        Opcion o = new Opcion { Id = id, Pagina = pagina, Titulo = titulo, Que = que, Ojo = ojo, Admin = admin, Accion = accion };
        lista.Add(o);
        return o;
    }

    static Opcion Limpiar(string id, string titulo, string que, string ojo, bool admin, Func<IEnumerable<Carpeta>> carpetas, string proceso = null, string programa = null)
    {
        Opcion o = Tarea(id, titulo, que, ojo, admin, delegate
        {
            if (proceso != null && Process.GetProcessesByName(proceso).Length > 0)
                throw new OmitidaException(programa + " está abierto. Ciérralo del todo y repite.");
            return Liberado(Limpieza.Vaciar(carpetas()));
        });
        o.Medida = delegate { return Limpieza.Medir(carpetas()); };
        return o;
    }

    static string Liberado(long n) { return n == 0 ? "No había nada que borrar" : Entorno.Tamano(n) + " liberados"; }

    static string Local(string r) { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), r); }
    static string Movil(string r) { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), r); }
    static string Windows(string r) { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), r); }
    static string Comun(string r) { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), r); }

    static IEnumerable<Carpeta> Cache(string raiz, params string[] nombres)
    {
        // La caché puede estar en la raíz o dentro de cada perfil.
        if (!Directory.Exists(raiz)) return new Carpeta[0];
        return new[] { raiz }.Concat(Directory.GetDirectories(raiz))
            .SelectMany(p => nombres.Select(n => Path.Combine(p, n))).Where(Directory.Exists).Select(r => new Carpeta(r)).ToArray();
    }

    static void Navegador(string nombre, string proceso, string raiz, params string[] nombres)
    {
        if (!Directory.Exists(raiz)) return;
        Limpiar("cache-" + nombre.ToLowerInvariant().Replace(" ", "-"), "Caché de " + nombre,
            "Borra copias de webs ya visitadas. No toca contraseñas, historial, marcadores ni sesiones.",
            "Cierra " + nombre + " antes. Las webs tardarán algo más la primera vez.", false,
            () => Cache(raiz, nombres), proceso, nombre);
    }

    static void App(string paquete, string nombre, string que, string ojo = null)
    {
        Opcion o = Tarea("app-" + paquete, nombre, que, ojo, false, delegate
        {
            string salida;
            int c = Proceso.PowerShell("$ErrorActionPreference='Stop'; try { Get-AppxPackage -Name '" + paquete + "' | Remove-AppxPackage; "
                + "if (Get-AppxPackage -Name '" + paquete + "') { exit 2 } } catch { exit 1 }", out salida);
            if (c != 0) throw new Exception("Windows no ha dejado desinstalarla.");
            return "Desinstalada";
        });
        o.Paquete = paquete;
    }

    public static List<Opcion> Crear()
    {
        lista = new List<Opcion>();
        Opcion o;

        // ----- Limpieza -----
        pagina = "limpieza";
        Limpiar("temp-usuario", "Archivos temporales de tus programas",
            "Borra restos que dejan las apps. Solo lo que lleva más de un día sin usarse.", null, false, delegate
            {
                string t = Path.GetTempPath().TrimEnd('\\');
                string n = Path.GetFileName(t).ToLowerInvariant();
                return n.Contains("temp") || n.Contains("tmp") ? new[] { new Carpeta(t, true) } : new Carpeta[0];
            }).Recomendada = true;
        Limpiar("temp-windows", "Archivos temporales de Windows",
            "Borra restos de instalaciones y del propio sistema con más de un día.", null, true,
            () => new[] { new Carpeta(Windows("Temp"), true) }).Recomendada = true;
        Limpiar("informes", "Informes de errores",
            "Borra los archivos que Windows guarda cuando un programa se cierra de golpe.",
            "No la marques si estás investigando un fallo o un pantallazo azul.", true,
            () => new[] { new Carpeta(Local("CrashDumps")), new Carpeta(Comun(@"Microsoft\Windows\WER\ReportArchive")),
                new Carpeta(Comun(@"Microsoft\Windows\WER\ReportQueue")), new Carpeta(Windows("Minidump")) });
        o = Tarea("windows-update", "Descargas de Windows Update",
            "Borra actualizaciones ya descargadas. Si alguna sigue haciendo falta, se vuelve a bajar.", null, true, delegate
            {
                Carpeta[] c = { new Carpeta(Windows(@"SoftwareDistribution\Download")) };
                if (Entorno.Simulado) return Liberado(Limpieza.Medir(c));
                List<string> parados = new List<string>();
                try
                {
                    foreach (string s in new[] { "wuauserv", "bits" }) if (CambioServicio.Parar(s)) parados.Add(s);
                    return Liberado(Limpieza.Vaciar(c));
                }
                finally { string nada; foreach (string s in parados) Proceso.Ejecutar(Entorno.Sistema32("sc.exe"), "start " + s, out nada); }
            });
        o.Medida = () => Limpieza.Medir(new[] { new Carpeta(Windows(@"SoftwareDistribution\Download")) });
        o.Recomendada = true;
        Navegador("Chrome", "chrome", Local(@"Google\Chrome\User Data"), "Cache", "Code Cache", "GPUCache");
        Navegador("Edge", "msedge", Local(@"Microsoft\Edge\User Data"), "Cache", "Code Cache", "GPUCache");
        Navegador("Brave", "brave", Local(@"BraveSoftware\Brave-Browser\User Data"), "Cache", "Code Cache", "GPUCache");
        Navegador("Opera", "opera", Local(@"Opera Software\Opera Stable"), "Cache", "Code Cache", "GPUCache");
        Navegador("Opera GX", "opera", Local(@"Opera Software\Opera GX Stable"), "Cache", "Code Cache", "GPUCache");
        Navegador("Firefox", "firefox", Local(@"Mozilla\Firefox\Profiles"), "cache2");
        if (Directory.Exists(Movil("discord")))
            Limpiar("cache-discord", "Caché de Discord", "Borra imágenes y vídeos ya vistos. No cierra tu sesión.",
                "Cierra Discord antes, también junto al reloj.", false,
                () => Cache(Movil("discord"), "Cache", "Code Cache", "GPUCache"), "Discord", "Discord");
        Limpiar("sombreadores", "Caché gráfica de los juegos",
            "Borra los sombreadores guardados. Útil si un juego va raro tras cambiar el controlador gráfico.",
            "Los juegos pueden dar tirones la primera vez, mientras la rehacen.", false,
            () => new[] { "D3DSCache", @"NVIDIA\DXCache", @"NVIDIA\GLCache", @"AMD\DxCache", @"AMD\DxcCache" }.Select(r => new Carpeta(Local(r))));
        o = Tarea("papelera", "Vaciar la papelera", "Elimina para siempre lo que hay en la papelera de todos los discos.",
            "No se puede deshacer. Mírala antes por si necesitas algo.", false, () => Liberado(Limpieza.VaciarPapelera()));
        o.Medida = Limpieza.MedirPapelera;
        o = Tarea("componentes", "Versiones antiguas de Windows Update",
            "Elimina piezas de Windows que ya fueron sustituidas por otras más nuevas.",
            null, true, delegate
            {
                Proceso.Exigir("dism.exe", "/Online /Cleanup-Image /StartComponentCleanup", 3010);
                return "Limpieza terminada";
            });
        o.Nota = "Entre 5 y 20 minutos";

        // ----- Rendimiento -----
        pagina = "rendimiento";
        Ajuste("segundo-plano", "Parar apps de la Tienda en segundo plano",
            "Impide que las apps de Microsoft Store gasten memoria cuando no las usas.",
            "Pueden dejar de llegar avisos de esas apps, como los de WhatsApp o Correo.",
            M(Directivas + @"Windows\AppPrivacy", "LetAppsRunInBackground", 2));
        Ajuste("edge-fondo", "Evitar que Edge siga en segundo plano",
            "Evita que Edge se precargue al encender y siga abierto después de cerrarlo.",
            "Edge mostrará el aviso «administrado por tu organización». Es normal.",
            M(Directivas + "Edge", "StartupBoostEnabled", 0), M(Directivas + "Edge", "BackgroundModeEnabled", 0));
        Ajuste("chrome-fondo", "Evitar que Chrome siga en segundo plano",
            "Hace que Chrome se cierre del todo al cerrar la última ventana.",
            "Chrome mostrará el aviso «administrado por tu organización». Es normal.",
            M(@"SOFTWARE\Policies\Google\Chrome", "BackgroundModeEnabled", 0)).Disponible = () => Directory.Exists(Local(@"Google\Chrome\User Data"));
        o = Ajuste("widgets", "Quitar los widgets", "Elimina el panel de noticias y tiempo de la barra, que consume memoria y datos.", null,
            Entorno.Win11 ? M(Directivas + "Dsh", "AllowNewsAndInterests", 0) : M(Directivas + @"Windows\Windows Feeds", "EnableFeeds", 0));
        o.Reiniciar = true; o.Recomendada = true;
        // Windows 11 trae una protección (UCPD) que impide a otros programas cambiarlo: ahí no se ofrece.
        o.Disponible = () => { object ucpd = Reg.Leer("HKLM", @"SYSTEM\CurrentControlSet\Services\UCPD", "Start"); return !Entorno.Win11 || ucpd == null || Convert.ToString(ucpd) == "4"; };
        o = Ajuste("espera-arranque", "Abrir antes los programas de inicio",
            "Quita la pausa que hace Windows antes de abrir los programas que arrancan solos.", null,
            U(Actual + @"Explorer\Serialize", "StartupDelayInMSec", 0));
        o.Reiniciar = true; o.Recomendada = true;
        o = Ajuste("menus", "Menús más rápidos", "Reduce la espera al abrir submenús de 0,4 a 0,1 segundos.", null,
            U(@"Control Panel\Desktop", "MenuShowDelay", "100"));
        o.Reiniciar = true; o.Recomendada = true;
        Ajuste("animaciones", "Quitar animaciones de ventanas",
            "Las ventanas y la barra aparecen al momento. Se nota sobre todo en equipos lentos.", null,
            U(@"Control Panel\Desktop\WindowMetrics", "MinAnimate", "0"), U(Avanzado, "TaskbarAnimations", 0)).Reiniciar = true;
        Ajuste("transparencia", "Quitar transparencias", "Fondos lisos en el menú Inicio y la barra. Alivia un poco la gráfica.", null,
            U(Actual + @"Themes\Personalize", "EnableTransparency", 0));
        Ajuste("indexado", "Parar el indexado de archivos", "Windows deja de revisar tus archivos para acelerar las búsquedas. Menos uso de disco.",
            "Buscar archivos será más lento, y Outlook puede no encontrar correos.", new CambioServicio("WSearch")).Disponible = () => CambioServicio.Existe("WSearch");
        Ajuste("sysmain", "Parar la precarga de programas (SysMain)", "Windows deja de cargar en memoria lo que cree que vas a abrir.",
            "Solo ayuda con un disco duro mecánico que esté siempre al 100 %. Con SSD, mejor no.", new CambioServicio("SysMain")).Disponible = () => CambioServicio.Existe("SysMain");
        Ajuste("impresion", "Parar el servicio de impresión", "Cierra un servicio que solo sirve para imprimir.",
            "No podrás imprimir, ni a PDF, hasta que lo deshagas.", new CambioServicio("Spooler")).Disponible = () => CambioServicio.Existe("Spooler");

        // ----- Juegos -----
        pagina = "juegos";
        Ajuste("modo-juego", "Activar el Modo Juego", "Da prioridad al juego y evita que Windows Update moleste mientras juegas.", null,
            U(@"Software\Microsoft\GameBar", "AutoGameModeEnabled", 1, 1)).Recomendada = true;
        Ajuste("grabacion", "Quitar la grabación de juegos de Xbox", "Apaga la captura de vídeo de Windows, que puede restar fotogramas.",
            "No podrás grabar con la barra de Xbox. OBS, Discord o NVIDIA siguen igual.",
            U(@"System\GameConfigStore", "GameDVR_Enabled", 0), U(Actual + "GameDVR", "AppCaptureEnabled", 0));
        Ajuste("boton-xbox", "Quitar la barra de Xbox del mando", "Evita que se abra la barra de Xbox al pulsar el botón central del mando.", null,
            U(@"Software\Microsoft\GameBar", "UseNexusForGameBarEnabled", 0));
        Ajuste("raton", "Quitar la aceleración del ratón", "El puntero recorre siempre lo mismo que tu mano. Mejor para apuntar.",
            "El ratón se sentirá distinto los primeros días.",
            U(@"Control Panel\Mouse", "MouseSpeed", "0"), U(@"Control Panel\Mouse", "MouseThreshold1", "0"), U(@"Control Panel\Mouse", "MouseThreshold2", "0"));
        Ajuste("teclas-especiales", "Quitar el aviso al pulsar Mayús cinco veces", "Quita la ventana de Teclas especiales que te saca del juego.", null,
            U(@"Control Panel\Accessibility\StickyKeys", "Flags", "506")).Reiniciar = true;
        o = Ajuste("gpu-hags", "Activar la programación de GPU por hardware", "La gráfica gestiona su propia memoria. Puede bajar el retardo y hace falta para generar fotogramas con DLSS.",
            "En algunos equipos da tirones. Si te pasa, deshazlo.",
            M(@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 2));
        o.Reiniciar = true;
        o.Disponible = () => Reg.Leer("HKLM", @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode") != null;

        // ----- Energía -----
        pagina = "energia";
        Ajuste("plan-alto", "Usar el plan de alto rendimiento", "El procesador se mantiene a más velocidad en lugar de ahorrar.",
            "Gasta más luz y da más calor. En un portátil, la batería dura menos.", new CambioPlanEnergia());
        Ajuste("sin-ahorro-apps", "No frenar programas en segundo plano", "Evita que Windows baje la velocidad de lo que no tienes delante.",
            "En un portátil, la batería dura menos.", M(@"SYSTEM\CurrentControlSet\Control\Power\PowerThrottling", "PowerThrottlingOff", 1)).Reiniciar = true;
        Ajuste("hibernacion", "Desactivar la hibernación", "Elimina un archivo oculto que ocupa varios GB en el disco C.",
            "Pierdes Hibernar y el inicio rápido, así que puede tardar algo más en encender.", new CambioHibernacion()).Disponible = CambioHibernacion.Disponible;
        Ajuste("inicio-rapido", "Apagar siempre por completo", "Al apagar, Windows se cierra del todo. Arregla fallos que solo se van al reiniciar.",
            "Encender puede tardar unos segundos más.", M(@"SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled", 0));

        // ----- Privacidad -----
        pagina = "privacidad";
        Ajuste("id-publicidad", "Desactivar el identificador de publicidad", "Impide que las apps usen un código tuyo para mostrarte anuncios a medida.", null,
            U(Actual + "AdvertisingInfo", "Enabled", 0)).Recomendada = true;
        Ajuste("sugerencias", "Quitar anuncios y sugerencias de Windows", "Quita recomendaciones de apps y consejos en Inicio, Configuración y las notificaciones.", null,
            U(Entrega, "SubscribedContent-338388Enabled", 0), U(Entrega, "SubscribedContent-338389Enabled", 0), U(Entrega, "SubscribedContent-338393Enabled", 0),
            U(Entrega, "SubscribedContent-353694Enabled", 0), U(Entrega, "SubscribedContent-353696Enabled", 0), U(Entrega, "SystemPaneSuggestionsEnabled", 0),
            U(Entrega, "SoftLandingEnabled", 0), U(Avanzado, "Start_IrisRecommendations", 0)).Recomendada = true;
        Ajuste("apps-solas", "Bloquear apps que se instalan solas", "Evita que Windows añada juegos y apps promocionadas sin preguntarte.", null,
            U(Entrega, "SilentInstalledAppsEnabled", 0), U(Entrega, "PreInstalledAppsEnabled", 0), U(Entrega, "OemPreInstalledAppsEnabled", 0)).Recomendada = true;
        Ajuste("bloqueo", "Quitar consejos de la pantalla de bloqueo", "Deja la pantalla de bloqueo sin curiosidades ni anuncios.", null,
            U(Entrega, "RotatingLockScreenOverlayEnabled", 0), U(Entrega, "SubscribedContent-338387Enabled", 0)).Recomendada = true;
        o = Ajuste("bing", "Quitar internet del buscador de Inicio", "El menú Inicio busca solo en tu equipo, sin enviar lo que escribes a Bing.", null,
            U(@"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1), U(Actual + "Search", "BingSearchEnabled", 0));
        o.Reiniciar = true; o.Recomendada = true;
        Ajuste("experiencias", "Desactivar las experiencias personalizadas", "Microsoft deja de usar tus datos de diagnóstico para darte consejos y anuncios.", null,
            U(Actual + "Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", 0)).Recomendada = true;
        Ajuste("telemetria", "Reducir el envío de diagnósticos", "Envía a Microsoft solo los datos obligatorios y para el servicio que los recoge.",
            "Configuración mostrará que tu organización gestiona esta opción. Es normal.",
            M(Directivas + @"Windows\DataCollection", "AllowTelemetry", 1), new CambioServicio("DiagTrack")).Disponible = () => CambioServicio.Existe("DiagTrack");
        Ajuste("actividad", "Desactivar el historial de actividad", "Windows deja de registrar qué archivos y apps abres.", null,
            M(Directivas + @"Windows\System", "EnableActivityFeed", 0), M(Directivas + @"Windows\System", "PublishUserActivities", 0)).Recomendada = true;
        Ajuste("opiniones", "Quitar las peticiones de opinión", "Windows deja de preguntarte qué te parece.", null,
            U(@"Software\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod", 0)).Recomendada = true;
        Ajuste("recall", "Bloquear Recall", "Impide que Windows guarde capturas de lo que haces en la pantalla. Solo afecta a equipos Copilot+.", null,
            M(Directivas + @"Windows\WindowsAI", "DisableAIDataAnalysis", 1)).Disponible = () => Entorno.Build >= 26100;

        // ----- Escritorio -----
        pagina = "escritorio";
        o = Ajuste("menu-clasico", "Usar el menú completo del botón derecho", "Recupera el menú de siempre, sin tener que pulsar «Mostrar más opciones».", null,
            U(@"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32", "", ""));
        o.Reiniciar = true; o.Disponible = () => Entorno.Win11;
        Ajuste("extensiones", "Mostrar las extensiones de archivo", "Verás .pdf, .jpg o .exe en los nombres. Ayuda a detectar archivos falsos.", null,
            U(Avanzado, "HideFileExt", 0)).Recomendada = true;
        Ajuste("este-equipo", "Abrir el Explorador en Este equipo", "Al abrir el Explorador verás tus discos en lugar de los archivos recientes.", null,
            U(Avanzado, "LaunchTo", 1));
        Ajuste("finalizar", "Finalizar tarea desde la barra", "Añade esa opción al botón derecho de cada programa para cerrar los que se cuelgan.", null,
            U(Avanzado + @"\TaskbarDeveloperSettings", "TaskbarEndTask", 1)).Disponible = () => Entorno.Build >= 22631;
        Ajuste("barra-izquierda", "Barra de tareas a la izquierda", "Coloca Inicio y los iconos a la izquierda, como en Windows 10.", null,
            U(Avanzado, "TaskbarAl", 0)).Disponible = () => Entorno.Win11;
        Ajuste("vista-tareas", "Ocultar el botón Vista de tareas", "Gana sitio en la barra. Con Windows + Tab sigue funcionando.", null, U(Avanzado, "ShowTaskViewButton", 0));
        Ajuste("buscador", "Buscador solo como icono", "Cambia el cuadro de búsqueda de la barra por una lupa.", null, U(Actual + "Search", "SearchboxTaskbarMode", 1));
        Ajuste("oscuro", "Activar el modo oscuro", "Pone Windows y las apps compatibles en colores oscuros.", null,
            U(Actual + @"Themes\Personalize", "AppsUseLightTheme", 0), U(Actual + @"Themes\Personalize", "SystemUsesLightTheme", 0));

        // ----- Red -----
        pagina = "red";
        Ajuste("compartir-updates", "No compartir actualizaciones", "Tu equipo deja de enviar actualizaciones de Windows a otros por internet.", null,
            M(Directivas + @"Windows\DeliveryOptimization", "DODownloadMode", 0)).Recomendada = true;
        Tarea("dns", "Vaciar la caché de DNS", "Olvida las direcciones guardadas. Arregla webs que no cargan y en otros equipos sí.", null, false, delegate
            {
                Proceso.Exigir("ipconfig.exe", "/flushdns");
                return "Caché vaciada";
            });
        Tarea("winsock", "Restablecer la conexión", "Devuelve los componentes de red de Windows a su estado original.",
            "Solo si internet falla. Reinicia después; alguna VPN puede necesitar reinstalarse.", true, delegate
            {
                Proceso.Exigir("netsh.exe", "winsock reset");
                return "Hecho. Reinicia el equipo";
            }).Nota = "No se puede deshacer";

        // ----- Apps de Windows -----
        pagina = "apps";
        App("Microsoft.BingNews", "Noticias", "Titulares de MSN.");
        App("Microsoft.BingWeather", "El Tiempo", "Previsión meteorológica de MSN.");
        App("Microsoft.MicrosoftSolitaireCollection", "Solitaire Collection", "Juegos de cartas con anuncios.", "Se pierde el progreso si no usas una cuenta de Microsoft.");
        App("Clipchamp.Clipchamp", "Clipchamp", "Editor de vídeo de Microsoft.", "Los proyectos guardados solo en este equipo se pierden.");
        App("Microsoft.MicrosoftOfficeHub", "Microsoft 365 Copilot", "Acceso a Office en la web. No afecta a Word ni a Excel instalados.");
        App("Microsoft.Copilot", "Copilot", "Asistente de IA de Microsoft.");
        App("Microsoft.WindowsFeedbackHub", "Centro de opiniones", "Sirve para enviar comentarios a Microsoft.");
        App("Microsoft.GetHelp", "Obtener ayuda", "Asistente de soporte de Microsoft.", "Lo usan los solucionadores de problemas de Windows 11.");
        App("Microsoft.Getstarted", "Consejos", "Guía de novedades de Windows.");
        App("Microsoft.PowerAutomateDesktop", "Power Automate", "Automatiza tareas repetitivas.");
        App("Microsoft.Todos", "Microsoft To Do", "Listas de tareas. Se conservan en tu cuenta.");
        App("Microsoft.People", "Contactos", "Agenda de Windows 10.");
        App("Microsoft.WindowsMaps", "Mapas", "Mapas de Microsoft, ya sin mantenimiento.");
        App("Microsoft.ZuneVideo", "Películas y TV", "Reproductor de vídeo antiguo.", "Comprueba que tienes otro reproductor.");
        App("Microsoft.YourPhone", "Enlace Móvil", "Conecta el móvil con el PC.", "No la quites si ves mensajes o fotos del móvil en el PC.");
        App("Microsoft.OutlookForWindows", "Outlook (nuevo)", "Correo gratuito que sustituye a Correo.", "No la quites si lees aquí tu correo.");
        App("MSTeams", "Microsoft Teams", "Reuniones y chat.", "No la quites si la usas para clase o trabajo.");
        App("Microsoft.SkypeApp", "Skype", "Servicio cerrado por Microsoft en 2025.");
        App("Microsoft.MixedReality.Portal", "Portal de realidad mixta", "Solo sirve con gafas de realidad virtual de Windows.");
        App("Microsoft.Microsoft3DViewer", "Visor 3D", "Abre modelos en tres dimensiones.");
        App("Microsoft.549981C3F5F10", "Cortana", "Asistente de voz ya retirado.");

        // ----- Mantenimiento -----
        pagina = "mantenimiento";
        string disco = Path.GetPathRoot(Environment.SystemDirectory).TrimEnd('\\');
        Tarea("optimizar-disco", "Optimizar el disco de Windows", "Desfragmenta los discos mecánicos y mantiene los SSD (TRIM). Windows elige lo adecuado.", null, true, delegate
            {
                Proceso.Exigir("defrag.exe", disco + " /O");
                return "Disco optimizado";
            }).Nota = "Desde segundos (SSD) hasta horas (disco mecánico)";
        Tarea("reparar", "Reparar archivos de Windows", "Busca archivos del sistema dañados y los sustituye. Útil si hay errores o cierres raros.", null, true, delegate
            {
                Proceso.Exigir("dism.exe", "/Online /Cleanup-Image /RestoreHealth", 3010);
                Proceso.Exigir("sfc.exe", "/scannow");
                return "Revisión terminada";
            }).Nota = "Entre 10 y 40 minutos, con internet";
        Tarea("revisar-disco", "Comprobar errores en el disco", "Revisa el disco de Windows mientras sigues usando el equipo.", null, true, delegate
            {
                string salida;
                int c = Proceso.Ejecutar(Entorno.Sistema32("chkdsk.exe"), disco + " /scan", out salida);
                if (c > 1) throw new Exception("Hay errores o no se ha podido revisar (código " + c + "). Haz copia de tus archivos.");
                return c == 0 ? "Sin errores" : "Había errores y se han corregido";
            }).Nota = "Unos minutos";
        Tarea("iconos", "Refrescar los iconos", "Hace que Windows vuelva a dibujar los iconos que salen en blanco o equivocados.", null, false, delegate
            {
                Proceso.Exigir("ie4uinit.exe", "-show");
                return "Iconos refrescados";
            });

        return lista.Where(x => x.Disponible == null || x.Disponible()).ToList();
    }

    /// Opciones que marca cada punto de partida de la pantalla de inicio.
    public static bool EnPerfil(string perfil, Opcion o)
    {
        switch (perfil)
        {
            case "recomendado": return o.Recomendada;
            case "espacio": return o.Pagina == "limpieza" && (o.Recomendada || o.Id.StartsWith("cache-"));
            case "juegos": return o.Pagina == "juegos" && o.Id != "gpu-hags" || o.Id == "edge-fondo" || o.Id == "widgets" || o.Id == "plan-alto";
            case "privacidad": return o.Pagina == "privacidad";
        }
        return false;
    }

    /// Nombres de las apps de la Tienda instaladas.
    public static HashSet<string> PaquetesInstalados()
    {
        string salida;
        Proceso.PowerShell("Get-AppxPackage | ForEach-Object { $_.Name }", out salida);
        return new HashSet<string>(salida.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()), StringComparer.OrdinalIgnoreCase);
    }

    /// Devuelve null si va bien, o el motivo por el que no se ha creado.
    public static string PuntoRestauracion()
    {
        if (Entorno.Simulado) return null;
        string salida;
        int c = Proceso.PowerShell("try { Checkpoint-Computer -Description 'A Punto' -RestorePointType MODIFY_SETTINGS -ErrorAction Stop -WarningVariable w -WarningAction SilentlyContinue; if ($w) { exit 5 } } catch { exit 1 }", out salida);
        if (c == 0) return null;
        return c == 5 ? "Windows solo permite un punto de restauración cada 24 horas y ya hay uno reciente."
            : "Windows no ha podido crear el punto de restauración. Suele ser porque la protección del sistema está apagada.";
    }
}
