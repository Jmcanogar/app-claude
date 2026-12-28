# Optimizador de PC

App de Windows para optimizar el PC eligiendo qué cambiar. Cada opción explica qué hace y qué pegas tiene.

## Usar

1. Entra en [Releases](https://github.com/Jmcanogar/app-claude/releases/tag/optimizador-pc) y descarga `Instalar-Optimizador-de-PC.exe`.
2. Ábrelo y sigue los pasos. Si sale "Windows protegió su PC", pulsa **Más información > Ejecutar de todas formas**. Pide permiso de administrador para poder cambiar Windows.
3. Marca opciones, pulsa **Revisar y aplicar** y confirma.

## Ten en cuenta

- Es una primera versión: no todas las opciones se han probado en equipos reales. Deja marcado el punto de restauración.
- Los ajustes se deshacen en **Cambios hechos**. Lo que se borra o se repara, no.
- No toca el antivirus ni desactiva las actualizaciones.

## Archivos

| Archivo | Qué es |
|---|---|
| `codigo/Catalogo.cs` | Las opciones y sus explicaciones |
| `codigo/Motor.cs` | Cambia Windows, guarda los valores originales y limpia |
| `codigo/Ventana.xaml`, `codigo/Ventana.cs` | La interfaz |
| `codigo/Pruebas.cs` | Pruebas en una clave y una carpeta aparte |
| `codigo/compilar.ps1` | Crea el `.exe` con el compilador de C# que ya trae Windows y pasa las pruebas |

Para verla sin cambiar nada: `"Optimizador de PC.exe" --simular`.
