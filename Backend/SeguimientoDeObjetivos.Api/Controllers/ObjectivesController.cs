using System.Linq;
using Application.Common;
using Application.DTOs.Objectives;
using Application.Interfaces.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers
{
    [Authorize]
    [ApiController]
    [Route("api/[controller]")]
    public class ObjectivesController : ApiControllerBase
    {
        private readonly IObjectiveService _objectiveService;
        private readonly IFollowService _followService;
        private readonly IObjectiveSocialService _socialService;

        public ObjectivesController(
            IObjectiveService objectiveService,
            IFollowService followService,
            IObjectiveSocialService socialService)
        {
            _objectiveService = objectiveService;
            _followService = followService;
            _socialService = socialService;
        }

        // Lo tuyo siempre; lo de otro, solo si lo sigues y el objetivo no es privado.
        //
        // Queda para GET {id}, que devuelve el objetivo entero. Likes y comentarios
        // ya NO preguntan aca: esa regla se mudo a ObjectiveSocialService, que la
        // impone el mismo y lanza ForbiddenException. Comprobarla en los dos sitios
        // costaba una consulta de seguidos de mas por peticion, y dejaba la
        // privacidad dependiendo de que cada endpoint nuevo se acordara de pedirla.
        private async Task<bool> PuedeVerAsync(int requesterId, ObjectiveDto objective)
            => objective.UserId == requesterId
            || (!objective.IsPrivate && await _followService.IsFollowingAsync(requesterId, objective.UserId));

        [HttpGet]
        public async Task<ActionResult<IEnumerable<ObjectiveDto>>> GetByUser([FromQuery] int userId)
        {
            var requesterId = RequesterId;
            if (requesterId != userId && !await _followService.IsFollowingAsync(requesterId, userId))
                return Forbid();

            var objectives = await _objectiveService.GetByUserIdAsync(userId);
            if (requesterId != userId)
                objectives = objectives.Where(o => !o.IsPrivate);

            return Ok(objectives);
        }

        [HttpGet("{id}")]
        public async Task<ActionResult<ObjectiveDto>> GetById(int id)
        {
            var objective = await _objectiveService.GetByIdAsync(id);
            if (!await PuedeVerAsync(RequesterId, objective)) return Forbid();

            return Ok(objective);
        }

        // ── Comunidad: likes y comentarios ─────────────────────

        // El feed de Comunidad: objetivos publicos de quienes sigues, con su dueño
        // y sus reacciones, en una sola peticion. Solo muestra lo del propio
        // usuario que pide, asi que no necesita mas control que el token.
        //
        // Lo mas reciente primero. Para la pagina siguiente se mandan beforeDate y
        // beforeId, que son los del ultimo item recibido; beforeDate va como texto
        // ISO y se lee en UTC (ver FeedDeComunidad.CursorUtc).
        [HttpGet("feed")]
        public async Task<ActionResult<IEnumerable<CommunityFeedItemDto>>> GetFeed(
            [FromQuery] int limit = 20,
            [FromQuery] string? beforeDate = null,
            [FromQuery] int? beforeId = null)
            => Ok(await _socialService.GetFeedAsync(
                RequesterId, limit, FeedDeComunidad.CursorUtc(beforeDate), beforeId));


        [HttpPut("{id}/like")]
        public async Task<ActionResult<ObjectiveSocialDto>> Like(int id)
            => await CambiarLike(id, true);

        [HttpDelete("{id}/like")]
        public async Task<ActionResult<ObjectiveSocialDto>> Unlike(int id)
            => await CambiarLike(id, false);

        private async Task<ActionResult<ObjectiveSocialDto>> CambiarLike(int id, bool liked)
            => Ok(await _socialService.SetLikeAsync(RequesterId, id, liked));

        [HttpGet("{id}/comments")]
        public async Task<ActionResult<IEnumerable<ObjectiveCommentDto>>> GetComments(int id)
            => Ok(await _socialService.GetCommentsAsync(RequesterId, id));

        [HttpPost("{id}/comments")]
        public async Task<ActionResult<ObjectiveCommentDto>> AddComment(int id, CreateObjectiveCommentDto dto)
            => Ok(await _socialService.AddCommentAsync(RequesterId, id, dto));

        // Quien lo escribio o el dueño del objetivo; lo decide el servicio.
        [HttpDelete("comments/{commentId}")]
        public async Task<IActionResult> DeleteComment(int commentId)
        {
            await _socialService.DeleteCommentAsync(RequesterId, commentId);
            return NoContent();
        }

        [HttpPost]
        public async Task<ActionResult<ObjectiveDto>> Create(CreateObjectiveDto dto)
        {
            var created = await _objectiveService.CreateAsync(RequesterId, dto);
            return CreatedAtAction(nameof(GetById), new { id = created.Id }, created);
        }

        [HttpPut("{id}")]
        public async Task<ActionResult<ObjectiveDto>> Update(int id, UpdateObjectiveDto dto)
        {
            var existing = await _objectiveService.GetByIdAsync(id);
            if (existing.UserId != RequesterId) return Forbid();

            return Ok(await _objectiveService.UpdateAsync(id, dto));
        }

        [HttpPut("{id}/primary")]
        public async Task<ActionResult<ObjectiveDto>> SetPrimary(int id, SetPrimaryObjectiveDto dto)
        {
            var requesterId = RequesterId;
            var existing = await _objectiveService.GetByIdAsync(id);
            if (existing.UserId != requesterId) return Forbid();

            return Ok(await _objectiveService.SetPrimaryAsync(requesterId, id, dto.IsPrimary));
        }

        [HttpPut("{id}/privacy")]
        public async Task<ActionResult<ObjectiveDto>> SetPrivate(int id, SetPrivateObjectiveDto dto)
        {
            var requesterId = RequesterId;
            var existing = await _objectiveService.GetByIdAsync(id);
            if (existing.UserId != requesterId) return Forbid();

            return Ok(await _objectiveService.SetPrivateAsync(requesterId, id, dto.IsPrivate));
        }

        [HttpDelete("{id}")]
        public async Task<IActionResult> Delete(int id)
        {
            var existing = await _objectiveService.GetByIdAsync(id);
            if (existing.UserId != RequesterId) return Forbid();

            await _objectiveService.DeleteAsync(id);
            return NoContent();
        }
    }
}
