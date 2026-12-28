# Organizador de descargas

App de Windows para ordenar la carpeta Descargas y encontrar archivos repetidos.

## Usar

1. Entra en [Releases](https://github.com/Jmcanogar/app-claude/releases/tag/organizador-descargas) y descarga `Instalar-Organizador-de-descargas.exe`.
2. Ábrelo y sigue los pasos. Si sale "Windows protegió su PC", pulsa **Más información > Ejecutar de todas formas**.
3. Desmarca lo que no quieras mover y pulsa **Ordenar**.

Para quitarla: **Configuración > Aplicaciones**.

## Ten en cuenta

- Lo ordenado se deshace en **Deshacer**. Lo borrado se recupera en la papelera de Windows.
- No deja ordenar carpetas del sistema.

## Archivos

| Archivo | Qué es |
|---|---|
| `codigo/Motor.cs` | Ordena, busca repetidos y deshace |
| `codigo/Ventana.xaml`, `codigo/Ventana.cs` | La interfaz |
| `codigo/Base.cs`, `codigo/Estilo.xaml` | Colores, estilo y utilidades |
| `codigo/Pruebas.cs` | Pruebas en una carpeta temporal |
| `codigo/compilar.ps1` | Crea el `.exe` con el compilador de C# que ya trae Windows y pasa las pruebas |
