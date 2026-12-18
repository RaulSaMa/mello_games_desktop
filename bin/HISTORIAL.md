# Aurora: historial del proyecto

Aurora es un organizador y lanzador para Windows de los juegos que tienes instalados. Reúne en una sola ventana tres listas:

- **Instalados:** las carpetas de tus juegos.
- **Pendientes:** juegos que quieres jugar.
- **Pasados:** juegos que ya te has pasado.

Las portadas y las fichas se sacan de Steam, GOG, Epic y SteamGridDB.

Diseño: MelloDream y JoelSM · Código: MelloDream.
Repositorio: https://github.com/RaulSaMa/mello_games_desktop (rama `main`).

## Cómo está hecho

- **`src/Aurora.cs`.** Es todo el programa, en C# para .NET Framework 4, y se compila con `src/build.bat` usando el `csc.exe` que trae Windows. Lleva dentro un servidor local en `127.0.0.1:47821` y abre la interfaz en una ventana de Edge en modo aplicación.
- **`bin/index.html`.** Es toda la interfaz (HTML, CSS y JS). Se sirve desde el disco, así que los cambios en la página no necesitan recompilar.
- **`Aurora.exe` se sube al repositorio ya compilado.** Quien tiene una copia con Git se actualiza con el botón **⬆ Actualizar**, que hace un `git pull`.
- **Datos locales, que nunca se suben:**
  - `Aurora.ini`;
  - `user_config/` (`Pasados.txt` y `Pendientes.txt`);
  - en `bin/`: `games.json`, portadas, fichas, logs y el perfil de Edge.
- **`tools/` es solo de desarrollo y no se sube.** `empaquetar.bat` crea el `.7z` portable para las Releases y `publicar.bat` además abre la página de la release.

## Versiones

| Versión | Qué trajo |
|---|---|
| 1.0–1.2 | Primera versión, entonces llamada MelloIncrementales: portadas de Steam, «✓ Pasado» que anota en `Pasados.txt`, Ajustes, créditos y actualizaciones automáticas desde GitHub. |
| 1.3 | Nuevo nombre: **Aurora**. Temas e icono. |
| 1.4 | Varias carpetas de juegos, también la biblioteca de Steam. La ventana se trae al frente al abrir. |
| 1.5 | GOG y SteamGridDB como tiendas. Ficha del juego en la caja de arriba. Cantidad de estrellas del fondo regulable. |
| 1.6–1.7 | Tema «Ciclo boreal». La app se cierra con la ventana. Ficha a lo ancho, letra más grande y capturas en mosaico 4×2. |
| 1.8 | Epic (egdata.app) como tienda. Clave de SteamGridDB incluida. Nombres sacados de los propios archivos del juego. |
| 1.9–1.10 | Ya no confunde el juego con lo que hay dentro de su carpeta (el caso Zelda / Hookshot). Un número de entrega distinto ya no cuenta como el mismo juego (el caso Kingdom Hearts). |
| 1.11 | TLS 1.3 en Windows 11, necesario para que funcione Epic. |
| 1.12 | Si ninguna tienda tiene el nombre exacto pero SteamGridDB sí, marca «no está en ninguna tienda» automáticamente. |
| 1.13–1.15 | Menú ⋯: quitar de pasados y cambiar el nombre. Un pasado cuya carpeta sigue ahí puede volver a la lista. |
| 1.16 | Depuración: seguridad del servidor local, guardado atómico de `games.json`, patrones de limpieza seguros y fallos de interfaz. Tema «Aurora clásica» por defecto. |
| (sin número) | El botón de la carpeta del programa pasa a Ajustes. Al cerrar Ajustes se recarga la biblioteca. «Pasado» sin confirmación en modo «mantener». Recargas sin parpadeo. |
| 1.17 | Tres listas: **Instalados**, **Pendientes** (nueva, opcional) y **Pasados**, en una zona que se desplaza arrastrando. JoelSM en los créditos. |
| 1.18 | Un juego no puede estar a la vez en Pendientes y en Pasados. Sin barra de desplazamiento. Caja ＋ para añadir. Cajas de instalados de tamaño fijo y grande. |
| (sin número) | Las cajas, sus sombras y su zoom ya no se cortan en los bordes, ni se meten por encima de la caja del juego. Cruces ＋ centradas. |
| 1.19 | **Reordenar** manteniendo pulsada una caja y arrastrándola; el orden se guarda. Arrastrar entre Pendientes y Pasados cambia el juego de lista. Botón «Orden alfabético» en Ajustes. Sin tooltips en las cajas. Las listas pasan a `user_config/` y la carpeta `_launcher` pasa a llamarse `bin`; los datos se mueven solos al arrancar. Versión portable en Releases. |
| 1.20 | **Tráileres de Steam** en las dos primeras casillas de la ficha, que se ven en el visor con sonido. Ventana de Ajustes más grande. |

## Fallos conocidos sin arreglar

- **Bloqueo en el primer arranque.** Las consultas a las tiendas se hacen con el servidor bloqueado, así que con muchos juegos nuevos la app puede quedarse congelada un rato.
- **Coincidencias erróneas guardadas.** Una vez guardada, una coincidencia equivocada no se vuelve a comprobar. Además, si Steam responde 429 (demasiadas peticiones), se puede quedar guardada una coincidencia equivocada de GOG o Epic.
- **Tildes.** Un `Pasados.txt` guardado en ANSI pierde las tildes.
- **Títulos no latinos.** Dos títulos escritos solo con letras no latinas pueden tomarse por el mismo juego.
- **Carpeta principal.** Se acepta `steamapps\common` como carpeta principal de juegos.
- **Juego en marcha.** A veces cree que un juego está en marcha cuando no lo está.
- **Actualizar.** Un doble clic en «Actualizar» puede lanzar dos actualizaciones a la vez.
- **Tráileres en HLS.** Los tráileres más nuevos de Steam solo vienen en HLS, y puede que Edge no los reproduzca. En ese caso Aurora ofrece verlos en Steam.

## Ideas para más adelante

- **Uso diario:**
  - buscador rápido que filtre al escribir;
  - horas jugadas por juego;
  - fecha y valoración al pasarlo;
  - botón «¿A qué juego?» que elija uno al azar;
  - notas por juego;
  - atajos de teclado.
- **Organización:**
  - etiquetas o colecciones propias;
  - destacar el primer pendiente como «el siguiente»;
  - aviso cuando un pendiente aparece instalado.
- **Ficha y aspecto:**
  - vista previa del tráiler al pasar el ratón;
  - fondo con el arte del juego;
  - duración estimada para pasarlo;
  - portadas verticales.
- **Distribución:**
  - release automática con `gh`;
  - aviso de versión nueva en las copias portables;
  - exportar e importar una copia de seguridad de las listas.
