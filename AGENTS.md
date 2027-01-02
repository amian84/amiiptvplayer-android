# AGENTS.md — AmiIptvPlayer Android

## Stack

- .NET 10, C# con `Nullable` activado y avisos como errores.
- .NET MAUI 10, solo Android en la v1 (`net10.0-android`).
- Núcleo `AmiIptv.Core` (2026-12-20): Domain + Application +
  Infrastructure viven en su propio repositorio
  (`amian84/amiiptvplayer-core`) y se publican en NuGet como un
  solo paquete con los tres ensamblados. Esta app lo consume por
  `PackageReference` (versión central en
  `Directory.Packages.props`); ya no hay proyectos del núcleo en
  este repo ni referencias de proyecto a ellos. Cambios del
  núcleo se hacen en su repo, se publica versión nueva y aquí se
  sube la versión central. Nada de referencias a plataforma en
  el núcleo: lo vigila `CorePackagingTests` contra el paquete.
  El contrato del reproductor (Player.Abstractions) queda para
  un paso posterior.
- AmiIptvParser 1.1.0 (NuGet), el motor común de las apps IPTV de
  David: `PlaylistLoader` carga la lista por URL o desde el path del
  JSON local ya procesado, `PlaylistCatalog` exporta ese JSON para la
  copia local y ofrece consultas paginadas por ventana
  (`Query`/`QuerySeries` con Skip/Take, grupo, búsqueda, predicado y
  orden), y las opciones (`PlaylistCatalogOptions`: agrupar repetidos,
  ocultar separadores, ocultar adultos) entienden de configuración.
  Cuándo refrescar lo decide la app; la librería solo carga, exporta y
  consulta. El motor propio anterior (agrupación, separadores, filtro
  de adultos, series, caché de lista en Domain) se borró: no
  reimplementarlo en la app. Favoritos, historial, EPG y ajustes
  viven en el núcleo `AmiIptv.Core`; en esta app quedan las
  vistas y el reproductor. La fila de la UI sigue
  siendo `Domain.Models.Channel` + `ChannelItemViewModel`, creada solo
  para la ventana visible mapeando desde `PlaylistEntry` con la URL
  resuelta contra la URL de la lista (la librería no resuelve URL
  relativas; favoritos/historial/matching siguen con URL absoluta).
- Presentación `AmiIptv.Presentation` (2027-01-02): los
  ViewModels y la lógica de presentación viven en
  `src/AmiIptvPlayer.Presentation` (net10.0, sin MAUI ni
  Android), packable como paquete `AmiIptv.Presentation` 0.1.0
  con API pública controlada (PublicAPI Shipped/Unshipped, la
  actual en Unshipped) y consumido por la app por referencia de
  proyecto en local, listo para mudarse a su propio repo y
  publicarse en NuGet para compartirlo con la app de Android
  TV. Los namespaces se quedan como estaban
  (`AmiIptvPlayer.App.ViewModels` / `.Services`), igual que el
  núcleo conservó los suyos; en XAML el `clr-namespace` de
  ViewModels lleva `assembly=AmiIptvPlayer.Presentation`. Lo de
  plataforma entra por contratos en la presentación
  (`INavigationService` navegación/diálogos por ruta,
  `IPlatformFileService` compartir/elegir ficheros,
  `IUiDispatcher` hilo de UI) implementados en la app
  (`ShellNavigationService`, `MauiPlatformFileService`,
  `MauiUiDispatcher`), con null-objects para tests que
  conservan el comportamiento sin Shell (confirmar sigue,
  navegar/alertar lanza). En la app se quedan las vistas, el
  reproductor y lo de plataforma (`EmbeddedChangelog`,
  `MauiThemeApplier`, `PreferenceAppSettingsStore`,
  `ShellChannelVariantPicker`, `ThemeResourceKeys`). Los tests
  referencian el proyecto de presentación, ya sin compilar
  ViewModels enlazados ni paquetes MAUI; lo vigila
  `PresentationPackagingTests`. README/CHANGELOG del paquete en
  `docs/presentation/`.
- Reproductor propio `ExoPlayerView` (pauta 50): `View` MAUI +
  `ViewHandler` en `Platforms/Android` que construye ExoPlayer
  (Media3 1.8.0) a mano con `DefaultRenderersFactory` en
  `EXTENSION_RENDERER_MODE_ON`, así la extensión FFmpeg del AAR de
  Jellyfin (`org.jellyfin.media3:media3-ffmpeg-decoder` 1.8.0+1,
  proyecto `AmiIptvPlayer.Media3.Ffmpeg`, Android Binding Library
  con `AndroidMavenLibrary`) aporta decodificadores software de
  audio (AC-3/E-AC-3). La app distribuida es GPL-3.0 por ese AAR
  (decisión de David del 2026-12-10; la licencia y el código fuente
  van en el `LICENSE` GPL-3.0 y el README del repo: la tarjeta de
  «Acerca de» en Ajustes queda limpia, solo logo y versión, sin
  nombre repetido ni recuadro diferenciado sobre el fondo de
  Ajustes, y sin texto de licencia, decisión de David del
  2026-12-15 tras ser avisado de que ahí iba el aviso GPL). El `MediaElement` del toolkit se eliminó del todo
  (tampoco hay servicio en primer plano ni notificación).

## Reglas de código (.NET)

- Gestión central de paquetes (`Directory.Packages.props`); nunca poner
  `Version=` en un `.csproj`.
- Namespaces de ámbito de archivo, un tipo público por archivo, clases
  `sealed` salvo diseño para heredar, records para DTOs.
- Async hasta abajo con `CancellationToken`; nunca `.Result`, `.Wait()` ni
  `new HttpClient()` (usar `IHttpClientFactory`).
- DI por constructor; patrón `Result`/`Result<T>` para errores esperados;
  excepciones solo para fallos inesperados.
- Tests: xUnit v3, NSubstitute, AwesomeAssertions (nunca FluentAssertions ni
  Moq), nombres `Should_<Outcome>_When_<Condition>`, `TimeProvider`
  inyectado, sin `Task.Delay` para esperar. Se ejecutan en proceso con
  Microsoft.Testing.Platform (`UseMicrosoftTestingPlatformRunner`, proyecto
  `Exe`); no usar el testhost de VSTest (`Microsoft.NET.Test.Sdk`,
  `xunit.runner.visualstudio`).
- XAML: bindings compilados. Cada página y cada `DataTemplate` llevan
  `x:DataType`; los comandos de un item viven en el ViewModel del item
  (`ChannelItemViewModel`, `SavedPlaylistItemViewModel`), y la selección de un `CollectionView` se
  hace con `SelectedItem` + el parcial `OnSelected<Prop>Changed`, nunca con
  `BindingContext.X` desde una plantilla (XamlC no lo resuelve).
- El filtro por grupo es un slide horizontal de chips en `ChannelListView`
  (como el de Inicio), con `GroupNames` (`"Todos"` primero) y
  `SelectedGroupName` en `ChannelsViewModel`; `SelectedGroup` sigue siendo
  la única fuente de verdad del filtro. Al cargar una lista, el grupo vuelve
  siempre a `"Todos"`. La búsqueda (`SearchText`) filtra dentro del grupo
  seleccionado. Los iconos de la barra inferior son SVG `MauiImage`
  (`Resources/Images/`) referenciados desde `AppShell.xaml`.
- Navegación por menú lateral (`Flyout` en `AppShell.xaml`): Inicio
  (`HomePage`), Favoritos, Canales, Cine (`MoviesPage`), Series
  (`SeriesPage`), Guía (`GuidePage`), Notificaciones
  (`NotificationsPage`, campana `notifications.svg`, pauta 73) y
  Ajustes, con la versión en el pie
  del menú. Sin inicio de sesión ni pestañas inferiores. El menú es
  siempre oscuro (`#121212`) y sus iconos SVG son blancos
  (`Resources/Images/`, `fill="#FFFFFF"`), con el texto del elemento
  seleccionado en blanco y el resto en gris claro, para que se vean con
  contraste en cualquier tema. Todos son iconos Material rellenos
  24x24; el de Series es `video_library` (pila de tarjetas con triángulo
  de play), mismo estilo que la claqueta de Cine (`movie.svg`), distinto
  de ella para no confundir las dos secciones.
- Inicio (`HomePage`) reutiliza el `ChannelsViewModel` singleton: reproductor
  en línea (`InlineSource`, vacío con "Canal no seleccionado"), grupos en
  fila horizontal con `SelectedGroupName` y carruseles Ahora TV / Películas / Series.
  Sin tira de solo logos de canal: el «Ahora TV» es quien reproduce arriba.
  Tocar una película o una serie en los carruseles de Inicio también
  reproduce arriba (`PlayHomeInlineCommand` del item; una serie, el
  primer episodio de la primera temporada), sin abrir la ficha ni ir
  a pantalla completa (decisión de David del 2026-12-17): la ficha es
  solo desde Cine/Series, y Favoritos no cambia. El historial no se
  guarda en línea; se guarda al pasar a pantalla completa con el
  botón de Inicio, como con un canal.
  En horizontal el reproductor va a la izquierda y el contenido a la
  derecha (`OnSizeAllocated` en `HomePage.xaml.cs`). El reproductor, el
  título de lo que suena (`InlineNowPlaying`) y el botón «Pantalla
  completa» quedan fijados fuera del `ScrollView` (pauta 80,
  `NowPlayingBar` en `HomePage.xaml`): en vertical el reproductor arriba,
  la barra de título/botón debajo y el scroll solo mueve lo de debajo
  (grupos, Ahora TV, Películas, Series); en horizontal el reproductor a
  la izquierda con la barra debajo de él en esa misma columna y el scroll
  en la columna derecha entera, así el título y el botón no se pierden
  con el scroll en ninguna orientación.
- EPG (XMLTV): `IEpgService` / `IXmlTvParser` / `IEpgGuideStore` en
  Application/Infrastructure. Fuente EPG por lista (pautas 60, 69 y
  72): cada lista guardada lleva su configuración en `SavedPlaylist`
  (`EpgMode` por defecto/custom y `EpgCustomUrl` si es custom) y se
  edita en el formulario de añadir/editar de «Mis listas»
  (`AddPlaylistPage`/`AddPlaylistViewModel`), junto al nombre, la URL,
  el User-Agent y el timeout, porque es de cada lista: una lista nueva
  nace en «Por defecto» pero puede nacer en custom, editar rellena el
  formulario con la configuración guardada (`EpgSource.ModeFor`/
  `CustomUrlFor`), cancelar no filtra cambios y el picker solo alterna
  la visibilidad del campo de URL, sin autoguardar ni refrescar. El
  guardado es atómico con la lista entera tras validar que carga: la
  URL custom no vacía se valida http/https antes de descargar la lista
  (error `EpgErrors.InvalidUrl` en español, sin guardar ni descargar
  si es inválida; vacía se permite y queda a null, y en por defecto la
  URL custom guardada se conserva aunque esté oculta, sin validar una
  posible legacy); el registro lleva el modo y el nombre, nunca la
  URL. En Ajustes generales, la sección «Guía de TV (EPG)» ya no edita
  la configuración: muestra la lista activa («Lista activa: X» /
  «Sin lista activa», refresco deshabilitado sin activa), el estado y
  la última actualización de su guía, el botón «Refrescar EPG», la
  periodicidad global y «Compartir registro EPG», con texto que apunta
  a «Mis listas» para configurar. En modo por defecto NO se muestra el
  campo de URL en el formulario (y sale aviso si la URL de la lista no
  deriva Xtream) y `EpgService` deriva la descarga de esa lista
  (`EpgSource.DeriveDefaultUrl` en Domain: mismo esquema, host y
  puerto, ruta `xmltv.php` y `username`/`password` de la query de la
  lista, conservando su codificación); sin datos Xtream no se descarga
  nada y se indica en español apuntando a «Mis listas». En custom se
  muestra el campo y se usa la URL escrita para esa lista (se conserva
  aunque se pase a por defecto). Migración pauta 69: la configuración global anterior
  (modo en preferencias `app_epg_source_mode` y URL en `epg-url.json`)
  pasa a ser la de la lista activa (o la de la primera si no hay
  activa) la primera vez que `SavedPlaylistStore` lee las listas, el
  resto quedan en «por defecto» explícito y se persiste en
  `playlists.json` sin perder la configuración; `Get/SaveEpgSourceModeAsync`
  en `IAppSettingsStore` quedan solo para esa lectura legacy. La copia
  local de la guía y el matching también son por lista
  (`epg-<hash del id>.json` / `epg-matches-<hash del id>.json` en la
  carpeta local; borrar una lista borra su guía y su matching): al
  cambiar de lista activa se usa la EPG de esa lista sin redescargar
  si hay copia vigente de su fuente. La guía única anterior
  (`epg.json`) se aprovecha solo si su `SourceHash` coincide con la
  fuente de la lista que la pide: se migra a la copia de esa lista y
  la única se vacía; el matching único anterior (`epg-matches.json`)
  se migra solo a la lista de su `PlaylistId` y se vacía. El botón
  «Refrescar EPG» de Ajustes y la periodicidad global están en los dos
  modos (el refresco manual reaplica la guía con
  `ChannelsViewModel.ScheduleEpgRefresh`). Guardar el formulario de
  «Mis listas» no llama a `ScheduleEpgRefresh`: si se edita la lista
  activa (o una nueva pasa a ser la activa) se usa el `ReloadAsync`
  existente y el enriquecimiento resuelve la fuente nueva por
  `SourceHash`; editar otra lista no recarga ni descarga su guía.
  La URL derivada lleva credenciales: nunca va a logs, diagnóstico ni
  UI (solo el host); la guía cacheada y el matching guardan el hash
  SHA-256 de la URL efectiva (`SourceHash`) y solo valen para esa
  fuente, así que al cambiar de modo, de URL custom o de URL de la
  lista no se reutiliza la guía anterior y el matching se regenera.
  La descarga de la guía lleva el User-Agent configurado en esa lista,
  como la descarga de la lista (pauta 64: sin él el servidor Xtream
  respondía HTTP 401 aunque la misma URL de `xmltv.php` cargaba en
  Chrome). Descarga y aplicación separadas (pauta 71): la resiliencia
  del cliente EPG es intento 60 s, total 120 s y un solo reintento
  (constantes en `InfrastructureExtensions`; muestreo del circuit
  breaker 120 s porque Polly exige ≥2×intento, y `HttpClient.Timeout`
  infinito para que no pise el total), porque `xmltv.php` puede tardar
  generando antes de responder; el timeout cubre solo la descarga
  HTTP (cuerpo bufferizado dentro del pipeline, sin
  `ResponseHeadersRead`) y el parseo XML va después, en `Task.Run`
  fuera de Polly y del hilo que llama. `TimeoutRejectedException` y
  `BrokenCircuitException` se capturan en `EpgService` como
  `Result.Failure` en español con el host, sin URL ni stack. Una sola
  descarga y una sola lectura de copia en vuelo por lista+fuente
  (tarea compartida en `EpgService`; el token de un llamante solo
  corta su espera, no la descarga compartida), y un solo
  enriquecimiento en vuelo por lista+fuente en `ChannelsViewModel`:
  repetirlo se coalesce, la secuencia solo invalida al cambiar de
  lista/fuente o en refresco explícito, un fallo en segundo plano no
  anula la guía ya aplicada/caducada usable y hay espera de 2 min
  antes de reintentar en segundo plano (el explícito la salta).
  Tiempos de descarga/parseo/matching en «Tiempos» con host y hash
  corto, nunca URL. Los errores de EPG y de lista se muestran siempre en
  español (`EpgErrors`, `PlaylistErrors`), sin el mensaje crudo de la
  excepción HTTP, que podría llevar la URL con credenciales. Los
  documentos `.xml.gz` se detectan por sus magic bytes (0x1F 0x8B) y
  se descomprimen en `XmlTvParser` antes de parsear, así que valen
  URLs `.xml` y `.xml.gz` (p. ej. open-epg.com/spain.xml.gz).
  El matching canal ↔ EPG (`ChannelsViewModel.FindProgrammes`) va en
  este orden: 1) por tvg-id (exacto o slug por tokens); 2) si el canal
  no tiene tvg-id, o su tvg-id no casa con ningún canal EPG, por título
  (exacto o slug O(1), y solo después prefijo con índice) y por el id
  EPG del nombre del fichero del
  tvg-logo (`LA1.es.png` -> `la1.es`); 3) si tvg-id y título casan con
  canales EPG distintos, gana el título y el conflicto queda en el
  registro de diagnóstico. El slug por tokens quita tildes, parte en
  tokens por lo que no sea letra o dígito, elimina el token «es» en
  cualquier posición, los tokens de calidad (hd/fhd/uhd/4k/sd/hevc) en
  cualquier posición y el «tve» inicial; el token «tv» NO se quita
  («ES - Aragón TV» -> «aragontv»). Los índices por guía (slug O(1) y
  claves ordenadas para prefijo por búsqueda binaria, pauta 71) se
  calculan una sola vez por guía; nada de escanear los canales EPG
  por canal. El matching se construye solo sobre los canales en
  directo (Live), deduplicado por título|tvg-id|logo, en segundo
  plano y en la misma pasada que el diagnóstico (match y conflicto
  comparten cálculo y caché, ejemplos acotados 10/50/20). El matching
  resuelto (URL de stream -> id de canal EPG) se guarda en local por
  lista (`IEpgMatchStore`, también vacío) y se reutiliza mientras
  valgan la misma lista, la misma fuente EPG y los mismos ids de
  canal de la guía (`ChannelIdsHash` nullable en
  `EpgMatchSet`/`EpgMatchFile`, pauta 71: redescargar la misma guía
  con fecha nueva no lo invalida; sin el hash, ficheros anteriores,
  se exige la misma fecha). Cada enriquecimiento escribe un registro de
  diagnóstico (`epg-diagnostics.txt`, máx. 64.000 caracteres, fichero
  único del último enriquecimiento) con el host de la EPG (solo el
  host), canales en directo con/sin match y conflictos tvg-id vs
  título, compartible desde Ajustes («Compartir registro EPG»). La EPG
  se descarga al cargar la lista si no hay guía de la fuente actual en
  caché, y se refresca sola si la guardada es más antigua que la
  periodicidad de Ajustes (24 h por defecto; opciones 6/12/24/48/168
  h), en los dos modos. El `url-tvg` de la cabecera de la lista ya no
  se usa como fuente: manda la configuración de la lista. Sin EPG,
  cada canal muestra "Sin EPG — configúrala en «Mis listas»."; con EPG pero
  sin programa para el canal, "EPG no disponible para este canal.".
  El botón "ⓘ" de cada canal abre la ficha con el programa actual y
  ofrece reproducir. La imagen del
  programa EPG en la fila del canal es de 160x90 con `AspectFit` en
  `ChannelListView.xaml` y el fondo del marco en `CardBackgroundColor`:
  las imágenes de programa no son todas 16:9 (pósters, fotos cuadradas)
  y con `AspectFill` se recortaban; con `AspectFit` la imagen se ve
  completa, una 16:9 llena el marco exacto y las demás muestran bandas
  que se funden con la fila. El título del programa en emisión va en
  la fila debajo del nombre del canal y el grupo siempre que haya
  EPG, haya o no imagen (pauta 74: `CurrentProgrammeTitle` con
  `HasEpgProgramme`; el marco de imagen solo sale con `HasEpgIcon`).
  La copia local de la guía ya resuelta en la sesión se sirve de
  memoria por lista+fuente en `EpgService`, también cuando no hay
  copia o la guardada es de otra fuente (pauta 77: antes cada
  llamada releía el fichero entero, 566-1.182 ms repetidos); una
  descarga nueva actualiza su clave.
- Lista real de David (19.853 entradas, 21 grupos; en la pauta 70 el
  log traía 166.056): la cabecera es solo `#EXTM3U`, SIN `url-tvg`; la
  EPG viene de la configuración de la lista (por defecto derivada de
  la lista si es Xtream, o custom). El `tvg-id` está vacío casi
  siempre; cuando tiene valor es como el título («LA 1 ES», «Antena 3
  ES»), no un id EPG, y a veces es erróneo. El `tvg-logo` de muchos
  canales españoles lleva el id EPG en el nombre del fichero
  (`static.epg.best/es/LA1.es.png`). Los separadores llevan ristras de
  3 o más `#`/`=` seguidos; «#0 ES» y «#Vamos ES» son canales reales,
  no separadores. En Ajustes hay tres interruptores de visualización
  que se pasan al catálogo como `PlaylistCatalogOptions`: «Ocultar
  canales separadores» y «Agrupar canales repetidos», ambos por
  defecto a true, y «Ocultar contenido para adultos», por defecto
  DESACTIVADO (pauta 40). La agrupación, los separadores y el filtro
  de adultos son los de AmiIptvParser (`ChannelGrouping.GroupKey`:
  clave con el grupo —pauta 56: sin el grupo, el mismo canal repetido
  en grupos distintos se fundía en un elemento con variantes de otros
  grupos/regiones—, nombre base sin calidad/país/variante, el `+` se
  conserva («m+», así «M+ HD 1080», «M+ HD» y «M+ SD» agrupan aunque
  traigan tvg-ids distintos y «M. Originales» no agrupa con «M+»),
  guardia de nombres base genéricos y tvg-id solo si el título no deja
  nombre base; `ChannelSeparators.IsSeparator`;
  `AdultContentFilter.IsAdultGroup`). Al cambiar una opción se
  reconstruye el wrapper del catálogo (pierde la caché de claves de
  agrupación, TTL deslizante de 5 min en la librería; la primera
  consulta agrupada construye las claves de todas las entradas), los
  grupos, la ventana y los carruseles. Al reproducir un grupo con
  varias variantes sale un ActionSheet con etiquetas únicas
  (`ChannelGrouping.VariantLabels` de la librería, guardadas en
  `ChannelItemViewModel.VariantLabels`: título repetido → título +
  grupo, y si aún se repite, numeradas) y la elección se resuelve por
  índice (`IChannelVariantPicker.PickVariantAsync` recibe las
  etiquetas y devuelve el índice, no por título: antes tocar cualquier
  «AXN HD» repetido reproducía siempre el primero). La estrella de
  favorito es hueca (☆) si el canal no es favorito y rellena (★) en
  color de acento si lo es (`ChannelItemViewModel.FavouriteStarGlyph`
  + trigger en `ChannelListView.xaml`, pauta 57).
  Solo los objetos que se ven (pauta 70): se crean
  `ChannelItemViewModel` solo para la ventana visible más la siguiente
  (`VisiblePageSize` 20 + 20 = `WindowSize` 40) y al hacer scroll se
  piden los siguientes 40 con las consultas por ventana del catálogo
  (`RemainingItemsThreshold` + `LoadMoreCommand`, asíncrono en segundo
  plano sin spinner de página, con guard de concurrencia y chequeo de
  firma/snapshot). Nada de crear un item por cada entrada antes de
  entrar (esa era la causa de los ~10 s con copia local: la copia
  cargaba en 1,6 s y «Lista lista para entrar» tardaba 9.953 ms).
  Mismo criterio en Favoritos, Cine «Ver todo»
  (`MoviesAllViewModel.LoadMoreMoviesCommand`), Series
  (`SeriesListViewModel.LoadMoreSeriesCommand`, ventana de
  `SeriesItem`), Guía (filas por ventana, `LoadMoreRowsCommand`) y
  carruseles de Inicio (Ahora TV 20 agrupado, Top 10 películas,
  Top 10 series, secciones de Cine Top 10 / Recientes 10 / 20 por
  grupo; el resto se ve en «Ver todo»). Sin filtro de tipo
  (Inicio/Canales) se consultan los tres tipos y se mezclan por
  `Entry.Number`, creando items solo de la ventana final. El catálogo
  agrupado según Ajustes manda en los canales en directo de
  Canales/Ahora TV/Favoritos/Guía; la agrupación por variantes es
  solo para directo (pautas 77-78): películas y episodios se
  consultan siempre en el catálogo sin agrupar perezoso, cada
  entrada suelta, sin selector de variantes en su ficha (las fichas
  de película/episodio ya no reciben `IChannelVariantPicker`), y en
  el detalle de serie el mismo episodio repetido sale una sola vez.
  Las entradas sin título real (vacío o solo marcadores tipo
  «() [ES]», `EntryTitle.HasRealTitle` en Domain) se omiten en
  canales, películas y series (pauta 79): predicado en todas las
  consultas por ventana, filtro de series en la app (`SeriesQuery`
  de la librería no lleva predicado) y grupos de solo entradas sin
  título fuera de los slides. Todo desde la app, sin tocar
  AmiIptvParser. En las consultas el filtro
  va antes que la agrupación y las variantes son solo las que casan el
  filtro. `ApplyFilter` no reconstruye si la firma del filtro no ha
  cambiado, y cambiar de pestaña no vuelve a descargar la lista.
  Excepción: si la carga falla, `InitializeAsync` se resetea y la
  próxima entrada en una pestaña vuelve a intentarlo (pauta 46): un
  fallo transitorio no deja la lista vacía para siempre en la sesión;
  sin lista guardada no hay nada que reintentar hasta activar una (eso
  ya llama a `ReloadAsync`).
  Refresco de la lista (pautas 53, 61 y 67): cada lista guardada queda
  cacheada en disco en su propio fichero
  (`playlist-cache-<hash de la URL>.json` en
  `LocalApplicationData/AmiIptvPlayer`,
  `IPlaylistCacheStore`/`PlaylistCacheStore` con
  `GetAsync(url, options)`/`SaveAsync(url, catalog)`/
  `GetEntryCountAsync(url)`/`DeleteAsync(url)`) con el JSON que
  exporta el catálogo de la librería (`ExportJsonAsync` a temporal +
  `Move`) y un fichero pequeño de metadatos
  (`playlist-cache-<hash>.meta.json`: nº de entradas y fecha) para el
  contador de Ajustes sin cargar el catálogo entero. El nombre lleva
  solo el hash SHA-256 de la URL (`Domain.Models.SourceUrlHash`),
  nunca la URL, que puede llevar credenciales. Migración: la copia
  antigua en el formato propio de la app (por lista, y también la
  única anterior a la pauta 67, `playlist-cache.json`, si es de esa
  lista) se migra sola al formato de la librería la primera vez que se
  pide la de su lista: se lee, se construye el catálogo con su fecha
  original y se guarda ya en el formato nuevo, sin perder la copia ni
  redescargar (el servidor ya respondió HTTP 429 alguna vez por
  descargar de más); la copia única migrada se borra. Guardar o editar
  una lista deja la descarga de validación como su copia (sin
  descargar dos veces seguidas), borrar una lista borra su copia y sus
  metadatos, y cambiar la URL en la edición borra la de la URL
  antigua, salvo que otra lista comparta esa URL. Con copia local, el
  arranque y el cambio de lista activa entran siempre con la copia de
  esa lista sin esperar a descargar nada, aunque la copia supere el
  intervalo (por defecto 5 h; opciones 1/3/5/12/24 en Ajustes,
  sección «Lista») o «Refrescar la lista al arrancar» esté activo
  (por defecto DESACTIVADO): en esos casos la actualización se
  descarga en segundo plano tras entrar
  (`SchedulePlaylistRefresh`/`WhenPlaylistRefreshedAsync`, con
  secuencia; al terminar guarda la copia y la aplica sin resetear el
  grupo si sigue existiendo) y si falla se sigue con la copia, sin
  pantalla de error, sin `ErrorMessage` y sin doble carga al cambiar
  de sección. Solo se descarga bloqueando sin copia que mostrar;
  «Refrescar lista ahora» con lista en pantalla va por debajo, sin
  spinner ni bloquear la UI (pauta 73,
  `RefreshPlaylistInBackgroundAsync`: si ya hay un refresco en vuelo
  se espera a ese; al terminar se aplica sola y el resultado queda
  en «Notificaciones» y en el estado de Ajustes; si falla habiendo
  copia, error en español y se sigue con la copia sin resetear
  `_initialized`). Sin copia y con fallo sí se
  resetea `_initialized` para reintentarlo en la próxima pestaña
  (pauta 46). Arranque con caché (pautas 58, 70 y 71): la splash no
  espera al enriquecimiento EPG ni a los carruseles de Inicio/Cine,
  que se construyen diferidos tras la primera ventana en segundo
  plano con secuencia (`ScheduleHomeCarousels`/
  `WhenCarouselsBuiltAsync`, catálogo capturado al lanzar; también al
  cambiar ajustes de visualización). El enriquecimiento va en segundo
  plano tras entrar (`ScheduleEpgEnrichment`/`WhenEpgEnrichedAsync`
  en `ChannelsViewModel`, coalescido por lista+fuente, matching y
  diagnóstico en segundo plano; los items creados tras resolver la
  guía nacen ya con programa y los anteriores se actualizan al
  terminar). Los tiempos de cada fase van
  al registro con etiqueta «Tiempos» (copia local cargada, lista
  obtenida, primera ventana con items/total, carruseles, ventana del
  filtro, matching, EPG en segundo plano, lista lista para entrar; sin
  URLs). `NullPlaylistCacheStore` (sin caché, siempre descarga) es el
  valor por defecto del parámetro opcional, para no tocar los
  ficheros de tests que construyen `ChannelsViewModelDependencies`.
- Cine y Series usan solo los datos del M3U (nombre y carátula si la trae):
  Cine tiene secciones Top 10, Recientes y hasta 3 grupos, y un botón
  «Ver todo» que abre `MoviesAllPage` (`MoviesAllViewModel`): slide
  horizontal de grupos arriba («Todos» primero), lupa para buscar solo
  dentro de las películas (dentro del grupo marcado, si hay uno),
  películas ordenadas alfabéticamente y ventana de 40 en 40 (pauta 70). Al tocar
  una película se abre su ficha (`MovieDetailPage` + `MovieDetailViewModel`,
  ruta `MovieDetailPage?movie=<url>`), no el popup de EPG: portada arriba
  con la puntuación al lado, título debajo, descripción, actores y botón
  de reproducir abajo del todo. Sin clave TMDB el título es el del M3U,
  la descripción dice que se configure la apikey de TMDB en Ajustes y la
  puntuación es «-»; con clave, esos campos son el hueco para rellenarlos
  con TMDB (la llamada a TMDB no está implementada). La clave se guarda
  en Ajustes (`IAppSettingsStore.GetTmdbApiKeyAsync`, campo «Clave API de
  TMDB (opcional)», vacía por defecto). Series agrupa
  los episodios en un único elemento por serie con el motor de la
  librería (`PlaylistCatalog.QuerySeries` → `SeriesItem`: título base
  sin año, SxxEyy ni calidad/idioma; temporadas del Sxx en
  `SeriesSeasonItem.Number`, «Sin temporada» si no trae código; clave
  `grupo:titulo-normalizado`, `Seasons.Length` para el nº de
  temporadas), y al entrar en una serie
  (`SeriesDetailPage` + `SeriesDetailViewModel`, ruta
  `SeriesDetailPage?series=<clave>`) se listan sus temporadas colapsadas
  por defecto (se expanden al tocarlas) con sus episodios en orden, cada
  uno reproducible desde su ficha. La lista de Series (`SeriesListViewModel`,
  que envuelve el `ChannelsViewModel` en solo lectura) tiene slide de
  grupos arriba y lupa para buscar dentro de las series (dentro del grupo
  marcado, si hay uno). Sin TMDB, sin matching.
- Favoritos tiene submenú Canales / Películas / Series
  (`FavouriteKind` en `ChannelsViewModel`).
- Guía (`GuideViewModel`): parrilla por horas desde el programa en
  emisión de cada canal, sin pasados, hasta +4 h (pauta 75), grupos
  arriba, ficha del programa abajo distinguiendo pasado («ya se
  emitió») de futuro («aún no se está emitiendo») y play solo si se
  emite ahora.
  Se reconstruye cada vez que se entra en la página (`ReloadAsync` en
  `OnAppearing`), con spinner y «Cargando guía…» mientras carga; el
  mensaje «EPG no disponible para estos canales» solo sale al terminar.
  Los canales de la Guía salen del mismo catálogo que Canales
  (agrupación y filtro de adultos según Ajustes) consultados por
  ventana de filas (pauta 70: tandas de canales hasta juntar 40 filas
  con programas, con tope de tandas por ventana); al dar «Reproducir
  en directo» en un
  canal agrupado sale el popup de variantes, igual que en Canales.
- Reproductor (`PlayerPage`): a pantalla completa inmersiva, sin lista de
  canales ni título superpuesto: el vídeo ocupa toda la página. Al
  aparecer oculta la barra de navegación y el menú lateral
  (`Shell.SetNavBarIsVisible` / `SetFlyoutBehavior`) y fuerza horizontal
  a pantalla completa en Android (`MainActivity.SetPlayerFullscreen`, con
  las barras del sistema en modo inmersivo transitorio); al salir lo
  restaura todo. La salida para la reproducción y restaura la
  orientación antes de navegar, sin depender de `OnDisappearing`
  (pauta 76), y va a la ruta de origen guardada al abrir la página
  (`PlayerViewModel.ResolveExitRoute`, por defecto `//ChannelsPage`):
  navegación absoluta si se abrió desde una sección, Pop (`..`) si
  se abrió desde una ficha empujada (película, episodio, «Ver
  todo», detalle de serie), para volver a donde estaba y no dejar
  el reproductor en la pila de la sección; tras salir, la página no
  reanuda sola si vuelve a aparecer (`ExitFullscreen`, solo un play
  nuevo lo levanta). El botón atrás de Android, el gesto atrás y el
  botón de salir de pantalla completa de los controles cierran el
  reproductor igual. La página de origen viaja explícita en la
  ruta (`PlayerViewModel.PlayerRoute`: `PlayerPage?origin=HomePage`,
  recibida en `PlayerPage.ApplyQueryAttributes`), porque la pila
  de Shell no siempre incluye la raíz de la sección y deducirla
  mandaba atrás a Canales aunque se hubiera abierto desde Inicio
  (arreglo de David del 2026-12-15); la pila queda como respaldo y
  se calcula con `PlayerViewModel.OriginRouteFromPageTypeNames` (nombres
  de página, nunca tipos: la presentación no conoce las vistas;
  null si la pila tiene menos de 2 páginas,
  la penúltima es null/vacía o no es una sección conocida) y
  `PlayerPage.OriginRouteFromStack()` lee la pila con `?.` y try/catch
  con log: durante el push inicial de `PlayerPage` (`OnAppearing` desde
  `OnPresentedPageParentSet`) `Shell.Current.Navigation` puede ser null
  y leer `.NavigationStack` lanzaba el `NullReferenceException` del
  primer play (pauta 54). El botón de los controles sí se engancha:
  `PlayerPage` suscribe `PlayerView.FullscreenButtonClick` (evento
  público de `AndroidX.Media3.UI.PlayerView`) sobre la vista de
  plataforma del manejador del `ExoPlayerView` (antes había que
  buscarlo en la jerarquía del `MediaElement` del toolkit); si no se
  encuentra, queda un warning en logs y la salida sigue siendo el
  atrás del sistema. La pausa y la restauración las hace
  `OnDisappearing` al salir; el canal se conserva en el coordinador
  (pauta 14). Al salir, `OnDisappearing` hace `Stop()` del
  `ExoPlayerView` y `StopFullscreen()` (→ `StopAll()` del
  coordinador, que vacía la fuente y conserva el canal para reanudar):
  sin esto, al volver desde la Guía la página sacada de la pila podía
  seguir sonando y al ir a Inicio sonaba dos veces (pauta 45). Toda la
  reproducción desde la Guía pasa por el mismo coordinador. Si el
  reproductor falla (`ExoPlayerView.MediaFailed`), `PlayerPage` avisa a
  `PlayerViewModel` (`ReportPlaybackFailure`): se muestra un mensaje de
  error claro en español en la página (el detalle técnico solo va a
  logs) en vez de quedarse en negro; `MediaOpened` limpia el error y
  apaga el spinner (`IsBusy` en `PlayerViewModel`, activo al asignar
  fuente nueva). El mensaje de error de reproducción es único y en
  español (`PlayerViewModel.PlaybackErrorMessage`: «No se pudo reproducir
  este canal. El dispositivo no puede decodificar el stream o la señal no
  está disponible.») y se limpia al reproducir bien, al cambiar de vista
  y automáticamente a los 8 s (`TimeProvider.CreateTimer` en
  `PlayerViewModel`, con nº de secuencia para no borrar un error nuevo);
  `ChannelsViewModel` usa el mismo mensaje y lo limpia al reproducir
  bien en línea o a pantalla completa, porque antes un solo fallo
  transitorio lo dejaba fijo para siempre (pauta 37). El reproductor en
  línea de Inicio también escucha `MediaFailed`/`MediaOpened`
  (`HomePage.xaml.cs`) con el mismo mensaje y limpieza. M+ y códecs
  (pauta 50): el `ExoPlayerView` construye el ExoPlayer con la
  extensión FFmpeg activada, así que los streams HEVC + AC-3/E-AC-3
  se decodifican por software aunque el dispositivo no tenga
  decodificador hardware; al abrir el stream el manejador registra en
  el log de depuración el tipo MIME de la pista de audio
  (`Format.SampleMimeType`) y avisa si ninguna queda seleccionada
  (pista descartada por falta de decodificador, el caso «vídeo sin
  sonido» de la pauta 44a). Ojo al recorrer las pistas (pauta 54):
  `Tracks.Groups` es `Google.Common.Collect.ImmutableList` SIN
  genéricos, y el `foreach (TrackGroup group in tracks.Groups)`
  reventaba con `InvalidCastException` porque el enumerador entrega
  `Java.Lang.Object`; se recorre por índice con `Size()`/`Get(i)` y
  conversión con `TryJavaCast<TrackGroup>` (de `Java.Interop`, devuelve
  bool, no lanza). La fuente de los ViewModels es la URL del
  stream como `string`, nunca un `MediaSource`: asignarla no lanza y
  la cadena síncrona `PlaybackChanged` no puede reventar con el
  `NullReferenceException` del primer play a pantalla completa
  (pauta 52, antes `MediaSource.FromUri` del toolkit).
  Sin servicio en primer plano de Android: al no usar ya el
  `MediaElement` del toolkit, nada arranca un servicio en primer plano
  con sesión multimedia de ExoPlayer y la notificación «Ami IPTV se
  está ejecutando» no aparece nunca (decisión de David, pauta 21:
  eliminada del todo, ni reproduciendo ni en pausa). No hay servicio
  propio en primer plano ni `MediaSession` en el código de la app.
- Reproducción única (`IPlaybackCoordinator` / `PlaybackCoordinator`,
  singleton en `Services`): un solo canal suena a la vez; reproducir en
  un reproductor para el otro (en línea de Inicio o pantalla completa).
  Guarda el canal actual y si está sonando o en pausa: al salir de una
  vista el reproductor se pausa (`HomePage`/`PlayerPage.OnDisappearing`),
  al volver se reanuda el mismo canal (`OnAppearing` + `ResumeInline` /
  `ResumeFullscreen`) y al salir de la app (`App.OnSleep`) se hace stop;
  `App.OnResume` reanuda si la vista visible tiene reproductor. Un
  segundo `Play` del mismo canal en el mismo reproductor mientras ya
  suena no emite `PlaybackChanged` (sin reinicio ni doble reproducción);
  cambiar de reproductor con el mismo canal sí emite el cambio y solo
  queda activo el nuevo. Sincronización con los controles nativos
  (pauta 55): la pausa/play de los controles de ExoPlayer se reporta
  al coordinador (`ReportNativePlaybackState`, evento
  `ExoPlayerPlayWhenReadyChangedEventArgs`) y el `IsPlaying` del
  `ExoPlayerView` va ligado a `InlineIsPlaying`/`FullscreenIsPlaying`,
  así pausar en Inicio para el audio de verdad y reanudar no duplica;
  además el handler tiene un claim estático de único reproductor
  sonando (si otro handler reclama, el anterior se pausa) y
  `DisconnectHandler` libera el ExoPlayer. El MIME de audio se
  registra en `OnTracksChanged`, cuando las pistas ya existen, sin el
  aviso falso «sin pista de audio» de antes. Los dos `ExoPlayerView` (en línea y pantalla
  completa) se vacían por el evento del coordinador cuando el otro toma
  el relevo, así que nunca hay dos fuentes activas a la vez. Además hay
  guard de reentrada contra doble navegación: `SelectChannelAsync` en
  `ChannelsViewModel` y `PlaySelectedAsync` en `GuideViewModel` ignoran
  un segundo toque mientras se navega al reproductor (`_navigatingToPlayer`,
  se libera en `finally`); sin él, dos `GoToAsync("PlayerPage")` seguidos
  apilan dos `PlayerPage` (transient, cada una con su `ExoPlayerView`) y
  suenan las dos a la vez. Las cuatro entradas a pantalla completa
  (Canales/Inicio, Guía y fichas de película y episodio) reproducen
  y navegan por el camino único
  `PlayerViewModel.PlayChannelAndNavigateAsync`: si la navegación a
  `PlayerPage` falla después de ordenar reproducir, la reproducción
  se para (`StopFullscreen`) y el coordinador queda en estado
  limpio, sin quedar «sonando» a pantalla completa sin página ni
  volver a sonar en línea; el canal se conserva para reanudar y el
  fallo se relanza para que cada entrada enseñe su error
  (decisión de David del 2026-12-16, OQ-3 de la revisión de la
  PR #5). El historial, que solo guarda la entrada de
  Canales/Inicio antes de navegar, es best-effort: si guardarlo
  falla se loguea sin la URL y el canal se reproduce igual, sin
  error en pantalla (decisión de David del 2026-12-17, OQ-1 de
  la revisión de la PR #6); Guía y las fichas no guardan
  historial al reproducir.
- OSD propio (pauta 51, 2026-12-19): los controles de serie de
  ExoPlayer están desactivados siempre (`UseController=false` en
  el handler, diga lo que diga `ShouldShowPlaybackControls`) y la
  app superpone `PlayerOsdView` + `PlayerOsdViewModel` en Inicio
  (en línea) y en `PlayerPage` (pantalla completa). Tocar el
  vídeo enseña/oculta el OSD (se oculta solo a los 4 s sonando,
  no en pausa ni con una lista de pistas o el panel abiertos;
  el toque simple espera la ventana del doble, 350 ms, porque
  el doble toque en el lado derecho avanza y en el izquierdo
  retrocede el intervalo de Ajustes «Reproductor» —10 s por
  defecto, opciones 10/20/30/60, ajuste solo de la app en
  `IPlayerSettingsStore`, no del núcleo— enseñando el OSD
  para ver el salto y un símbolo «▶▶ 10 s» / «◀◀ 10 s» a su
  lado, con los segundos configurados, que se desvanece;
  `VideoTapHandler` en las dos páginas, decisión de David
  del 2027-01-01). Controles:
  play/pausa (la pausa se dibuja con dos barras `BoxView`, el
  glifo ❚❚ salía recortado a una sola barra y el CC a una
  sola C por el padding del botón, que va a cero en los
  iconos; pausa mantiene lo seleccionado en pausa por donde
  iba), STOP (ningún canal seleccionado: «Canal no seleccionado»
  en Inicio; a pantalla completa además sale a la vista de
  origen), directo con puntito rojo y «EN VIVO» sin barra, VOD
  con barra de progreso con seek y tiempo transcurrido/restante,
  iconos separados de audio (♪) y subtítulos (CC) —pauta 82,
  sustituyen a la rueda—: cada uno sale solo si hay elección
  (audio con más de una pista, subtítulos con alguna y su
  «Desactivados») y abre solo su lista, nunca las dos; la lista
  va en hoja anclada abajo ocupando toda la altura del OSD (en
  línea a todo el ancho sobre la barra de controles, con tres
  filas visibles porque el vídeo mide 220 de alto; a pantalla
  completa a la derecha con ancho máximo y por encima de la
  barra, con cinco), scroll siempre visible, y se cierra al
  tocar una pista, también la que ya está elegida (comando de
  toque en el item, porque la selección no cambia al re-tocarla;
  decisión de David en la revisión de la PR #10). La barra inferior va en dos filas (progreso
  con sus tiempos en la suya, encogiendo entre ellos;
  controles en la otra) para que los tiempos no se pisen en
  el reproductor pequeño, botón de pantalla completa y
  «Siguiente capítulo» abajo a la derecha en los últimos 10 s de
  un episodio con siguiente, visible aunque el OSD esté oculto
  (va fuera de la capa del OSD en `PlayerOsdView`). Posición: el coordinador guarda la
  del canal actual (`SavedPosition`, informada por sondeo de la
  vista cada 500 ms y al salir/traspasar) y el VOD retoma por
  donde iba al cambiar de reproductor o al volver a Inicio
  (`ResumePosition` del `ExoPlayerView`, solo VOD). Idiomas:
  Ajustes «Reproductor» con audio preferido (español por defecto)
  y subtítulos preferidos (desactivados por defecto), aplicados
  al cargar cada fuente con `TrackSelectionParameters`
  (`preferredAudioLanguage`/`preferredTextLanguage` y tipo de
  texto desactivado; la elección manual en la lista es override
  exacto de grupo+pista, vale solo para esa reproducción y se
  limpia al cargar otra fuente, que coge los valores por
  defecto; un cambio de la preferencia en Ajustes no se reaplica
  a la fuente ya cargada, `TrackPreferencePolicy`).
  Panel lateral solo a pantalla completa: la flechita del borde
  izquierdo (visible con el OSD) abre `PlayerSidebarView`
  deslizándose hacia la derecha con transición; canal →
  canales con flechas ◀ ▶ de grupo arriba (abre en el grupo
  desde el que se abrió lo que suena y posicionado en su fila,
  con carga de ventana hacia arriba y hacia abajo desde ahí;
  variantes como en Canales), película → grupos y películas
  igual, episodio → solo temporadas y episodios de esa serie,
  nada más, posicionado en el episodio que suena (decisión de
  David del 2027-01-01);
  ventana de objetos visibles (40 y siguientes al scroll, pauta
  70), películas de la A a la Z como en Cine
  (`QueryMoviesWindow`, orden por título), spinner overlay si
  carga, tocar reproduce sin salir, guarda historial igual que
  desde Canales (best-effort) y cierra el panel, atrás con el
  panel abierto lo cierra. Filas y total de la ventana salen de
  la misma consulta al catálogo: pedir el total aparte con
  ventana de tamaño 0 lanzaba en la librería (`Take` debe ser
  positivo) y el panel quedaba vacío con solo el encabezado
  (prueba en el móvil de la PR #7; tests directos del
  `PlayerSidebarViewModel` para canal y película). Botón
  de pantalla completa del OSD: en línea entra (sonando o en
  pausa, como estaba; pasar a horizontal en Inicio con algo
  seleccionado también entra —cuenta el tamaño, así que también
  la pantalla dividida en horizontal—, solo si Inicio está
  visible y se vio en vertical en esa aparición, para no
  reabrir al volver aún en horizontal;
  `HomeFullscreenPolicy`)
  y a pantalla completa sale a la vista de origen: si venía de
  Inicio en línea sin parar (sigue en línea sonando o en pausa,
  también saliendo con el atrás; `OnDisappearing` no hace
  StopAll en ese traspaso), desde otra vista como el atrás
  (para y conserva el canal). Al entrar en Inicio navegando
  desde otra sección con algo seleccionado se queda en pausa
  por donde iba, sin autorreproducir; solo suena con el play
  del OSD o eligiendo algo desde Inicio (ajuste «Reproducir
  automáticamente al volver a Inicio», defecto desactivado).
  Volver a Inicio saliendo de pantalla completa no es eso:
  continúa tal como estaba allí, sonando si sonaba y en pausa
  si estaba en pausa (el traspaso a en línea marca esa vuelta
  en el coordinador, `ConsumeInlineTransfer`, y `ResumeInline`
  la consume una vez sin aplicar el ajuste; aclaración de
  David en la prueba en el móvil de la PR #7). Series: al terminar un
  episodio pasa solo al siguiente (siguiente de la temporada y
  si no, primero de la siguiente; ajuste defecto sí), también en
  línea; con el automático desactivado se queda en pausa al
  final. Si termina una película o el último episodio sin
  siguiente es como darle al stop: se deselecciona
  (`ChannelsViewModel.HandlePlaybackEndedAsync`, en línea y a
  pantalla completa, donde además sale a la vista de origen).
  `StopAll` (ciclo de vida) sigue conservando el canal; el stop
  del OSD es `StopAndClearSelection`.
- Registro de versiones: carpeta `changelog/` en la raíz del
  repo con un `changelog/<versión>.md` por versión (cambios
  respecto a la anterior, en español de usuario, en resumen
  corto y coloquial en primera persona —«He renovado…»—, 5-7
  viñetas breves sin detalle técnico; cómo añadir y recopilar
  al etiquetar, en `changelog/README.md`) y un
  marcador `changelog/published.txt` con la última versión
  publicada, embebidos en la app (`EmbeddedResource` en el
  csproj, sin el README) y sin red. Entrada «Novedades» abajo
  del todo del menú lateral: enseña solo los cambios de la
  versión en ejecución (release X.Y.Z, su archivo, toda la
  diferencia respecto a la anterior, que es la suma de las
  builds de por medio acumuladas en ese archivo; build
  `X.Y.Z-build.{hash}`, solo novedades de sus cambios desde la
  última publicada: el archivo más reciente solo si es mayor
  que la de `published.txt`, sin repetir las de la release
  anterior y con texto neutro si aún no lleva cambios nuevos).
  Los archivos ya publicados se quedan como historial, así el
  título nombra la anterior (la 1.1.0, la última 1.0.X). Al
  publicar, el primer commit posterior actualiza
  `published.txt`. Título: en build «Novedades de la build X»,
  en release «Novedades de la versión X respecto a la versión
  anterior Y». Puntito rojo 🔴 junto a «Novedades» en el menú
  hasta abrirla por primera vez con esa versión de novedades,
  también en la primera instalación: la última leída se guarda
  en local (`IAppSettingsStore.Get/SaveLastReadChangelogVersionAsync`)
  y se compara con la versión de novedades del build (no con el
  hash, para que cada build de la misma próxima versión no lo
  reencienda; la siguiente versión sí).
  Cada versión tiene además su gemelo en inglés
  `changelog/<versión>.en.md` (mismos cambios, mismo estilo),
  excluido del embebido: es la sección «Changelog» de la página
  de la release en GitHub, que el workflow recoge de ese archivo
  y antepone a las notas generadas.
- Ajustes: sin botón «Cuenta Xtream» (eliminado); campo «Clave API de TMDB
  (opcional)» con guardado por botón (`IAppSettingsStore`, clave
  `TmdbApiKey`, vacía por defecto). Refrescar la EPG y la lista va por
  debajo, sin spinner ni bloquear la UI (pauta 73): el estado dice
  «Actualizando … en segundo plano…», un segundo toque mientras
  descarga no lanza otra, y al terminar el estado se actualiza solo;
  su configuración por lista se edita en «Mis listas» (pauta 72), no
  en Ajustes. Listas guardadas («Mis listas», `AddPlaylistPage`): la
  lista activa se marca con «Activa» en color de acento y su botón
  dice «Activa», va deshabilitado y se ve gris (pauta 63; el de las
  demás dice «Activar»); al activar otra se recarga su contenido
  (`ReloadAsync`). Sin interruptor «Actualizar al iniciar» por lista
  (pauta 62: se pisaba con el de Ajustes; el campo `RefreshOnStart`
  salió de `SavedPlaylist` y el que guardaban las versiones
  anteriores en `playlists.json` se ignora al leer). Una lista
  guardada se puede editar (pautas 65 y 72): «Editar» rellena el
  mismo formulario (nombre, URL, User-Agent, timeout y la
  configuración de EPG de esa lista: modo por defecto/custom y URL
  custom solo visible en custom, sin botón «Guardar EPG» propio),
  guardar valida cargándola primero —una edición rota no pisa la
  guardada—, conserva su Id y, si era la activa, recarga su contenido
  con la fuente EPG nueva; «Cancelar edición» limpia el formulario
  (vuelve a por defecto y URL vacía). Contadores de Ajustes (canales, favoritos,
  historial, listas guardadas; pauta 66): se refrescan al entrar en
  la página y cuando cambia la lista activa o se recarga su
  contenido, también con Ajustes ya en pantalla
  (`SettingsViewModel` se suscribe a `ActivePlaylistId`/`ChannelCount`
  del `ChannelsViewModel` singleton y se desuscribe al desaparecer la
  página, porque el ViewModel de Ajustes es transitorio). El contador
  de canales es siempre el de la lista activa: si en memoria sigue la
  anterior (la recarga de la nueva aún no terminó o falló, p. ej. HTTP
  429), se cuenta la copia local de la activa (pauta 67) sin
  descargar nada, nunca el número de la lista anterior. Filtro de
  contenido para adultos: interruptor «Ocultar contenido para adultos»
  en Ajustes, por defecto DESACTIVADO (`IAppSettingsStore`, clave
  `HideAdultContent`, false por defecto); activado, oculta en Cine,
  Series y Canales (lista, slide de grupos, carruseles y secciones) los
  grupos adultos según `AdultContentFilter.IsAdultGroup` (Domain, lista
  única de palabras: xxx, adulto/s, porno, erótico, sexo, sexual,
  pornográfico/a; casa por token con tildes quitadas, así «SEXTO» no
  casa); desactivado se ve todo como ahora, y se aplica al cambiar el
  ajuste sin reiniciar. Episodios: al tocar un episodio se abre su ficha
  (`EpisodeDetailPage` + `EpisodeDetailViewModel`, ruta
  `EpisodeDetailPage?episode=<url>`), igual que la de películas: portada
  de la serie arriba con la puntuación al lado, título, descripción,
  actores y botón de reproducir abajo del todo; sin clave TMDB, aviso de
  configurar la apikey y «-»; con clave, hueco para TMDB (sin llamada).
- Notificaciones internas (pauta 73): sección «Notificaciones» en el
  menú con campana, registro interno de eventos de la app —inicio,
  fin con éxito y errores de las cargas/actualizaciones de lista y
  EPG (automáticas y manuales) y errores de reproducción—, las más
  recientes arriba, con hora (y fecha si no es de hoy), punto de
  nivel (información/éxito/error) y no leídas en negrita; se borran
  desplazándolas (SwipeView, `DismissCommand` del item) o todas con
  «Borrar todas». Solo dentro de la app: NADA de notificaciones de
  Android ni de su gestor. `INotificationService` (Application/Ports,
  `NullNotificationService` para constructores sin servicio real,
  dependencia opcional en los records de Channels/Settings y
  parámetro opcional en `PlayerViewModel`) con implementación
  persistente `NotificationService` (Infrastructure/Persistence,
  `notifications.json`, máximo 100 entradas, caen las más antiguas;
  operaciones en cola en orden con carga inicial perezosa, nunca
  lanza). Al abrir la sección se marcan todas como leídas y el menú
  muestra el nº sin leer en el título («Notificaciones (3)»,
  `AppShell.OnHandlerChanged` resuelve el servicio porque AppShell
  se crea con `new`, pauta 46). Con la sección en pantalla, un
  cambio del registro actualiza la lista sola (la página escucha
  `Changed` y reconstruye en el hilo de UI). Sin ruido: la EPG con
  guía guardada vigente y la entrada con copia local no apuntan
  nada; solo descargas reales y errores. Los textos van en español
  y nunca llevan URLs.
- Marca oficial (elegida por David el 2026-12-15): tele retro con
  antena en azul, texto «ami iptv» en blanco dentro de la pantalla
  con un play en la «a», fondo oscuro de marca `#0C141F`; wordmark
  «AmiIptvPlayer» con «Iptv» en azul y «IPTV PLAYER» debajo. El
  icono del lanzador es el pack Android de David como recursos
  nativos (`Platforms/Android/Resources/mipmap-*`: adaptive icon
  `mipmap-anydpi-v26/ic_launcher.xml` con foreground/background y
  densidades legacy mdpi-xxxhdpi con `ic_launcher` e
  `ic_launcher_round`; el manifiesto apunta a `@mipmap/ic_launcher`
  y no hay `MauiIcon`, que generaría otro icono). La splash
  (`Resources/Splash/splash.png` sobre `#0C141F`) y el logo de la
  pantalla de arranque y de «Acerca de» en Ajustes
  (`Resources/Images/amiptv_logo.png`) llevan la marca completa, y
  la cabecera del README del repo es `docs/brand/amiptv-logo.png`.
  El isotipo transparente del pack (`amiptv_symbol.png`) queda en el
  repo sin `MauiImage` hasta que una vista lo use, para no empaquetar
  un asset que nadie muestra. No sustituirla por el icono
  anterior (círculo con play en verde azulado); el color de acento
  de los temas no cambia por la marca.
- Arranque: al abrir la app sale una pantalla de arranque
  (`StartupPage` + `StartupViewModel`, fondo de marca `#0C141F`) que
  cubre todo mientras carga, con el logo oficial de AmiIptvPlayer
  (`amiptv_logo.png`) y los pasos «Inicializando»,
  «Cargando lista» y «Cargando EPG (en segundo plano)» que se van
  marcando según avanza la carga real (reutiliza
  `ChannelsViewModel.InitializeAsync`, una sola obtención de la lista;
  la EPG ya no bloquea la splash ni se comprueba si hay guía al
  arrancar, pauta 58: se aplica detrás y sin guía cada canal muestra
  «Sin EPG» como hasta ahora). Sin lista guardada o
  si la carga falla, muestra el error en español y un botón «Continuar a
  la app»; nunca se queda bloqueada. Al terminar sustituye la ventana
  por `AppShell`, que se crea directamente con `new AppShell()`: NUNCA
  se resuelve desde DI, porque AppShell no está registrada y
  `GetRequiredService<AppShell>()` lanza InvalidOperationException y la
  app se cierra al arrancar (pauta 46: pasaba tanto al darle a
  «Continuar» tras un error o sin lista como al terminar bien la carga,
  porque en los dos casos se llega a `OnStartupCompleted`).
- Spinner, regla general: todo proceso que deje la UI no responsiva
  muestra spinner (`IsBusy` + `Task.Yield()` antes del trabajo pesado),
  sin excepciones: entrar en cada sección, cambiar de grupo o búsqueda,
  volver atrás, abrir detalles y abrir el reproductor. El spinner va en
  la CAPA SUPERIOR de cada página (último hijo del layout raíz, fondo
  semitransparente `#80000000`, ligado a `IsBusy`): antes iba en flujo
  (fila propia o primer hijo del ScrollView) y quedaba tapado o empujaba
  el contenido («medio a meter»). Refiltro asíncrono (pauta 59, sin la
  excepción conocida anterior): cambiar de grupo/búsqueda en Canales
  ya no bloquea el hilo de UI; se captura una copia, el cálculo
  (filtrar + agrupar) corre en `Task.Run` (CPU puro) y el resultado se
  aplica en el hilo de UI, con número de secuencia (solo aplica el
  último cambio), spinner con contador y `WhenFilterAppliedAsync`
  para esperar el resultado. El mismo patrón va en los carruseles de
  Inicio, la Guía, Series y la ordenación de Cine
  (`MoviesAllViewModel`: secuencia + contador +
  `WhenMovieFilterAppliedAsync`; sin secuencia, dos refiltros
  concurrentes aplicaban en cualquier orden sobre `VisibleMovies`,
  que era el flake de tests). Comprobación en el móvil: en Canales con
  la lista real, cambiar de grupo o buscar muestra el overlay y la UI
  sigue respondiendo; al cambiar de sección el spinner sale al entrar.
- Registros de depuración (pauta 47): `ILogService` / `AppLogService`
  (Infrastructure/Logging) escribe líneas con fecha/hora, nivel y
  etiqueta en `LocalApplicationData/AmiIptvPlayer/app-debug.log`, con
  rotación a 1 MB (conserva la segunda mitad, las líneas más recientes).
  Nunca lanza: cualquier fallo de E/S se traga. Las URLs se redactan
  como `[url]` antes de escribir, así que nunca quedan credenciales de
  listas en el fichero. Interruptor «Registros de depuración» en
  Ajustes (`IAppSettingsStore`, clave `app_debug_logging_enabled`),
  por defecto DESACTIVADO: con él apagado no se escribe nada; al
  activarlo se escribe la línea de activación y al desactivarlo la de
  desactivación antes de apagar. Botón «Compartir registro» en Ajustes
  (igual que el de la EPG). El interruptor se sincroniza al arrancar
  (`App.CreateWindow` lee la preferencia directamente, para que el
  servicio escriba desde el primer paso del arranque), al cargar
  Ajustes y al cambiar el interruptor. Se loguea: pasos del arranque
  (sin lista / error de carga / con o sin EPG), carga de la lista
  (nombre, nº de canales y grupos, error si falla), EPG (descarga con
  host, nº de canales y programas; resumen de aplicación a la lista),
  reproducción (play/pausa/reanudar/stop del coordinador, play en línea
  y a pantalla completa, MediaFailed con su detalle y MediaOpened),
  cambio de sección (Inicio/Canales/Favoritos/Cine/Series), tiempos
  de arranque por fase (etiqueta «Tiempos», pauta 58, sin URLs),
  activación y guardado de listas, y filtro de adultos. Las líneas de
  error con excepción incluyen también el stack trace (pauta 52: sin
  él no se podía localizar el nulo del primer play). Los ViewModels
  y servicios que no reciben un `ILogService` real usan
  `NullLogService.Instance` (parámetro opcional en `PlayerViewModel`,
  `PlaybackCoordinator` y `AddPlaylistViewModel`; parámetro obligatorio
  en los records de dependencias y en `StartupViewModel`/`EpgService`).
- Binding FFmpeg (pauta 50): el proyecto
  `src/AmiIptvPlayer.Media3.Ffmpeg` es una Android Binding Library con
  `AndroidMavenLibrary` para `org.jellyfin.media3:media3-ffmpeg-decoder`
  1.8.0+1 (se descarga de Maven Central al compilar, sin binarios en
  el repo). Peculiaridades: la gestión central de paquetes está
  desactivada solo en ese proyecto (`ManagePackageVersionsCentrally`
  a false), porque la verificación de dependencias Java del SDK
  (`_VerifyJavaDependencies`) lee el metadato `Version` del
  `PackageReference` y con gestión central llega vacío (XAJDV7004);
  `Transforms/Metadata.xml` quita todo el paquete
  `androidx.media3.decoder.ffmpeg` de la generación de bindings
  (el generador no puede compilarlo: `FfmpegAudioDecoder` no es
  público en Java y `FfmpegAudioRenderer` quedaba sin implementar los
  abstractos; las clases Java y las `.so` se empaquetan igual, y
  `DefaultRenderersFactory` las carga por reflexión). El build del
  binding avisa `BG8601: No '<package>' elements found`, esperado al
  quitar el paquete entero; no es un error.
- Pósters de Cine: las carátulas se cargan con `UriImageSource` en caché
  (`CachedImageSourceConverter`: `CachingEnabled=true`, `CacheValidity`
  30 días) y el marco usa `CardBackgroundColor` como placeholder en vez
  de negro; antes el binding directo de string dejaba el rectángulo
  negro mientras cargaba o si la URL fallaba. Los pósters de Series
  siguen con fondo negro.
- Solo la vista visible reproduce (registro de David del
  2026-12-15, la app se cerró sola probando la 1.0.1): las
  páginas son transient y los ViewModels singleton, así que las
  instancias viejas de Inicio quedaban ligadas a la misma fuente
  e `InlineIsPlaying` y todas reaccionaban a cada cambio
  reclamando la reproducción y pausándose entre sí; el bucle
  pausa/reanudar del coordinador inundó el log (2.135 reclamos en
  segundos) hasta que el proceso murió sin excepción .NET.
  `ExoPlayerView.IsPlaybackActive` (la página lo activa en
  `OnAppearing` y lo desactiva en `OnDisappearing`, Inicio y
  pantalla completa) es la puerta: el manejador de una vista no
  activa nunca reproduce, nunca reclama, no carga la fuente ni
  levanta MediaOpened/MediaFailed y nunca sincroniza su
  playWhenReady con el coordinador; al activarse re-aplica la
  fuente (mapper de `IsPlaybackActive`); y una pausa nativa sin
  reclamo tampoco llega al coordinador.
- Exportar/importar configuración (decisión de David del
  2026-12-15): facilidad gratuita manual frente a la futura
  sincronización cloud de pago. En Ajustes, sección
  «Configuración» con «Exportar configuración» (JSON versionado
  compartido con el Share del sistema) e «Importar configuración»
  (selector de fichero, validación, confirmación antes de
  sustituir y recarga de la lista activa). El formato
  (`AppConfigurationExport`, versión 1, en
  Application/Configuration) es portable, sin nada específico de
  Android, para importarlo mañana en otra app de AmiIptv: listas
  guardadas con su EPG por lista, lista activa, ajustes generales,
  tema, favoritos, historial y la clave API de TMDB (David: quien
  la puso debe poder exportarla e importarla). No viajan cachés
  (copia de lista, guía EPG, matching), logs ni notificaciones;
  al importar se borra la copia local de las listas que ya no
  existan o cambien de URL, y la guía/matching de las que
  desaparezcan (si el id sigue con otra URL, la guía y el
  matching se invalidan solos por el hash de la fuente EPG). El fichero contiene datos sensibles
  (URLs de lista con posibles credenciales y la clave de TMDB):
  la UI avisa de guardarlo en sitio seguro y nunca se registra su
  contenido en logs (ToString redactados en los records). El
  fichero temporal de la exportación vive en la caché privada
  (`IExportedConfigurationFileStore` /
  `ExportedConfigurationFileStore`, nombre fijo
  `amiptvplayer-configuracion.json` como única fuente de verdad)
  solo para compartirlo: se borra best-effort al arrancar la app
  (`App.CreateWindow`) y al abrir Ajustes
  (`SettingsViewModel.LoadAsync`), sin enseñar error si el
  borrado falla; el exportado en la visita actual a Ajustes no
  se borra al recargar la página (la app destino del Share puede
  no haberlo leído aún) y sí en la siguiente entrada
  (decisión de David del 2026-12-16, OQ-2 de la revisión de la
  PR #5).
- Antes de entregar: self-grep DN-01…DN-19, `dotnet build`,
  `dotnet format --verify-no-changes` y `dotnet test`.

## Git

- CI (`android-apk.yml`): cada commit en main genera el APK firmado
  como artefacto de Actions con versión `X.X.X-build.{hash corto}` y
  una etiqueta `vX.Y.Z` crea la release con la versión limpia. El
  separador es un punto, nunca guión bajo: `build_{hash}` no es
  SemVer válido y rompía el restore de NuGet en el publish
  (2026-12-16).
- Commits como David (amian84), sin mencionar al asistente.
- Cada feature en una rama desde `main`: `feature/texto_descriptivo`.
- Se abre PR por feature; cada PR se revisa en un chat aparte con la skill
  de revisión de código (partes .NET) y todos los chequeos mecánicos.

## Adaptaciones MAUI

- No hay `appsettings.json`: las opciones tienen valores por defecto
  (`PlaylistOptions.Default`) y se validan al arrancar en `MauiProgram`.
- El almacenamiento local es JSON bajo `LocalApplicationData`
  (`JsonFileStore`), no SQLite todavía.
- `usesCleartextTraffic` está activado en Android porque muchas listas IPTV
  sirven los streams por HTTP.
