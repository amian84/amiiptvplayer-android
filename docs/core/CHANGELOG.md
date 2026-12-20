# Changelog de AmiIptv.Core

Versionado semántico. Mientras la versión sea 0.x el API puede
moverse entre versiones menores; cada cambio de API pública queda
registrado en los `PublicAPI.Unshipped.txt` de cada proyecto y al
publicar una versión pasa a `PublicAPI.Shipped.txt`. Al subir la
versión en `src/AmiIptvPlayer.Core.props` hay que actualizar
también la versión esperada en `CorePackagingTests`.

## 0.1.0 (sin publicar)

- Primera extracción del núcleo (Domain + Application +
  Infrastructure) desde AmiIptvPlayer Android, sin cambio de
  comportamiento.
- Un solo paquete `AmiIptv.Core` con los tres ensamblados;
  la app Android lo consume por referencia de proyecto en local.
- API pública controlada con PublicApiAnalyzers en los tres
  proyectos.
