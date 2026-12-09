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
