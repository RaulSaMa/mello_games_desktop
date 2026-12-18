# MelloIncrementales: contexto para seguir trabajando

Resumen del desarrollo hasta la versión 1.2, para retomar el proyecto en otro equipo. El usuario escribe en español. Toda la interfaz, los mensajes, el log y los comentarios del `.ini` van en español. Autor y créditos: **MelloDream**.

## Qué es

Lanzador de escritorio para Windows de juegos incrementales pendientes. Cada subcarpeta de la carpeta de juegos aparece como una portada de Steam:
- Un clic abre el juego.
- «✓ Pasado» lo anota en `Pasados.txt` y lo pasa a la lista de pasados.
- Hay ficha con información de Steam, sección «Jugando», ajustes y actualizaciones automáticas desde GitHub.

Repositorio: https://github.com/RaulSaMa/mello_games_desktop (público, rama `main`).

## Arquitectura

- **`src/MelloIncrementales.cs`** contiene un único archivo de C# para .NET Framework 4:
  - Un servidor HTTP mínimo sobre `TcpListener` en `127.0.0.1:47821` (puerto configurable).
  - Una API por GET con query string.
  - Abre una ventana de Edge en modo app con un perfil propio, `--user-data-dir=_launcher\edge-perfil`, para poder cerrarla sin tocar el Edge del usuario.
  - Un vigilante cierra el programa tras 150 s sin peticiones; la página consulta cada 10 s.
- **`_launcher/index.html`**: toda la interfaz en un solo archivo (HTML, CSS y JS). Se sirve desde el disco en cada petición, así que los cambios de HTML no requieren recompilar.
- **`src/build.bat`**: compila con el `csc.exe` de .NET Framework, que trae Windows, y deja `MelloIncrementales.exe` en la raíz del repositorio. Referencias: `System.Web.Extensions`, `Microsoft.VisualBasic`, `System.Windows.Forms`, `System.Management` y `System.Drawing`. El equipo no tiene Python ni Node.
- **Datos locales** (excluidos por `.gitignore`):
  - `MelloIncrementales.ini` y `Pasados.txt`, en la raíz del programa.
  - `_launcher/games.json`, `img/`, `info/` (caché de fichas de 14 días), `logs/` (uno por ejecución, se guardan 5) y `edge-perfil/`.

### Funciones y dónde viven

| Función | Detalles |
|---|---|
| Escaneo de carpetas (`Scan`) | Ignora las carpetas que empiezan por `_` o `.`, la del propio programa o una copia suya (`IsProgramFolder`), y `src`, `docs` y `_launcher` cuando la carpeta de juegos es la del programa. Si `LimpiarCarpetas=si`: aplana las subcarpetas únicas (`Flatten`), borra la basura (admite `*`, por ejemplo `*.url`) y quita sufijos de webs de descarga con la expresión de `SufijoCarpeta`. |
| Detección del ejecutable | Usa ColdClientLoader si existe `ColdClientLoader.ini`. Si no, búsqueda en anchura hasta 3 niveles con listas negras de nombres de `.exe` y de carpetas. |
| Portadas | Usa `steam_appid.txt` si existe. Si no, `storesearch` con alternativas. Después `appdetails` → `header_image`, que se guarda en `_launcher/img/{appid}.jpg`. |
| Ficha | `appdetails` con `l=` y `cc=` según el `.ini`. Como `appreviews` ya no funciona, muestra `recommendations.total`. |
| Pasado | Botón de doble clic: el primero pide «¿Seguro?». Según `AlMarcarPasado`: `papelera`, `borrar` o `mantener`. Rechaza el borrado si el juego está en marcha o si la carpeta es la del programa. |
| ◇+ en Pasados | Añade un pasado a mano. Sugerencias de Steam con `/api/suggest`. Si se elige una sugerencia, se guarda su AppID. |
| ⚙ Ajustes | Pestañas: Biblioteca, Al pasarte un juego, Limpieza, Steam, Ventana y Créditos. Cada cambio se guarda al momento con `/api/setsetting`, que solo admite las claves de `EditableKeys`. El puerto y el sufijo de carpeta solo se cambian en el `.ini`. |
| 📁 junto a ⚙ | Abre la carpeta del programa. |
| Selector de carpeta de juegos | `IFileOpenDialog` por COM, con el `FolderBrowserDialog` clásico de respaldo. `CheckGamesFolder` prohíbe la raíz del disco, las carpetas del sistema y del usuario, y la carpeta del programa o cualquiera dentro de ella. |
| Instancia única | Si el puerto está ocupado, la copia nueva llama a `/api/quit` en la vieja. La vieja cierra su ventana de Edge (proceso principal localizado por WMI con la línea de comandos que contiene `edge-perfil`) y sale. Si no responde, se fuerza el cierre. |
| Configuración | `Config.Load` lee el `.ini`. Las claves que falten se añaden al final con su comentario y su valor por defecto (`AddMissingKeys`, migración). Los valores por defecto están en el código (`ToIni`); no hay un `.ini` por defecto aparte. |
| Pasados | `Pasados.txt` está junto al `.ini`. Si una versión anterior lo tenía en la carpeta de juegos, `MigratePasados` lo trae. Si falta, se crea vacío (`EnsurePasados`). |
| Actualizaciones | Solo si junto al `.exe` hay carpeta `.git` y Git instalado. Ver la sección siguiente. |

### Actualizaciones automáticas

1. Al arrancar, cada 30 minutos y al pulsar «Recargar», hace `git fetch`.
2. Si `HEAD..origin/main` tiene commits, aparece el botón verde **⬆ Actualizar**, con la lista de cambios al pasar el ratón.
3. Al pulsarlo:
   - `/api/update/pull` renombra el `.exe` en marcha a `MelloIncrementales.old.exe`, hace `git checkout -- MelloIncrementales.exe` si está versionado y luego `git pull --ff-only`.
   - `/api/update/build` compila solo si el pull no ha traído `.exe` y lanza la versión nueva.
   - La nueva cierra la vieja y borra el `.old`.
4. Si algo falla, se restaura el `.exe` anterior.
5. Si hay archivos versionados modificados en local (estado `dirty`), no se actualiza solo.

El `.exe` compilado va en el repositorio: los familiares tienen el repositorio clonado y no compilan. **Cada push a `main` les llega**, así que no se debe subir nada a medias.

## Normas de trabajo acordadas con el usuario

- **Tras cada cambio funcional:**
  1. Compilar con `src\build.bat`.
  2. Probar.
  3. Hacer commit **del código y del `.exe`** y push a `main`, sin preguntar.
- Los commits terminan con la línea `Co-Authored-By` que indique el entorno.
- **Mensajes de commit:** escribirlos en un archivo UTF-8 **sin BOM** y usar `git commit -F archivo`. PowerShell 5.1 rompe los argumentos que llevan comillas, y `Set-Content -Encoding UTF8` añade BOM; eso dejó un carácter invisible en el título de `c765286`.
- Los avisos LF→CRLF de Git son normales.
- **Para compilar desde PowerShell:** `& "<repo>\src\build.bat"`. Desde bash, `cmd //c` falla.
- Antes de compilar hay que cerrar el programa: `Stop-Process -Name MelloIncrementales`. Después se vuelve a abrir el `.exe`.
- **Cómo probar sin tocar los datos reales del usuario:**
  - Copiar el `.exe` y `_launcher/index.html` a una carpeta temporal.
  - Crear allí un `.ini` con otro `Puerto` (47822 o más) y otra `CarpetaJuegos`.
  - Hablar con esa copia con `Invoke-WebRequest` y cerrarla con `/api/quit`.
- **Comprobar que la página carga sin errores de JavaScript:**
  ```
  msedge --headless=new --disable-gpu --user-data-dir=<temporal> --virtual-time-budget=6000 --dump-dom http://127.0.0.1:47821/
  ```
  Después, buscar `ERROR-WEB` en el log, porque la página envía sus errores a `/api/log`.
- No probar «Jugar» ni «Pasado» con los juegos reales del usuario.
- **Gustos del usuario:**
  - Estilo visual «Cine»: tarjetas oscuras con esquinas redondeadas y sin nombre debajo.
  - Pasados más pequeños, en gris, que se iluminan al pasar el ratón.
  - Fondo animado suave: auroras y estrellas.
  - Todo tiene que caber en la pantalla maximizada sin hacer scroll (función `fit()`).
  - Le gustan las confirmaciones con doble clic en vez de ventanas modales.

## Puntos de acceso de la API

| Para qué | Rutas |
|---|---|
| Estado y juegos | `/api/state`, `/api/reload`, `/api/playing`, `/api/launch?id=`, `/api/done?id=`, `/api/image?id=&passed=&force=`, `/api/info?id=&passed=` |
| Abrir cosas | `/api/folder?id=`, `/api/steam?id=&passed=`, `/api/open?what=ini\|logs\|juegos\|programa\|github` |
| Configuración | `/api/config`, `/api/settings`, `/api/setsetting?key=&value=`, `/api/pickfolder` |
| Pasados a mano | `/api/addpassed?title=&appid=`, `/api/suggest?term=` |
| Actualizaciones | `/api/update`, `/api/update/check`, `/api/update/pull`, `/api/update/build` |
| Sistema | `/api/ping`, `/api/quit`, `/api/log?level=&msg=` |

Las peticiones a la red, a Git y al diálogo de carpeta se atienden fuera del candado (`Lock`). El resto, dentro.

## Ideas pendientes o propuestas sin hacer

- Pestaña «Descubrir» con recomendaciones de Steam: le interesó, pero quería ver antes cómo funcionaría.
- Un campo en la ficha para pegar el enlace correcto de Steam cuando la portada encontrada es de otro juego.
- Vigilar la carpeta de juegos para que los juegos nuevos aparezcan sin pulsar «Recargar».
- Juegos que no están en Steam: el log ya los registra («no encontrado en Steam…»). El usuario iba a pasar un log para decidir qué hacer con ellos, por ejemplo una portada manual o una búsqueda en otra fuente.
- Opcional: que la actualización solo avise con etiquetas o versiones, en vez de con cada commit.
- `docs/propuestas.html` es la galería de las 6 propuestas de diseño iniciales; se guarda como referencia.

## Historial breve de versiones

1. **v1:** lanzador básico (portadas, jugar, pasados, recargar, limpieza de carpetas), diseño Cine, sección Jugando, ficha, `.ini` y log.
2. Instancia única con perfil de Edge propio, selector de carpeta, repositorio en GitHub, ventana de Ajustes y créditos de MelloDream.
3. **v1.2:** actualizaciones automáticas con Git y `.exe` versionado, protección para no listar el propio programa como juego, `Pasados.txt` local y autogenerado, botón 📁 del programa, «Recargar» que también busca actualizaciones, y ◇+ para añadir pasados con sugerencias de Steam.
