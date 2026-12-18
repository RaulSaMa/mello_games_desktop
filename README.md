# MelloIncrementales

Lanzador de escritorio para Windows para la biblioteca de juegos pendientes. Cada carpeta de juego aparece como una portada al estilo Steam: un clic lo abre y, al pasártelo, lo marcas como pasado y se va a la lista de pasados.

## Funciones

- **Portadas automáticas.** Busca cada juego en Steam y descarga su portada. Si la carpeta tiene un `steam_appid.txt`, usa ese AppID.
- **Jugar con un clic.** Detecta el ejecutable del juego. Si usas ColdClientLoader, lo lanza a través de él.
- **Jugando.** Arriba se muestra el último juego que has abierto, con un indicador si sigue en marcha.
- **Ficha.** Descripción, géneros, precio, recomendaciones y capturas de Steam.
- **Pasado.** Se marca con doble clic: el primero pide confirmación con «¿Seguro?». Añade el título a `Pasados.txt` y, según la configuración, envía la carpeta a la papelera, la borra o la deja donde está.
- **Añadir pasados a mano.** El botón **◇+** junto a «Pasados» abre un buscador con sugerencias de Steam (con miniatura). Si eliges una, se añade con su nombre y AppID exactos; si no, se añade tal como lo escribiste. En los dos casos, la portada y la ficha se completan solas.
- **Recargar.** Detecta las carpetas nuevas y las limpia:
  - quita sufijos de webs de descarga del nombre;
  - borra los archivos `.url` y otros archivos de publicidad;
  - si el juego viene metido en una subcarpeta, lo saca de ella.
- **Una sola ventana.** Si lo vuelves a abrir, se cierra la ventana anterior.
- **Ajustes.** Ventana de configuración con secciones y guardado automático.
- **Actualizaciones.** Si el programa está en un clon de este repositorio, avisa con un botón verde cuando hay cambios nuevos en GitHub y se actualiza y reinicia solo. Sin carpeta `.git` no se usa.
- **Logs.** Cada ejecución crea un log en `_launcher\logs`. Se guardan los 5 últimos.

## Requisitos

- Windows 10 u 11. Incluyen .NET Framework 4 y Microsoft Edge, así que no hace falta instalar nada más.
- Para las actualizaciones automáticas: [Git](https://git-scm.com/download/win) y el programa instalado con `git clone`.

## Compilar

```bat
src\build.bat
```

Genera `MelloIncrementales.exe` en la raíz del repositorio. Usa el compilador `csc.exe` que viene con .NET Framework.

El `.exe` compilado **se sube al repositorio**: es lo que reciben los demás al actualizar, sin compilar nada. Compila antes de cada commit para que el `.exe` y el código vayan siempre a la par.

## Actualizaciones

1. Al arrancar y cada 30 minutos, el programa hace `git fetch`.
2. Si `origin/main` tiene commits nuevos, aparece **⬆ Actualizar** en verde, arriba a la izquierda. Al pasar el ratón por encima muestra la lista de cambios.
3. Al pulsarlo:
   - Renombra el `.exe` en marcha a `MelloIncrementales.old.exe`.
   - Hace `git pull --ff-only`.
   - Arranca la versión nueva, que cierra la anterior con su ventana y borra el `.old`.
4. Si algo falla, se restaura el `.exe` anterior y queda registrado en el log.

Qué no se toca nunca al actualizar:
- `MelloIncrementales.ini`: no está en el repositorio. Si una versión nueva trae opciones nuevas, se añaden al final con su valor por defecto, sin cambiar las tuyas.
- Tus juegos, `Pasados.txt` y los datos de `_launcher`.

Casos en los que no se actualiza solo:
- Si hay archivos versionados modificados en local (por ejemplo, en el PC de quien desarrolla). En ese caso hay que usar `git` a mano.
- **Si tienes una versión anterior a la 1.2,** que todavía no tiene el botón. Actualiza una vez a mano: cierra el programa y ejecuta `git pull` en su carpeta.

## Uso

1. Ejecuta `MelloIncrementales.exe`. La primera vez crea `MelloIncrementales.ini` con los valores por defecto. También crea vacío `Pasados.txt`, la lista de juegos pasados. Los dos archivos se guardan en la carpeta del programa y son locales de cada equipo, así que no se suben al repositorio.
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
