# AGENTS.md — AmiIptvPlayer Android

## Stack

- .NET 10, C# con `Nullable` activado y avisos como errores.
- .NET MAUI 10, solo Android en la v1 (`net10.0-android`).
- AmiIptvParser 1.0.0 (NuGet) para listas M3U/M3U8.
- `CommunityToolkit.Maui.MediaElement` para reproducir HLS con ExoPlayer.

## Reglas (Bundleport .NET)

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
- El filtro por grupo es un `Picker` de una fila en `ChannelListView`, con
  `GroupNames` (`"Todos"` primero) y `SelectedGroupName` en
  `ChannelsViewModel`; `SelectedGroup` sigue siendo la única fuente de
  verdad del filtro. Al cargar una lista, el Picker vuelve siempre a
  `"Todos"`. Los iconos de la barra inferior son SVG `MauiImage`
  (`Resources/Images/`) referenciados desde `AppShell.xaml`.
- Navegación por menú lateral (`Flyout` en `AppShell.xaml`): Inicio
  (`HomePage`), Favoritos, Canales, Cine (`MoviesPage`), Series
  (`SeriesPage`), Guía (`GuidePage`) y Ajustes, con la versión en el pie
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
  En horizontal el reproductor va a la izquierda y el contenido a la
  derecha (`OnSizeAllocated` en `HomePage.xaml.cs`).
- EPG (XMLTV): `IEpgService` / `IXmlTvParser` / `IEpgGuideStore` en
  Application/Infrastructure; la URL se guarda en Ajustes
  (`SettingsViewModel`: guardar carga la guía, refrescar la vuelve a
  descargar). Los documentos `.xml.gz` se detectan por sus magic bytes
  (0x1F 0x8B) y se descomprimen en `XmlTvParser` antes de parsear, así
  que valen URLs `.xml` y `.xml.gz` (p. ej. open-epg.com/spain.xml.gz).
  El matching canal ↔ EPG (`ChannelsViewModel.FindProgrammes`) va en
  este orden: 1) por tvg-id (exacto o slug por tokens); 2) si el canal
  no tiene tvg-id, o su tvg-id no casa con ningún canal EPG, por título
  (exacto, prefijo o slug) y por el id EPG del nombre del fichero del
  tvg-logo (`LA1.es.png` -> `la1.es`); 3) si tvg-id y título casan con
  canales EPG distintos, gana el título y el conflicto queda en el
  registro de diagnóstico. El slug por tokens quita tildes, parte en
  tokens por lo que no sea letra o dígito, elimina el token «es» en
  cualquier posición, los tokens de calidad (hd/fhd/uhd/4k/sd/hevc) en
  cualquier posición y el «tve» inicial; el token «tv» NO se quita
  («ES - Aragón TV» -> «aragontv»). El índice de slugs se calcula una
  sola vez por guía para que el lookup sea O(1). El
  matching resuelto (URL de stream -> id de canal EPG) se guarda en
  local (`epg-matches.json`, `IEpgMatchStore`) y se reutiliza en cada
  carga mientras valgan la misma lista y la misma guía; si cambia
  alguna, se regenera. Cada enriquecimiento escribe un registro de
  diagnóstico (`epg-diagnostics.txt`, máx. 64.000 caracteres) con el
  host de la EPG (solo el host), canales con/sin match y conflictos
  tvg-id vs título, compartible desde Ajustes («Compartir registro
  EPG»). La EPG se refresca sola al cargar la lista si la
  guía guardada es más antigua que la periodicidad de Ajustes (24 h por
  defecto; opciones 6/12/24/48/168 h). Si la lista trae `url-tvg` y no hay EPG en caché, se carga
  de ahí al cargar la lista. Sin EPG, cada canal muestra "Sin EPG —
  configúrala en Ajustes."; con EPG pero sin programa para el canal,
  "EPG no disponible para este canal.". El botón "ⓘ" de cada canal abre
  la ficha con el programa actual y ofrece reproducir. La imagen del
  programa EPG en la fila del canal es de 160x90 (16:9, `AspectFill` en
  `ChannelListView.xaml`, con el tamaño explícito también en la `Image`
  para que rellene el marco exacto): se decidió hacerla más grande y con
  recorte manteniendo proporción en vez de solo ajustar el marco, porque
  `AspectFill` ya rellenaba sin deformar y lo que faltaba era tamaño;
  160x90 cabe en la fila sin quitar sitio al título.
- Lista real de David (19.853 entradas, 21 grupos): la cabecera es solo
  `#EXTM3U`, SIN `url-tvg`, así que la EPG solo puede venir de Ajustes.
  El `tvg-id` está vacío en 19.731 entradas; cuando tiene valor es como
  el título («LA 1 ES», «Antena 3 ES»), no un id EPG, y a veces es
  erróneo. El `tvg-logo` de muchos canales españoles lleva el id EPG
  en el nombre del fichero (`static.epg.best/es/LA1.es.png`). Los
  separadores llevan ristras de 3 o más `#`/`=` seguidos; «#0 ES» y
  «#Vamos ES» son canales reales, no separadores. En Ajustes hay dos
  interruptores, ambos por defecto a true: «Ocultar canales
  separadores» (`ChannelSeparators.IsSeparator`) y «Agrupar canales
  repetidos» (`ChannelGrouping.GroupKey`: por tvg-id si lo hay, si no
  por nombre base sin calidad/país/variante; al reproducir un grupo con
  varias variantes sale un ActionSheet para elegir). La lista filtrada
  y agrupada queda cacheada en memoria (`_filteredItems`) y
  `VisibleChannels` muestra solo las 20 primeras, cargando tandas de 20
  al hacer scroll (`RemainingItemsThreshold`); `ApplyFilter` no
  reconstruye si la firma del filtro no ha cambiado, y cambiar de
  pestaña no vuelve a descargar la lista.
- Cine y Series usan solo los datos del M3U (nombre y carátula si la trae):
  Cine tiene secciones Top 10, Recientes y hasta 3 grupos. Series agrupa
  los episodios en un único elemento por serie (`SeriesGrouping` en
  Domain: título base sin año, SxxEyy ni calidad/idioma; temporadas del
  Sxx, «Sin temporada» si no trae código), y al entrar en una serie
  (`SeriesDetailPage` + `SeriesDetailViewModel`, ruta
  `SeriesDetailPage?series=<clave>`) se listan sus temporadas con sus
  episodios en orden, cada uno reproducible desde su ficha. Sin TMDB,
  sin matching, sin campo de clave TMDB.
- Favoritos tiene submenú Canales / Películas / Series
  (`FavouriteKind` en `ChannelsViewModel`).
- Guía (`GuideViewModel`): parrilla por horas (ventana -30 min / +4 h),
  grupos arriba, ficha del programa abajo y play solo si se emite ahora.
  Se reconstruye cada vez que se entra en la página (`ReloadAsync` en
  `OnAppearing`), con spinner y «Cargando guía…» mientras carga; el
  mensaje «EPG no disponible para estos canales» solo sale al terminar.
- Reproductor (`PlayerPage`): a pantalla completa inmersiva, sin lista de
  canales ni título superpuesto: el vídeo ocupa toda la página. Al
  aparecer oculta la barra de navegación y el menú lateral
  (`Shell.SetNavBarIsVisible` / `SetFlyoutBehavior`) y fuerza horizontal
  a pantalla completa en Android (`MainActivity.SetPlayerFullscreen`, con
  las barras del sistema en modo inmersivo transitorio); al salir lo
  restaura todo. El botón atrás de Android y el gesto atrás cierran el
  reproductor y vuelven a la sección de origen (`OnBackButtonPressed` en
  `PlayerPage`: Pop con `GoToAsync("..")`; si la pila no tiene a dónde
  volver, navega a la ruta de origen guardada al abrir la página
  —`//HomePage`, `//ChannelsPage`, `//GuidePage`…; por defecto
  `//ChannelsPage`—). La pausa y la restauración las hace
  `OnDisappearing` al salir; el canal se conserva en el coordinador
  (pauta 14). El botón de pantalla completa de los controles del propio
  reproductor NO se puede enganchar: en CommunityToolkit MediaElement
  10.0.0 lo gestiona en privado su vista Android
  (`MauiMediaElement.OnFullscreenButtonClick`, sin evento público), así
  que esa vía no cierra la página; la salida es el atrás del sistema.
  Sin servicio en primer plano de Android: `MauiProgram` llama a
  `UseMauiCommunityToolkitMediaElement(false)` para que el MediaElement
  no publique nunca la notificación «Ami IPTV se está ejecutando»
  (decisión de David, pauta 21: eliminada del todo, ni reproduciendo ni
  en pausa). Con `true`, el toolkit arranca un servicio en primer plano
  con sesión multimedia de ExoPlayer al crear el reproductor y la
  notificación aparece aunque no suene nada; no hay servicio propio en
  primer plano ni `MediaSession` en el código de la app.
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
  queda activo el nuevo. Los dos `MediaElement` (en línea y pantalla
  completa) se vacían por el evento del coordinador cuando el otro toma
  el relevo, así que nunca hay dos fuentes activas a la vez. Además hay
  guard de reentrada contra doble navegación: `SelectChannelAsync` en
  `ChannelsViewModel` y `PlaySelectedAsync` en `GuideViewModel` ignoran
  un segundo toque mientras se navega al reproductor (`_navigatingToPlayer`,
  se libera en `finally`); sin él, dos `GoToAsync("PlayerPage")` seguidos
  apilan dos `PlayerPage` (transient, cada una con su `MediaElement`) y
  suenan las dos a la vez.
- Antes de entregar: self-grep DN-01…DN-19, `dotnet build`,
  `dotnet format --verify-no-changes` y `dotnet test`.

## Git

- Commits como David (amian84), sin mencionar al asistente.
- Cada feature en una rama desde `main`: `feature/texto_descriptivo`.
- Se abre PR por feature; cada PR se revisa en un chat aparte con la skill
  `bundleport-code-reviewer` (partes .NET) y todos los chequeos mecánicos.

## Adaptaciones MAUI

- No hay `appsettings.json`: las opciones tienen valores por defecto
  (`PlaylistOptions.Default`) y se validan al arrancar en `MauiProgram`.
- El almacenamiento local es JSON bajo `LocalApplicationData`
  (`JsonFileStore`), no SQLite todavía.
- `usesCleartextTraffic` está activado en Android porque muchas listas IPTV
  sirven los streams por HTTP.
