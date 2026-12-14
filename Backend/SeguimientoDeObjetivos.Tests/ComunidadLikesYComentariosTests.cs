using System.Security.Claims;
using Api.Controllers;
using Application.DTOs.Notifications;
using Application.DTOs.Objectives;
using Application.Interfaces.Repositories;
using Application.Interfaces.Services;
using Application.Services;
using Domain.Entities;
using Domain.Enums;
using Domain.Exceptions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace SeguimientoDeObjetivos.Tests;

// Likes y comentarios en Comunidad. Se arma el controller con los servicios
// REALES y solo los repositorios falsos, asi se prueba la regla completa: quien
// puede ver el objetivo, que admita reacciones y a quien le llega la alerta.
//
// Las negativas se comprueban como ForbiddenException y no como ForbidResult
// porque la regla de visibilidad se mudo del controller al servicio: el handler
// la convierte en 403 (ver GlobalExceptionHandlerTests). Asi el test falla
// tambien si alguien llama al servicio sin pasar por el controller.
public class ComunidadLikesYComentariosTests
{
    private const int Duenio = 1;
    private const int Amigo = 2;
    private const int Extranio = 3;

    private static Objective Objetivo(ObjectiveStatus estado = ObjectiveStatus.Completed, bool privado = false) =>
        new() { Id = 50, UserId = Duenio, Title = "Correr 10K", Status = estado, IsPrivate = privado };

    private sealed class Escenario
    {
        public SocialRepoEnMemoria Social { get; } = new();
        public AlertasAnotadas Alertas { get; } = new();
        public ObjectivesController Como(int userId) => _armar(userId);
        private readonly Func<int, ObjectivesController> _armar;

        public Escenario(Objective objetivo)
        {
            // El amigo sigue al dueño; el extraño no sigue a nadie.
            var follows = new SeguidosFijos(new Follow { FollowerId = Amigo, FollowingId = Duenio });
            var usuarios = new UserRepoFalso();
            var uow = new UnitOfWorkFalso();

            var objetivos = new ObjectiveService(new ObjectiveRepoFalso(objetivo), uow,
                new BadgeAwardFalso(), Alertas, follows, usuarios);
            var seguir = new FollowService(follows, usuarios, uow, Alertas);
            var social = new ObjectiveSocialService(Social, new ObjectiveRepoFalso(objetivo), usuarios, Alertas, uow, follows);

            _armar = userId => new ObjectivesController(objetivos, seguir, social)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext
                    {
                        User = new ClaimsPrincipal(new ClaimsIdentity(
                            new[] { new Claim(ClaimTypes.NameIdentifier, userId.ToString()) }, "test"))
                    }
                }
            };
        }
    }

    [Fact]
    public async Task Un_amigo_le_da_like_a_un_logro_y_al_duenio_le_llega_la_alerta()
    {
        var e = new Escenario(Objetivo());

        var respuesta = await e.Como(Amigo).Like(50);

        var resumen = (ObjectiveSocialDto)Assert.IsType<OkObjectResult>(respuesta.Result).Value!;
        Assert.Equal(1, resumen.LikeCount);
        Assert.True(resumen.LikedByMe);
        var alerta = Assert.Single(e.Alertas.Creadas);
        Assert.Equal(Duenio, alerta.UserId);
        Assert.Equal("objective_liked", alerta.Type);
    }

    // Un doble click no duplica el like ni la alerta.
    [Fact]
    public async Task Dar_like_dos_veces_cuenta_uno_solo()
    {
        var e = new Escenario(Objetivo());

        await e.Como(Amigo).Like(50);
        await e.Como(Amigo).Like(50);

        Assert.Single(e.Social.Likes);
        Assert.Single(e.Alertas.Creadas);
    }

    [Fact]
    public async Task Quien_no_sigue_al_duenio_no_puede_dar_like()
    {
        var e = new Escenario(Objetivo());

        await Assert.ThrowsAsync<ForbiddenException>(() => e.Como(Extranio).Like(50));

        Assert.Empty(e.Social.Likes);
        Assert.Empty(e.Alertas.Creadas);
    }

    // Tampoco puede leer los comentarios de algo que no podria ver.
    [Fact]
    public async Task Quien_no_sigue_al_duenio_no_puede_leer_los_comentarios()
    {
        var e = new Escenario(Objetivo());
        e.Social.AddComment(new ObjectiveComment { Id = 9, ObjectiveId = 50, UserId = Amigo, Content = "Hola" });

        await Assert.ThrowsAsync<ForbiddenException>(() => e.Como(Extranio).GetComments(50));
    }

    [Fact]
    public async Task Un_objetivo_privado_no_se_puede_comentar_aunque_lo_sigas()
    {
        var e = new Escenario(Objetivo(privado: true));

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            e.Como(Amigo).AddComment(50, new CreateObjectiveCommentDto { Content = "¡Bien!" }));

        Assert.Empty(e.Social.Comentarios);
    }

    // El dueño si entra a lo suyo aunque sea privado.
    [Fact]
    public async Task El_duenio_comenta_su_objetivo_privado()
    {
        var e = new Escenario(Objetivo(privado: true));

        await e.Como(Duenio).AddComment(50, new CreateObjectiveCommentDto { Content = "Anotado" });

        Assert.Single(e.Social.Comentarios);
    }

    // Antes solo se podia reaccionar a los logrados. El animo sirve justo cuando
    // la persona va a mitad de camino, asi que ahora tambien vale lo que esta en
    // marcha; el texto de la alerta es el que cambia.
    [Fact]
    public async Task Un_objetivo_en_marcha_admite_likes_con_otro_aviso()
    {
        var e = new Escenario(Objetivo(ObjectiveStatus.InProgress));

        var respuesta = await e.Como(Amigo).Like(50);

        var resumen = (ObjectiveSocialDto)Assert.IsType<OkObjectResult>(respuesta.Result).Value!;
        Assert.Equal(1, resumen.LikeCount);
        var alerta = Assert.Single(e.Alertas.Creadas);
        Assert.Equal("objective_liked", alerta.Type);
        Assert.Contains("cómo vas", alerta.Message);
        Assert.DoesNotContain("cumpliste", alerta.Message);
    }

    [Fact]
    public async Task Un_objetivo_en_marcha_se_puede_comentar()
    {
        var e = new Escenario(Objetivo(ObjectiveStatus.InProgress));

        await e.Como(Amigo).AddComment(50, new CreateObjectiveCommentDto { Content = "¡Vas bien!" });

        Assert.Single(e.Social.Comentarios);
        var alerta = Assert.Single(e.Alertas.Creadas);
        Assert.Contains("comentó tu objetivo", alerta.Message);
    }

    // Lo cancelado no se celebra ni se alienta: ahi no hay nada que decir.
    [Fact]
    public async Task Un_objetivo_cancelado_no_admite_reacciones()
    {
        var e = new Escenario(Objetivo(ObjectiveStatus.Cancelled));

        await Assert.ThrowsAsync<BusinessRuleException>(() => e.Como(Amigo).Like(50));
        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            e.Como(Amigo).AddComment(50, new CreateObjectiveCommentDto { Content = "Hola" }));
        Assert.Empty(e.Social.Likes);
        Assert.Empty(e.Social.Comentarios);
    }

    [Fact]
    public async Task Al_comentar_al_duenio_le_llega_la_alerta_con_el_texto()
    {
        var e = new Escenario(Objetivo());

        var respuesta = await e.Como(Amigo).AddComment(50, new CreateObjectiveCommentDto { Content = "  ¡Felicidades!  " });

        var comentario = (ObjectiveCommentDto)Assert.IsType<OkObjectResult>(respuesta.Result).Value!;
        Assert.Equal("¡Felicidades!", comentario.Content);
        var alerta = Assert.Single(e.Alertas.Creadas);
        Assert.Equal(Duenio, alerta.UserId);
        Assert.Equal("objective_comment", alerta.Type);
        Assert.Contains("¡Felicidades!", alerta.Message);
    }

    // El dueño puede contestar en su propio logro, pero no se manda una alerta a si mismo.
    [Fact]
    public async Task El_duenio_puede_comentar_lo_suyo_sin_alertarse()
    {
        var e = new Escenario(Objetivo());

        await e.Como(Duenio).AddComment(50, new CreateObjectiveCommentDto { Content = "¡Gracias!" });

        Assert.Single(e.Social.Comentarios);
        Assert.Empty(e.Alertas.Creadas);
    }

    [Fact]
    public async Task Un_comentario_ajeno_no_lo_borra_un_tercero_pero_si_el_duenio_del_objetivo()
    {
        var e = new Escenario(Objetivo());
        e.Social.AddComment(new ObjectiveComment { Id = 7, ObjectiveId = 50, UserId = Amigo, Content = "Hola" });

        await Assert.ThrowsAsync<ForbiddenException>(() => e.Como(Extranio).DeleteComment(7));
        Assert.Single(e.Social.Comentarios);

        Assert.IsType<NoContentResult>(await e.Como(Duenio).DeleteComment(7));
        Assert.Empty(e.Social.Comentarios);
    }

    // ── Aviso a los seguidores al lograr un objetivo ───────────

    private static UpdateObjectiveDto Completar(Objective o) =>
        new() { Title = o.Title, Status = ObjectiveStatus.Completed, ProgressPercentage = 100 };

    [Fact]
    public async Task Al_lograr_un_objetivo_publico_se_avisa_a_los_seguidores()
    {
        var objetivo = Objetivo(ObjectiveStatus.InProgress);
        var e = new Escenario(objetivo);

        await e.Como(Duenio).Update(50, Completar(objetivo));

        Assert.Contains(e.Alertas.Creadas, a => a.UserId == Amigo && a.Type == "friend_objective_completed");
    }

    [Fact]
    public async Task Al_lograr_un_objetivo_privado_no_se_avisa_a_nadie_mas()
    {
        var objetivo = Objetivo(ObjectiveStatus.InProgress, privado: true);
        var e = new Escenario(objetivo);

        await e.Como(Duenio).Update(50, Completar(objetivo));

        Assert.All(e.Alertas.Creadas, a => Assert.Equal(Duenio, a.UserId));
    }
}

internal sealed class SeguidosFijos : IFollowRepository
{
    private readonly List<Follow> _follows;
    public SeguidosFijos(params Follow[] follows) => _follows = follows.ToList();

    public Task<Follow?> GetAsync(int a, int b) =>
        Task.FromResult(_follows.FirstOrDefault(f => f.FollowerId == a && f.FollowingId == b));
    public Task<IEnumerable<Follow>> GetFollowersAsync(int userId) =>
        Task.FromResult<IEnumerable<Follow>>(_follows.Where(f => f.FollowingId == userId).ToList());

    public Task<Follow?> GetByIdAsync(int id) => throw new NotSupportedException();
    public Task<IEnumerable<Follow>> GetFollowingAsync(int userId) =>
        Task.FromResult<IEnumerable<Follow>>(_follows.Where(f => f.FollowerId == userId).ToList());
    public Task<Follow> CreateAsync(Follow follow) => throw new NotSupportedException();
    public Task<bool> DeleteAsync(int a, int b) => throw new NotSupportedException();
    public Task DeleteAllForUserAsync(int userId) => throw new NotSupportedException();
}

internal sealed class SocialRepoEnMemoria : IObjectiveSocialRepository
{
    public List<ObjectiveLike> Likes { get; } = new();
    public List<ObjectiveComment> Comentarios { get; } = new();

    public Task<ObjectiveLike?> GetLikeAsync(int objectiveId, int userId) =>
        Task.FromResult(Likes.FirstOrDefault(l => l.ObjectiveId == objectiveId && l.UserId == userId));
    public Task<Dictionary<int, int>> CountLikesAsync(IEnumerable<int> objectiveIds)
    {
        var ids = objectiveIds.ToList();
        return Task.FromResult(Likes.Where(l => ids.Contains(l.ObjectiveId))
            .GroupBy(l => l.ObjectiveId).ToDictionary(g => g.Key, g => g.Count()));
    }
    public Task<HashSet<int>> GetLikedByUserAsync(IEnumerable<int> objectiveIds, int userId)
    {
        var ids = objectiveIds.ToList();
        return Task.FromResult(Likes.Where(l => ids.Contains(l.ObjectiveId) && l.UserId == userId)
            .Select(l => l.ObjectiveId).ToHashSet());
    }
    public void AddLike(ObjectiveLike like) => Likes.Add(like);
    public void RemoveLike(ObjectiveLike like) => Likes.Remove(like);

    public Task<IEnumerable<ObjectiveComment>> GetCommentsAsync(int objectiveId) =>
        Task.FromResult<IEnumerable<ObjectiveComment>>(Comentarios.Where(c => c.ObjectiveId == objectiveId).ToList());
    public Task<Dictionary<int, int>> CountCommentsAsync(IEnumerable<int> ids) =>
        Task.FromResult(Comentarios.Where(c => ids.Contains(c.ObjectiveId))
            .GroupBy(c => c.ObjectiveId).ToDictionary(g => g.Key, g => g.Count()));
    public Task<ObjectiveComment?> GetCommentAsync(int id) =>
        Task.FromResult(Comentarios.FirstOrDefault(c => c.Id == id));
    public void AddComment(ObjectiveComment comment) => Comentarios.Add(comment);
    public void RemoveComment(ObjectiveComment comment) => Comentarios.Remove(comment);
    public Task<IEnumerable<ObjectiveComment>> GetCommentsByUserAsync(int userId) =>
        Task.FromResult<IEnumerable<ObjectiveComment>>(Comentarios.Where(c => c.UserId == userId).ToList());
    public Task<IEnumerable<int>> GetLikedObjectiveIdsAsync(int userId) =>
        Task.FromResult<IEnumerable<int>>(Likes.Where(l => l.UserId == userId).Select(l => l.ObjectiveId).ToList());
}

internal sealed class AlertasAnotadas : INotificationService
{
    public List<CreateNotificationDto> Creadas { get; } = new();

    public Task<NotificationDto> CreateAsync(CreateNotificationDto dto)
    {
        Creadas.Add(dto);
        return Task.FromResult(new NotificationDto());
    }

    public Task<IEnumerable<NotificationDto>> GetByUserIdAsync(int userId) => throw new NotSupportedException();
    public Task<IEnumerable<NotificationDto>> GetUnreadByUserIdAsync(int userId) => throw new NotSupportedException();
    public Task<IEnumerable<NotificationDto>> GetPageByUserIdAsync(int userId, int limit, int? beforeId) => throw new NotSupportedException();
    public Task<int> CountUnreadAsync(int userId) => throw new NotSupportedException();
    public Task<NotificationDto> GetByIdAsync(int id) => throw new NotSupportedException();
    public Task MarkAsReadAsync(int id) => throw new NotSupportedException();
    public Task<int> MarkAllAsReadAsync(int userId) => throw new NotSupportedException();
    public Task DeleteAsync(int id) => throw new NotSupportedException();
}
