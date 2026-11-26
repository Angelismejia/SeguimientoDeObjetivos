using Application.Common;
using Application.Interfaces;
using Domain.Entities;
using Domain.Enums;
using Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Infrastructure.BackgroundServices
{
    public class TaskReminderBackgroundService : BackgroundService
    {
        private static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(1);

        private readonly IServiceScopeFactory _scopeFactory;
        private readonly IAppClock _appClock;
        private readonly ILogger<TaskReminderBackgroundService> _logger;

        public TaskReminderBackgroundService(
            IServiceScopeFactory scopeFactory,
            IAppClock appClock,
            ILogger<TaskReminderBackgroundService> logger)
        {
            _scopeFactory = scopeFactory;
            _appClock = appClock;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            using var timer = new PeriodicTimer(CheckInterval);
            do
            {
                try
                {
                    await CheckDueTasksAsync(stoppingToken);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error checking due task reminders");
                }
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }

        private async Task CheckDueTasksAsync(CancellationToken stoppingToken)
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

            // DateTime.Today / DateTime.Now aca eran la hora del servidor (UTC en
            // Azure), no la del usuario que programo la tarea con ScheduledTime en
            // su propia hora local -> los recordatorios llegaban desfasados. Despues
            // se paso a la zona de la app, pero era UNA para todos: a alguien en
            // otra zona le avisaba a la hora de la app, no a la suya. Ahora cada
            // tarea se mira con el "hoy" y la hora de su dueño (UserSetting.TimeZone).
            //
            // Ninguna zona habitada esta a mas de 14 h de UTC, asi que el "hoy" de
            // cualquier usuario cae entre ayer y mañana de la app: ese es el filtro
            // grueso que hace la base.
            var hoyApp = _appClock.Today;
            var desde = hoyApp.AddDays(-1);
            var hasta = hoyApp.AddDays(1);

            // Si toca HOY (recurrencia) y si ya llego su momento de aviso lo decide
            // RecurrenciaDeTareas, la misma regla que usa el front para el calendario.
            // Antes se pedia ScheduledDate == hoy, y una recurrente solo tiene UNA
            // ScheduledDate (el dia que empieza): avisaba el primer dia y nunca mas.
            var candidatas = await db.Tasks
                .Where(t => t.ScheduledTime != null
                    && t.ScheduledDate.Date <= hasta
                    && (t.IsRecurring || t.ScheduledDate.Date >= desde)
                    && (t.EndRepeatDate == null || t.EndRepeatDate.Value.Date >= desde)
                    && t.Status != TaskItemStatus.Skipped)
                .ToListAsync(stoppingToken);

            if (candidatas.Count == 0) return;

            var duenios = candidatas.Select(t => t.UserId).Distinct().ToList();
            var zonas = await db.UserSettings
                .Where(s => duenios.Contains(s.UserId) && s.TimeZone != null)
                .ToDictionaryAsync(s => s.UserId, s => s.TimeZone, stoppingToken);

            // Las recurrentes no usan Status: lo hecho en cada dia esta en TaskCompletions.
            var ids = candidatas.Select(t => t.Id).ToList();
            var hechas = (await db.TaskCompletions
                .Where(c => ids.Contains(c.TaskId) && c.Date >= desde && c.Date <= hasta)
                .Select(c => new { c.TaskId, c.Date })
                .ToListAsync(stoppingToken))
                .Select(c => (c.TaskId, c.Date.Date))
                .ToHashSet();

            foreach (var task in candidatas)
            {
                var zona = zonas.GetValueOrDefault(task.UserId);
                var hoy = _appClock.TodayIn(zona);
                var ahora = _appClock.NowIn(zona).TimeOfDay;

                if (!RecurrenciaDeTareas.DebeAvisar(task, hechas.Contains((task.Id, hoy)), hoy, ahora))
                    continue;

                // CreatedAt se guarda en UTC (ver Notification.CreatedAt), asi que para
                // "ya se lo notifique hoy" se compara contra el rango UTC del dia del
                // usuario, no contra .Date (eso mezclaria UTC con hora local otra vez).
                var hoyInicioUtc = _appClock.ToUtc(hoy, zona);
                var hoyFinUtc = _appClock.ToUtc(hoy.AddDays(1), zona);

                var alreadyNotified = await db.Notifications.AnyAsync(n =>
                    n.TaskId == task.Id
                    && n.Type == "TaskReminder"
                    && n.CreatedAt >= hoyInicioUtc && n.CreatedAt < hoyFinUtc, stoppingToken);

                if (alreadyNotified) continue;

                db.Notifications.Add(new Notification
                {
                    UserId = task.UserId,
                    TaskId = task.Id,
                    Title = "Es hora de tu tarea",
                    Message = task.ReminderMinutesBefore is > 0
                        ? $"\"{task.Title}\" empieza en {task.ReminderMinutesBefore} minutos."
                        : $"\"{task.Title}\" estaba programada para ahora.",
                    Type = "TaskReminder",
                    SentAt = DateTime.UtcNow
                });
            }

            await db.SaveChangesAsync(stoppingToken);
        }
    }
}
