# Soundboard para Discord

App de Windows para poner sonidos por el micro y que se oigan en Discord.

## Instalar

1. Entra en **Releases** (a la derecha de esta página) y descarga el instalador `.exe`.
2. Ábrelo. Si sale "Windows protegió su PC", pulsa **Más información > Ejecutar de todas formas**.
3. La app se abre con una guía de 3 pasos para conectarla con Discord. Usa [VB-CABLE](https://vb-audio.com/Cable/), un micro virtual gratis que la app descarga de su web oficial.

Hace falta Windows 10 u 11 de 64 bits. La app viene sin sonidos: se añaden con **Añadir sonidos**.

## Qué hace

- Atajos de teclado y botones del ratón para cada sonido, y uno para pararlos todos.
- Volumen por sonido, y volumen aparte para ti y para tus amigos.
- Apartados para ordenar los sonidos, y favoritos que salen los primeros.
- La onda de cada sonido, que se rellena mientras suena.
- Menú rápido con Alt + Q para lanzar cualquier sonido sin abrir la app.
- Recomienda un atajo libre para cada sonido.
- Nueve temas con seis estéticas distintas, colores a tu gusto y fotos de fondo.
- Recortar los sonidos sin tocar el archivo original.
- Copia de todo en un archivo, para llevarlo a otro PC.
- Avisa de las versiones nuevas y se actualiza con un clic. Para eso consulta esta página de GitHub al arrancar.
- Botón que comprueba por qué no se oyen los sonidos, y aviso si Discord usa otro micro.
- Filtro de ruido del micro, que deja pasar gritos y voces raras.
- Sigue funcionando en segundo plano, junto al reloj, y puede abrirse al encender el PC. Las dos cosas se eligen en la app.

## Archivos

| Archivo | Qué es |
|---|---|
| `app.py` | La ventana y los atajos |
| `audio.py` | Mezcla del micro y los sonidos |
| `salida.py` | Salida de sonido que no se cuela al compartir pantalla |
| `bandeja.py`, `arranque.py` | Icono junto al reloj y abrirse con Windows |
| `tablero.py`, `lateral.py` | Los sonidos con su onda, y la barra de la izquierda |
| `personalizar.py`, `temas.py`, `fondo.py` | Temas, colores y fondos |
| `rapido.py`, `atajos.py` | Menú rápido y atajos recomendados |
| `copia.py` | Guardar y cargar una copia de todo |
| `actualizar.py` | Buscar e instalar versiones nuevas |
| `comprobar.py` | Averiguar por qué no se oyen los sonidos |
| `cortina.py` | Que la ventana no se vea a medio dibujar al cambiar |
| `vbcable.py` | Instalación guiada de VB-CABLE |
| `instalador/` | Lo que crea y prueba el instalador |

Para abrirla desde el código hace falta Python 3.11 y ejecutar `Abrir soundboard.bat`.

El filtro de ruido es [RNNoise](https://github.com/xiph/rnnoise); su licencia está en `rnnoise-LICENSE.txt`.
