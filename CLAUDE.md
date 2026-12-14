# CLAUDE.md

Convenciones de este repo. `README.md` cuenta **qué** hace la app y `OBSTACULOS.md`
**por qué** se tomaron las decisiones técnicas grandes; aquí están las reglas de
cómo se escribe el código. Lee `OBSTACULOS.md` antes de explicar un problema
técnico de memoria: es la documentación canónica de esos casos.

## Idioma

- Comentarios, nombres de tests, mensajes de commit y mensajes de error que ve el
  usuario: **en español**.
- Nombres de tipos, métodos y propiedades: en inglés cuando ya lo están
  (`ObjectiveService`, `GetFeedAsync`), en español cuando son conceptos propios
  del dominio sin equivalente ya usado (`FeedDeComunidad`, `SelloDeSesion`,
  `Paginacion`). No renombres lo que ya existe para unificar.
- Los comentarios del código van **sin tildes** (`asi`, `peticion`); el texto que
  lee el usuario final y la documentación `.md` sí las llevan.

## Comentarios

Esta es la convención más importante del repo. Un comentario explica **por qué**
está así y, cuando aplica, **qué bug arregló**, no qué hace la línea:

```csharp
// Sin fallback hardcodeado a proposito: si falta la config, la app debe fallar
// al arrancar en vez de firmar tokens con un secreto conocido/predecible.
```

Si vas a cambiar una línea que tiene un comentario de este tipo, **lee el
comentario primero**: suele documentar un fallo real de producción. Si el cambio
lo deja desactualizado, actualízalo; un comentario que ya no describe el código
es peor que ninguno.

## Arquitectura

Clean Architecture, cuatro proyectos. Las dependencias apuntan hacia adentro:

```
Api  →  Application  →  Domain
         ↑
    Infrastructure
```

- **Domain**: entidades, enums y excepciones. No referencia nada.
- **Application**: DTOs, interfaces de repositorios y servicios, y los servicios.
  No conoce EF Core ni ASP.NET.
- **Infrastructure**: `ApplicationDbContext`, repositorios, migraciones, SMTP,
  background services.
- **Api**: controllers, middleware, hubs, `Program.cs`.

Los controllers no hacen lógica: resuelven la identidad, llaman al servicio y
traducen a HTTP.

## Autorización

- Todo controller lleva `[Authorize]` salvo `AuthController`.
  `ControllersProtegenPropiedadTests` lo comprueba por reflexión y frena el CI.
- La identidad **siempre** sale del token, nunca de la URL ni del body:
  `RequesterId`, heredado de `ApiControllerBase`. Si un endpoint recibe un
  `userId` por query, tiene que contrastarlo contra `RequesterId`.
- Las reglas de permiso van en el **servicio**, no en el controller, y se avisan
  lanzando `ForbiddenException` (el handler la convierte en 403). Un servicio no
  debe aceptar un id cualquiera y confiar en que alguien ya preguntó.
- Regla de visibilidad de un objetivo: lo tuyo siempre; lo de otra persona solo si
  la sigues y el objetivo no es privado.

## Errores

Tres excepciones del dominio, y `GlobalExceptionHandler` las traduce:

| Excepción | HTTP | Cuándo |
|---|---|---|
| `NotFoundException` | 404 | No existe |
| `ForbiddenException` | 403 | Existe pero no te toca |
| `BusinessRuleException` | 400 | Lo pedido no se puede hacer |

Cualquier otra cosa es 500 con un mensaje genérico: **nunca** se le devuelve al
cliente el texto de una excepción técnica (ver `OBSTACULOS.md` §5).

## DTOs y validación

Los DTOs de entrada llevan `DataAnnotations` (`[Required]`, `[MaxLength]`), y el
`[MaxLength]` **coincide con el `HasMaxLength` del `DbContext`**. Sin eso, un
valor largo revienta contra la base y sale un 500 en vez de un 400 legible.

## Paginación

Los listados que crecen sin techo se paginan **por cursor**, no por número de
página: `?limit=N&beforeId=X` (o `beforeDate` + `beforeId` en el feed). El front
propone el tamaño y el backend lo acota con `Paginacion.Limite`. Para saber si
queda cola se pide **un elemento de más** y se usa de centinela, sin mostrarlo.

Nada debe devolver una tabla entera.

## Consultas

Contar se cuenta en la base (`GROUP BY`), no trayendo las filas para contarlas en
memoria. Si una pantalla necesita varias cosas, una consulta que las trae juntas
es mejor que N consultas por elemento.

EF Core ya crea un índice por cada clave foránea: antes de "agregar el índice que
falta", comprueba en las migraciones si ya existe.

## Fechas

El tema más delicado del repo; está explicado largo en `ApplicationDbContext` y
en `OBSTACULOS.md` §3. En corto:

- Los **instantes** (`CreatedAt`, `UpdatedAt`) son `timestamp with time zone` y
  nacen de `DateTime.UtcNow`.
- Los **días** (`ScheduledDate`, `EntryDate`, `StartDate`, `EndDate`) son
  `timestamp without time zone`: pasarlos a una columna con zona los correría de
  día.
- La hora del usuario sale de `UserSetting.TimeZone` vía `IAppClock`, nunca de la
  hora del servidor.

Si agregas una propiedad `DateTime`, decide a cuál de los dos grupos pertenece y,
si es un día, añádela a `FechasDeUnDia`.

## Migraciones

**Nada las aplica solo**, ni el deploy. Después de `dotnet ef migrations add` hay
que aplicarlas a mano; si la base se queda atrás de una entidad, esa entidad
devuelve 500 en todos sus endpoints.

Si regeneras migraciones, borra **también** `ApplicationDbContextModelSnapshot.cs`:
si no, la migración sale vacía y falla en silencio.

```bash
dotnet ef migrations add <Nombre> -p Backend/SeguimientoDeObjetivos.Infrastructure -s Backend/SeguimientoDeObjetivos.Api
```

Revisa siempre el archivo generado antes de darlo por bueno: una migración vacía
casi nunca es la respuesta correcta.

## Tests

```bash
dotnet build Backend/SeguimientoDeObjetivos.sln
dotnet test Backend/SeguimientoDeObjetivos.sln --no-build
cd Frontend && npx ng test --watch=false
```

- xUnit en el backend, Vitest en el frontend. Los dos corren en el CI y un fallo
  bloquea el deploy.

- La línea **Tests:** del `README.md` la reescribe el CI con el conteo real
  después de correr las dos suites. No la edites a mano: el siguiente push a
  `master` la vuelve a pisar.
- Nombres de test en español y descriptivos:
  `Quien_no_sigue_al_duenio_no_puede_dar_like`.
- **Dobles escritos a mano**, no una librería de mocks: ver `Fakes.cs`. Solo los
  métodos que hacen falta tienen comportamiento; el resto lanza
  `NotSupportedException`.
- Si cambias una interfaz de repositorio, hay dobles que implementarla en
  `Fakes.cs` y dentro de varios archivos de test.
- Un test que documenta un bug real lleva arriba el comentario de qué pasó.

## Build y deploy

`npm run build` del front se copia a `wwwroot` del Api y se sirve todo desde el
mismo origen. El workflow despliega a Azure App Service solo en push a `master`;
los PR solo validan.

La base es Postgres en Supabase, por el **session pooler** (`us-west-2`): el host
directo es solo IPv6 y no resuelve desde App Service. Se pausa por inactividad,
así que la primera petición tras un rato puede fallar.

## Cosas que NO hacer

- **No hagas commit ni push.** El usuario los hace él.
- **No pongas `Co-Authored-By` ni líneas de atribución** en los mensajes de
  commit: la autoría va solo a nombre del usuario.
- No metas secretos en `appsettings.json`. Van en user-secrets en local y en
  Application settings en Azure; los `_comment` de ese archivo dicen cuál es cuál.
- No pruebes contra la base de producción: tiene cuota mensual limitada.
- No escondas elementos en pantallas pequeñas. Se reordenan o se redimensionan,
  pero toda pantalla tiene que seguir siendo usable en móvil.
