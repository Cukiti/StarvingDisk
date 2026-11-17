# StarvingDisk — checklist de producción

Versión del código: **2.1.0-preview.22** (binarios **2.1.0.21**). La instalación de QA se actualizó de **2.1.0.0** a **2.1.0.4** con firma de desarrollo. Los controles para una publicación estable siguen en esta lista.

## Condiciones para declarar una versión lista

La compilación y las pruebas locales son necesarias, pero todavía no autorizan a etiquetar esta versión como estable. Los siguientes puntos tienen prioridad sobre añadir funciones:

1. Validar interrupciones y recuperación de operaciones, incluyendo resultados sin recibo completo, sin repetir movimientos o borrados de forma automática.
2. Repetir la revisión de soporte y dependencias del artefacto antes de publicar. La copia actual migra a .NET 10 LTS, SDK 10.0.403 y runtime 10.0.14, con auditoría NuGet y restauración bloqueada; el resultado debe mantenerse vigente.
3. Firmar con identidad de producción y verificar instalación, actualización desde la versión anterior y trabajador AppContainer bajo identidad MSIX real en un entorno de QA.
4. Completar los recorridos de organización/papelera/deshacer con datos de prueba desde la interfaz instalada; medir cancelación y rendimiento en equipos y unidades distintos, además de teclado, escalado y lector de pantalla.

Las referencias incrementales, formatos de vista previa adicionales y ampliaciones del catálogo pueden planificarse por separado. No sustituyen estas comprobaciones de salida. La recuperación guiada local de ajustes exige revisar y aceptar un respaldo válido, conserva el principal ilegible y bloquea la sesión hasta reiniciar; su QA instalado y de cortes reales sigue pendiente.

## Antes de publicar

- [x] Seis ubicaciones Windows en cabecera, icono/etiqueta/selección activa y resolución de Known Folders; navegación bloqueada durante trabajos y sin fallback al perfil si falta una ubicación
- [x] Comandos WPF reales comprobados con seis carpetas aisladas y capturas claro/oscuro a 1180 y 960 píxeles, sin solapamientos con las herramientas
- [x] Papelera manual desde Archivos con revisión de rutas/bytes/selección oculta, propuestas intactas y bloqueo de selección completa ante Conservar/Proteger/Revisar después/inventario/referencia externa; reutiliza diario, recibo, cancelación y Deshacer
- [x] 16 casos nuevos para papelera manual y ocho capturas en ambos temas, incluidos ancho compacto, selección bloqueada y confirmación mínima; botones sin solapamiento y explicación del vaciado desde Windows
- [x] Resultado sin falsas garantías: archivos sin propuestas siguen pendientes de revisión; inventario vacío no se presenta como limpieza, organización hecha ni espacio recuperado; aviso visible en Resumen y alcance parcial/recursivo conservado
- [x] 14 casos de presentación y ocho escenas adicionales claro/oscuro a 960 píxeles; aviso de revisión visible, sin recorte y con acceso a Archivos
- [ ] Revisar interactivamente el nuevo envío manual con teclado/lector de pantalla y en una instalación actualizada; el candidato firmado 2.1.0.1 no incluye este flujo de preview.3
- [x] Candidato de actualización MSIX 2.1.0.1 (preview.2) con los seis accesos, firma criptográfica de QA y 485 archivos conservados; 480 pruebas/13 etapas de aplicación/18 de empaquetado correctas
- [x] Actualizar de 2.1.0.0 a 2.1.0.4 con el certificado de QA autorizado. Verificar los 485 archivos, el trabajador y la activación principal con una carpeta sintética. Comprobar ajustes, historial y decisiones de 2.1.0.0 con una copia exacta del binario instalado

- [x] Fallos gestionados no controlados: inhibir nuevos movimientos/papelera/deshacer/restauración antes de diagnosticar y avisar; cierre con código de error y mensaje sin garantías falsas sobre el trabajo en curso
- [x] Diagnóstico local mínimo acotado, sin mensajes/pilas/rutas de documentos ni envíos; cierre aun si falla el registro o el aviso
- [x] Subprocesos sin ventanas para fallos de Dispatcher, hilo, ruta de arranque simulada y Windows Forms: no continuar, no ejecutar finally normal, conservar pendientes y rechazar nuevo trabajo
- [ ] QA del aviso nativo visible y de fallos fatales durante operaciones Shell/lotes reales instalados; sin certificar todos los puntos de corte ni fallos nativos que impidan ejecutar el manejador

- [x] Ajustes con reemplazo atómico, respaldo previo, lectura validada hasta 1 MiB y bloqueo entre editores; listas de reglas vacías conservadas y cambios de apariencia/reglas/sondeo/recordatorio/cierre por campos
- [x] Preferencias dañadas o principal ausente con respaldo conservados sin reparación automática; acciones bloqueadas hasta verificarlas y aviso de guardado fallido en Ajustes, sin falso éxito
- [x] Recuperación guiada local: JSON/huellas revisados, aceptación explícita, respaldo intacto, principal ilegible conservado, rechazo de cambios tardíos y sesión bloqueada para guardar o modificar archivos hasta reiniciar
- [ ] QA de recuperación instalada y ampliación de permisos/disco lleno, desconexión, editores externos y corte eléctrico real
- [x] Runtime .NET 10 LTS y parche 10.0.14 contrastados con Microsoft; SDK 10.0.403 local verificado por SHA-512, sin sustituir runtimes globales
- [x] Locks de los tres proyectos, fuente explícita de paquetes/avisos y auditoría directa/transitiva con rechazo de errores de consulta; comprobación del runtime declarado y sus componentes al publicar
- [ ] Repetir auditoría y actualizar las fijaciones cuando haya nuevas revisiones antes de la publicación definitiva; la consulta de avisos no certifica fallos desconocidos

- [x] Revisión interactiva básica autorizada con datos aislados: navegación, temas, búsqueda, duplicados, simulación, historial, referencias, vigilancia y cancelación; título restablecido y mapa reconstruido al volver de otra sección
- [x] «Qué cambió» en Resumen con referencias locales por carpeta/alcance e identidad, archivos nuevos/modificados/no observados y crecimiento lógico por carpeta; olvido explícito sin tocar originales
- [x] Análisis parciales no sustituyen referencias completas; límites de almacenamiento, conservación de JSON inválido, orden temporal y capturas en claro/oscuro con archivos reales de prueba
- [x] Navegar desde novedades al inspector y a carpetas con crecimiento usando el inventario actual; rutas ausentes sin acciones, selección de limpieza intacta y acceso visible a archivos agrupados/de cero bytes
- [x] Vista Novedades en Archivos y acceso desde Resumen, con índice completo de cambios presentes, búsqueda/filtros/ordenación combinados y selección previa conservada; estados sin comparación/sin cambios/sin coincidencias
- [x] Gestor de referencias locales por carpeta/alcance, tamaño de metadatos/respaldo, registros dañados y respaldos huérfanos; olvido selectivo con huella revisada e invalidación de novedades activas incluso al cerrar durante la operación
- [x] Regreso desde una referencia a su carpeta y alcance, sin análisis automático; comprobación de disponibilidad al elegir, inventario anterior descartado incluso para la misma carpeta y vigilancia desactivada
- [ ] Paginar catálogos excepcionales y ampliar revisión de registros fuera de límites; no borrar automáticamente archivos no reconocidos
- [x] Vigilancia opcional durante la sesión: avisos locales agrupados, sin análisis automático, invalidación por cambio de carpeta/alcance y señal explícita de fallo
- [x] Actualización manual desde el aviso, bloqueada durante otros trabajos, con revisión incompleta conservada tras parciales, cancelaciones o errores
- [x] Reactivación explícita de vigilancia interrumpida, reintento ante carpeta no disponible e intervalo sin avisos pendiente hasta un análisis completo nuevo
- [ ] Inventario incremental y estudio de primera experiencia/retorno con usuarios reales
- [x] Starving Preview de texto y PNG/JPEG con lectura diferida, límites, cancelación, caché acotada y pruebas con contenido real
- [x] Inspector y eventos del hover renderizados fuera de pantalla en claro y oscuro, con comprobación de bindings
- [x] Comparación de duplicados de solo lectura desde lista/mapa: dos copias distintas del grupo del análisis, texto/PNG reales, cancelación al cerrar y capturas en ambos temas, tamaño compacto y copia desaparecida
- [x] Reverificación explícita de la pareja elegida con hashes completos, identidad/metadatos, cancelación, límite de lectura y descarte de resultados de otra selección
- [x] Progreso de lectura por copia, bytes y validación final; actualizaciones agrupadas y ambas copias mantenidas contra escritura/borrado ordinarios durante la verificación
- [x] Comparación de la copia externa verificada con referencia temporal de identidad/metadatos, ubicación diferenciada y exclusión del inventario/selección de limpieza
- [ ] QA ampliado de teclado/lector de pantalla y referencias externas en otros equipos/sistemas de archivos
- [x] Códec en proceso independiente sin ventanas; Job Object aplicado antes del contenido, límites nativos consultados y terminación comprobada por cancelación, plazo y cierre del Job
- [x] Trabajador AppContainer sin capacidades, integridad baja y solo privilegio de recorrido, token comprobado desde el padre antes del contenido y entorno mínimo sin diagnóstico .NET
- [x] Prueba nativa con modificación, borrado y creación denegados en archivos desechables de integridad media, manteniendo intacto el padre
- [x] Publicación win-x64 con runtime externo e incluido; PNG/JPEG decodificados desde ambas distribuciones con las restricciones activas
- [x] MSIX win-x64 autocontenido sin firma, creado con validación completa de MakeAppx, desempaquetado y comparado por SHA256; trabajador comprobado desde su contenido
- [x] QA local autorizada: MSIX de desarrollo firmado e instalado, firma validada por Windows y 485 archivos instalados idénticos al paquete por SHA256; PNG/JPEG probados desde ese código con copia privada AppContainer
- [x] Comprobador instalado repetible y de solo lectura: identidad de usuario/ubicación/estado, rechazo de rutas o paquetes no registrados y hashes intactos tras el trabajador
- [x] Activar la aplicación principal bajo la identidad MSIX instalada y analizar una carpeta de QA con un archivo sintético
- [x] Arquitectura PE, versiones, Windows mínimo 22621, identidad histórica, logos y runtime comprobados; guardas contra salida existente/fuera de artifacts y casos inválidos
- [x] AppContainer: lectura privada denegada y TCP local sin conexión dentro del plazo, con control positivo conectado; código de arranque legible y recursos temporales eliminados en terminación normal
- [x] Registro de propiedad antes de crear el perfil y bloqueo entre procesos; recuperación de restos abandonados sin interferir con propietarios activos, con PID/hora de inicio y rechazo de enlaces/registros ambiguos
- [x] Prueba de terminación forzada del propietario sin finally: Job cierra trabajador, siguiente inicio retira perfil/código y una nueva miniatura funciona
- [x] Recuperación paginada con cursor persistente y bloqueo entre barridos; alcanzar restos después de más de 128 registros ambiguos y volver al principio para reintentos
- [x] Copia privada de código por proceso, verificada con SHA256 y handles que impiden escritura/borrado; acceso por SID temporal y perfiles/trabajadores nuevos por imagen, con recuperación de la copia tras cierre abrupto
- [x] Cargas nativas acotadas dentro de AppContainer: solicitud de memoria superior al límite rechazada con control pequeño positivo, CPU terminada y notificaciones del Job por PID; miniatura posterior válida
- [x] Supervisor padre de CPU desde el arranque: consulta cada 100 ms, cierre del Job por consumo observado o fallo de consulta y comprobación final; comparación nativa con/sin supervisión, sin prometer tiempo real
- [ ] Medir reacción del supervisor bajo carga y en otros equipos; conservar cuota nativa y plazo independiente de vista previa
- [ ] Medir rendimiento en otros equipos; ampliar corpus hostil, presión sostenida/concurrente de recursos e instalación/firma MSIX
- [ ] QA de cortes eléctricos y todos los puntos de creación/eliminación; no borrar perfiles antiguos sin registro verificable automáticamente
- [ ] Ampliar QA de red/capacidades y ACL de datos en otras configuraciones Windows; un timeout local no certifica por sí solo todos los casos de red
- [x] Desplegables de Resumen con cabecera completa, descripción, foco de teclado, estados explícitos, barras visibles y estado vacío; apertura/cierre renderizados en ambos temas
- [ ] QA físico del hover, teclado, lector de pantalla, escalado y texto largo; ampliar formatos solo tras definir sus límites y aislamiento

- [x] Ciclo nativo básico de envío/restauración con recibo e identidad, destino ocupado y rechazo de identidad incorrecta, usando un archivo aislado
- [x] Mediciones antes/después separadas de bytes enviados, con pruebas de cuota, cambio de volumen y fallos de medición
- [x] Actividad e historial renderizados sin ventanas con variación observada y selección pendiente
- [ ] QA de papelera deshabilitada/llena, cuotas, políticas empresariales, otros sistemas de archivos e idiomas; no habilitar más tipos de unidad sin validar
- [x] Diario por archivo con intención/resultado, recuperación revisada de resultados completos, historial atómico y prueba en procesos separados
- [x] Diagnóstico de pendientes/incidencias/restauración interrumpida sobre rutas registradas, sin completar recibos ni mover archivos; distinción de ausencia frente a acceso/bloqueo/protección e identidad no verificable
- [x] Bloqueo del registro durante la operación nativa y su confirmación; revisiones tardías invalidadas al cerrar o cambiar de selección, sin reactivar Confirmar
- [ ] Verificar copia y recuperación en unidades físicas distintas y simular desconexión durante la copia. La verificación local de fallos del diario usa dos volúmenes lógicos simulados sobre NTFS.
- [ ] Ampliar el diagnóstico de interrupciones en operaciones que carecen de una copia verificada o un recibo completo.
- [ ] Retención y paginación del diario grande; no eliminar recibos pendientes automáticamente

- [x] Pruebas de cancelación inmediata y parcial, exclusión de lotes simultáneos, errores de historial y cierre del estado ocupado
- [x] Pruebas de bloqueo de deshacer tras cambios de tamaño/fecha y validación de identidad de papelera sin coincidencias solo por nombre
- [x] Informe de última operación e incidencias renderizado con datos sintéticos en claro y oscuro
- [ ] Verificar restauración real de papelera con nombres repetidos, extensiones ocultas, otros idiomas de Windows y restauración lenta

- [x] Consulta de planes guardados y preparación de otra vista previa comprobadas con datos sintéticos
- [x] Navegación a Revisar limpieza y filtro Sin proyecto comprobados después de corregir el conversor inverso
- [ ] QA ampliado de recuperación entre sesiones con cortes reales, otras unidades y registros numerosos

- [x] Revisión visual de Proyectos y ventana de movimientos con archivos sintéticos (formulario compacto y confirmación deshabilitada hasta revisión)
- [ ] QA de Proyectos con teclado, lector de pantalla, escala de texto y destinos en otras unidades
- [ ] Validar cierres inesperados durante movimientos; la recuperación exige preparar pendientes y confirmar otra vista previa

- [ ] QA visual del filtro de prioridad y botones Conservar / Proteger / Restablecer
- [ ] Validar StarvingDisk con ajustes, historial y registros de Windows de una instalación anterior
- [x] Verificar manifiesto MSIX con esquema del SDK e identidad histórica; contenido sin firma comprobado fuera de una instalación
- [ ] Validar firma, instalación y actualización con identidad histórica antes de distribuir; comportamiento del trabajador bajo identidad MSIX real

- [ ] QA visual de los nuevos niveles y motivos, incluyendo texto largo y escalado de pantalla
- [ ] QA del flujo de papelera y restauración con archivos de prueba, volúmenes sin papelera y errores de Shell
- [ ] Validar las nuevas protecciones con carpetas redirigidas y sincronizadas
- [ ] Validar ejecución tras cerrar y abrir la app: el historial persiste, la pila de deshacer sigue siendo de sesión
- [x] Ejecutar la suite actual en Release: 544 pruebas de servicios/integración y verificador WPF; conservar evidencia por ejecución en `artifacts/tests`
- [ ] QA visual de inventario recursivo, resumen de omisiones, carpetas principales y transición Revisar carpeta
- [ ] Validar rendimiento con 50 000 archivos y unidades lentas, y cancelar/pausar durante el recorrido
- [ ] Comprobar que resultados parciales y zonas protegidas no se presentan como disco limpio ni espacio liberable
- [x] `.\scripts\dotnet.ps1 build -c Release` sin errores ni warnings (2.1.0-preview.1; comprobación local, no publicación certificada)
- [x] Branding MSIX actual: ShortName StarvingDisk, ShowNameOnTiles del esquema vigente y logo 71×71 propio; validación del SDK y de dimensiones
- [x] app.manifest y etiquetas UI (Imágenes/Música) alineadas (v2.0.43+)
- [x] Overlay de escaneo y mensajes de reglas/historial con confianza premium (v2.0.44)
- [x] Tras escanear carpeta impecable: CTA **Ver resultado** y título de ventana correctos (v2.0.17+)
- [x] Tras organizar/liberar: título de ventana no se resetea al genérico (v2.0.19+)
- [ ] QA manual final del flujo de valor (checklist abajo)
- [ ] **Escanear → Organizar carpeta → Ver resultado → Deshacer**
- [ ] **Liberar lo seguro** (preview) → papelera Windows → **Deshacer**
- [ ] **Crear carpeta** + mover selección (preview)
- [ ] **Simular** no toca archivos
- [ ] **Cancelar** a mitad de organizar/limpiar deja deshacer disponible
- [ ] Empty states: sin escaneo, historial vacío, lista filtrada, reglas sin selección, carpeta vacía
- [ ] Accesos rápidos Descargas/Documentos/Escritorio + arrastrar carpeta + Enter en ruta
- [ ] Menú contextual del Explorador
- [ ] Icono en ventana, exe y bandeja
- [ ] Tooltips oscuros legibles
- [x] Empaquetar sin firma y comprobar: `.\scripts\test-msix.ps1`
- [x] Firma e instalación de desarrollo autorizadas y registradas en este equipo; los ciclos automáticos de comprobación no importan certificados ni instalan paquetes
- [ ] `Publisher` del AppxManifest = certificado de producción
- [ ] Tile/splash con fondo `#071525` y logo de marca
- [ ] Landing/Store: privacidad 100% local · sin cuenta

## Propuesta de valor

**Organiza Documentos y Descargas en un clic.**  
Crea PDF, Word, Apps… con vista previa, papelera de Windows y deshacer. **100% local · sin cuenta.**

### Diferenciadores

1. Organización *in-place* por tipo  
2. Modo confiado + simulación + cancelación segura  
3. 100% local y privado  
4. Integración Windows (bandeja, menú, inicio)

### Atajos

| Atajo | Acción |
|--------|--------|
| Ctrl+E / F5 | Escanear |
| Ctrl+O | Organizar carpeta |
| Ctrl+Enter | Liberar lo seguro |
| Ctrl+F | Buscar en lista avanzada |
| Ctrl+A | Seleccionar visibles |
| Ctrl+Z | Deshacer |
| Ctrl+H | Historial |
| Enter (en ruta) | Escanear carpeta |
| Esc | Cancelar operación |

## Precio sugerido

- One-time **$9–15 USD** o licencia de por vida  
- Freemium: escanear gratis · organizar/limpiar en pago  

## Comandos

```powershell
.\scripts\dotnet.ps1 build StarvingDisk\StarvingDisk.csproj -c Release
.\scripts\dotnet.ps1 run --project StarvingDisk -c Release
.\scripts\test-msix.ps1
```
