# StarvingDisk: auditoría y primera iteración

Este documento conserva el diagnóstico inicial. Los avances posteriores en identidad, asignación, hashing, papelera, métricas, diario persistente, recuperación revisada y Starving Preview se detallan en [EVOLUCION.md](EVOLUCION.md). La suite actual reúne 480 pruebas, dos ciclos nativos aislados, recuperación entre procesos y un trabajador AppContainer sin capacidades. Se comprueban vigilancia opcional de actividad durante la sesión, referencias persistidas de «Qué cambió» con gestor local y recuperación de carpeta/alcance sin análisis automático, navegación y filtro completo de novedades en Archivos, comparación de duplicados de solo lectura con texto/PNG reales, lectura privada denegada, red local acotada con control positivo, cargas de memoria/CPU con supervisor padre y recuperación paginada de perfiles/código compartido tras terminar al propietario, sin certificar estudios de uso humano, todos los escenarios de red, tiempos estrictos, cortes eléctricos ni instalación MSIX.

Fecha: 1 de noviembre de 2026. Alcance: inspección del código disponible, compilación, pruebas automatizadas y renderizado de controles WPF reales. No es una certificación de producción ni una implementación completa del prompt maestro.

El empaquetado MSIX también se ha validado con el SDK, desempaquetado y comparado por hash, con miniaturas ejecutadas desde el contenido extraído. Las 15 etapas de comprobación no incluyen firma, instalación, identidad de paquete en ejecución ni actualización desde una versión anterior; véase el registro de evolución.

## 1. Diagnóstico de arquitectura y tecnología

La aplicación es nativa de Windows: C#, WPF, .NET 9, MVVM con CommunityToolkit.Mvvm 8.4.2 e inyección de dependencias con Microsoft.Extensions.DependencyInjection 10.0.9. El destino de compilación es `net9.0-windows10.0.22621.0`, con Windows SDK 10.0.22621.57. Las referencias directas y transitivas se restauran y compilan en este equipo. No se realizó una auditoría de vulnerabilidades de paquetes ni una comprobación del ciclo de soporte del runtime.

`StarvingDisk.slnx` contiene la aplicación y las pruebas xUnit. `tools/StarvingDisk.UiPreview` es una herramienta separada para comprobar los controles reales con datos sintéticos, sin iniciar bandeja, sondeo ni integraciones de Windows.

La separación actual es útil:

- `Models`: inventario, decisiones, reglas, planes, historial e impacto.
- `Services`: escaneo, clasificación, duplicados, seguridad, operaciones, persistencia e integraciones con Windows.
- `ViewModels`: estado y comandos de interfaz; varios componentes ya están separados por responsabilidad.
- `Views`, `MainWindow.xaml`, `App.xaml`: ventanas, estilos y controles.
- Persistencia JSON local; no se requiere una cuenta ni un servicio remoto para las funciones revisadas.

Se conserva WPF. El proyecto ya dispone de temas, virtualización, comandos, renderizado de prueba y separación de servicios. Una migración de interfaz no resuelve las carencias prioritarias del motor y añadiría riesgo. No se incorpora ninguna dependencia de producción en esta iteración.

La copia accesible no contiene un repositorio Git reconocible: `git status` falla. Por ello no hay diff, commit ni estado previo de cambios verificable mediante Git. No se eliminaron los scripts de reparación/refactorización existentes.

## 2. Funciones y estado observado

| Función | Estado real |
| --- | --- |
| Análisis de carpeta | Implementado. Primer nivel por defecto, ejecución fuera del hilo de interfaz. |
| Inventario recursivo | Implementado con pausa, cancelación, incidencias y límites; no equivale a un análisis completo de cualquier disco. |
| Límites | 50 000 archivos, 10 000 carpetas, profundidad 64 y 2 minutos activos; hay resultados parciales explícitos. |
| Clasificación | Implementada por reglas y tipos; protecciones y decisiones personales se vuelven a aplicar. |
| Duplicados | Agrupación por tamaño y SHA-256 completo por streaming; también existe búsqueda en otras carpetas. El flujo recursivo omite esta etapa. |
| Mapa | Treemap con rutas, navegación, selección, lista alternativa y panel de metadatos/decisiones. Agrupa los niveles grandes en páginas de hasta 60 nodos. |
| Lista y búsqueda | Lista virtualizada, filtros y ordenación; muestra hasta 2000 resultados. Búsqueda por palabras, frases y exclusiones, sin distinguir acentos/mayúsculas. |
| Organización | Reglas, destinos, organización por tipo y vista previa de archivos/destinos. Hay proyectos y planes guardados para revisar pendientes. |
| Simulación | Existe impacto por movimientos y papelera, con listado de operaciones. Falta balance por volumen y medición posterior. |
| Operaciones | Lotes secuenciales, cancelación entre archivos, conflictos sin sobrescritura, revalidación de tamaño/fechas y hash cuando está disponible. |
| Protección | Rutas críticas, enlaces/reparse points, atributos sensibles, decisiones Conservar/Proteger/Revisar después y preferencias ilegibles que bloquean cambios. |
| Papelera y deshacer | Integración real con Shell de Windows; pila de deshacer de sesión y validaciones de identidad/conflicto. Su integración real sigue pendiente de QA ampliado. |
| Historial | JSON local, hasta 50 sesiones. No equivale a un diario transaccional recuperable de todas las operaciones. |
| Apariencia | Temas claro/oscuro/sistema, iconos pixel art, animaciones opcionales y respeto por reducción de movimiento. |
| Windows | Bandeja, inicio opcional, menú contextual, recordatorio/sondeo y scripts MSIX existentes; no se validó instalación/firma. |
| Starving Preview | No existe aún un motor de contenido. La vista previa de cambios existente es una confirmación de operaciones, no un visor de documentos. |
| Centro de unidades | Incorporado en esta iteración: tarjetas reales de unidades locales/extraíbles y acceso al inventario recursivo. |
| Recuperación real, migración verificada, historial de consumo | Pendientes. No se presentan como implementados. |

## 3. Problemas técnicos y riesgos

### Prioridad alta

1. **Tamaño lógico y enlaces físicos.** `FileScanService` mide `FileInfo.Length`; `DiskMapService` elimina rutas repetidas, pero no identidades físicas repetidas. No se mide asignación real ni se deduplican hard links. No debe interpretarse la suma del mapa como ocupación física o espacio recuperable.
2. **Duplicados bajo cambios concurrentes.** `DuplicateDetectionService` y `CrossFolderDuplicateService` abren con `FileShare.ReadWrite`; SHA-256 no recibe cancelación durante la lectura de un archivo. Hay excepciones silenciadas. Falta comprobar estabilidad antes/después del hash, informar omisiones, identificar hard links y evitar cualquier atribución de ahorro físico prematura.
3. **Papelera por volumen.** `WindowsRecycleBinService` usa `SHFileOperation` y `FOF_ALLOWUNDO`; que el archivo desaparezca del origen no demuestra por sí solo recuperación confirmada en una papelera. Antes de ampliar limpieza a unidades extraíbles se debe validar comportamiento por volumen y rechazar operaciones sin recuperación confirmable. El nuevo análisis de unidad sigue siendo de solo lectura y no habilita operaciones masivas.
4. **Medición de recuperación inexistente.** `ImpactPreview.BytesLiberable` es un alias de bytes enviados a papelera. Falta un modelo separado para estimación, selección, datos en papelera y variación observada de espacio libre antes/después. Deben revisarse también textos residuales como «deshacer siempre» y «Liberar lo seguro».
5. **Ventana entre validar y actuar.** Hay revalidación previa, pero `FileActionService` no mantiene una identidad/handle del archivo durante todo el flujo. Otro proceso puede sustituirlo entre comprobaciones. No es una garantía contra modificaciones concurrentes maliciosas.

### Prioridad media

6. **Capacidad y alcance.** Los límites acotan el consumo, pero todavía no permiten prometer inventarios de cientos de miles de archivos, continuidad incremental o instantáneas consistentes. El progreso es conteo de trabajo observado, no porcentaje de un total conocido.
7. **Persistencia desigual.** Los planes guardados tienen escritura temporal y reemplazo; `SettingsStore` e `HistoryStore` escriben directamente. El historial ilegible se interpreta como vacío. Falta uniformar escrituras atómicas, errores y recuperación sin perder registros anteriores.
8. **Acoplamiento de interfaz.** `MainViewModel.cs` supera 1300 líneas no vacías y combina selección, resumen, filtros, mensajes y acciones. Hay parciales y viewmodels especializados, pero aún conviene extraer coordinación de sesión y estado de almacenamiento.
9. **Duplicación.** Los dos servicios de duplicados contienen sus propias lecturas SHA-256. La consulta de capacidad del escáner y la nueva detección también deberán converger en un proveedor de mediciones para operaciones futuras. Existen numerosos scripts `fix_*.py`/`refactor*.py` sin integrar en la compilación; requieren revisión antes de archivar o eliminar.
10. **Protección frente a exploración.** La política de rutas actual también poda el inventario: omite sistema, junctions y ciertos archivos de nube. Es conservadora para modificar, pero limita explorar el disco. Separar permisos de lectura y modificación exige otra revisión de seguridad, no quitar protecciones globales.
11. **Compatibilidad.** El README anuncia Windows 10/11, pero el destino de compilación usa SDK 22621; falta verificar el mínimo real en máquinas limpias y el manifiesto del paquete antes de distribuir.

### Límites de la mejora entregada

- `DriveInfo.GetDrives()` descubre unidades con ruta de unidad; no es un enumerador completo de volúmenes montados solo en carpetas.
- Se incluyen `Fixed` y `Removable`; no se infiere si el hardware es SSD, HDD, NVMe o USB a partir de ese dato. Algunos discos USB aparecen como locales.
- Se excluyen red, ópticas y otros tipos de esta pantalla. No se afirma que sean incompatibles con Windows en general.
- La disponibilidad permite intentar un inventario, no certifica permisos de escritura, papelera ni restauración.
- Las consultas de metadatos son secuenciales en un hilo de trabajo. El servicio admite cancelación cooperativa entre unidades; la pantalla no expone cancelación de detección y no puede interrumpir una llamada nativa bloqueada.
- Las mediciones se actualizan al abrir la ventana, al pulsar Actualizar y antes de analizar desde una tarjeta. No son telemetría continua ni acreditan espacio recuperado.
- La revalidación comprueba disponibilidad por ruta; todavía no fija un identificador persistente del volumen frente a sustitución de dispositivo en la misma letra.

## 4. Arquitectura propuesta

Evolucionar los servicios existentes, manteniendo modelos independientes de WPF:

| Módulo | Evolución compatible |
| --- | --- |
| Disk Discovery | `DriveDiscoveryService` como primer adaptador; añadir identidad de volumen, capacidades y proveedor común de medición. |
| File Scanner | Separar política de lectura de política de cambios; metadatos de identidad/asignación, progreso estructurado y almacenamiento por lotes. |
| Classification | Conservar clasificación actual; separar tipo de archivo de estado de duplicado y riesgo explicado. |
| Preview Engine | Servicio nuevo de solo lectura, cancelación por selección, caché acotada y límites de tamaño/tiempo; comenzar con texto e imágenes. |
| Duplicate Engine | Unificar hashing cancelable por bloques, estabilidad de archivo y agrupación por identidad física; resultados con incidencias explícitas. |
| Recommendation Engine | Separar recomendaciones explicables de acciones ejecutables. Ninguna recomendación autoriza una operación. |
| Operation Manager | Reutilizar cola y validaciones; añadir capacidades por volumen, diario duradero y verificación de movimientos entre unidades. |
| Storage Visualization | Mantener treemap y lista virtualizada; extraer dashboard y panel inspector del coordinador principal. |
| Local Data | JSON atómico para preferencias pequeñas. Evaluar SQLite para inventarios/historial extensos solo cuando se implemente ese alcance. |

## 5. Navegación y experiencia propuesta

La primera entrega conserva las secciones y atajos para no romper flujos existentes. Resumen abre con Tus unidades y mantiene el análisis actual debajo; cada tarjeta distingue capacidad, ocupación y disponibilidad para el usuario.

Evolución posterior:

| Sección | Propósito |
| --- | --- |
| Inicio | Unidades, cobertura del último análisis y resumen de oportunidades con cifras reales. |
| Explorar | Integrar Mapa y Archivos, con mapa/lista/categorías, rutas e inspector común. |
| Liberar espacio | Recomendaciones y selección de revisión; simulación antes de ejecutar. |
| Duplicados | Grupos confirmados y comparación de copias; conservar al menos una sin preseleccionar borrado. |
| Organizar | Reglas y Proyectos existentes, destinos y comparación antes/después. |
| Actividad | Historial, estado de lotes, pendientes y restauración posible. |
| Configuración | Apariencia, protección, privacidad y límites de rendimiento. |

El inspector debe compartir selección entre mapa/lista y ofrecer teclado además de hover. El contenido se carga con demora/cancelación, nunca ejecuta código activo y explica formatos no soportados. El texto de riesgo y cobertura siempre acompaña a la cifra; no depende únicamente del color.

## 6. Plan priorizado y criterios de salida

1. **Fase 0, auditoría:** esta entrega. Revisión de código y dependencias, línea base, riesgos y validación reproducible.
2. **Fase 1, motor:** primera porción entregada (unidades y entrada a inventario). Siguiente: identidad de volumen/archivo, hard links, tamaño lógico frente a asignado, política de exploración y progreso estructurado. Salida: resultados coherentes en unidades reales, límites/omisiones claros y pruebas de desconexión/cancelación/rutas largas.
3. **Fase 2, explorador:** consolidar mapa/lista/inspector y filtros. Salida: misma selección y cifras en vistas, navegación por teclado y QA a distintos escalados, sin inventario ficticio.
4. **Fase 3, Preview:** texto e imágenes acotados primero, después PDF y multimedia con motores seguros. Salida: contenido real, archivos dañados, cancelación, límites y ausencia de ejecución de contenido.
5. **Fase 4, limpieza/duplicados:** hashing fiable, comparación, capacidades de papelera, diario y simulación por volumen. Salida: ninguna limpieza sin revisión; medición antes/después presentada como variación observada que otros procesos pueden afectar.
6. **Fase 5, organización:** estructura antes/después, aplicar parte de un plan, verificación y reversión duradera. Salida: conflictos y fallos sin pérdida/sobrescritura; copia verificada antes de retirar el origen al cruzar unidades.
7. **Fase 6, funciones avanzadas:** historial de consumo, comparación de unidades, objetivos y migración asistida. Dependen de métricas e identidad verificadas en las fases anteriores.

## 7. Primera mejora implementada y validaciones

Archivos incorporados:

- `Models/StorageVolume.cs`: instantánea de capacidad, libre total, disponible y ocupación.
- `Services/DriveDiscoveryService.cs`: adaptador real de `DriveInfo`, lectura asíncrona fuera de interfaz y errores por unidad. `IStorageDrive` permite probar fallos sin desconectar hardware.
- `ViewModels/StorageVolumeViewModel.cs` y `ScanViewModel.Drives.cs`: tarjetas, actualización, mensajes y revalidación antes de lanzar inventario recursivo de solo lectura.
- `StarvingDisk.Tests/DriveDiscoveryTests.cs`: 17 casos nuevos, incluidos límites de medición, cuotas, tipos excluidos, errores de lectura, cancelación, integración con metadatos reales y flujo con archivos aislados.

Integración en `MainWindow.xaml`, carga inicial de ventana y constructor compatible de `ScanViewModel`. La herramienta de renderizado añade `--overview`, con datos sintéticos expresamente etiquetados; la aplicación normal siempre usa el adaptador real.

Resultados:

- Línea base: **157/157 pruebas** correctas.
- Tras la implementación: **174/174 pruebas** correctas en Release, sin omitidas.
- Compilación Release: **0 errores, 0 advertencias**.
- Renderizado de Resumen en claro/oscuro con unidades disponibles y no disponible: completado y revisado visualmente. Se detectó y corrigió durante esta validación un enlace WPF bidireccional a `UsedPercentage`, propiedad de solo lectura; ahora usa `Mode=OneWay`.
- Registro de renderizado sin avisos/errores de binding.
- Ninguna prueba de esta iteración limpia documentos reales. El caso de integración consulta únicamente metadatos de unidades; los casos de inventario usan el directorio aislado de la suite.

Comandos reproducibles desde la raíz:

```powershell
dotnet build StarvingDisk.slnx -c Release --nologo
dotnet test StarvingDisk.slnx -c Release --nologo
dotnet run --project tools/StarvingDisk.UiPreview -c Release -- --render --overview
dotnet run --project StarvingDisk -c Release
```

Las capturas se guardan en `arte/previews/overview-dark.png` y `overview-light.png`. Son QA del diseño con datos sintéticos, no mediciones del equipo.

## 8. Siguiente iteración recomendada

Priorizar identidad física y fiabilidad del inventario antes de habilitar más limpieza: detectar hard links mediante identificadores de archivo/volumen, separar tamaño lógico del asignado, unificar mediciones y probar archivos Unicode/sin extensión, enlaces, modificaciones concurrentes y desconexión durante recorrido. Mantener resultados parciales explícitos.

Después, endurecer duplicados con lectura cancelable por bloques y estabilidad de metadatos, y validar papelera real por volumen con archivos desechables. El soporte de USB para analizar no debe ampliar implícitamente el permiso para eliminar.

Quedan pendientes pruebas físicas de extraer USB durante operaciones, papelera real y restauración entre sesiones, falta de espacio entre unidades, formatos dañados para el futuro Preview, lectores de pantalla, teclado, distintos escalados y pruebas de carga de cientos de miles de archivos. No se afirman verificadas por la suite actual.
