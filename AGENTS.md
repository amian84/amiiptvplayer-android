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
  del menú. Sin inicio de sesión ni pestañas inferiores.
- Inicio (`HomePage`) reutiliza el `ChannelsViewModel` singleton: reproductor
  en línea (`InlineSource`, vacío con "Canal no seleccionado"), grupos en
  fila horizontal con `SelectedGroupName`, logos de canal que reproducen
  arriba (`PlayInlineCommand`) y carruseles Ahora TV / Películas / Series.
  En horizontal el reproductor va a la izquierda y el contenido a la
  derecha (`OnSizeAllocated` en `HomePage.xaml.cs`).
- EPG (XMLTV): `IEpgService` / `IXmlTvParser` / `IEpgGuideStore` en
  Application/Infrastructure; la URL se guarda en Ajustes
  (`SettingsViewModel`: guardar carga la guía, refrescar la vuelve a
  descargar). Los documentos `.xml.gz` se detectan por sus magic bytes
  (0x1F 0x8B) y se descomprimen en `XmlTvParser` antes de parsear, así
  que valen URLs `.xml` y `.xml.gz` (p. ej. open-epg.com/spain.xml.gz).
  El matching canal ↔ EPG (`ChannelsViewModel.FindProgrammes`) prueba
  primero el directo (tvg-id, nombre exacto o prefijo) y, si no casa,
  un slug que quita el prefijo de país («ES - »), el sufijo «.es», las
  tildes y todo lo no alfanumérico («ES - AMC Living» casa con
  «AMCLiving.es»). Si la lista trae `url-tvg` y no hay EPG en caché, se carga
  de ahí al cargar la lista. Sin EPG, cada canal muestra "Sin EPG —
  configúrala en Ajustes."; con EPG pero sin programa para el canal,
  "EPG no disponible para este canal.". El botón "ⓘ" de cada canal abre
  la ficha con el programa actual y ofrece reproducir.
- Cine y Series usan solo los datos del M3U (nombre y carátula si la trae):
  secciones Top 10, Recientes y hasta 3 grupos. Sin TMDB, sin matching,
  sin campo de clave TMDB.
- Favoritos tiene submenú Canales / Películas / Series
  (`FavouriteKind` en `ChannelsViewModel`).
- Guía (`GuideViewModel`): parrilla por horas (ventana -30 min / +4 h),
  grupos arriba, ficha del programa abajo y play solo si se emite ahora.
- Reproductor (`PlayerPage`): al aparecer fuerza horizontal a pantalla
  completa en Android (`MainActivity.SetPlayerFullscreen`) y lo restaura
  al salir.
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
