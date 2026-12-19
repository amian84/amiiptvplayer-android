# Registro de versiones

Un archivo por versión, con los cambios de esa versión respecto a
la anterior, en español y en lenguaje de usuario (lo que se nota
al usar la app, no detalles internos).

## Cómo se añade

- Cada cambio que entre en una versión añade su línea al archivo
  de la próxima versión: `changelog/<versión>.md` (por ejemplo
  `changelog/1.0.2.md`). Si el archivo de la próxima versión aún
  no existe, se crea con el título `# Novedades de la versión
  X.Y.Z` y una viñeta `- …` por cambio.
- La próxima versión es la siguiente a la última publicada: tras
  publicar la 1.0.1, los cambios nuevos van a `1.0.2.md` hasta que
  se etiquete esa release. Después, los siguientes van a
  `1.0.3.md`, y así sucesivamente.
- Los archivos van embebidos en la app al compilar (sin red): la
  entrada «Novedades» del menú, abajo del todo, enseña solo los
  cambios de la versión en ejecución. Una release `X.Y.Z` muestra
  su archivo `X.Y.Z.md`; un build de desarrollo
  (`1.0.0-build.{hash}`) muestra el archivo más reciente incluido,
  porque ya lleva los cambios de la próxima versión. Si la versión
  en ejecución no tiene archivo, se enseña un texto neutro.

## Al etiquetar una release

1. Comprobar que `changelog/<versión>.md` recoge todo lo habido
   entre la etiqueta anterior y esta: cada archivo de versión
   mayor que la anterior y menor o igual que la nueva forma parte
   de la release (normalmente será solo el de la nueva versión,
   porque los cambios se fueron apuntando ahí).
2. Usar ese contenido como notas de la release, tal cual o
   resumido.
3. Tras publicar, el siguiente cambio crea el archivo de la
   siguiente versión; los archivos de versiones ya publicadas se
   quedan en la carpeta como historial y siguen viajando en la
   app, pero «Novedades» solo enseña el de la versión en
   ejecución.
