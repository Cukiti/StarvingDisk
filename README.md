# StarvingDisk

Antes llamado **LimpiaDescargas**. Los proyectos y espacios de nombres ahora son `StarvingDisk` y `StarvingDisk.Tests`; la solución es `StarvingDisk.slnx` y el ejecutable es `StarvingDisk.exe`. La carpeta raíz de este workspace conserva su ubicación actual.

En instalaciones existentes se reutiliza `%LocalAppData%\LimpiaDescargas`; las nuevas usan `%LocalAppData%\StarvingDisk`. Se conservan los identificadores de integración y de paquete para compatibilidad. Al iniciar, se actualizan las rutas de las integraciones de Windows que ya estuvieran activadas.

Aplicación de escritorio **Windows nativa** (WPF · .NET 10) para **organizar y revisar Documentos, Descargas y Escritorio**, con vista previa antes de aplicar cambios.

La cabecera incluye los seis accesos de Windows: **Escritorio, Descargas, Documentos, Imágenes, Música y Vídeos**, con icono, nombre y resaltado de la ubicación activa. Al pulsarlos se analiza la ubicación configurada en Windows —incluidas carpetas redirigidas— respetando la opción **Subcarpetas**. Se deshabilitan durante análisis u operaciones; una ubicación no disponible conserva el inventario anterior y muestra el aviso. **Elegir otra carpeta** sigue disponible junto a las herramientas de la cabecera.

> **Organiza primero** · vista previa · papelera Windows · deshacer · 100% local · sin cuenta  
> Versión actual: **2.1.0-preview.5** (versión binaria 2.1.0.4, en desarrollo, basada en 2.0.44); ver [EVOLUCION.md](EVOLUCION.md) y los controles pendientes en `PRODUCTION.md`.

## Qué hace (promesa de producto)

1. **Organiza carpetas in-place** (PDF, Word, Apps, Imagenes…) con **Ctrl+O**
2. Escanea el primer nivel y clasifica con confianza
3. Vista previa antes de cada cambio · **nada sorprende**
4. **Revisar limpieza** y enviar archivos confirmados a la papelera de Windows (opcional)
5. **Deshacer** durante la sesión (Ctrl+Z), sujeto a que los archivos sigan disponibles
6. Protecciones (recientes, lista blanca) e inteligencia local (duplicados, OCR, apps instaladas)
7. Bandeja, menú del Explorador, historial local, reglas opcionales, MSIX

## Apariencia e interacción

### Centro de unidades

En **Resumen → Tus unidades** se muestran las unidades locales y extraíbles detectadas, con capacidad, ocupación y espacio disponible para tu usuario. **Actualizar** vuelve a consultar las mediciones. **Analizar** comprueba otra vez la disponibilidad e incluye las subcarpetas, respetando protecciones y límites. En **Archivos** puedes revisar cambios para los resultados elegibles. Las cifras de unidad no representan espacio recuperable y el análisis puede ser parcial.

Si una letra de unidad apunta a una carpeta local mediante `subst`, StarvingDisk resuelve su ruta real para analizar, medir espacio y aplicar las protecciones. Durante un movimiento o envío a la Papelera comprueba que la letra siga apuntando a la carpeta revisada. El diario de estos cambios usa la ruta física verificada.

### Qué cambió desde la última vez

En **Referencias guardadas**, selecciona una referencia y pulsa **Elegir esta carpeta y alcance** para volver a Resumen con su carpeta y modo de subcarpetas. Después pulsa **Analizar** cuando quieras actualizar. Elegirla descarta el inventario anterior y desactiva su vigilancia; no inicia tareas ni modifica la referencia. Si la carpeta ya no está disponible, se conserva la carpeta activa y puedes volver a intentarlo más tarde. Los registros sin carpeta o alcance verificables no ofrecen este acceso.

En **Resumen**, el primer análisis completo guarda una referencia local de esa carpeta y alcance. Al volver a analizarla, la tarjeta muestra archivos nuevos, cambios de tamaño/fecha/identidad observados y rutas que ya no aparecen, además de las cinco carpetas de primer nivel con mayor crecimiento de tamaño lógico. «Solo primer nivel» y «Con subcarpetas» tienen referencias independientes. La última referencia completa pasa a ser la base del próximo análisis.

**Inspeccionar** abre los archivos nuevos o modificados en el inspector del mapa de StarvingDisk, sin aplicaciones externas. Usa las vistas previas compatibles existentes y no marca archivos para limpiar. **Explorar** entra en la carpeta con crecimiento dentro del mismo inventario; la zona de archivos de raíz lleva a la raíz. Las rutas que ya no aparecen son informativas y no ofrecen inspección. Los accesos se deshabilitan durante trabajos o al cambiar el análisis, y un archivo de cero bytes queda visible en Lista aunque normalmente estuviera dentro de «Otros».

**Ver novedades en Archivos**, o la pestaña **Novedades**, muestra todos los archivos presentes que son nuevos o tienen metadatos cambiados respecto a la referencia. No se limita a las 200 muestras de Resumen: conserva el límite visual habitual de 2000 coincidencias, con sus contadores completos y ordenación previa al recorte. Puedes combinarlo con búsqueda, prioridad y proyecto. Abrir el acceso de Resumen restablece esos filtros para mostrar las novedades del análisis y conserva la selección de limpieza existente, incluidos los avisos de marcados fuera de la vista. Sin referencia comparable no se muestran archivos como si fueran novedades; las rutas ausentes siguen consultándose en Resumen. **Restablecer filtros** vuelve a Todos.

Un análisis con errores de acceso, interrupciones, límites u omisiones de protección no infiere ausencias ni sustituye la referencia completa. La única excepción es `desktop.ini`: la configuración de carpetas de Windows siempre queda fuera de la comparación, y el estado lo explica si esa es la única omisión. Esto permite comparar carpetas habituales como Descargas sin incluir su configuración de Windows. Si no puede verificarse una identidad estable de carpeta/unidad, no guarda la referencia; si esa identidad cambia, inicia otra sin inferir desapariciones. Cambiar de nombre o trasladar un archivo puede aparecer como una ruta nueva y otra que ya no aparece. No se determina por ello que se haya eliminado, ni se presenta la variación de tamaño lógico por rutas como espacio físico recuperado. Tampoco se verifica igualdad de contenido.

Solo se guardan rutas relativas, tamaños, fechas e identidades, junto a carpeta, alcance y fecha de referencia. Se almacenan junto a los ajustes en `scan-baselines`, sin contenido de archivos ni envíos. **Olvidar referencia** borra la referencia y su respaldo para la carpeta/alcance actuales, sin tocar tus archivos. Las referencias dañadas se conservan hasta una decisión explícita. Hay un máximo de 20 referencias, 50 000 rutas y 16 MiB por referencia; el almacenamiento retenido de metadatos se limita conservadoramente a 64 MiB, con un archivo temporal adicional de escritura como máximo. Se muestran hasta 200 cambios de mayor tamaño sin reducir los contadores totales.

**Gestionar referencias guardadas** abre el catálogo de carpetas y alcances, con fecha, número de archivos y tamaño de sus metadatos/respaldo. Funciona también para carpetas o unidades desconectadas: no consulta los originales. Puedes seleccionar y olvidar referencias que ya no necesites sin volver a analizarlas. Si otra instancia actualizó el registro desde que se mostró, debes actualizar antes de olvidarlo. El gestor distingue registros no verificables y respaldos huérfanos; los archivos ajenos al formato, enlaces o registros fuera de los límites seguros se conservan sin acciones. Olvidar la referencia activa invalida sus novedades sin iniciar otro análisis, incluso si cierras el gestor cuando el olvido ya está terminando.

Los informes comparan inventarios terminados. En **Resumen**, «Avisarme de actividad en esta carpeta» permite activar un vigilante local durante la sesión, con el alcance elegido (primer nivel o subcarpetas). Los avisos se agrupan en pantalla cada medio segundo y sugieren pulsar **Analizar**; no lanzan análisis ni acciones automáticamente, ni leen contenidos. Cambiar de carpeta o alcance lo desactiva; cerrar la aplicación libera el vigilante. La opción no se guarda ni activa el inicio con Windows. Se rechazan volúmenes completos, rutas protegidas, enlaces y carpetas no disponibles.

Un aviso indica actividad, sin enumerar diferencias exactas ni contar archivos afectados. No tener avisos no garantiza un inventario actualizado. Un análisis completo retira únicamente los avisos anteriores a su inicio; los recibidos durante el análisis permanecen pendientes. Un análisis parcial, cancelado o fallido no los retira. Ante errores o pérdida del búfer se informa de incertidumbre y se ofrece **Reactivar vigilancia**, bloqueado durante otros trabajos. Reactivarla no inicia un análisis: mantiene **Vigilancia reactivada · falta analizar** por el intervalo sin avisos, hasta terminar un análisis completo en esa nueva sesión. Si la carpeta no está disponible, muestra el error y permite volver a intentarlo. El índice incremental y la validación con usuarios reales siguen pendientes.

La tarjeta ofrece **Actualizar análisis** cuando hay avisos o una revisión incompleta. El acceso ejecuta el mismo análisis manual de solo lectura y se bloquea durante otro trabajo. Distingue vigilancia activa, actividad pendiente, análisis en curso, intento incompleto y vigilancia interrumpida. Si el último intento fue parcial, cancelado o fallido, mantiene el aviso y propone consultar **Cobertura y detalles**; únicamente un análisis completo puede reconocer la actividad anterior a su inicio. Desactivar la vigilancia descarta estos estados efímeros.

**Unidades** incluye los volúmenes locales que Windows monta en una carpeta sin letra de unidad. Si un análisis recursivo encuentra un volumen montado dentro de su ruta, lo indica en **Cobertura y detalles**. Para incluir sus archivos, analiza ese volumen desde su tarjeta o selecciona directamente su carpeta de montaje. Las unidades de red y ópticas están fuera de esta detección. [Diagnóstico y evolución del almacenamiento](AUDITORIA-ALMACENAMIENTO.md)

En **Aplicaciones**, busca programas de escritorio y paquetes registrados para tu usuario por nombre, editor o versión. **Actualizar** consulta qué procesos asociados son visibles en ese momento. **Uso sin verificar** indica que falta evidencia sobre su uso. Selecciona una aplicación, usa **Copiar nombre** para facilitar la búsqueda y elige **Revisar en Windows**. Comprueba la entrada en **Aplicaciones instaladas** y confirma allí cualquier desinstalación. Los paquetes también tienen acceso a sus detalles en Configuración. [Páginas de Configuración de Windows](https://learn.microsoft.com/en-us/windows/apps/develop/launch/launch-settings)

**Observar actividad en esta sesión** comprueba los procesos visibles cada minuto mientras StarvingDisk esté abierto. La última detección guardada se puede consultar tras reiniciar, durante un máximo de 180 días. Los procesos breves y los periodos con StarvingDisk cerrado quedan fuera del historial. **Detecciones más antiguas primero** deja al final las aplicaciones sin fecha. **Borrar historial de actividad** retira los registros de StarvingDisk y desactiva la observación de la sesión.

Para comprobar el diseño con datos sintéticos: `.\scripts\dotnet.ps1 run --project tools/StarvingDisk.UiPreview -c Release -- --render --overview`.

En Resumen, **Espacio por carpeta** y **Cobertura y detalles** son tarjetas desplegables con una descripción y estado **Mostrar/Ocultar**. Toda la cabecera se puede pulsar; también admite Tab y Espacio, con foco visible. La primera muestra distribución, porcentajes y acceso al análisis de cada carpeta; la segunda explica alcance, mediciones y omisiones. Si todavía no hay datos de carpetas, se indica cómo obtenerlos.

### Mapa del espacio

El mapa usa **tamaño lógico** y cuenta una sola vez las identidades conocidas, incluidos enlaces físicos. Las rutas adicionales permanecen en **Lista** con área cero; el tamaño se atribuye a la primera ruta del inventario. Las rutas sin identidad se indican y podrían repetir almacenamiento compartido. En **Resumen → Cobertura y detalles** se distingue tamaño lógico por ruta, total sin identidades repetidas y asignación informada por Windows; las mediciones incompletas se muestran como no disponibles. No son cifras de espacio recuperado. Los enlaces físicos identificados requieren revisión manual y quedan protegidos de las operaciones habituales.

La sección **Mapa** muestra bloques proporcionales al tamaño de los archivos del último análisis. Pulsa una carpeta para entrar y usa la flecha o la ruta superior para volver. **Lista** permite acceder también a archivos vacíos o demasiado pequeños para formar un bloque visible; los niveles grandes se agrupan de forma navegable.

Selecciona un archivo para ver tamaño, fecha, prioridad y acciones **Conservar**, **Proteger** y **Revisar después**. Esta última se guarda por ruta y bloquea movimientos y papelera hasta **Restablecer decisión**. Puedes encontrar esos archivos con el filtro **Revisar después** de **Archivos**.

Para explorar carpetas internas activa **Subcarpetas** y analiza de nuevo. En el inspector del mapa, **Enviar a papelera…** muestra la revisión de ese archivo y **Vista previa del cambio** revisa la propuesta existente para el archivo. **Analizar esta carpeta** acota el análisis al primer nivel. El mapa indica cobertura parcial y las cifras corresponden al alcance analizado.

Para validar la interfaz sin abrir ventanas ni usar archivos personales: `.\scripts\dotnet.ps1 run --project tools/StarvingDisk.UiPreview -c Release -- --render`. Genera vistas de los controles WPF reales en `arte/previews/`, con datos sintéticos y en ambos temas. Los avisos de enlaces de datos se guardan en `tools/preview-data/bindings.log`.

### Starving Preview

En **Mapa**, selecciona un archivo o mantén el puntero sobre su bloque para inspeccionar contenido compatible sin abrir otra aplicación. La lectura empieza al seleccionar o abrir el hover, y se cancela al cambiar de archivo, navegar o cerrar el hover. Los resultados anteriores no sustituyen al archivo actual.

Esta primera versión muestra texto plano UTF-8 y UTF-16 con BOM (`txt`, `md`, `csv`, `json`, `log`, `ini`, `xml`, `yaml`, `yml`) y miniaturas estáticas PNG/JPEG. Limita el texto a 64 KiB, 12.000 caracteres y 160 saltos de línea; las imágenes a 8 MiB, 16 millones de píxeles y 8192 píxeles por lado, con miniaturas de hasta 512 píxeles. Indica fragmentos, formatos no compatibles y archivos cambiados o bloqueados. No interpreta etiquetas, fórmulas ni scripts. La caché es temporal y se limita a seis resultados.

PDF, vídeo, Office, archivos comprimidos y otros formatos siguen pendientes. Se omiten metadatos auxiliares, orientación EXIF y perfiles de color. Las imágenes se decodifican en un proceso independiente y sin ventanas, con un máximo configurado de 384 MiB de memoria comprometida, dos segundos de CPU de usuario y un único proceso activo por trabajo. El plazo de vista previa de tres segundos incluye la espera y el arranque; cancelar o vencer el plazo termina el trabajador. La aplicación recibe solo píxeles acotados y verificados. Si no puede aplicar los límites, informa del fallo sin recurrir a la decodificación en el proceso principal.

La cuota de CPU de Windows no es un corte instantáneo: se observó una terminación después de unos 7,1 segundos de CPU con dos segundos configurados, probando el Job sin el plazo habitual de la vista previa. El padre añade una consulta de CPU de usuario cada 100 ms desde el arranque del trabajador y cierra su Job cuando observa el presupuesto agotado; si no puede consultar el contador, detiene la vista previa. Antes de aceptar el resultado vuelve a comprobar el consumo final. La prueba local con supervisión terminó la carga tras unos 2,02 segundos de CPU, frente a unos 6,83 segundos con solo la cuota nativa. No son garantías de tiempo real: se mantienen tanto la cuota de Windows como el plazo independiente de vista previa.

El trabajador nace dentro de un AppContainer de Windows sin capacidades, incluidas las de red. Se crea suspendido, se limita con el Job y se comprueba su identidad antes de ejecutarlo; antes de enviar la imagen se vuelve a verificar su estado. Conserva únicamente el privilegio de recorrido de directorios necesario para cargar el código, además de integridad baja y entorno mínimo sin diagnóstico .NET. Si falla el aislamiento, no se vuelve a decodificar fuera del contenedor.

La primera decodificación prepara una copia temporal privada del código y sus dependencias declaradas. Las siguientes reutilizan esa copia dentro del mismo proceso de la aplicación, con permiso de lectura/ejecución para cada contenedor mientras la utiliza. Cada imagen conserva un perfil y un trabajador nuevos, sin compartir su espacio temporal. La copia se compara con SHA256 y se mantienen abiertos origen y destino para impedir escritura/borrado durante su uso; actualizar esos binarios requiere cerrar la aplicación. No se copian imágenes ni archivos personales al disco. Windows puede permitir también recursos del sistema accesibles a AppContainers. En la prueba, la lectura privada es denegada y la conexión TCP local no se completa en dos segundos, mientras un control fuera del contenedor sí se conecta. Ese plazo no se presenta como un error de «acceso denegado» de red cuando Windows no lo devuelve.

El perfil se elimina al terminar o cancelar cada imagen. La copia de código tiene su propio registro y permanece hasta la salida normal del proceso; si aún está en uso o falla su retirada, queda registrada para el siguiente inicio. Antes de crear cada recurso se guarda un registro de propiedad y se mantiene un bloqueo durante su uso. Al siguiente inicio —también antes de la primera miniatura— se recuperan los restos registrados cuyo propietario terminó, comprobando PID y hora de inicio. Se conservan trabajadores activos, registros inválidos/antiguos sin propiedad verificable y árboles con enlaces. Los errores mantienen el registro para reintentar y se anotan en `recovery-last.json` del directorio temporal de StarvingDisk.

La primera copia/verificación y las llamadas nativas de perfil tienen un coste; estas últimas no son inmediatamente cancelables. La caché permite hasta dos ejecutables distintos por proceso, cada uno con 1024 archivos/512 MiB como máximo; no se reutiliza entre arranques. El barrido revisa hasta 128 directorios por ejecución y guarda un punto de continuación entre arranques, protegido por un bloqueo entre barridos. Los registros conservados no bloquean las páginas siguientes; al terminar una vuelta se vuelve al principio. Ordenar la página exige enumerar los nombres del directorio raíz, conservando en memoria solo una página y una entrada adicional. No certifica todos los momentos de un corte eléctrico. Quedan pendientes corpus hostil, medición de rendimiento en otros equipos y validación del paquete instalado. La comprobación `scripts/test-distribution.ps1` publica con runtime externo/incluido y prueba el mismo trabajador; `scripts/test-msix.ps1` lo comprueba desde el contenido desempaquetado.

### Revisar y buscar archivos

Para eliminar archivos elegidos por ti: analiza su carpeta, entra en **Archivos**, marca los archivos y pulsa **Enviar a papelera…**. La vista previa muestra todos los nombres, rutas y bytes seleccionados, incluidas las marcas ocultas por filtros. Solo **Enviar a papelera** en esa revisión aplica el envío. **Revisar propuestas** revisa las acciones sugeridas por la app, que también pueden organizar archivos.

El icono de Papelera de cada fila revisa solo ese archivo. Para revisar varios, márcalos y usa **Enviar a papelera…**. La selección completa debe admitir papelera. «Conservar», «Proteger», «Revisar después» y las referencias externas bloquean el envío. Se comprueban de nuevo las decisiones guardadas, identidad, metadatos y protecciones antes de cada cambio. Cancelar conserva la selección y las propuestas.

Si StarvingDisk verifica que las unidades de la selección carecen de Papelera utilizable, muestra las rutas y ofrece **Elegir una carpeta de recuperación…** o **Eliminar permanentemente**. El traslado requiere revisar el destino. El borrado permanente requiere aceptar que no admite Deshacer y pulsar su botón. El diario distingue esta operación del reciclaje. Revisa por separado archivos de unidades con y sin Papelera.

**Mover a…** permite elegir una carpeta existente y revisar el destino exacto de los archivos marcados. También aparece en los detalles de un archivo y en el Mapa. Puedes usarlo para conservar un archivo en otra carpeta cuando la unidad carece de Papelera utilizable. Los conflictos se informan sin sobrescribir ni asignar nombres alternativos.

Al trasladar entre unidades, StarvingDisk verifica el contenido principal y los flujos de datos adicionales, vacía la copia a disco y registra su huella antes de retirar el original. Desde **Recuperación** puedes revisar y restaurar los traslados registrados con esa comprobación. Si el origen sigue ocupado, cambió una unidad o la huella difiere, el registro queda para revisión. Un error después de copiar puede dejar las dos rutas presentes.

Los envíos usan la papelera de Windows, su recibo y el diario existentes. **Deshacer** está disponible durante la sesión mientras el archivo siga disponible y verificable. Para liberar espacio debes vaciar la papelera desde Windows; hacerlo impide deshacer esos envíos. La app no vacía la papelera automáticamente.

El resumen distingue **Archivos pendientes de revisión** de **Sin archivos en el inventario actual**, con un aviso visible y acceso a **Revisar archivos** cuando no hay propuestas de organización. La ausencia de propuestas no significa que una carpeta esté limpia; un inventario vacío después de una operación tampoco acredita organización ni espacio recuperado. Consulta **Actividad** para ver el resultado de la operación y la cobertura para conocer omisiones o límites. Los textos de métricas diferencian bytes **propuestos para papelera** de las mediciones de espacio libre.

La sección **Archivos** muestra el estado de la búsqueda de duplicados y sus incidencias desplegables. Se usa SHA-256 completo con lectura cancelable por bloques, identidad y metadatos verificados. Los candidatos bloqueados, modificados o no verificables se omiten con aviso; los límites de búsqueda externa producen un resultado parcial. Una coincidencia no preselecciona la eliminación. El inventario recursivo no ejecuta esta búsqueda: analiza una carpeta de primer nivel para utilizarla.

En los detalles de un archivo con duplicados del análisis, **Comparar duplicados** abre dos copias lado a lado. También está disponible en el inspector del mapa. Puedes elegir otras copias del grupo, consultar sus ubicaciones completas, tamaño, modificación, proyecto y decisión, y leer texto o ver PNG/JPEG con Starving Preview. La consulta es de solo lectura y no cambia la selección de limpieza. Los grupos locales muestran hasta 200 copias del inventario y excluyen enlaces físicos identificados.

Cuando la búsqueda opcional de copias externas confirma una coincidencia, también puedes comparar el archivo local con **una referencia externa verificada**. La tarjeta identifica esa ubicación como externa y de solo lectura. Su identidad, tamaño y fechas observados se conservan únicamente durante ese análisis; no se añade al inventario, contadores, mapa, referencias de cambios o selección de limpieza. No se obtiene una ruta del texto de recomendación ni se admite una ruta externa libre. «Verificar de nuevo» vuelve a comprobar ambas identidades y contenidos; si la referencia cambió o desapareció, informa de ello sin reutilizar la igualdad anterior. Referencias antiguas sin esta evidencia temporal requieren volver a analizar.

**Verificar de nuevo** vuelve a leer completas las dos copias elegidas con SHA-256, comprobación de metadatos e identidad y validación final. Distingue coincidencia, contenido distinto y archivos no verificables, y renueva las vistas previas compatibles. La comprobación admite **2 GiB entre ambas copias** y un presupuesto de lectura de **30 segundos**, con cancelación cooperativa; si se alcanza un límite no confirma la igualdad. Cambiar de pareja o cerrar cancela y descarta resultados atrasados. El resultado describe esa lectura, puede quedar obsoleto después y no cambia hashes/grupos del inventario ni decide qué eliminar. Ante cambios de metadatos, copias desaparecidas o bloqueadas, vuelve a analizar.

Durante la verificación se muestran **bytes leídos, porcentaje y copia en lectura**, seguidos de la validación final. Llegar al 100 % de lectura todavía no confirma igualdad. Las actualizaciones se agrupan cada 100 ms, además de los cambios de fase. Ambas copias permanecen abiertas con uso compartido solo de lectura hasta terminar o cancelar, impidiendo escrituras y borrados ordinarios entre ambas lecturas; al finalizar se liberan. Cancelar, cambiar de pareja o cerrar descarta los avisos de progreso atrasados.

En **Archivos**, los accesos **Todos**, **Grandes** (100 MB o más) y **Pendientes** cambian la vista sin autorizar operaciones. Combina **Grandes** o la búsqueda con los filtros de **Última modificación** y **Último acceso** de 90 o 365 días. Los detalles muestran ambas fechas. La ordenación por acceso deja al final los archivos sin fecha disponible. Windows puede demorar u omitir actualizaciones del último acceso, así que úsalo como pista para revisar. La ordenación y búsqueda abarcan todo el inventario, aunque la lista muestra un máximo de 2000 resultados. [Fechas de archivo en Windows](https://learn.microsoft.com/windows/win32/api/fileapi/nf-fileapi-getfiletime)

La búsqueda ignora mayúsculas y acentos: `calculo pdf` combina palabras, `"tesis final"` busca una frase y `tesis -copia` excluye coincidencias. Si hay archivos marcados fuera de la vista actual, aparece un aviso con **Desmarcar ocultos**; **Ninguna** desmarca todo el inventario.

Las confirmaciones incluyen una lista completa de archivos, acciones y carpetas de destino propuestas, además del resumen. El espacio posterior aparece como **No medido**. Los envíos requieren consulta de papelera, señal de reciclaje e identidad confirmada del elemento reciclado; los casos no validados se rechazan o se informan como incidencias. La papelera sigue ocupando espacio. Los conflictos de nombre se resuelven sin sobrescribir y las operaciones se vuelven a validar antes de ejecutar.

Actividad e historial distinguen tamaños lógicos seleccionados, enviados y movidos de la **variación observada** del espacio libre de cada unidad antes/después del lote. Cambiar de dispositivo, perder acceso o recibir medidas inconsistentes produce una medición no comparable, no un ahorro de cero. Otros procesos pueden modificar el espacio libre; no se atribuye la variación automáticamente a StarvingDisk ni se vacía la papelera. Estas mediciones aún no abarcan Proyectos ni Deshacer.

### Ejecución, cancelación y recuperación

Una excepción no controlada de la interfaz, Windows Forms o un hilo gestionado detiene los nuevos cambios de archivos y muestra un aviso de cierre. Al aceptar el aviso, la sesión termina con código de error; no ofrece seguir trabajando con ese estado ni asegura el resultado del trabajo que estaba en curso. Al reiniciar, revisa **Historial → Recuperación**. Las operaciones no se repiten automáticamente y los casos sin recibo completo siguen necesitando revisión manual. Los errores esperados y las cancelaciones se gestionan en sus propios flujos.

Cuando es posible, se guarda un diagnóstico mínimo en `diagnostics`, junto a `settings.json`: fecha UTC, identificador, origen/categoría del fallo, código numérico y versiones de aplicación/runtime. El JSON no contiene mensajes o pilas de excepción, rutas de documentos, argumentos ni contenido de archivos, y no se envía a ningún servicio. Se conservan hasta diez informes de como máximo 4 KiB; las entradas desconocidas consumen el mismo presupuesto y no se borran. Si falta espacio en ese presupuesto o no se puede escribir, el aviso lo indica y la sesión se cierra igualmente. Un fallo fatal no guarda los formularios pendientes ni garantiza ejecutar la limpieza normal de cierre; el diario y la recuperación de recursos conservan sus propias comprobaciones.

Los movimientos y envíos guardan intención y resultado en un diario local. En **Historial → Recuperación** puedes consultar operaciones de otras sesiones, **Revisar registro** y **Confirmar restauración**. La confirmación revalida el archivo y exige el destino original libre; este flujo no sobrescribe ni restaura entre unidades. Los registros incompletos o no verificables se conservan para revisión manual y nunca se reanudan al iniciar. La pila de **Ctrl+Z** sigue siendo de sesión.

Para un resultado sin confirmar, una operación con incidencias o una restauración interrumpida, **Revisar registro** ofrece un diagnóstico de las ubicaciones registradas. Distingue archivo compatible por identidad/tamaño/fecha, cambiado, ausente, no verificable y no disponible por acceso, bloqueo o protección. «Compatible» no verifica el contenido ni confirma el resultado de la operación. El diagnóstico indica cuándo se observó, conserva el registro y no habilita **Confirmar restauración**. No inspecciona la Papelera ni intenta localizar archivos por nombre; si falta el recibo, esa comprobación sigue siendo manual. Cerrar la ventana o cambiar de selección invalida cualquier revisión pendiente.

El diario `operation-journal` se guarda junto a `settings.json`, con rutas y metadatos, sin contenidos de documentos. Vaciar el historial de resúmenes no elimina esos recibos. Historial y diario usan reemplazo desde temporal, vaciado a disco y copia previa; un historial ilegible se conserva y bloquea guardados que lo pudieran sustituir por datos vacíos. La consulta del diario tiene límites y avisa cuando es parcial.

Los lotes se ejecutan de uno en uno y usan una copia de las acciones confirmadas. **Cancelar** detiene los archivos pendientes después de terminar el actual; conserva los cambios ya completados y su pila de deshacer durante la sesión. Un fallo al guardar el historial se comunica sin ocultar los cambios que sí ocurrieron.

**Actividad** muestra completados, errores, pendientes y las incidencias de cada archivo. **Deshacer** queda bloqueado durante otros trabajos, comprueba tamaño y fecha del archivo movido y actualiza el análisis tras una restauración correcta. Si el archivo se modificó, se mantiene la entrada de deshacer para revisión y no se mueve automáticamente.

Los nuevos envíos guardan un recibo con la ruta concreta en papelera y su identidad. La restauración verifica ese elemento, su ubicación original y sus metadatos, rechaza destinos ocupados y comprueba el resultado. Se usan los verbos disponibles del elemento mediante [FolderItem.Verbs](https://learn.microsoft.com/en-us/windows/win32/shell/folderitem-verbs) y [FolderItemVerb.DoIt](https://learn.microsoft.com/en-us/windows/win32/shell/folderitemverb-doit). El ciclo básico real está probado con un archivo aislado en esta máquina; otras políticas, idiomas y unidades requieren QA antes de publicar.

### Temas

En **Ajustes → Apariencia** puedes elegir **Claro**, **Oscuro** o **Sistema** (predeterminado). Sistema sigue el tema de aplicaciones de Windows y actualiza las ventanas abiertas. La elección se guarda automáticamente.

La navegación usa iconos pixel art originales de Aseprite. Los archivos muestran acciones rápidas de conservar y proteger; el botón de información despliega rutas, motivos y otras acciones. Los mensajes completos quedan disponibles en **Actividad**. Las transiciones breves se pueden desactivar y respetan la preferencia de animaciones de Windows. Los originales editables están documentados en [arte/README.md](arte/README.md).

## Requisitos de ejecución

- Windows con build 22621 o posterior (Windows 11 22H2 o posterior): mínimo declarado por el proyecto y el MSIX actual. No se acredita compatibilidad con builds anteriores.
- Para compilar: SDK **10.0.403**, fijado en `global.json`. Las salidas framework-dependent requieren **.NET 10 Desktop Runtime 10.0.14 o un parche posterior compatible**; las autocontenidas incluyen 10.0.14.

Preparación local reproducible (Windows x64, sin instalador ni cambios persistentes de PATH):

```powershell
.\scripts\bootstrap-dotnet.ps1
.\scripts\dotnet.ps1 build StarvingDisk.slnx -c Release
.\scripts\test-dependencies.ps1
```

El SDK oficial se descarga en `.tools` y se verifica por SHA-512 antes de extraerlo. `scripts/dotnet.ps1` utiliza esa copia y restaura las variables de entorno al terminar. Se concede lectura/ejecución a AppContainer únicamente sobre el host/runtime público de esa copia para poder probar el trabajador aislado; no se cambian permisos de documentos ni del perfil. La primera preparación necesita red y unos 300 MiB de descarga, más el espacio del SDK extraído. Si ya existe una copia global exacta, los scripts también pueden utilizarla. El SDK local no configura Visual Studio: para compilar desde el IDE se necesita una versión compatible con el SDK fijado; el flujo CLI funciona con la copia local.

Los tres proyectos conservan `packages.lock.json`, utilizan NuGet.org como fuente explícita y auditan dependencias directas y transitivas. La comprobación de dependencias restaura en modo bloqueado y rechaza avisos conocidos o consultas incompletas. Las publicaciones comprueban TFM, parche declarado y versiones de los componentes incluidos. Esto no certifica ausencia de vulnerabilidades desconocidas; las versiones fijadas deben revisarse antes de cada publicación. La elección de .NET 10 LTS y el parche actual se contrastó con la [política oficial de soporte](https://dotnet.microsoft.com/en-us/platform/support/policy) y los [metadatos oficiales de .NET 10](https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json) el 2 de noviembre de 2026.

## Ejecutar

```powershell
cd C:\Users\ander\source\repos\LimpiaDescargas
.\scripts\dotnet.ps1 run --project StarvingDisk
```

O abrir `StarvingDisk.slnx` en Visual Studio.

## Uso rápido

1. Elige **Documentos** o **Descargas** (atajos, Examinar o arrastrar)
2. **Escanear** (`Ctrl+E` / `F5` / Enter en la ruta)
3. **Organizar carpeta** (`Ctrl+O`) → PDF, Word, Apps… · con vista previa
4. **Ver resultado** en el Explorador · **Deshacer** (`Ctrl+Z`) si hace falta
5. Opcional: **Revisar limpieza** (`Ctrl+Enter`) o **Simular** (sin tocar nada)

### Protecciones

- **Días recientes** (3 por defecto): excluye esos archivos de las sugerencias y acciones colectivas. Puedes elegir uno desde su botón de Papelera o **Mover a…** y confirmar la vista previa. La lista blanca y las decisiones de protección se comprueban también al ejecutar.
- **Lista blanca** (glob): `*.pem`, `*wallet*`, etc.
- Guardar en el panel derecho del resumen y volver a escanear

### Inteligencia (Fase 2)

| Función | Qué hace |
|---------|----------|
| Software instalado | Busca nombres parecidos en el registro Uninstall; propone revisar, sin preseleccionar eliminaciones |
| Cross-folder | Hash en Documentos/Imágenes/Vídeos/Música/Escritorio/OneDrive |
| OCR local | Windows OCR offline en hasta 25 imágenes (factura, IBAN, Amazon…) |
| Plantillas | En **Reglas**: Mínimo, Freelance, Estudiante, Gamer, Completo |

Se pueden desactivar en el panel de protecciones del resumen.

### Sistema (Fase 3)

| Función | Cómo usarla |
|---------|-------------|
| Sondeo background | Usa las mismas protecciones y reglas; muestra el tamaño de candidatos para revisar |
| Menú Explorador | Check «Menú del Explorador» o scripts en `/scripts` |
| Arranque CLI | Ver abajo |
| MSIX | `packaging/pack-msix.ps1` |

#### Línea de comandos

```powershell
# Abrir y escanear una carpeta (también lo usa el menú contextual)
StarvingDisk.exe --scan "C:\Users\...\Downloads"

# Iniciar minimizado a bandeja
StarvingDisk.exe --minimized

# Registrar / quitar menú contextual (usuario actual, sin admin)
StarvingDisk.exe --register-context-menu
StarvingDisk.exe --unregister-context-menu --quiet
```

Scripts:

```powershell
.\scripts\register-context-menu.ps1
.\scripts\unregister-context-menu.ps1
```

#### Icono e inicio con Windows

- Icono: `StarvingDisk/Assets/app.ico` (regenerar con `.\scripts\generate-icon.ps1`)
- En la app: check **Iniciar con Windows** (HKCU Run → `--minimized`)

#### Empaquetar y firmar MSIX (dev)

```powershell
# Empaquetar sin firma, con runtime incluido por defecto
.\packaging\pack-msix.ps1

# Verificar paquete y contenido fuera de pantalla, sin instalar ni firmar
.\scripts\test-msix.ps1

# Firma de desarrollo explícita (puede modificar el almacén de certificados)
.\packaging\pack-msix.ps1 -SignDev

# Preparar solo archivos, sin crear un MSIX
.\packaging\pack-msix.ps1 -SkipMakeAppx
```

Cada ejecución conserva una carpeta nueva bajo `artifacts/packages`: publicación, layout, MSIX sin firma, log del SDK y `package-info.json` con SHA256 y estado de prueba. No borra salidas anteriores ni escribe una marca global de «listo para producción». Una ruta `-OutputDirectory` debe ser nueva y estar dentro de `artifacts`. Si falta MakeAppx, falla salvo que se solicite explícitamente solo el layout. `-SelfContained:$false` crea una salida que requiere el runtime externo.

Requisitos: .NET 10 SDK y Windows SDK (`MakeAppx`; `signtool` solo para firma). El manifiesto conserva nombre, Application Id y Publisher históricos: `LimpiaDescargas.Desktop`, `LimpiaDescargas` y `CN=LimpiaDescargas-Dev`. La arquitectura y versión se comprueban contra los binarios; Windows mínimo deriva del TFM del proyecto. Se mantiene `runFullTrust`, requerido por las operaciones de la aplicación de escritorio; esto no añade aislamiento de lectura/red al trabajador.

El flujo opcional `-SignDev` crea/usa un certificado de desarrollo y puede incorporarlo al almacén de confianza del usuario. No se ejecuta en las pruebas ni certifica instalación correcta. Para producción siguen pendientes firma de confianza, compatibilidad de identidad de actualización, instalación y QA del paquete instalado. Un cambio de Publisher exige revisar también los controles de identidad del empaquetador.

**Auto-update:** con MSIX firmado y alojado (Store / web), Windows puede actualizar el paquete.

El paquete de QA **2.1.0.4 / 2.1.0-preview.5** se firmó con un certificado de desarrollo autorizado en este equipo y se instaló sobre **2.1.0.0**. El recibo está en `artifacts/local-installer/20261113-150548-0968857e/installation-info.json`.

#### Probar la organización con IA local

Analiza una carpeta, marca hasta 12 archivos elegibles en **Archivos** y abre **Organizar con IA local…**. Pulsa **Generar propuesta** para ver el origen, destino y motivo de cada sugerencia. Marca los movimientos que te interesen y pulsa **Revisar movimientos**. La siguiente vista muestra las rutas exactas y pide confirmación antes de crear carpetas o mover archivos. Los movimientos confirmados se pueden deshacer desde la sesión o revisar en el diario.

Abre **Iniciar llama-server desde StarvingDisk**, elige un `llama-server.exe` de confianza y un modelo GGUF instruct local. Cuando el modelo esté listo, pulsa **Generar propuesta**. El servidor que inicia StarvingDisk se cierra al detenerlo o salir de la ventana. El motor y el modelo se obtienen por separado. [Versiones de llama.cpp](https://github.com/ggml-org/llama.cpp/releases) · [Modelo Qwen usado en QA](https://huggingface.co/Qwen/Qwen2.5-0.5B-Instruct-GGUF)

Si ya tienes un servidor local, también puedes iniciarlo por separado e indicar su puerto en StarvingDisk.

```powershell
.\llama-server.exe --host 127.0.0.1 --port 9931 -m .\qwen2.5-0.5b-instruct-q4_k_m.gguf -c 4096 --log-disable
```

StarvingDisk envía el identificador, nombre y categoría de cada archivo de la lista al servidor de bucle local. Las rutas absolutas y los contenidos de los archivos permanecen en la app. La consulta requiere una acción explícita.

#### Comprobar una instalación de QA existente

```powershell
.\scripts\test-installed-package.ps1 -InstallationInfo ".\artifacts\local-installer\20261102-131108-87d548a5\installation-info.json"
```

Usa el recibo de la instalación de QA ya autorizada. El comprobador verifica su identidad y estado para el usuario actual, la firma del MSIX, los hashes de los archivos instalados y PNG/JPEG reales usando el código de WindowsApps. El trabajador sigue ejecutándose desde su copia privada AppContainer, con los límites existentes. El script no importa certificados, instala/actualiza paquetes, modifica WindowsApps ni abre la interfaz. Conserva evidencia en `artifacts/tests/installed-*`. No equivale a probar la activación de la ventana principal bajo identidad MSIX o los flujos interactivos de la instalación; tampoco incorpora a esa copia los cambios posteriores del código fuente.

## Recuperar ajustes ilegibles

Si Ajustes muestra un problema de lectura o guardado, **Revisar respaldo** permite comprobar el archivo `settings.json.bak`: ruta, huella SHA-256, resumen de protecciones/integraciones y JSON completo de solo lectura. Revisar o descartar no sustituye el principal ni el respaldo.

Después de revisar, marca la aceptación y pulsa **Restaurar respaldo revisado**. La app comprueba de nuevo las huellas de ambos archivos bajo el mismo bloqueo usado para guardar ajustes. Solo recupera un principal ausente o ilegible; rechaza un principal legible, archivos cambiados, respaldos inválidos/incompletos, enlaces y entradas mayores de 1 MiB. Los casos no admitidos se conservan para revisión manual.

La recuperación copia los bytes exactos del respaldo y conserva el principal ilegible como `settings.json.unreadable-<id>.json`, sin rotarlo sobre `.bak`. Un principal ausente no genera archivo de conservación. Pulsa **Cerrar StarvingDisk** y vuelve a abrirlo: la sesión actual queda bloqueada para guardar ajustes o modificar archivos, incluidos Deshacer y las restauraciones. Si falla un intento de sustitución, también pide reiniciar por precaución. La recuperación no aplica automáticamente las opciones ni modifica las integraciones de Windows en esa sesión.

El bloqueo coordina los escritores de StarvingDisk; no constituye una comparación y sustitución atómica frente a editores ajenos que ignoren ese bloqueo. Quedan pendientes QA instalado, permisos/disco lleno y cortes eléctricos reales. El diario de operaciones y el historial no se restauran mediante este respaldo.

## Reglas personalizadas

Botón **Reglas** en la ventana principal. Se guardan en:

`%LocalAppData%\StarvingDisk\settings.json` (o la carpeta histórica `LimpiaDescargas` si ya existía).

Ejemplos de patrón (glob):

| Patrón | Extensión | Acción |
|--------|-----------|--------|
| `*factura*` | `.pdf` | → `{Documents}\Facturas` |
| `*setup*` | `.exe` | Papelera si edad ≥ 30 días |
| `Screenshot*` | | → Imágenes |

Tokens de ruta: `{Documents}`, `{Pictures}`, `{Videos}`, `{Music}`, `{Downloads}`, `{UserProfile}`, `{Desktop}`.

## Bandeja del sistema

- **Cerrar a bandeja**: al cerrar o minimizar, la app queda en la bandeja (clic derecho → Salir para cerrar del todo).
- **Aviso semanal**: si Descargas tiene muchos archivos, un globo te lo recuerda cada 7 días.
- Menú bandeja: Mostrar · Escanear ahora · Reglas · Salir.

## Notas de seguridad

- En la lista puedes filtrar por nivel y combinarlo con búsqueda y categoría. **Conservar** bloquea enviar a la papelera; **Proteger** bloquea también mover; **Restablecer** elimina únicamente tu decisión para esa ruta.
- Las decisiones se guardan localmente en `file-preferences.json`, separado de los ajustes. Si el registro no se puede leer, las acciones se bloquean. Se pueden guardar decisiones desde el inventario sin modificar los archivos analizados.
- Las decisiones corresponden a rutas, no al reconocimiento permanente de un archivo. Al organizar un archivo marcado Conservar desde la app, la decisión se copia al destino y se mantiene en la ruta anterior. Movimientos realizados fuera de la aplicación requieren revisar la nueva ubicación.

- Windows, Program Files, ProgramData, AppData, carpetas de arranque, datos internos de la app, enlaces y archivos con atributo System quedan bloqueados por la política de rutas.
- Las protecciones se consultan durante el análisis y al ejecutar movimientos o envíos a la papelera, también al llamar directamente al servicio de acciones.
- Cambios de tamaño, fechas o hash disponible desde el escaneo obligan a analizar de nuevo. Esto no constituye una garantía frente a modificaciones concurrentes de otros procesos.
- `.bak`, `.old`, `.log` y ejecutables sin indicios de instalador requieren revisión. Temporales, instaladores y duplicados no se preseleccionan para eliminación, incluso con reglas antiguas marcadas como seguras.
- La lista muestra prioridades **0, 25, 50 y 75**, independientes de la categoría y de la acción. Son orientativas, no probabilidades. El nivel **100** está reservado; todavía no existe un flujo de confirmación que lo asigne.
- Organizar dentro del mismo disco no libera espacio; la papelera sigue ocupándolo hasta vaciarse.
- Los envíos usan **IFileOperation** con solicitud explícita de reciclaje y comprobaciones previas/posteriores. Solo se intentan en unidades `Fixed` consultables; no se ofrece un fallback a eliminación permanente.
- **Deshacer** intenta restaurar desde la papelera de Windows (Shell.Application).
- Si vaciaste la papelera o restauraste a mano, el deshacer de ese archivo fallará.
- Los instaladores recientes y los “Revisar” no se preseleccionan.
- No se usa borrado permanente (`Shift+Supr`) en el MVP.

## Estructura

```
StarvingDisk/
  Models/         # FileItem, categorías, acciones
  Services/       # Escaneo, clasificación, duplicados, mover/deshacer
  ViewModels/     # MVVM (CommunityToolkit.Mvvm)
  Converters/     # Conversores WPF
  MainWindow.xaml # UI
```

## Validación

Para ejecutar pruebas y verificar la interfaz sin mostrar ventanas ni controlar el escritorio: `.\scripts\test-app.ps1`. Guarda informes y renderizados en `artifacts/tests`. Consulta [PRUEBAS.md](PRUEBAS.md) para alcance y limitaciones.

```powershell
.\scripts\dotnet.ps1 test StarvingDisk.slnx
.\scripts\dotnet.ps1 build StarvingDisk/StarvingDisk.csproj -c Release
```

Las pruebas crean archivos aislados en `%UserProfile%\StarvingDisk-TestData\<id>` y eliminan únicamente su propia carpeta al terminar. Una prueba envía y restaura un archivo desechable propio en la papelera real; no vacía la papelera ni realiza una limpieza de datos personales. Consulta [PRUEBAS.md](PRUEBAS.md).

## Conservación de ajustes

Los ajustes se guardan mediante reemplazo atómico y conservan la versión anterior en `settings.json.bak`. Cambiar apariencia, reglas o registrar sondeos/recordatorios actualiza solo sus campos para conservar los cambios de otras pantallas. Una lista de reglas vacía permanece vacía; las reglas iniciales solo se cargan para una configuración nueva.

Si los ajustes están dañados, no se sustituyen por valores predeterminados ni se restaura el respaldo automáticamente. La aplicación permite consultar con valores de reserva, pero bloquea las operaciones sobre archivos hasta verificar las protecciones. **Ajustes** muestra el problema y la ubicación del archivo; un guardado fallido conserva las versiones existentes y no informa de éxito. También se bloquea un reinicio silencioso si falta el archivo principal y sigue existiendo un respaldo. El límite de lectura y de versiones aceptadas es 1 MiB. El respaldo local no sustituye una copia de seguridad independiente ni acredita recuperación ante todo corte eléctrico.

## Inventario con subcarpetas

- Marca **Subcarpetas** y pulsa **Analizar**, o usa **Analizar disco de Windows** para seleccionar la unidad donde está Windows (normalmente C:).
- El resumen distingue espacio ocupado/disponible del volumen y tamaño de archivos analizados. Las zonas protegidas se omiten: su tamaño no se estima ni se presenta como basura.
- El inventario muestra hasta 12 carpetas principales por tamaño encontrado y un detalle de rutas omitidas o inaccesibles. Cada ruta omitida puede representar una carpeta completa; el contador no equivale al número de archivos dentro de ella.
- El recorrido admite **Pausar / Continuar** y **Cancelar**. Se limita a 50 000 archivos, 10 000 carpetas, 64 niveles y 2 minutos de recorrido activo. Si alcanza un límite muestra cobertura parcial. Cancelar descarta el análisis en curso.
- El análisis profundo consulta metadatos y clasificación por reglas; no ejecuta hash de contenido, OCR ni comparaciones externas. No permite organizar ni limpiar sus resultados directamente.
- **Revisar carpeta** realiza un nuevo análisis de primer nivel para organizar una ubicación concreta con vista previa. Los enlaces y las carpetas protegidas permanecen bloqueados.
- La lista presenta hasta 2000 coincidencias por filtro; la búsqueda por nombre, ruta, extensión o motivo recorre todos los archivos analizados.

El inventario incremental persistente y el asistente conversacional local siguen pendientes; ver [EVOLUCION.md](EVOLUCION.md).

## Proyectos: Universidad, YouTube, Familia y Personal

1. Abre **Proyectos** y despliega **Crear proyecto**. Escribe un nombre y elige categoría; opcionalmente selecciona un destino local. Crear el proyecto guarda su definición, sin crear el destino ni mover archivos.
2. Analiza una carpeta o unidad. En la lista usa **Asignar proyecto**, o marca archivos y pulsa **Asignar los marcados** en Proyectos. **Quitar etiqueta** conserva el archivo en su ubicación.
3. Los archivos etiquetados quedan fuera de la organización automática genérica. Puedes encontrarlos buscando el nombre del proyecto. La pantalla muestra hasta 500 miembros encontrados en el análisis actual, no todos los archivos guardados en el catálogo.
4. Para mover, marca los miembros del proyecto en los resultados y pulsa **Vista previa de movimientos**. Comprueba cada origen y destino y marca la confirmación antes de aplicar.
5. Los nombres se conservan. Los conflictos, archivos protegidos y extensiones conocidas de proyectos o datos vinculados se omiten. Se revalidan todos los movimientos antes de comenzar y cada archivo al ejecutarse. Cancelar puede dejar un lote parcial, con deshacer disponible durante la sesión.

Las referencias externas entre archivos todavía no se detectan de forma general. El listado de extensiones omitidas es conservador, pero no prueba que un PDF, vídeo u otro archivo sea independiente de un proyecto existente. Puedes conservar únicamente las etiquetas.

`projects.json` guarda proyectos y asignaciones por ruta. Los movimientos propios y el deshacer copian las etiquetas a la nueva ubicación y conservan la asignación anterior. `project-plans/<id>.json` registra la vista previa y el estado de ejecución, incluidos cambios parciales. En **Proyectos → Planes guardados** puedes consultar los registros y preparar una nueva vista previa de los pendientes. Los planes ya procesados no se ejecutan otra vez directamente. La pila de deshacer no se conserva al cerrar la aplicación.

### Consultar planes y preparar pendientes

- En **Proyectos**, selecciona un proyecto y despliega **Planes guardados**. **Actualizar registros** relee el almacenamiento local. Se muestran hasta 50 planes de un máximo de 200 archivos explorados, y se indican límites o registros inválidos.
- **Ver registro** abre una consulta sin botón para mover. Sus rutas y contadores reflejan lo guardado, no garantizan el estado actual de los archivos. Los estados incluyen pendiente, parcial, completado, cancelado, fallido y en ejecución o interrumpido.
- **Preparar pendientes** comprueba los archivos en segundo plano y crea otro plan enlazado al anterior. Esa revisión se puede cancelar. Siempre necesita otra vista previa y otra confirmación; no continúa automáticamente al abrir la aplicación.
- Los archivos ya registrados como movidos no se repiten. Si un origen falta y su destino existe, la app no infiere que terminó correctamente: lo omite y solicita revisión manual. Los archivos modificados, protegidos o sin pertenencia vigente también se omiten y requieren revisar o analizar de nuevo.
- Los registros completados no se reabren como acciones, incluso si luego se usó Deshacer. Si quieres otra organización, realiza un análisis nuevo. La continuación solo considera los movimientos pendientes registrados, no los archivos omitidos del plan original.
- Se valida el formato de cada registro, sus rutas y sus instantáneas; los registros inválidos se conservan y se muestra la incidencia. Un bloqueo exclusivo evita ejecutar o reconstruir el mismo plan simultáneamente desde dos operaciones.

En **Revisar limpieza**, el filtro de proyecto permite elegir un proyecto concreto o **Sin proyecto**, combinado con prioridad, categoría y búsqueda. Se corrigió también el enlace de datos de los botones del menú para evitar excepciones al cambiar de sección.

### Preview de interfaz para desarrollo

```powershell
.\scripts\dotnet.ps1 run --project tools/StarvingDisk.UiPreview/StarvingDisk.UiPreview.csproj
```

Carga la ventana real con archivos sintéticos bajo `tools/preview-data`, ajustes aislados y sin iniciar bandeja, sondeos o integraciones de Windows. Al cerrar elimina únicamente su propia carpeta de prueba. Incluye un proyecto y un plan sintéticos para revisar Proyectos, planes guardados, filtros y vistas previas sin usar documentos personales.
