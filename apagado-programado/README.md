# Apagado programado

App de Windows para que el PC se apague, se reinicie o se suspenda solo a la hora que quieras.

## Usar

1. Entra en [Releases](https://github.com/Jmcanogar/app-claude/releases/tag/apagado-programado) y descarga `Instalar-Apagado-programado.exe`.
2. Ábrelo y sigue los pasos. Si sale "Windows protegió su PC", pulsa **Más información > Ejecutar de todas formas**.
3. Pulsa en el reloj la hora y los minutos, y dale a **Programar**.

## Qué hace

- Se programa a una hora exacta o dentro de un tiempo.
- Al cerrar la ventana sigue en segundo plano. Para cancelar, clic derecho en su icono junto al reloj.
- Avisa en el último minuto, con botones para cancelar o dar 10 minutos más.
- No cierra a la fuerza los programas con cosas sin guardar, salvo que lo marques.

## Archivos

| Archivo | Qué es |
|---|---|
| `codigo/Apagado.cs` | La app |
| `codigo/compilar.ps1` | Crea el `.exe` con el compilador de C# que ya trae Windows |

Para probarla sin apagar nada: `"Apagado programado.exe" --simular registro.txt`. Cada minuto dura 5 segundos y la acción solo se anota en ese archivo.
