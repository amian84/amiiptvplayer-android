# Registro de versiones

Un archivo por versión, con los cambios de esa versión respecto a
la anterior, en español y en lenguaje de usuario (lo que se nota
al usar la app, no detalles internos). Estilo: resumen corto y
coloquial, en primera persona, como quien cuenta los cambios que
hizo («He renovado…», «he añadido…»), con 5-7 viñetas breves como
mucho y sin enumerar cada ajuste ni detalle técnico. El marcador
`published.txt` lleva la última versión publicada (una línea,
p. ej. `1.0.1`); los archivos de versiones ya publicadas se
quedan como historial, para que el título de una release nombre
la anterior (la 1.1.0 tendrá como anterior la última 1.0.X
publicada).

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
- Los archivos y el marcador van embebidos en la app al compilar
  (sin red): la entrada «Novedades» del menú, abajo del todo,
  enseña solo los cambios de la versión en ejecución. Una release
  `X.Y.Z` muestra su archivo `X.Y.Z.md`, toda la diferencia
  respecto a la anterior (la suma de las builds de por medio, que
  fueron acumulando sus cambios en ese archivo). Un build de
  desarrollo (`1.0.0-build.{hash}`) solo lleva novedades de sus
  cambios desde la última publicada: muestra el archivo más
  reciente solo si es mayor que la de `published.txt`; una build
  posterior a una release no repite cosas de esa release y, si
  aún no lleva cambios nuevos, se enseña un texto neutro y no
  sale el puntito rojo.

## Al etiquetar una release

1. Comprobar que `changelog/<versión>.md` recoge todo lo habido
   entre la etiqueta anterior y esta: cada archivo de versión
   mayor que la anterior y menor o igual que la nueva forma parte
   de la release (normalmente será solo el de la nueva versión,
   porque los cambios se fueron apuntando ahí).
2. La página de la release en GitHub lleva, además de las notas
   generadas, una sección «Changelog» con los mismos cambios que
   Novedades pero en inglés: cada `changelog/<versión>.md` tiene
   su gemelo `changelog/<versión>.en.md` con la traducción (mismo
   estilo corto y en primera persona), que se mantiene a la par
   al añadir cada viñeta. El workflow de release lo recoge
   automáticamente de `changelog/<versión>.en.md` y lo antepone
   a las notas generadas; si falta el archivo, la release sale
   solo con las notas generadas. El gemelo en inglés no va
   embebido en la app (excluido en el csproj): Novedades sigue
   en español.
3. Tras publicar, actualizar `published.txt` con la versión
   recién publicada (en el primer commit posterior a la
   etiqueta): a partir de ahí las builds ya no repiten las
   novedades de esa release. El siguiente cambio crea el archivo
   de la siguiente versión y va acumulando ahí los cambios de
   las builds de por medio; los archivos de versiones ya
   publicadas se quedan en la carpeta como historial y siguen
   viajando en la app, pero «Novedades» solo enseña el de la
   versión en ejecución.
