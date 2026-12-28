# Monitor en pantalla

App de Windows que muestra los FPS, la temperatura, el ping y otros datos del PC encima de tus juegos.

## Usar

1. Entra en [Releases](https://github.com/Jmcanogar/app-claude/releases/tag/monitor-en-pantalla) y descarga `Instalar-Monitor-en-pantalla.exe`.
2. Ábrelo y sigue los pasos. Si sale "Windows protegió su PC", pulsa **Más información > Ejecutar de todas formas**.
3. En **Qué se ve** marca los datos que quieras, y en **En qué juegos**, dónde sale el panel.

| Atajo | Qué hace |
|---|---|
| Ctrl + Mayús + F10 | Quita o pone el panel |
| Ctrl + Mayús + F11 | Lo cambia de sitio |

Los dos se pueden cambiar en la app. Para quitarla: **Configuración > Aplicaciones**.

## Ten en cuenta

- Para contar los FPS, Windows pide permiso de administrador cada vez que abres la app. Si marcas **Dar el permiso de los FPS una sola vez**, tu usuario se añade al grupo de Windows "Usuarios del registro de rendimiento". Vale desde que cierras sesión o reinicias. Desmárcalo antes de desinstalar la app si no quieres que se quede.
- El panel es una ventana normal por encima de las demás: no modifica los juegos. A pantalla completa exclusiva puede no salir; usa ventana sin bordes.
- Según el equipo, puede faltar algún dato, como el ventilador o el consumo.
- El ping se mide contra `8.8.8.8`.

## Archivos

| Archivo | Qué es |
|---|---|
| `codigo/Lector.cs` | Lee los datos del PC |
| `codigo/Fps.cs`, `codigo/Permiso.cs` | Cuentan los FPS y gestionan su permiso |
| `codigo/Juegos.cs` | Encuentra los juegos instalados |
| `codigo/Panel.cs` | El panel que sale sobre el juego y los ajustes |
| `codigo/Ventana.xaml`, `codigo/Ventana.cs` | La interfaz |
| `codigo/Base.cs`, `codigo/Estilo.xaml` | Colores, estilo y utilidades |
| `codigo/Pruebas.cs` | Las pruebas |
| `codigo/compilar.ps1` | Crea el `.exe` con el compilador de C# que ya trae Windows y pasa las pruebas |
