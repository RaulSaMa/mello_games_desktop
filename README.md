# Aurora

Organizador y lanzador de escritorio para Windows de tus juegos instalados. Cada carpeta de juego aparece como una portada al estilo Steam: al elegirla sube a la caja de arriba con su ficha, se juega desde ahí y, al pasártelo, lo marcas como pasado y se va a la lista de pasados.

## Funciones

- **Portadas y fichas automáticas.** Busca cada juego en Steam, GOG y Epic, y si no está en ninguna tienda, su portada en SteamGridDB. Si la carpeta tiene un `steam_appid.txt`, usa ese AppID.
- **Jugar con un clic.** Detecta el ejecutable del juego. Si usas ColdClientLoader, lo lanza a través de él.
- **Jugando.** Arriba se muestra el último juego que has abierto, con un indicador si sigue en marcha.
- **Ficha.** Descripción, géneros, precio, recomendaciones y capturas de Steam.
- **Tres listas.** **Instalados** (las carpetas de juegos), **Pendientes** (juegos que quieres jugar y aún no tienes, en `Pendientes.txt`) y **Pasados**. Están en una zona que se desplaza con la rueda o arrastrando con el ratón. Pendientes se puede ocultar en **⚙ Ajustes → Biblioteca**.
- **Pasado.** Añade el título a `Pasados.txt` y, según la configuración, envía la carpeta a la papelera, la borra o la deja donde está. Con «mantener» va al primer clic; con papelera o borrar pide confirmación.
- **Añadir pasados o pendientes a mano.** El botón **◇+** junto a «Pasados» o «Pendientes» abre un buscador con sugerencias de Steam (con miniatura). Si eliges una, se añade con su nombre y AppID exactos; si no, se añade tal como lo escribiste. En los dos casos, la portada y la ficha se completan solas.
- **Recargar.** Detecta las carpetas nuevas y las limpia:
  - quita sufijos de webs de descarga del nombre;
  - borra los archivos `.url` y otros archivos de publicidad;
  - si el juego viene metido en una subcarpeta, lo saca de ella.
- **Una sola ventana.** Si lo vuelves a abrir, se cierra la ventana anterior.
- **Ajustes.** Ventana de configuración con secciones y guardado automático.
- **Temas.** Cuatro combinaciones de celeste y morado (Aurora clásica, Noche boreal, Amanecer lavanda y Monograma), a elegir en **⚙ Ajustes → Ventana**. Se guarda en `Tema` del `.ini`.
- **Actualizaciones.** Si el programa está en un clon de este repositorio, avisa con un botón junto al icono de Aurora cuando hay cambios nuevos en GitHub y se actualiza y reinicia solo. Sin carpeta `.git` no se usa.
- **Logs.** Cada ejecución crea un log en `bin\logs`. Se guardan los 5 últimos.

## Requisitos

- Windows 10 u 11. Incluyen .NET Framework 4 y Microsoft Edge, así que no hace falta instalar nada más.
- Para las actualizaciones automáticas: [Git](https://git-scm.com/download/win) y el programa instalado con `git clone`.

## Compilar

```bat
src\build.bat
```

Genera `Aurora.exe` en la raíz del repositorio. Usa el compilador `csc.exe` que viene con .NET Framework.

El `.exe` compilado **se sube al repositorio**: es lo que reciben los demás al actualizar, sin compilar nada. Compila antes de cada commit para que el `.exe` y el código vayan siempre a la par.

## Actualizaciones

1. Al arrancar y cada 30 minutos, el programa hace `git fetch`.
2. Si `origin/main` tiene commits nuevos, aparece **⬆ Actualizar** arriba a la izquierda, junto al icono. Al pasar el ratón por encima muestra la lista de cambios.
3. Al pulsarlo:
   - Renombra el `.exe` en marcha a `Aurora.old.exe`.
   - Hace `git pull --ff-only`.
   - Arranca la versión nueva. Esta pide a la anterior que se cierre (su ventana se cierra sola) y borra el `.old`.
4. Si algo falla, se restaura el `.exe` anterior y queda registrado en el log.

Al actualizar nunca se compila nada: `Aurora.exe` llega ya compilado desde el repositorio.

Qué no se toca nunca al actualizar:
- `Aurora.ini`: no está en el repositorio. Si una versión nueva trae opciones nuevas, se añaden al final con su valor por defecto, sin cambiar las tuyas.
- Tus juegos, la carpeta `user_config` (`Pasados.txt` y `Pendientes.txt`) y los datos de `bin`.

Casos en los que no se actualiza solo:
- Si hay archivos versionados modificados en local (por ejemplo, en el PC de quien desarrolla). En ese caso hay que usar `git` a mano.
- **Si tienes una versión anterior a la 1.2,** que todavía no tiene el botón. Actualiza una vez a mano: cierra el programa y ejecuta `git pull` en su carpeta.

## Cambio de nombre (v1.3)

Hasta la v1.2 el programa se llamaba MelloIncrementales. Para pasar a Aurora:

1. Pulsa **⬆ Actualizar** en tu versión 1.2. Descargará todo y al final dirá que no pudo preparar la versión nueva: es normal, porque la 1.2 busca su `.exe` con el nombre antiguo. También puedes cerrar el programa y hacer `git pull` en su carpeta.
2. Abre **`Aurora.exe`** una vez. Cierra la versión anterior, convierte tu `MelloIncrementales.ini` en `Aurora.ini` sin perder nada y borra los `.exe` antiguos.
3. Los accesos directos a `MelloIncrementales.exe` dejan de funcionar: crea uno nuevo a `Aurora.exe`.

Si descargas Aurora de nuevo en otra carpeta, copia dentro tu `MelloIncrementales.ini` y tu `Pasados.txt` antes de abrirlo: se convierten solos.

## Uso

1. Ejecuta `Aurora.exe`. La primera vez crea `Aurora.ini` con los valores por defecto, junto al programa. También crea la carpeta `user_config` con `Pasados.txt` vacío, la lista de juegos pasados (allí va también `Pendientes.txt`). Son locales de cada equipo, así que no se suben al repositorio. Si vienes de una versión anterior, Aurora mueve sola tus `Pasados.txt` y `Pendientes.txt` a `user_config`.
2. Elige la carpeta de tus juegos de una de estas dos formas:
   - desde **⚙ Ajustes → Biblioteca** (la rueda de abajo a la derecha): se guarda en el `.ini` y el listado se recarga al momento;
   - escribiéndola en `CarpetaJuegos` del `.ini`, por ejemplo `CarpetaJuegos=D:\Juegos\Pendientes`, y volviendo a abrir el programa.

   Si la carpeta configurada no existe, al arrancar te ofrece elegir otra. No se permiten carpetas del sistema, la raíz de un disco ni las carpetas de usuario, porque la limpieza renombra carpetas y borra archivos.
3. Opcional: añade **otras carpetas de juegos** en **⚙ Ajustes → Biblioteca → ＋ Añadir carpeta…** (o en `OtrasCarpetas` del `.ini`, separadas por `|`). Por ejemplo, otra carpeta con más juegos o la biblioteca de Steam.
   - Igual que la principal, solo se miran sus subcarpetas directas: no se busca más adentro, y no se permite añadir una carpeta que esté dentro de otra de la lista.
   - Son de solo lectura: Aurora nunca renombra, limpia ni borra nada en ellas. Al marcar uno de sus juegos como pasado, solo se oculta.
   - Si eliges la biblioteca de Steam (`SteamLibrary`, `steamapps` o `steamapps\common`), Aurora lee el nombre y el AppID de cada juego de los manifiestos de Steam. Esos juegos se abren con Steam y sus portadas siempre aciertan. Las carpetas de herramientas de Steam y los restos de juegos desinstalados se ignoran.

La rueda **⚙ Ajustes** agrupa por secciones las opciones más habituales (Biblioteca, Al pasarte un juego, Limpieza, Steam, Ventana) y los **Créditos**; cada cambio se guarda al momento en el `.ini`. Cada opción del `.ini` lleva una explicación. Puedes cambiar el tema, el archivo de pasados, qué hacer al marcar un juego como pasado (`papelera`, `borrar` o `mantener`), las reglas de limpieza, el país y el idioma de Steam, y el navegador.

## Estructura

| Ruta | Contenido |
|---|---|
| `src/Aurora.cs` | Servidor local (HTTP en 127.0.0.1) y toda la lógica |
| `src/build.bat` | Script de compilación |
| `src/aurora.ico`, `src/icono.ps1` | Icono del programa y el script que lo genera |
| `bin/index.html` | Interfaz, que se abre en una ventana de Edge en modo aplicación |
| `docs/propuestas.html` | Propuestas de diseño iniciales |

Las carpetas `bin/img`, `info`, `logs` y `edge-perfil`, el archivo `games.json` y la carpeta `user_config` (`Pasados.txt` y `Pendientes.txt`) se generan al usar el programa. No se versionan.

## Versión portable (sin Git)

En [Releases](https://github.com/RaulSaMa/mello_games_desktop/releases) hay un `Aurora-v<versión>.7z` con una carpeta `Aurora`. Lleva solo `Aurora.exe`, `bin/index.html` y este README: sin Git, sin código fuente y sin datos de nadie. Descomprímelo donde quieras y abre `Aurora.exe`. La primera vez se crea todo de cero.

Esa copia no se actualiza sola, porque no tiene `.git`. Para pasar a una versión nueva, descomprime el `.7z` nuevo encima: tus listas (`user_config`), tu `Aurora.ini` y tus portadas no vienen en el paquete, así que no se pisan.

## Créditos

Diseño y código: **MelloDream**.

Portadas e información de los juegos vía Steam, © de sus respectivos propietarios. Sin afiliación con Valve.
