# AmiIptv.Core

Núcleo compartido de las apps AmiIptv: listas guardadas, guía EPG
(XMLTV) y su matching con los canales, favoritos, historial,
ajustes, exportar/importar la configuración y notificaciones
internas, sobre [AmiIptvParser](https://github.com/amian84/AmiIptvParser).

Es `net10.0` sin plataforma: no sabe de Android, MAUI ni de
ningún reproductor. `AddInfrastructure` registra lo genérico
(descarga con resiliencia, reloj del sistema); cada app aporta
sus rutas de almacenamiento y enchufa su interfaz y su
reproductor por los puertos de Application.

## Piezas

El paquete lleva tres ensamblados, en este orden de dependencia:

- `AmiIptvPlayer.Domain`: modelos y reglas puras.
- `AmiIptvPlayer.Application`: puertos y servicios de aplicación
  (EPG, configuración, notificaciones).
- `AmiIptvPlayer.Infrastructure`: implementación genérica
  (JSON en disco, descarga y parseo XMLTV, caché de listas y de
  guía, registro en DI con `AddInfrastructure`).

## Estado

Versión 0.1.0: núcleo extraído de AmiIptvPlayer Android sin
cambio de comportamiento, todavía consumido por referencia de
proyecto en local. Se publicará en NuGet desde su propio
repositorio cuando el API se estabilice; hasta entonces el API
pública está controlada con `PublicAPI.Shipped/Unshipped.txt` en
cada proyecto y cualquier cambio en ella sale en la revisión.

## Licencia

MIT, como AmiIptvParser (ver `LICENSE` del repositorio del paquete). La app Android sigue siendo GPL-3.0.
