// Para añadir un proyecto, copia un bloque { ... }, pégalo debajo y cambia los textos.
//   carpeta:   carpeta del proyecto, con su propio index.html
//   logo:      imagen del proyecto (opcional; sin ella sale la inicial del nombre)
//   colores:   colores del mosaico, los que quieras
//   descarga:  enlace directo al programa (opcional)
const PROYECTOS = [
  {
    nombre: "Soundboard",
    frase: "Pon sonidos por el micro y que tus amigos los oigan en Discord, con atajos de teclado y ratón.",
    detalles: ["Windows", "Gratis", "2026"],
    carpeta: "soundboard/index.html",
    logo: "soundboard/logo.png",
    colores: ["#38bdf8", "#f472b6", "#34d399", "#fbbf24", "#a78bfa", "#fb923c"],
    descarga: "https://github.com/Jmcanogar/app-claude/releases/download/soundboard/Instalar-Soundboard.exe"
  },
  {
    nombre: "Apagado programado",
    frase: "Elige una hora en el reloj y tu PC se apaga, se reinicia o se suspende solo.",
    detalles: ["Windows", "Gratis", "2026"],
    carpeta: "apagado-programado/index.html",
    logo: "apagado-programado/logo.png",
    colores: ["#60a5fa", "#38bdf8", "#818cf8"],
    descarga: "https://github.com/Jmcanogar/app-claude/releases/download/apagado-programado/Apagado-programado.exe"
  },
  {
    nombre: "Optimizador de PC",
    frase: "Haz limpieza y aligera Windows eligiendo tú qué cambiar, con cada opción explicada.",
    detalles: ["Windows", "Gratis", "2026"],
    carpeta: "optimizador-pc/index.html",
    logo: "optimizador-pc/logo.png",
    colores: ["#4fd1b0", "#34d399", "#2dd4bf"],
    descarga: "https://github.com/Jmcanogar/app-claude/releases/download/optimizador-pc/Optimizador-de-PC.exe"
  }
];
