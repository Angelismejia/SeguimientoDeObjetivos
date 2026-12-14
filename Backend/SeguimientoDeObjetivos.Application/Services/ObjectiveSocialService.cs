using Application.Common;
using Application.DTOs.Follows;
using Application.DTOs.Notifications;
using Application.DTOs.Objectives;
using Application.Interfaces;
using Application.Interfaces.Repositories;
using Application.Interfaces.Services;
using Domain.Entities;
using Domain.Enums;
using Domain.Exceptions;

namespace Application.Services
{
    public class ObjectiveSocialService : IObjectiveSocialService
    {
        private const int LargoDelExtracto = 80;

        private readonly IObjectiveSocialRepository _socialRepository;
        private readonly IObjectiveRepository _objectiveRepository;
        private readonly IUserRepository _userRepository;
        private readonly INotificationService _notificationService;
        private readonly IUnitOfWork _unitOfWork;
        private readonly IFollowRepository _followRepository;

        public ObjectiveSocialService(
            IObjectiveSocialRepository socialRepository,
            IObjectiveRepository objectiveRepository,
            IUserRepository userRepository,
            INotificationService notificationService,
            IUnitOfWork unitOfWork,
            IFollowRepository followRepository)
        {
            _socialRepository = socialRepository;
            _objectiveRepository = objectiveRepository;
            _userRepository = userRepository;
            _notificationService = notificationService;
            _unitOfWork = unitOfWork;
            _followRepository = followRepository;
        }

        // Todo el feed en una sola consulta. Antes el front pedia los objetivos y
        // los likes de cada persona seguida por separado: con 50 seguidos eran 100
        // peticiones. La regla de visibilidad es la misma que en GET api/objectives:
        // solo de quienes sigues, y nunca los privados.
        //
        // Se pagina por cursor, igual que el diario y las alertas: beforeDate +
        // beforeId son la fecha y el id del ULTIMO item que el front ya tiene. El
        // orden lo pone FeedDeComunidad, no este metodo.
        public async Task<IEnumerable<CommunityFeedItemDto>> GetFeedAsync(
            int requesterId, int limit, DateTime? beforeDate = null, int? beforeId = null)
        {
            var seguidos = (await _followRepository.GetFollowingAsync(requesterId))
                .Select(f => f.FollowingId)
                .ToList();
            if (seguidos.Count == 0) return Enumerable.Empty<CommunityFeedItemDto>();

            var objetivos = (await _objectiveRepository.GetPublicFeedAsync(
                seguidos, Paginacion.Limite(limit), beforeDate, beforeId)).ToList();
            var social = (await GetSummariesAsync(requesterId, objetivos.Select(o => o.Id)))
                .ToDictionary(s => s.ObjectiveId);

            return objetivos.Select(o => new CommunityFeedItemDto
            {
                Objective = ObjectiveService.ToDto(o),
                Owner = new UserSummaryDto
                {
                    Id = o.User.Id,
                    Username = o.User.Username,
                    Name = o.User.Name,
                    ProfilePhotoUrl = o.User.ProfilePhotoUrl
                },
                Social = social[o.Id],
                FeedDate = FeedDeComunidad.FechaDeActividad(o)
            }).ToList();
        }

        public async Task<IEnumerable<ObjectiveSocialDto>> GetSummariesAsync(int requesterId, IEnumerable<int> objectiveIds)
        {
            var ids = objectiveIds.Distinct().ToList();
            if (ids.Count == 0) return Enumerable.Empty<ObjectiveSocialDto>();

            // Tres consultas que devuelven numeros e ids, no filas. Antes se traian
            // TODOS los likes de la pagina y despues, por cada objetivo, se recorria
            // la lista entera dos veces (Count + Any): O(n*m) en memoria para algo
            // que la base resuelve con un GROUP BY.
            var likes = await _socialRepository.CountLikesAsync(ids);
            var mios = await _socialRepository.GetLikedByUserAsync(ids, requesterId);
            var comentarios = await _socialRepository.CountCommentsAsync(ids);

            return ids.Select(id => new ObjectiveSocialDto
            {
                ObjectiveId = id,
                LikeCount = likes.TryGetValue(id, out var cuantos) ? cuantos : 0,
                LikedByMe = mios.Contains(id),
                CommentCount = comentarios.TryGetValue(id, out var n) ? n : 0
            }).ToList();
        }

        // Idempotente: dar like dos veces o quitar uno que no estaba no es un error,
        // asi un doble click no le muestra nada raro al usuario.
        public async Task<ObjectiveSocialDto> SetLikeAsync(int requesterId, int objectiveId, bool liked)
        {
            var objective = await ObjetivoQueAdmiteReaccionesAsync(objectiveId, requesterId);
            var existente = await _socialRepository.GetLikeAsync(objectiveId, requesterId);

            if (liked && existente is null)
            {
                _socialRepository.AddLike(new ObjectiveLike { ObjectiveId = objectiveId, UserId = requesterId });
                await _unitOfWork.SaveChangesAsync();
                await AvisarAlDuenioAsync(objective, requesterId, nombre => new CreateNotificationDto
                {
                    UserId = objective.UserId,
                    Title = EsLogro(objective) ? "¡Le gustó tu logro!" : "¡Te están apoyando!",
                    Message = EsLogro(objective)
                        ? $"A {nombre} le gustó que cumpliste \"{objective.Title}\"."
                        : $"A {nombre} le gusta cómo vas con \"{objective.Title}\".",
                    Type = "objective_liked"
                });
            }
            else if (!liked && existente is not null)
            {
                _socialRepository.RemoveLike(existente);
                await _unitOfWork.SaveChangesAsync();
            }

            return (await GetSummariesAsync(requesterId, new[] { objectiveId })).Single();
        }

        public async Task<IEnumerable<ObjectiveCommentDto>> GetCommentsAsync(int requesterId, int objectiveId)
        {
            await ObjetivoVisibleAsync(objectiveId, requesterId);
            var comentarios = await _socialRepository.GetCommentsAsync(objectiveId);
            return comentarios.Select(ToDto);
        }

        public async Task<ObjectiveCommentDto> AddCommentAsync(int requesterId, int objectiveId, CreateObjectiveCommentDto dto)
        {
            var contenido = (dto.Content ?? string.Empty).Trim();
            if (contenido.Length == 0)
                throw new BusinessRuleException("El comentario no puede estar vacío.");

            var objective = await ObjetivoQueAdmiteReaccionesAsync(objectiveId, requesterId);
            var autor = await _userRepository.GetByIdAsync(requesterId);
            if (autor is null) throw new NotFoundException("User", requesterId);

            var comentario = new ObjectiveComment
            {
                ObjectiveId = objectiveId,
                UserId = requesterId,
                Content = contenido,
                User = autor
            };
            _socialRepository.AddComment(comentario);
            await _unitOfWork.SaveChangesAsync();

            await AvisarAlDuenioAsync(objective, requesterId, nombre => new CreateNotificationDto
            {
                UserId = objective.UserId,
                Title = "Nuevo comentario",
                Message = EsLogro(objective)
                    ? $"{nombre} comentó tu logro \"{objective.Title}\": \"{Extracto(contenido)}\""
                    : $"{nombre} comentó tu objetivo \"{objective.Title}\": \"{Extracto(contenido)}\"",
                Type = "objective_comment"
            });

            return ToDto(comentario);
        }

        // Lo puede borrar quien lo escribio o el dueño del objetivo (es su logro:
        // puede limpiar lo que no quiere que se vea ahi).
        public async Task DeleteCommentAsync(int requesterId, int commentId)
        {
            var comentario = await _socialRepository.GetCommentAsync(commentId);
            if (comentario is null) throw new NotFoundException("ObjectiveComment", commentId);

            if (comentario.UserId != requesterId)
            {
                var objetivo = await _objectiveRepository.GetByIdAsync(comentario.ObjectiveId);
                if (objetivo is null) throw new NotFoundException("Objective", comentario.ObjectiveId);
                if (objetivo.UserId != requesterId)
                    throw new ForbiddenException("Solo puedes borrar tus comentarios o los que están en tus objetivos.");
            }

            _socialRepository.RemoveComment(comentario);
            await _unitOfWork.SaveChangesAsync();
        }

        public async Task<IEnumerable<ObjectiveCommentDto>> GetCommentsByUserAsync(int userId)
            => (await _socialRepository.GetCommentsByUserAsync(userId)).Select(ToDto).ToList();

        public Task<IEnumerable<int>> GetLikedObjectiveIdsAsync(int userId)
            => _socialRepository.GetLikedObjectiveIdsAsync(userId);

        // Quien puede VER un objetivo: lo tuyo siempre; lo de otro, solo si lo
        // sigues y el objetivo no es privado. La misma regla que GET api/objectives.
        //
        // Vive aca y no en el controller a proposito. Antes el controller la
        // comprobaba y el servicio aceptaba cualquier objectiveId que le pasaran:
        // funcionaba, pero la privacidad dependia de que CADA endpoint se acordara
        // de preguntar. Ahora no se puede llamar a este servicio sin pasar por ella.
        private async Task<Objective> ObjetivoVisibleAsync(int objectiveId, int requesterId)
        {
            var objective = await _objectiveRepository.GetByIdAsync(objectiveId);
            if (objective is null) throw new NotFoundException("Objective", objectiveId);

            if (objective.UserId == requesterId) return objective;

            var loSigue = await _followRepository.GetAsync(requesterId, objective.UserId) is not null;
            if (objective.IsPrivate || !loSigue)
                throw new ForbiddenException("No tienes acceso a este objetivo.");

            return objective;
        }

        // Se puede reaccionar a cualquier objetivo que siga vivo, no solo a los
        // logrados: felicitar algo ya terminado es simpatico, pero el animo sirve
        // justo cuando la persona va a mitad de camino. Un objetivo cancelado no
        // admite nada: no hay nada que celebrar ni que alentar ahi.
        private async Task<Objective> ObjetivoQueAdmiteReaccionesAsync(int objectiveId, int requesterId)
        {
            var objective = await ObjetivoVisibleAsync(objectiveId, requesterId);
            if (objective.Status == ObjectiveStatus.Cancelled)
                throw new BusinessRuleException("No se puede reaccionar a un objetivo cancelado.");
            return objective;
        }

        private static bool EsLogro(Objective o) => o.Status == ObjectiveStatus.Completed;

        // Nadie recibe una alerta por reaccionar a lo suyo.
        private async Task AvisarAlDuenioAsync(Objective objective, int requesterId, Func<string, CreateNotificationDto> armar)
        {
            if (objective.UserId == requesterId) return;
            var quien = await _userRepository.GetByIdAsync(requesterId);
            await _notificationService.CreateAsync(armar(quien?.Name ?? "Alguien"));
        }

        private static string Extracto(string texto)
            => texto.Length <= LargoDelExtracto ? texto : texto[..LargoDelExtracto].TrimEnd() + "…";

        private static ObjectiveCommentDto ToDto(ObjectiveComment c) => new()
        {
            Id = c.Id,
            ObjectiveId = c.ObjectiveId,
            UserId = c.UserId,
            Username = c.User?.Username ?? string.Empty,
            Name = c.User?.Name ?? string.Empty,
            ProfilePhotoUrl = c.User?.ProfilePhotoUrl,
            Content = c.Content,
            CreatedAt = c.CreatedAt
        };
    }
}
