<p align="center">
  <img src="docs/brand/amiptv-logo.png" alt="AmiIptvPlayer" width="420" />
</p>

# AmiIptvPlayer Android

Reproductor IPTV para Android en .NET 10 con .NET MAUI. Las listas
M3U/M3U8 se cargan y consultan con
[AmiIptvParser](https://github.com/amian84/AmiIptvParser) 1.1.0 (el
motor común de las apps IPTV: carga por URL o desde la copia local en
JSON, agrupación de canales repetidos, separadores, filtro de adultos
y consultas por ventana, creando solo los objetos visibles) y se
reproducen con un reproductor propio `ExoPlayerView` sobre ExoPlayer
(Media3 1.8.0) con la extensión FFmpeg de Jellyfin para decodificar
audio AC-3/E-AC-3 por software. Un solo reproductor suena a la vez en
toda la app; a pantalla completa va en horizontal.

## Capturas

<p align="center">
  <img src="docs/screenshots/startup.jpg" alt="Pantalla de arranque cargando la lista y la EPG" width="240" />
  <img src="docs/screenshots/home.jpg" alt="Inicio con reproductor en línea y carruseles Ahora TV y Películas" width="240" />
  <img src="docs/screenshots/menu.jpg" alt="Menú lateral de navegación" width="240" />
</p>
<p align="center">
  <img src="docs/screenshots/channel-info.jpg" alt="Canales con la ficha del programa EPG en emisión" width="240" />
  <img src="docs/screenshots/channel-variants.jpg" alt="Selector de variantes de un canal repetido" width="240" />
  <img src="docs/screenshots/guide.jpg" alt="Guía EPG por horas desde el programa en emisión" width="240" />
</p>
<p align="center">
  <img src="docs/screenshots/movies.jpg" alt="Cine con secciones de películas" width="240" />
  <img src="docs/screenshots/all-movies.jpg" alt="Todas las películas con grupos y búsqueda" width="240" />
  <img src="docs/screenshots/series.jpg" alt="Series agrupadas con grupos y búsqueda" width="240" />
</p>
<p align="center">
  <img src="docs/screenshots/series-seasons.jpg" alt="Detalle de serie con sus temporadas" width="240" />
  <img src="docs/screenshots/series-episodes.jpg" alt="Episodios de una temporada" width="240" />
  <img src="docs/screenshots/notifications.jpg" alt="Notificaciones internas de cargas y errores" width="240" />
</p>
<p align="center">
  <img src="docs/screenshots/settings.jpg" alt="Ajustes con contadores y refresco de la lista" width="240" />
  <img src="docs/screenshots/settings-epg.jpg" alt="Ajustes de la guía de TV (EPG)" width="240" />
  <img src="docs/screenshots/settings-tmdb.jpg" alt="Ajustes de TMDB y registros de depuración" width="240" />
</p>
<p align="center">
  <img src="docs/screenshots/themes.jpg" alt="Temas: modo y colores de acento" width="240" />
</p>

## Requisitos

- .NET 10 SDK (ver `global.json`)
- Carga de trabajo MAUI para Android:

```bash
dotnet workload install maui-android
```

- Android SDK (API 36) y JDK 17, por ejemplo con `sdkmanager` y
  Microsoft OpenJDK 17. Para compilar la app hay que indicar sus rutas:

```bash
dotnet build AmiIptvPlayer.sln -c Release \
  -p:AndroidSdkDirectory=$HOME/Android \
  -p:JavaSdkDirectory=$HOME/jdk-17
```

El APK firmado queda en
`src/AmiIptvPlayer.App/bin/Release/net10.0-android/`.

## Compilar y probar

```bash
dotnet build AmiIptvPlayer.sln -c Release
dotnet test AmiIptvPlayer.sln -c Release
dotnet format --verify-no-changes
```

Las pruebas unitarias no necesitan el emulador ni la carga de trabajo
MAUI: cubren `AmiIptvPlayer.Domain`, `AmiIptvPlayer.Application`,
`AmiIptvPlayer.Infrastructure` y los ViewModels (compilados enlazados
en el proyecto de tests). Se ejecutan en proceso con
Microsoft.Testing.Platform (xUnit v3, NSubstitute, AwesomeAssertions),
así que también se pueden lanzar directamente con:

```bash
dotnet run --project tests/AmiIptvPlayer.UnitTests -c Release
```

## Estructura

```text
src/
  AmiIptvPlayer.Domain/         # Modelos, Result/Result<T>, errores, temas, EPG. Solo BCL.
  AmiIptvPlayer.Application/    # PlaylistService, ThemeService, puertos, opciones.
  AmiIptvPlayer.Infrastructure/ # Adaptador de AmiIptvParser, EPG XMLTV, almacenamiento local JSON, DI.
  AmiIptvPlayer.App/            # App MAUI (solo Android): vistas, ViewModels y reproductor propio.
  AmiIptvPlayer.Media3.Ffmpeg/  # Binding del AAR de la extensión FFmpeg de Media3 (Jellyfin).
tests/
  AmiIptvPlayer.UnitTests/      # xUnit v3, NSubstitute, AwesomeAssertions.
```

## Pantallas

Navegación por menú lateral, en vertical y horizontal:

- **Inicio:** reproductor en línea fijado arriba (con título y botón
  de pantalla completa), grupos y carruseles Ahora TV / Películas /
  Series.
- **Canales:** grupos en slide horizontal, búsqueda dentro del grupo,
  programa EPG en emisión en cada fila y variantes de canales
  repetidos al reproducir.
- **Cine** y **Series:** secciones y «Ver todo» con grupos y búsqueda;
  ficha de película/episodio con portada, puntuación y reproducir
  (la información extra de TMDB usa la clave que ponga cada usuario
  en Ajustes; sin clave se muestra solo la de la lista).
- **Guía:** parrilla EPG por horas desde el programa en emisión, con
  ficha del programa y reproducción en directo.
- **Favoritos:** submenú de canales, películas y series.
- **Notificaciones:** registro interno de cargas, refrescos y
  errores, borrable desplazando cada entrada. Solo dentro de la app.
- **Mis listas:** listas guardadas con su configuración de EPG por
  lista (por defecto, derivada del servidor Xtream de la lista, o
  custom con su URL), User-Agent y timeout; copia local por lista
  para arrancar sin descargar y actualización en segundo plano.
- **Ajustes:** contadores, visualización (separadores, agrupación,
  adultos), refresco de lista y EPG, clave de TMDB, registros de
  depuración opcionales y acerca de.
- **Temas:** modo oscuro/claro, 6 colores de acento predefinidos
  (verde azulado, azul, morado, rojo, naranja, verde) y color
  personalizado con paleta y código hex. La elección se guarda en
  local y se aplica al instante en toda la app.

La guía EPG (XMLTV, también `.xml.gz`) se descarga y se cachea por
lista, con su matching canal ↔ EPG persistido; los errores se
muestran en español y las URLs con credenciales nunca van a los
registros ni a la interfaz.

## Reglas de código

El proyecto sigue las reglas Bundleport para .NET 10: `Nullable`
activado, avisos como errores, gestión central de paquetes,
namespaces de ámbito de archivo, clases `sealed`, records para DTOs,
async con `CancellationToken`, sin `new HttpClient()` (se usa
`IHttpClientFactory`), DI por constructor y patrón `Result` para los
errores esperados. Antes de entregar, se pasa el self-grep
DN-01…DN-19 (`scripts/bundleport-dotnet-self-grep.sh`, en el
repositorio de trabajo) sobre los archivos tocados.

## Pendiente

- Descargas para ver sin conexión.
- Matching con TMDB (hoy la ficha muestra la información de la lista
  y el hueco para TMDB; la llamada aún no está implementada).
- El timeout por lista guardada se almacena y se valida, pero la
  descarga usa el timeout global de las opciones.

## Comunidad

Tenemos un [grupo de Telegram](https://t.me/+VMKjSb5ncssaZ64G) para
resolver dudas, aceptar sugerencias de funcionalidades y dar
feedback. Pásate y cuéntanos qué te parece la app o qué te gustaría
que hiciera.

## Licencia

La app distribuida es GPL-3.0 porque incluye la extensión FFmpeg de
Media3 (Jellyfin, GPL-3.0) para decodificar AC-3/E-AC-3 por software;
el código fuente está en este repositorio y la licencia completa en
el fichero `LICENSE`.
