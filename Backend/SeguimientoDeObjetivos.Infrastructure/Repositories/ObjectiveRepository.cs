using Application.Common;
using Application.Interfaces.Repositories;
using Domain.Entities;
using Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Repositories
{
    public class ObjectiveRepository : IObjectiveRepository
    {
        private readonly ApplicationDbContext _context;

        public ObjectiveRepository(ApplicationDbContext context)
        {
            _context = context;
        }

        public async Task<Objective?> GetByIdAsync(int id)
            => await _context.Objectives.FindAsync(id);

        public async Task<IEnumerable<Objective>> GetByUserIdAsync(int userId)
            => await _context.Objectives
                .Where(o => o.UserId == userId)
                .ToListAsync();

        // Los publicos de varias personas, lo mas reciente primero. El orden, el
        // cursor y el tope van en la consulta, no en memoria: ver FeedDeComunidad.
        public async Task<IEnumerable<Objective>> GetPublicFeedAsync(IEnumerable<int> userIds, int limit, DateTime? beforeDate, int? beforeId)
        {
            var ids = userIds.ToList();
            return await _context.Objectives
                .Include(o => o.User)
                .Where(o => ids.Contains(o.UserId) && !o.IsPrivate)
                .MasRecientesPrimero(beforeDate, beforeId)
                .Take(limit)
                .ToListAsync();
        }

        public Task<Objective> CreateAsync(Objective objective)
        {
            _context.Objectives.Add(objective);
            return Task.FromResult(objective);
        }

        public Task<Objective> UpdateAsync(Objective objective)
        {
            _context.Objectives.Update(objective);
            return Task.FromResult(objective);
        }

        public async Task<bool> DeleteAsync(int id)
        {
            var objective = await _context.Objectives.FindAsync(id);
            if (objective is null) return false;

            // Tasks.ObjectiveId no cascadea, asi que sin esto el DELETE choca
            // contra la FK en cuanto el objetivo tenga tareas. Se sueltan en vez
            // de borrarlas: ObjectiveId es opcional (la app admite tareas sin
            // objetivo) y el dialogo de borrado no avisa de perder tareas.
            var tasks = await _context.Tasks
                .Where(t => t.ObjectiveId == id)
                .ToListAsync();
            foreach (var task in tasks)
                task.ObjectiveId = null;

            _context.Objectives.Remove(objective);
            return true;
        }
    }
}
