# Pendientes

Lista de trabajo para retomar. Escrita el 2026-11-10, actualizada el 2026-12-01.

## Hecho desde entonces

- **Zona horaria por usuario y gráficos en modo oscuro** (puntos 1 y 2 de la lista
  original): commiteado y pusheado el 2026-11-26, con la migración
  `AgregarZonaHorariaDelUsuario` aplicada en Supabase. Verificado el 2026-12-01 con
  `dotnet ef migrations list`: las 5 migraciones están aplicadas.
- **El feed de Comunidad** (2026-12-01): orden cronológico, paginación por cursor con
  "Ver más", fecha relativa en cada tarjeta y reacciones también en los objetivos en
  marcha. El razonamiento está en la sección 7 de `OBSTACULOS.md`.

**Lo del 2026-11-26 y lo del feed siguen sin probarse en el navegador.** Al abrir
Comunidad hay que mirar: que lo más reciente salga arriba (y no los logros viejos),
que "Ver más" traiga la página siguiente sin repetir ni saltear tarjetas, que la
fecha relativa diga lo que corresponde, y que un objetivo en marcha acepte like y
comentario. Del 2026-11-26 queda por mirar el cambio de tema con los gráficos en
pantalla y el `PUT /api/users/{id}/time-zone` al abrir la app.

## Lo siguiente, en este orden

### 1. Mantener la app despierta con cron-job.org

GitHub no respeta el cron `*/5 * * * *` de `.github/workflows/mantener-despierta.yml`:
en un repo gratuito lo dispara cada 4-8 horas. Con eso, Azure apaga la app, se para
el servicio de recordatorios y los avisos de "es hora de tu tarea" casi nunca salen.

1. Crear una cuenta gratis en https://cron-job.org (UptimeRobot también sirve).
2. Crear un cronjob con la URL
   `https://better-me-d6gugua2dnhucpfg.centralus-01.azurewebsites.net/api/health`,
   que corra cada 5 minutos.
3. Dejar el workflow de GitHub como respaldo y actualizar su comentario y el de
   OBSTACULOS.md.

### 2. Notificaciones push de los recordatorios (Web Push)

Hoy un recordatorio es solo una alerta dentro de la app: si no está abierta, no te
enteras. Con Web Push llegaría al celular como una notificación normal. **Depende
del punto 1**: si la app está dormida, no manda nada.

La app todavía no tiene service worker, así que esto es desde cero.

**Backend**
- Generar un par de claves VAPID. La pública puede ir en `appsettings.json`; la
  privada va en user-secrets en local y en `Push__VapidPrivateKey` en Azure, igual
  que `Jwt__Secret`.
- Entidad `PushSubscription` (UserId, Endpoint, P256dh, Auth, CreatedAt), con índice
  único por Endpoint. Necesita migración, que hay que aplicar en Supabase antes de
  desplegar.
- Endpoints `POST api/push/subscribe` y `DELETE api/push/subscribe`, que sacan el
  usuario del token, nunca de la URL.
- Paquete NuGet `WebPush`. En `TaskReminderBackgroundService`, además de crear la
  `Notification`, mandar el push a cada suscripción del usuario.
- Si el servicio de push responde `410 Gone`, borrar esa suscripción: el usuario la
  quitó desde el navegador.

**Frontend**
- Un service worker que reciba el evento `push` y llame a `showNotification`. Al
  tocar la notificación tiene que abrir la app en la tarea.
- Un interruptor en Ajustes del perfil: "Recibir recordatorios en este dispositivo".
  Pide el permiso del navegador y manda la suscripción al backend.
- Revisar la CSP de `Program.cs`. El service worker sale de `'self'`, así que en
  principio no hace falta tocarla.

**Límites que hay que saber**
- En iPhone solo funciona si la app está **instalada en la pantalla de inicio**
  (iOS 16.4 o posterior). En Android y en escritorio funciona desde el navegador.
- Solo se puede probar con HTTPS: en producción, o en local con `localhost`.

## Para más adelante

- **Correos:** elegir Brevo o Gmail y configurar `Email__Host`, `Email__User`,
  `Email__Password` y `Email__FromAddress` en Azure. Hasta entonces, "olvidé mi
  contraseña" no manda nada. Después: correos de recordatorio y de felicitación (la
  idea es una cola con `Notification.SendEmail`/`SentAt` y un interruptor en
  `UserSetting`).
- **Separar el modal de Ajustes** de `profile.component.ts` (684 líneas) en un
  componente propio. Hay que revisarlo en el navegador después.
- **Tamaño de la app:** el bundle inicial pesa 525 kB y el presupuesto es 500 kB. Ver
  qué lo infla (sospecha: Chart.js cargado de entrada).
