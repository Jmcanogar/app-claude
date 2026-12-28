# Conversor de archivos

App de Windows para convertir fotos, vídeos, audio y PDF, y sacar el MP3 de un enlace.

## Usar

1. Entra en [Releases](https://github.com/Jmcanogar/app-claude/releases/tag/conversor-archivos) y descarga `Instalar-Conversor-de-archivos.exe`.
2. Ábrelo y sigue los pasos. Si sale "Windows protegió su PC", pulsa **Más información > Ejecutar de todas formas**.
3. Arrastra tus archivos, elige qué hacer y pulsa **Convertir**. Para un enlace, pégalo arriba y pulsa **Guardar MP3**.

Para quitarla: **Configuración > Aplicaciones**.

## Ten en cuenta

- Usa los enlaces con vídeos tuyos, libres o con permiso de su autor.
- Los enlaces funcionan con [yt-dlp](https://github.com/yt-dlp/yt-dlp), que va en el instalador con sus licencias. Si lo compilas tú, la app se ofrece a descargarlo.
- Convierte con lo que ya trae Windows. Si un formato no lo conoce, la app te avisa.

## Archivos

| Archivo | Qué es |
|---|---|
| `codigo/Motor.cs` | Convierte fotos, vídeo y audio, y descarga los enlaces |
| `codigo/Pdf.cs` | Une y separa PDF |
| `codigo/Ventana.xaml`, `codigo/Ventana.cs` | La interfaz |
| `codigo/Base.cs`, `codigo/Estilo.xaml` | Colores, estilo y utilidades |
| `codigo/Pruebas.cs` | Pruebas en una carpeta temporal |
| `codigo/compilar.ps1` | Crea el `.exe` con el compilador de C# que ya trae Windows y pasa las pruebas |
