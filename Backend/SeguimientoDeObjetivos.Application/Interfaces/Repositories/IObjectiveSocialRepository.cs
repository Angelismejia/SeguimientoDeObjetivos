using Domain.Entities;

namespace Application.Interfaces.Repositories
{
    public interface IObjectiveSocialRepository
    {
        Task<ObjectiveLike?> GetLikeAsync(int objectiveId, int userId);
        Task<Dictionary<int, int>> CountLikesAsync(IEnumerable<int> objectiveIds);
        Task<HashSet<int>> GetLikedByUserAsync(IEnumerable<int> objectiveIds, int userId);
        void AddLike(ObjectiveLike like);
        void RemoveLike(ObjectiveLike like);

        Task<IEnumerable<ObjectiveComment>> GetCommentsAsync(int objectiveId);
        Task<Dictionary<int, int>> CountCommentsAsync(IEnumerable<int> objectiveIds);
        Task<ObjectiveComment?> GetCommentAsync(int id);
        void AddComment(ObjectiveComment comment);
        void RemoveComment(ObjectiveComment comment);

        Task<IEnumerable<ObjectiveComment>> GetCommentsByUserAsync(int userId);
        Task<IEnumerable<int>> GetLikedObjectiveIdsAsync(int userId);
    }
}
