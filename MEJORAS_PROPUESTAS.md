# Análisis y mejoras propuestas

Este documento recoge una revisión del proyecto SocketCommand, una biblioteca .NET para comunicación de comandos sobre TCP, con discovery UDP opcional, serialización, compresión y cifrado.

## Resumen

La prioridad recomendada es reforzar primero el protocolo de transporte y la seguridad. Después conviene corregir los problemas de concurrencia y ciclo de vida, y ampliar las pruebas de integración antes de añadir más funcionalidades.

## Prioridad alta: fiabilidad del protocolo

### 1. Añadir encuadre explícito de mensajes TCP

TCP proporciona un flujo de bytes, no mensajes. `SocketManager.ReceiveAsync` acumula lecturas mientras el búfer se llena y toma el resultado como si fuese un mensaje completo. Un mensaje puede llegar fragmentado o varias escrituras pueden recibirse juntas, por lo que actualmente existe riesgo de truncamiento o mezcla.

**Propuesta:** definir tramas con longitud explícita y leer exactamente encabezado y cuerpo. Establecer un tamaño máximo configurable y rechazar tramas que lo superen.

### 2. Validar encabezados y datos antes de procesarlos

`ParseHeader` presupone un mínimo de 33 bytes y no valida longitud, tipo de comando ni formato. El identificador de conexión que extrae no se utiliza para validar o correlacionar el mensaje.

**Propuesta:** validar versión de protocolo, tipo, longitud, nombre de comando e identificadores. Tratar paquetes incompletos o inválidos como errores de protocolo y cerrar la conexión cuando corresponda.

### 3. Correlacionar solicitudes y respuestas por identificador

Las respuestas se buscan por nombre de comando en una lista compartida y se sincronizan con `ManualResetEventSlim`. Llamadas simultáneas al mismo comando pueden consumir la respuesta equivocada; las listas tampoco están protegidas para acceso concurrente.

**Propuesta:** asignar un ID a cada solicitud y mantener una tabla concurrente de operaciones pendientes (`TaskCompletionSource`), con timeout y cancelación individuales.

### 4. Serializar las escrituras por conexión

Los envíos concurrentes escriben directamente en el mismo `NetworkStream`, lo que puede intercalar bytes de distintas tramas.

**Propuesta:** proteger las escrituras con un semáforo asíncrono o una cola de salida por conexión. La cola también puede aplicar contrapresión cuando el receptor no pueda seguir el ritmo.

## Prioridad alta: seguridad

### 5. Sustituir AES-CBC con IV fijo por cifrado autenticado

`DefaultSocketMessageAESEncryption` utiliza AES-CBC con un IV reutilizado y sin autenticación del mensaje. CBC no permite detectar de forma segura una alteración del contenido.

**Propuesta:** usar AES-GCM con nonce único por mensaje y validar la etiqueta de autenticación. Para redes no confiables, evaluar TLS y autenticación mutua. Este cambio requiere versionar el protocolo y coordinar la migración de clientes y servidores.

### 6. Eliminar secretos predeterminados y credenciales de los ejemplos

Hay valores de clave e IV en el README y una clave AES predeterminada en el código. `UdpSecret` tiene un valor por defecto conocido.

**Propuesta:** obtener secretos de configuración segura y fallar al iniciar cuando una función de seguridad está activada sin credenciales válidas. Documentar cómo generar y rotar claves.

### 7. No registrar secretos y evitar errores silenciosos

`UdpHost` registra el secreto recibido. `DefaultMessageProcessor` captura excepciones y devuelve arreglos vacíos o `null`, ocultando fallos de cifrado, compresión o serialización.

**Propuesta:** eliminar los secretos de los logs y propagar errores tipados hasta el gestor de conexión, donde puedan registrarse sin datos sensibles y gestionarse de forma consistente.

## Prioridad media: concurrencia y ciclo de vida

### 8. Hacer seguro para concurrencia el registro de conexiones

`ConnectionManager` modifica un `Dictionary<Guid, Connection>` mientras acepta, cierra y enumera conexiones.

**Propuesta:** sincronizar el acceso al registro o usar una colección concurrente. Hacer el cierre idempotente y observar las excepciones de cada ciclo de conexión.

### 9. Ordenar el cierre y la cancelación

`CloseConnection` intenta enviar el comando de desconexión antes de cancelar el ciclo. Esto puede bloquear o fallar si el canal ya no está disponible. También es importante que toda ruta de salida retire y libere la conexión.

**Propuesta:** implementar un cierre ordenado con timeout, cancelación y liberación garantizada. Distinguir errores transitorios de errores que deben terminar el listener.

### 10. Reemplazar el sondeo UDP y `async void`

`ConnectionManager.Discover` consulta `UdpClient.Available` en un bucle sin espera, consumiendo CPU. `UdpHost.TryRespond` es `async void`, de modo que el llamador no puede esperar su finalización ni observar correctamente sus errores.

**Propuesta:** usar recepción UDP asíncrona con timeout y cancelación, y convertir el procesamiento de respuestas a métodos `Task` supervisados por el host.

### 11. Validar configuración al iniciar

Los puertos, tamaño de búfer, timeout y parámetros de keepalive admiten valores inválidos. Además, `TcpClient.Connected` no es una comprobación fiable del estado actual de una conexión.

**Propuesta:** añadir validación de opciones con rangos claros y detectar el cierre mediante operaciones de lectura/escritura y sus resultados.

## Otras mejoras

### Ejecución de comandos

Los handlers se ejecutan mediante `DynamicInvoke`. Si un handler devuelve `Task`, el resultado asíncrono no se espera adecuadamente; esto puede dejar excepciones sin observar y bloquear el procesamiento.

**Propuesta:** validar y compilar los handlers al registrarlos, y esperar correctamente sus resultados asíncronos. Mantener el scope de DI vivo hasta que finalice el handler.

### Compresión y consumo de recursos

La descompresión de datos no tiene límites de tamaño explícitos, lo que puede permitir consumos desproporcionados de memoria.

**Propuesta:** establecer límites antes y después de descomprimir y comprimir solo cuando el tamaño del mensaje lo justifique.

### Observabilidad

Hay rutas de error que escriben directamente en consola en lugar de utilizar el sistema de logging de .NET.

**Propuesta:** utilizar `ILogger` de forma consistente y añadir métricas de conexiones activas, errores de protocolo, tamaños de mensaje, timeouts y latencia.

### Compatibilidad de paquetes

El baseline inicial declaraba `net8.0` y mezclaba paquetes `Microsoft.Extensions.*` 9.0.4. Esta propuesta quedó resuelta en la preparación de la v2: todos los proyectos apuntan a `net10.0` y los paquetes Microsoft.Extensions usan 10.0.16. Los tres paquetes NuGet tienen versión `2.0.0`.

**Estado:** resuelto; la v2 requiere .NET 10. La compilación de la solución y el consumo de los artefactos generados se verificaron localmente.

## Pruebas recomendadas

Las pruebas existentes se centran en serialización, cifrado y compresión. Antes de publicar cambios en el protocolo, añadir pruebas de integración que cubran:

- Mensajes TCP fragmentados y varias tramas recibidas juntas.
- Encabezados malformados, tramas incompletas y límites de tamaño.
- Solicitudes simultáneas del mismo comando y de comandos distintos.
- Escrituras concurrentes, cancelación, timeout y desconexión remota.
- Errores de cifrado autenticado y compresión malformada.
- Discovery UDP con timeout, cancelación y paquetes inválidos.
- Ejecución y errores de handlers asíncronos.

## Orden sugerido de implementación

1. Enmarcado de mensajes, validación y límites de tamaño.
2. Correlación por ID y escrituras serializadas.
3. Cifrado autenticado y gestión segura de claves, junto con una nueva versión de protocolo.
4. Ciclo de vida de conexiones, cancelación y discovery UDP.
5. Handlers asíncronos, observabilidad, documentación y compatibilidad de paquetes.

## Seguimiento de implementación

En la rama `docs/analisis-mejoras-sockets` están implementados el framing con longitud y límites, la validación del encabezado versionado, correlación por ID, escrituras serializadas, AES-GCM, límites de descompresión, registro concurrente de conexiones, cierre con cancelación y timeout, discovery UDP asíncrono y validación de configuración. También se integra TLS mutuo con validación de confianza delegada al sistema operativo. Los handlers asíncronos se esperan, y ahora se valida y compila un adaptador al registrar cada handler. Se quitaron los secretos estáticos de la biblioteca y los ejemplos versionados; el script de desarrollo genera secretos locales aleatorios.

Siguen pendientes o parciales: omitir compresión cuando no reduce el tamaño, definir una taxonomía pública de errores, ampliar las métricas con latencia y errores por categoría, revisar el consumo con versiones compatibles del runtime y diseñar negociación o migración entre versiones del protocolo. La v2 define y documenta el protocolo TCP versión 2, usa UUID en orden de bytes de red y rechaza versiones anteriores; no negocia compatibilidad. La referencia de API y la guía para asistentes de IA se incluyen en los tres paquetes NuGet.

La suite pasó con 96 pruebas en esta actualización. Añadir tests a cada cambio sigue siendo parte del proceso.
