# MelloIncrementales

Lanzador de escritorio para Windows para la biblioteca de juegos pendientes. Cada carpeta de juego aparece como una portada al estilo Steam: un clic lo abre y, al pasártelo, lo marcas como pasado y se va a la lista de pasados.

## Funciones

- **Portadas automáticas.** Busca cada juego en Steam y descarga su portada. Si la carpeta tiene un `steam_appid.txt`, usa ese AppID.
- **Jugar con un clic.** Detecta el ejecutable del juego. Si usas ColdClientLoader, lo lanza a través de él.
- **Jugando.** Arriba se muestra el último juego que has abierto, con un indicador si sigue en marcha.
- **Ficha.** Descripción, géneros, precio, recomendaciones y capturas de Steam.
- **Pasado.** Se marca con doble clic: el primero pide confirmación con «¿Seguro?». Añade el título a `Pasados.txt` y, según la configuración, envía la carpeta a la papelera, la borra o la deja donde está.
- **Recargar.** Detecta las carpetas nuevas y las limpia:
  - quita sufijos de webs de descarga del nombre;
  - borra los archivos `.url` y otros archivos de publicidad;
  - si el juego viene metido en una subcarpeta, lo saca de ella.
- **Una sola ventana.** Si lo vuelves a abrir, se cierra la ventana anterior.
- **Ajustes.** Ventana de configuración con secciones y guardado automático.
- **Logs.** Cada ejecución crea un log en `_launcher\logs`. Se guardan los 5 últimos.

## Requisitos

- Windows 10 u 11. Incluyen .NET Framework 4 y Microsoft Edge, así que no hace falta instalar nada más.

## Compilar

```bat
src\build.bat
```

Genera `MelloIncrementales.exe` en la raíz del repositorio. Usa el compilador `csc.exe` que viene con .NET Framework.

## Uso

1. Ejecuta `MelloIncrementales.exe`. La primera vez crea `MelloIncrementales.ini` con los valores por defecto.
2. Elige la carpeta de tus juegos de una de estas dos formas:
   - desde **⚙ Ajustes → Biblioteca** (la rueda de abajo a la derecha): se guarda en el `.ini` y el listado se recarga al momento;
   - escribiéndola en `CarpetaJuegos` del `.ini`, por ejemplo `CarpetaJuegos=D:\Juegos\Pendientes`, y volviendo a abrir el programa.

   Si la carpeta configurada no existe, al arrancar te ofrece elegir otra. No se permiten carpetas del sistema, la raíz de un disco ni las carpetas de usuario, porque la limpieza renombra carpetas y borra archivos.

La rueda **⚙ Ajustes** agrupa por secciones las opciones más habituales (Biblioteca, Al pasarte un juego, Limpieza, Steam, Ventana) y los **Créditos**; cada cambio se guarda al momento en el `.ini`. Cada opción del `.ini` lleva una explicación. Puedes cambiar el título, el archivo de pasados, qué hacer al marcar un juego como pasado (`papelera`, `borrar` o `mantener`), las reglas de limpieza, el país y el idioma de Steam, y el navegador.

## Estructura

| Ruta | Contenido |
|---|---|
| `src/MelloIncrementales.cs` | Servidor local (HTTP en 127.0.0.1) y toda la lógica |
| `src/build.bat` | Script de compilación |
| `_launcher/index.html` | Interfaz, que se abre en una ventana de Edge en modo aplicación |
| `docs/propuestas.html` | Propuestas de diseño iniciales |

Las carpetas `_launcher/img`, `info`, `logs` y `edge-perfil` y el archivo `games.json` se generan al usar el programa. No se versionan.

## Créditos

Diseño y código: **MelloDream**.

Portadas e información de los juegos vía Steam, © de sus respectivos propietarios. Sin afiliación con Valve.
