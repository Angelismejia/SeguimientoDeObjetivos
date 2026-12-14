using Application.DTOs.Objectives;

namespace Application.Interfaces.Services
{
    /// <summary>
    /// Likes y comentarios en los objetivos de la comunidad.
    ///
    /// Todo metodo que toque UN objetivo recibe el requesterId y comprueba el mismo
    /// permiso que GET api/objectives/{id}: lo tuyo siempre, lo de otro solo si lo
    /// sigues y no es privado. Si no, lanza ForbiddenException (403). Esa regla
    /// vivia en el controller y el servicio aceptaba cualquier id que le dieran.
    /// </summary>
    public interface IObjectiveSocialService
    {
        Task<IEnumerable<CommunityFeedItemDto>> GetFeedAsync(int requesterId, int limit, DateTime? beforeDate = null, int? beforeId = null);
        Task<IEnumerable<ObjectiveSocialDto>> GetSummariesAsync(int requesterId, IEnumerable<int> objectiveIds);
        Task<ObjectiveSocialDto> SetLikeAsync(int requesterId, int objectiveId, bool liked);
        Task<IEnumerable<ObjectiveCommentDto>> GetCommentsAsync(int requesterId, int objectiveId);
        Task<ObjectiveCommentDto> AddCommentAsync(int requesterId, int objectiveId, CreateObjectiveCommentDto dto);
        Task DeleteCommentAsync(int requesterId, int commentId);
        Task<IEnumerable<ObjectiveCommentDto>> GetCommentsByUserAsync(int userId);
        Task<IEnumerable<int>> GetLikedObjectiveIdsAsync(int userId);
    }
}
