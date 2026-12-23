# Obstáculos y decisiones técnicas

Este documento registra los problemas reales que aparecieron construyendo BetterMe:
qué se rompió, por qué, cómo se arregló y qué quedó aprendido. No es una lista de
tareas ni un changelog; es el razonamiento detrás de las decisiones que hoy están en
el código, para que quien lo lea (o yo misma en seis meses) no tenga que volver a
descubrirlo.

Cada sección cita los commits donde vive el cambio.

---

## 1. Los datos de cada usuario estaban abiertos a cualquier usuario logueado

**El problema (IDOR — Insecure Direct Object Reference).**
Los controladores recibían el `userId` por query string y confiaban en él. Pero ese
número lo elige quien llama. Estar autenticado como cualquier usuario alcanzaba para
cambiar un id en la URL y operar sobre los datos de otro.

No fue un descuido puntual: fue el mismo error repetido en casi todo el backend, y
salió en tandas a medida que se auditaba controller por controller.

| Commit | Qué estaba expuesto |
|---|---|
| `637a90e` | Tareas, objetivos y conversaciones de chat ajenas. Además, el secreto del JWT estaba commiteado en `appsettings.json` de un repo público: cualquiera podía firmar un token válido para cualquier `userId` sin siquiera loguearse. |
| `abacbee` | `UsersController` entero: borrar la cuenta de otro sin pedir contraseña, cambiarle nombre/email, pisarle la foto, y leer su export completo de datos incluido el diario privado. |
| `9139ddc` | El diario, las categorías, los follows y las invitaciones de racha compartida. También se quitó `POST badges/assign`, que dejaba regalarse cualquier insignia. |
| (2026-09-30) | Las notificaciones: leer, marcar y borrar las alertas de cualquiera, y `POST /api/notifications` permitía fabricarle una alerta falsa a cualquier usuario. |

**La solución.**
La identidad sale siempre del claim del token (`ClaimTypes.NameIdentifier`), nunca de
la URL. Cada endpoint que opera sobre un recurso por id comprueba la propiedad antes
de leer, editar o borrar, y devuelve `403` si no corresponde. Los endpoints que
existían solo como superficie de ataque y que el frontend nunca llamaba se eliminaron
en vez de protegerse.

Lo que queda deliberadamente abierto está documentado con un comentario en el propio
controller: las listas de seguidores son información social, y `GetById` /
`GetByUsername` siguen públicos porque se usan para buscar perfiles — pero ocultan el
email cuando el perfil consultado no es el propio.

**Lo aprendido.**

Un endpoint que recibe un id por la URL tiene que contrastarlo contra el token
*siempre*, aunque el frontend propio nunca mande un id ajeno. El frontend no es la
frontera de seguridad: cualquiera puede hablarle a la API directo.

Y una segunda lección, más cara: **un test que mira la forma del código no prueba el
comportamiento.** `ControllersProtegenPropiedadTests` se escribió justamente para que
esto no volviera a pasar en silencio, y verifica que todo controller que reciba
`userId` por query defina una propiedad `RequesterId`. `NotificationsController` la
definía —la usaba un solo endpoint, `read-all`— así que **pasaba el test con cinco
endpoints desprotegidos**. El test daba verde falso.

Por eso la protección de notificaciones se cubrió con `NotificacionesSonPrivadasTests`,
que no mira la forma: llama a cada endpoint haciéndose pasar por otro usuario y exige
un `403`. Y no se conforma con el código de respuesta — comprueba además que la acción
**no se haya ejecutado**, porque un `403` devuelto después de borrar el dato no sirve
de nada.

---

## 2. La racha se perdía sola

Este fue el problema más largo de cerrar, porque no era un bug sino una decisión de
modelado que se filtró a seis lugares distintos.

**El problema.**
Una tarea recurrente es **una sola fila con una única `ScheduledDate`**. No había
historial por día. Así que "¿en qué días se completó algo?" —la pregunta de la que
dependen la racha y los mapas de calor— se respondía leyendo esa única fecha. Una
tarea recurrente marcada lunes, martes y miércoles aportaba **un solo día**. Las
rachas se cortaban solas y los mapas de calor mostraban huecos donde sí había habido
actividad.

**La cadena de arreglos.**

- `d4c6afa` — Al completar una recurrente, el backend movía su `ScheduledDate` a hoy
  para que la racha viera el día como completado. En el frontend, una recurrente pasa
  a contar como "hecha" solo si su fecha es exactamente el día que se está mostrando,
  así que al otro día vuelve a verse pendiente en vez de quedar marcada para siempre.
- `45819dc` — Marcar una recurrente desde el calendario en un día pasado la movía
  igual a hoy, dejando el día pasado sin marcar y rompiendo el conteo. Ahora se guarda
  el día que se está marcando. En el mismo commit: un objetivo con tareas recurrentes
  dejó de completarse solo al llegar a 100%, porque un hábito no "termina" por estar al
  día hoy.
- `ec90ef4` — Se agregó el historial real por día (`TaskCompletion`, con índice único
  `(TaskId, Date)`), que es lo que faltaba desde el principio.
- `7244cd3` — El arreglo anterior se había quedado corto. La misma pregunta se
  respondía con **seis copias del mismo bucle escritas a mano en cuatro pantallas**:
  el mapa de calor de estadísticas, la racha y el mapa de 364 días del perfil, el
  listado de un día concreto, la racha del amigo, y la racha y el mapa de cada
  objetivo. Por eso arreglar una no arreglaba las otras, y por eso el perfil y el
  dashboard mostraban rachas distintas para el mismo usuario. Las seis pasan ahora por
  `completedDayKeys()` / `isTaskDoneOn()` en `core/utils/task-status.util.ts`.

**Lo aprendido.**
Cuando la misma pregunta se responde en varios lugares, arreglar uno da la falsa
sensación de haber terminado. Antes de dar por cerrado un bug de cálculo conviene
buscar todas las copias de ese cálculo: el arreglo real fue centralizar la decisión en
un helper, no corregir el bucle.

---

## 3. La hora del servidor no es la hora del usuario

**El problema, primera mitad: los cálculos.**
Varios servicios comparaban `DateTime.UtcNow` / `DateTime.Today` —la hora del
servidor— contra fechas que en realidad representan el **día local** del usuario. La
racha para las insignias podía quedar corta durante la noche, retrasando el otorgado;
lo mismo con la racha compartida; y los recordatorios llegaban desfasados.

**La solución** (`713eddb`): se agregó `IAppClock` (Application) con su implementación
`AppClock` (Infrastructure), que traduce `DateTime.UtcNow` a la zona configurada en
`AppTimeZone` (`appsettings.json`). Acepta tanto el id de Windows como el IANA, y si no
resuelve cae a UTC en vez de tirar una excepción al arrancar. Los servicios reciben
"hoy" ya calculado en vez de preguntárselo a `DateTime`.

**El problema, segunda mitad: lo que se muestra en pantalla.**
Todas las marcas de tiempo de las entidades nacen como `DateTime.UtcNow`, pero las
columnas son `timestamp without time zone`. Npgsql las devuelve con
`DateTimeKind.Unspecified` y `System.Text.Json` serializa eso **sin la `Z` final**: al
frontend llega `"2026-09-30T20:40:05"`.

El navegador interpreta una fecha sin zona como **hora local**. Como el valor guardado
es UTC, cada hora que muestra la app queda corrida por el desfase de la zona: un
mensaje enviado a las 16:40 se ve como enviado a las 20:40.

**La solución, en tres capas.** Lo que hace que esto sea delicado es que no todas las
columnas `DateTime` son instantes: `ScheduledDate`, `EntryDate`, `StartDate`, `EndDate`,
`EndRepeatDate` y `TaskCompletions.Date` representan **un día**, no un momento. Marcar
una de esas como UTC la corre de día: un `2026-09-30T00:00:00` se muestra como *29 de
septiembre a las 20:00* en UTC-4, y las tareas y el diario se irían al día anterior. Por
eso ninguna de las tres capas usa una regla global; las tres distinguen instante de día.

1. **La base dice que es UTC.** Las 21 columnas de instante pasaron a
   `timestamp with time zone` (migración `FechasDeInstanteConZonaHoraria`). Npgsql las
   devuelve con `Kind = Utc` y el JSON sale con la `Z` sin que nadie se acuerde. Las 6
   columnas de día se quedan sin zona, a propósito, y están listadas en `FechasDeUnDia`
   dentro de `ApplicationDbContext`.
2. **La API la manda igual aunque la base no lo diga.** Los instantes de los DTOs llevan
   `[JsonConverter(typeof(InstanteUtcJsonConverter))]`. Esto importa porque la migración
   se aplica a mano: si la base va atrás, la API sigue respondiendo bien. Va propiedad
   por propiedad justamente para no tocar las fechas de día.
3. **El frontend la agrega si falta.** `fechaDelBackend()` en `core/utils/fecha.util.ts`
   pone la `Z` solo cuando el texto no trae zona, y deja intactas las fechas sin hora.
   Lo usan el chat y las alertas, que son los dos únicos lugares de la app que muestran
   una hora.

Las tres capas son redundantes a propósito: cada una sola arregla el síntoma, pero juntas
el valor es correcto en cualquier combinación de versiones de base, API y frontend.

El contrato está fijado por tests de los dos lados. El guard que más vale es
`Una_fecha_suelta_NO_lleva_la_Z_aunque_este_al_lado_de_un_instante`: serializa un `TaskDto`
y exige que `ScheduledDate` salga sin `Z` mientras `CreatedAt` sí la lleva.

**Ojo al desplegar:** el modelo ahora espera columnas con zona, así que la migración y el
deploy van juntos. Si el código sube y la migración no se aplicó, la base y el modelo no
coinciden (ver sección 6).

**Lo aprendido.**
"Guardar en UTC" solo es media decisión. La otra mitad es **decir que es UTC** en el
borde del sistema. Un `timestamp` sin zona viaja como un texto ambiguo, y el navegador
resuelve esa ambigüedad de la peor manera posible: en silencio y mal.

---

## 4. Una regla de negocio nueva rompe los datos viejos

**El problema.**
Se agregó una validación de rango de fechas en los objetivos (`d3a3a5a`). Correcta,
pero llegó **después** de que la base ya hubiera aceptado objetivos con las fechas
dadas vuelta. Esas filas quedaron imposibles de actualizar por cualquier motivo,
incluso por uno que no tocaba las fechas.

Y se notó de la peor forma: marcar una tarea mostraba *"La fecha de fin no puede ser
anterior a la de inicio"*. El mensaje venía del **objetivo**, no de la tarea — al
marcar una tarea el frontend recalcula el progreso del objetivo ligado y le manda un
`PUT` completo, que reenvía `startDate` y `endDate` tal como estaban guardados.

**La solución** (`8493651`): el rango se valida **solo si el `PUT` lo está cambiando**,
comparando por día para no confundir un cambio de hora con un cambio de rango. Quien
edite las fechas sigue obligado a dejarlas en orden. `TaskService` tenía la misma
trampa con los horarios y se arregló igual, mirando cada regla por separado para que
corregir el horario no obligara a arreglar también el fin de repetición.

El mismo patrón se aplicó después a la validación de recurrencia (`92619f9`):
`ValidarRecurrenciaQueCambio` en el `PUT`, para no bloquear las filas ya guardadas mal.

**Lo aprendido.**
Toda regla de negocio nueva que se aplique en un `PUT` completo necesita preguntarse
qué pasa con las filas que ya están guardadas sin cumplirla. El patrón que quedó:
**validar solo lo que el request está cambiando.**

---

## 5. El arranque en frío de la base le mostraba EF Core al usuario

**El problema.**
Sondeando producción, un login contestó:

> HTTP 400 — "An exception has been raised that is likely due to a transient failure.
> Consider enabling transient error resiliency by adding 'EnableRetryOnFailure' to the
> 'UseSqlServer' call."

Dos fallos encadenados, y el segundo es el grave.

**El primero:** la base era Azure SQL serverless con auto-pause, así que se apagaba
sola y la primera consulta que llegaba mientras despertaba fallaba. Tardó 26 segundos.
No es un incidente raro: es el arranque en frío de todos los días. Faltaba
`EnableRetryOnFailure`, justo lo que EF sugiere en el mensaje. Era seguro ponerlo
porque no hay transacciones explícitas en el código; si las hubiera, habría que
reintentarlas enteras dentro de la estrategia.

**El segundo:** `GlobalExceptionHandler` convertía en `400` **cualquier**
`InvalidOperationException`, dando por hecho que solo las lanzaban las reglas de
negocio. Pero EF Core lanza una cuando pierde la conexión, así que un fallo de
infraestructura se presentaba como un error de formulario, con el texto interno de EF
metido en el `Detail` — y ese `Detail` se muestra tal cual en pantalla.

**La solución** (`508e11a`): las reglas de negocio pasaron a tener su propia excepción,
`BusinessRuleException`, y solo el mensaje de esa se le devuelve al cliente, porque
está escrito para leerse. Todo lo demás cae en el `500` genérico. Fueron 23 sitios. El
único `InvalidOperationException` que se dejó como estaba es *"JWT Secret not
configured"*, que no es culpa del usuario y debe ser un `500`.

**Lo aprendido.**
Un tipo de excepción no es una categoría de error. Mapear `InvalidOperationException` a
`400` parecía razonable hasta que una librería de terceros la usó para otra cosa. Las
reglas de negocio necesitan **su propio tipo**, y el mensaje que ve el usuario tiene
que estar escrito a propósito para él, nunca ser el texto que venga adentro de una
excepción cualquiera.

---

## 6. Migrar la base con la app en producción

**El problema.** La cuota mensual gratuita de Azure se agotó y la base quedó caída
hasta el mes siguiente.

**La solución** (`9ae2b4e`): migración de Azure SQL a **PostgreSQL en Supabase**. Trajo
su propia cola de detalles:

- Hay que conectarse por el **session pooler** de la región; el host directo es solo
  IPv6 y no resuelve desde cualquier lado.
- PostgreSQL rechaza escribir un `DateTime` con `Kind = Utc` en columnas
  `timestamp without time zone`, lo que obligó a normalizar las fechas al guardar
  (`fde6521`).

**Dos cosas que hay que tener presentes siempre en este proyecto:**

1. **Nada aplica las migraciones de EF solo.** Ni el deploy ni el CI. Si la base va
   atrás respecto del modelo, **todos los endpoints de esa entidad devuelven 500**. La
   migración se aplica a mano.
2. **Al regenerar una migración hay que borrar también el `ModelSnapshot`.** Si no, EF
   cree que el cambio ya está aplicado y genera una migración vacía, que falla en
   silencio: el `dotnet ef` termina bien y la columna nunca se crea.

---

## 7. Un feed ordenado por estado deja de ser un feed

**El problema.** El feed de Comunidad ordenaba los objetivos de la gente que sigues
poniendo primero los logrados y solo después por fecha, con un tope de 30. Suena
razonable y está mal por tres lados a la vez:

- Un logro de hace tres meses quedaba **fijo arriba para siempre**: el orden no
  dependía de cuándo pasó algo, así que el feed casi no cambiaba al entrar.
- El tope se gastaba en logros viejos, así que los objetivos **en marcha** de las
  personas seguidas podían no aparecer **nunca**.
- No había paginación ni "ver más": lo que no entraba en los 30 era invisible.

**La solución.** Orden cronológico puro (`UpdatedAt ?? CreatedAt`, lo más reciente
primero) y "Logrado" pasó a ser una insignia en la tarjeta en vez de un criterio de
orden. Con eso el estado dejó de competir con la fecha. No hizo falta migración: dar
un objetivo por terminado es un `PUT`, así que ya movía `UpdatedAt` y el logro sube
al tope igual.

**Lo que se aprendió:**

1. **El orden y el cursor van juntos, en un solo lugar.** Están en
   `FeedDeComunidad` como extensión de `IQueryable`, así que la *misma* expresión se
   traduce a SQL contra Postgres y corre en memoria en los tests. La regla no está
   copiada en dos lados, que es lo que pasó con la recurrencia de tareas (front y
   backend).
2. **El cursor tiene que ser el par (fecha, id).** Dos objetivos pueden compartir
   fecha de actividad; sin el id para desempatar, entre una página y la siguiente uno
   se repite o se salta.
3. **Un cursor de instante que viaja por la URL se lee en UTC a la fuerza.** Son dos
   razones distintas que apuntan al mismo lado: las columnas de instante son
   `timestamptz` y Npgsql rechaza un `DateTime` que no sea `Utc`; y el JSON del
   backend puede salir sin la `Z` final (el mismo problema que resolvió
   `fecha.util.ts` en el front), así que el texto que el front devuelve tal cual lo
   recibió hay que interpretarlo como UTC y no como hora local, que lo correría por
   el desfase de la zona. Eso es `FeedDeComunidad.CursorUtc`.

**De paso se cambió una decisión de producto.** Los likes y comentarios eran solo
para objetivos logrados; ahora valen para cualquiera que siga vivo (lo cancelado
sigue sin admitir nada). Felicitar algo terminado es simpático, pero el ánimo sirve
justo cuando la persona va a mitad de camino. El texto de la alerta cambia según el
caso.

## 8. Una ilustración recortada no es un problema de tamaño de letra

**El problema.** La ilustración del login se veía borrosa y mal encuadrada. El
primer instinto fue el tamaño del texto de la página, y no tenía nada que ver.

La columna de la imagen medía 630x600 y la ilustración es de 1397x1126. Con
`object-fit: cover` eso significa dibujarla al 53 % y **recortarle 114 px por la
derecha**: desaparecían la diana y parte de los libros. En pantallas 2x y 3x, ese
mismo `cover` la ampliaba por encima de sus 1126 px de alto, y eso es lo que se
leía como "borroso".

El alto no dependía del texto en ningún momento: las dos caras del formulario son
`position: absolute`, así que no empujan nada. El alto salía del `min-height: 600px`
de `.form-col`. Achicar la letra no habría movido un píxel.

**La solución.** La tarjeta pasó de 1050 a 1240 px para que la columna quede en
744x600, que es **exactamente la proporción de la imagen** (1397/1126 = 1,24), y
`cover` pasó a `contain`. Así entra entera y no se amplía nunca. El breakpoint de
móvil ya hacía esto desde el principio con `aspect-ratio: 1397 / 1126`; lo que
faltaba era que escritorio siguiera la misma regla.

**Lo que se aprendió:**

1. **"Se ve borroso" casi nunca es lo que uno cree.** Aquí eran dos causas
   distintas sumadas (recorte y reescalado) y ninguna era la que se sospechaba.
   Medir el hueco real en el navegador costó cinco minutos y descartó la hipótesis.
2. **El hueco debe tener la proporción del contenido.** Cuando la caja y la imagen
   comparten proporción, `cover` y `contain` dan el mismo resultado y deja de
   importar cuál se elija.
3. **Cuidado con los assets a medio migrar.** Había un `loginimagen.webp` ya
   versionado, de 522x450 y sin usar por nadie. Si alguien lo hubiera conectado
   "porque pesa menos", habría habido que ampliarlo de 522 a 744 px de ancho: el
   borroso de verdad. Pesar menos no sirve de nada si la resolución no llega.
4. **Lo que no se referencia, igual se despliega.** `loginimagen-a.png` y
   `loginimagen-b.png` (3,1 MB) sobraban de un crossfade que ya no existía en el
   HTML, pero seguían en `public/` y viajaban en cada despliegue. El CSS todavía
   tenía sus `@keyframes`. Entre eso y un logo de 1254x1254 que se pinta a 30 px,
   la primera carga arrastraba 2,1 MB evitables; ahora son 214 KB.

---

---

## Qué queda abierto

- Al cumplir un objetivo público se crea una alerta por cada seguidor, cada una con
  su propio guardado. Con pocos seguidores alcanza; con cientos conviene insertarlas
  todas juntas.
- **Correos:** "olvidé mi contraseña" manda el enlace por SMTP (`SmtpEmailSender`, con
  MailKit). Mientras no se configure la sección `Email` (Host, User, Password,
  FromAddress) no se manda nada: el endpoint responde igual y queda anotado en el log.
  En Development el log trae el correo entero, enlace incluido, para probar en local.
- **Recordatorios a tiempo:** el workflow `mantener-despierta.yml` llama a
  `/api/health` cada 5 minutos para que Azure no apague la app (y con ella el servicio
  de recordatorios). GitHub puede atrasar esos disparos varios minutos y los
  desactiva si el repo pasa 60 días sin actividad; si eso molesta, cron-job.org puede
  llamar a la misma URL.
- **Sesiones:** cada token lleva un sello del hash de la contraseña
  (`SelloDeSesion`) y la API lo vuelve a comprobar en cada petición, así que cambiar
  o restablecer la contraseña, desactivar o borrar la cuenta cierra todas las
  sesiones. Cuesta una consulta por clave primaria por petición. En SignalR el token
  se valida al conectar, así que un chat que ya estaba abierto sigue vivo hasta que
  se reconecta.
- **Límite de `/api/auth` por IP:** depende de que `UseForwardedHeaders` lea bien la
  IP real detrás del proxy de Azure. Si en producción todos los 429 parecen venir
  de la misma IP, eso es lo primero que hay que revisar.
- **Zona horaria por usuario:** `UserSetting.TimeZone` guarda la zona del navegador
  (la manda el front solo, al abrir la app) y decide el "hoy" de las insignias, la
  racha compartida y los recordatorios. Sin zona guardada se usa `AppTimeZone`, como
  antes. La migración `AgregarZonaHorariaDelUsuario` hay que aplicarla en Supabase
  **antes** de desplegar: sin la columna, todo lo que lee `UserSettings` (tema,
  insignias, rachas, recordatorios) da 500.
- **Los tests del front ya sí corren en Windows.** Esta entrada decía lo contrario:
  que `npx ng test` fallaba con *"Vitest failed to find the runner"* en el módulo
  virtual `angular:test-bed-init`, y que el CI en Ubuntu era el único sitio donde se
  verificaban. Comprobado el 2026-12-23 en Windows 11: los 9 archivos y los 70 tests
  pasan en local (Angular 21.2, `@angular/build` 21.2.17, Vitest 4.1.9, Node 24.15).
  Se deja escrito el síntoma por si reaparece, pero **no hay que probar las funciones
  puras a mano**: `cd Frontend && npx ng test --watch=false` funciona.
