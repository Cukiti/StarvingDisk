# Iconos de StarvingDisk

22 iconos originales dibujados y exportados con Aseprite. Los archivos editables están en `aseprite/`; los PNG que usa WPF están en `../StarvingDisk/Assets/Icons/`.

`aseprite/icon-library.aseprite` reúne los 21 iconos iniciales en una hoja. `starvingdisk-icons.png` es su vista previa ampliada. El nuevo mapa usa `aseprite/map.aseprite`.

- Lienzo: 32 × 32 píxeles, fondo transparente.
- Paleta compartida de 14 colores: contorno azul tinta, sombras frías y luces claras; acentos cian, violeta, verde y dorado.
- Mostrar a 32 o 64 unidades con `BitmapScalingMode=NearestNeighbor`. Los controles vuelven a escala exacta al terminar las transiciones.
- Editar el `.aseprite` y exportar el PNG con el mismo nombre. La compilación lo incluye como recurso; no necesita Aseprite instalado para ejecutar la aplicación.
- `pixel-icons.json` conserva la cuadrícula inicial de los 18 iconos principales. Los `.aseprite` son los originales finales, incluidos imágenes, vídeo y comprimidos.
- `StarvingDisk/Assets/app.ico` contiene versiones de 16, 32 y 64 píxeles del icono de disco, con escalado por vecino más cercano.

El aspecto claro y oscuro comparten los mismos iconos. Los colores de controles, texto y superficies se resuelven mediante recursos dinámicos de WPF.
