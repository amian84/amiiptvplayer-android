# AmiIptvPlayer Android

Reproductor IPTV para Android en .NET 10 con .NET MAUI. Las listas M3U/M3U8 se
analizan con [AmiIptvParser](https://github.com/amian84/AmiIptvParser) 1.0.0 y
se reproducen con ExoPlayer (Media3) a través de
`CommunityToolkit.Maui.MediaElement`.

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

Las pruebas unitarias no necesitan el emulador ni la carga de trabajo MAUI:
cubren `AmiIptvPlayer.Domain`, `AmiIptvPlayer.Application` y
`AmiIptvPlayer.Infrastructure`. Se ejecutan en proceso con
Microsoft.Testing.Platform (xUnit v3, NSubstitute, AwesomeAssertions), así
que también se pueden lanzar directamente con:

```bash
dotnet run --project tests/AmiIptvPlayer.UnitTests -c Release
```

## Estructura

```text
src/
  AmiIptvPlayer.Domain/         # Modelos, Result/Result<T>, errores, temas. Solo BCL.
  AmiIptvPlayer.Application/    # PlaylistService, ThemeService, puertos, opciones.
  AmiIptvPlayer.Infrastructure/ # Adaptador de AmiIptvParser, almacenamiento local JSON, DI.
  AmiIptvPlayer.App/            # App MAUI (solo Android en la v1): vistas y ViewModels.
tests/
  AmiIptvPlayer.UnitTests/      # xUnit v3, NSubstitute, AwesomeAssertions.
```

## Pantallas (v1)

- **Inicio:** buscador, grupos de la lista, canales con logo, grupo y distintivo
  EN VIVO, favoritos.
- **Favoritos** y **Películas:** filtros sobre la misma lista de canales.
- **Reproductor:** `MediaElement` a pantalla completa con la lista de canales.
- **Añadir lista:** URL M3U, User-Agent, timeout y actualización al iniciar;
  listas guardadas en local.
- **Perfil:** nombre, estadísticas (canales, favoritos, historial), menú.
- **Temas:** modo oscuro/claro, 6 colores de acento predefinidos
  (verde azulado, azul, morado, rojo, naranja, verde) y color personalizado
  con paleta y código hex. La elección se guarda en local y se aplica al
  instante en toda la app.

## Reglas de código

El proyecto sigue las reglas Bundleport para .NET 10: `Nullable` activado,
avisos como errores, gestión central de paquetes, namespaces de ámbito de
archivo, clases `sealed`, records para DTOs, async con `CancellationToken`,
sin `new HttpClient()` (se usa `IHttpClientFactory`), DI por constructor y
patrón `Result` para los errores esperados. Antes de entregar, se pasa el
self-grep DN-01…DN-19 (`scripts/bundleport-dotnet-self-grep.sh`, en el
repositorio de trabajo) sobre los archivos tocados.

## Pendiente (fuera de la v1)

- Cuenta Xtream (usuario, contraseña y servidor).
- EPG desde `url-tvg` de la cabecera de la lista.
- Descargas para ver sin conexión.
- El timeout por lista guardada se almacena, pero la descarga usa el timeout
  global de las opciones.
- La lista de canales en horizontal del reproductor está en vertical en esta
  versión; el panel lateral en apaisado es trabajo pendiente.
- No hay pruebas de los almacenamientos JSON locales: `JsonFileStore`
  escribe bajo `LocalApplicationData` y aún no acepta una ruta inyectable.

## Licencia

MIT — Copyright (c) 2026 David Amian Valle.
