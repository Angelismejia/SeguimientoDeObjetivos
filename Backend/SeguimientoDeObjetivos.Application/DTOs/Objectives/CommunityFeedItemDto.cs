using Application.DTOs.Follows;

namespace Application.DTOs.Objectives
{
    /// <summary>Un objetivo del feed de Comunidad, con su dueño y sus reacciones.</summary>
    public class CommunityFeedItemDto
    {
        public ObjectiveDto Objective { get; set; } = null!;
        public UserSummaryDto Owner { get; set; } = null!;
        public ObjectiveSocialDto Social { get; set; } = null!;

        /// <summary>
        /// Cuando paso algo con este objetivo. Es lo que ordena el feed, lo que la
        /// tarjeta muestra como "hace 2 h" y la mitad del cursor para pedir la
        /// pagina siguiente (la otra mitad es el Id del objetivo).
        /// </summary>
        public DateTime FeedDate { get; set; }
    }
}
