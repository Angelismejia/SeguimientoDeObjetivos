using Application.Common;
using Application.DTOs.Objectives;
using Application.Interfaces.Repositories;
using Application.Services;
using Domain.Entities;
using Domain.Enums;
using Domain.Exceptions;

namespace SeguimientoDeObjetivos.Tests;

// El orden del feed de Comunidad y su paginacion por cursor.
//
// La regla vive en FeedDeComunidad como extension de IQueryable, asi que aqui
// corre la MISMA expresion que contra Postgres, solo que sobre una lista en
// memoria. Si alguien vuelve a ordenar por estado, estos tests se caen.
public class FeedDeComunidadTests
{
    private static readonly DateTime Base = new(2026, 11, 20, 12, 0, 0, DateTimeKind.Utc);

    private static Objective Objetivo(int id, int horasAtras, ObjectiveStatus estado, int duenio = 1) =>
        new()
        {
            Id = id,
            UserId = duenio,
            Title = $"Objetivo {id}",
            Status = estado,
            UpdatedAt = Base.AddHours(-horasAtras),
            User = new User { Id = duenio, Username = $"user{duenio}", Name = $"Usuario {duenio}" }
        };

    private static List<Objective> Ordenar(IEnumerable<Objective> objetivos, DateTime? beforeDate = null, int? beforeId = null)
        => objetivos.AsQueryable().MasRecientesPrimero(beforeDate, beforeId).ToList();

    // Lo que motivo el cambio: antes el logrado iba primero por ser logrado, y un
    // logro viejo se quedaba clavado arriba tapando lo de hoy.
    [Fact]
    public void Un_logro_viejo_no_le_gana_a_algo_de_hoy()
    {
        var logroViejo = Objetivo(1, horasAtras: 500, ObjectiveStatus.Completed);
        var enMarchaDeHoy = Objetivo(2, horasAtras: 1, ObjectiveStatus.InProgress);

        var orden = Ordenar(new[] { logroViejo, enMarchaDeHoy });

        Assert.Equal(new[] { 2, 1 }, orden.Select(o => o.Id));
    }

    [Fact]
    public void El_estado_no_decide_la_posicion()
    {
        var objetivos = new[]
        {
            Objetivo(1, horasAtras: 4, ObjectiveStatus.Pending),
            Objetivo(2, horasAtras: 3, ObjectiveStatus.Completed),
            Objetivo(3, horasAtras: 2, ObjectiveStatus.Cancelled),
            Objetivo(4, horasAtras: 1, ObjectiveStatus.InProgress)
        };

        var orden = Ordenar(objetivos);

        Assert.Equal(new[] { 4, 3, 2, 1 }, orden.Select(o => o.Id));
    }

    // Sin UpdatedAt manda CreatedAt: un objetivo recien creado es actividad nueva.
    [Fact]
    public void Un_objetivo_sin_editar_se_ordena_por_cuando_se_creo()
    {
        var editadoHaceRato = new Objective
        {
            Id = 1, UserId = 1, Title = "Viejo",
            CreatedAt = Base.AddHours(-100), UpdatedAt = Base.AddHours(-10)
        };
        var recienCreado = new Objective
        {
            Id = 2, UserId = 1, Title = "Nuevo",
            CreatedAt = Base.AddHours(-1), UpdatedAt = null
        };

        var orden = Ordenar(new[] { editadoHaceRato, recienCreado });

        Assert.Equal(new[] { 2, 1 }, orden.Select(o => o.Id));
    }

    [Fact]
    public void El_cursor_sigue_desde_el_ultimo_item_sin_repetirlo()
    {
        var objetivos = Enumerable.Range(1, 5)
            .Select(i => Objetivo(i, horasAtras: i, ObjectiveStatus.InProgress))
            .ToList();

        var primera = Ordenar(objetivos).Take(2).ToList();
        var ultimo = primera[^1];
        var segunda = Ordenar(objetivos, FeedDeComunidad.FechaDeActividad(ultimo), ultimo.Id);

        Assert.Equal(new[] { 1, 2 }, primera.Select(o => o.Id));
        Assert.Equal(new[] { 3, 4, 5 }, segunda.Select(o => o.Id));
    }

    // Dos objetivos con la misma fecha de actividad: sin el id en el cursor, el
    // segundo se repetiria en la pagina siguiente o se saltaria.
    [Fact]
    public void Con_la_misma_fecha_el_id_desempata_y_nada_se_repite()
    {
        var objetivos = new[]
        {
            Objetivo(10, horasAtras: 2, ObjectiveStatus.Completed),
            Objetivo(11, horasAtras: 2, ObjectiveStatus.InProgress),
            Objetivo(12, horasAtras: 5, ObjectiveStatus.Pending)
        };

        var primera = Ordenar(objetivos).Take(1).ToList();
        var ultimo = primera[^1];
        var segunda = Ordenar(objetivos, FeedDeComunidad.FechaDeActividad(ultimo), ultimo.Id);

        Assert.Equal(new[] { 11 }, primera.Select(o => o.Id));
        Assert.Equal(new[] { 10, 12 }, segunda.Select(o => o.Id));
    }

    // ── El cursor que llega por la URL ────────────────────────

    [Fact]
    public void El_cursor_sin_zona_se_lee_como_UTC()
    {
        var fecha = FeedDeComunidad.CursorUtc("2026-11-20T12:00:00");

        Assert.Equal(DateTimeKind.Utc, fecha!.Value.Kind);
        Assert.Equal(Base, fecha.Value);
    }

    [Fact]
    public void El_cursor_con_Z_tambien_queda_en_UTC()
    {
        var fecha = FeedDeComunidad.CursorUtc("2026-11-20T12:00:00Z");

        Assert.Equal(DateTimeKind.Utc, fecha!.Value.Kind);
        Assert.Equal(Base, fecha.Value);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Sin_cursor_se_pide_la_primera_pagina(string? texto)
    {
        Assert.Null(FeedDeComunidad.CursorUtc(texto));
    }

    [Fact]
    public void Un_cursor_que_no_es_fecha_se_rechaza()
    {
        Assert.Throws<BusinessRuleException>(() => FeedDeComunidad.CursorUtc("manana"));
    }

    // ── El feed completo, pasando por el servicio ─────────────

    private static ObjectiveSocialService Servicio(List<Objective> objetivos, out ObjetivosDelFeedFalso repo)
    {
        repo = new ObjetivosDelFeedFalso(objetivos);
        // El que pide (id 9) sigue al dueño 1.
        var follows = new SeguidosFijos(new Follow { FollowerId = 9, FollowingId = 1 });
        return new ObjectiveSocialService(new SocialRepoEnMemoria(), repo, new UserRepoFalso(),
            new AlertasAnotadas(), new UnitOfWorkFalso(), follows);
    }

    [Fact]
    public async Task Cada_item_trae_la_fecha_que_lo_ordena()
    {
        var objetivos = new List<Objective> { Objetivo(1, horasAtras: 3, ObjectiveStatus.Completed) };
        var servicio = Servicio(objetivos, out _);

        var item = (await servicio.GetFeedAsync(9, 20)).Single();

        Assert.Equal(Base.AddHours(-3), item.FeedDate);
        Assert.Equal(1, item.Objective.Id);
    }

    // El tope lo acota Paginacion: un ?limit=1000000 no puede bajar todo de una vez.
    [Fact]
    public async Task El_limite_que_llega_al_repositorio_queda_acotado()
    {
        var servicio = Servicio(new List<Objective> { Objetivo(1, 1, ObjectiveStatus.InProgress) }, out var repo);

        await servicio.GetFeedAsync(9, 1000000);

        Assert.Equal(Paginacion.Maximo, repo.UltimoLimite);
    }

    [Fact]
    public async Task El_cursor_llega_tal_cual_al_repositorio()
    {
        var servicio = Servicio(new List<Objective> { Objetivo(1, 1, ObjectiveStatus.InProgress) }, out var repo);

        await servicio.GetFeedAsync(9, 20, Base, 7);

        Assert.Equal(Base, repo.UltimoBeforeDate);
        Assert.Equal(7, repo.UltimoBeforeId);
    }

    // Sin seguidos no se consulta nada: el feed vacio no cuesta una query.
    [Fact]
    public async Task Quien_no_sigue_a_nadie_recibe_un_feed_vacio()
    {
        var repo = new ObjetivosDelFeedFalso(new List<Objective> { Objetivo(1, 1, ObjectiveStatus.Completed) });
        var servicio = new ObjectiveSocialService(new SocialRepoEnMemoria(), repo, new UserRepoFalso(),
            new AlertasAnotadas(), new UnitOfWorkFalso(), new SeguidosFijos());

        Assert.Empty(await servicio.GetFeedAsync(9, 20));
        Assert.Equal(0, repo.Consultas);
    }
}

// Repositorio en memoria que aplica la regla real de orden y cursor, y anota con
// que argumentos lo llamaron.
internal sealed class ObjetivosDelFeedFalso : IObjectiveRepository
{
    private readonly List<Objective> _objetivos;
    public ObjetivosDelFeedFalso(List<Objective> objetivos) => _objetivos = objetivos;

    public int Consultas { get; private set; }
    public int UltimoLimite { get; private set; }
    public DateTime? UltimoBeforeDate { get; private set; }
    public int? UltimoBeforeId { get; private set; }

    public Task<IEnumerable<Objective>> GetPublicFeedAsync(IEnumerable<int> userIds, int limit, DateTime? beforeDate, int? beforeId)
    {
        Consultas++;
        UltimoLimite = limit;
        UltimoBeforeDate = beforeDate;
        UltimoBeforeId = beforeId;

        var ids = userIds.ToList();
        return Task.FromResult<IEnumerable<Objective>>(_objetivos.AsQueryable()
            .Where(o => ids.Contains(o.UserId) && !o.IsPrivate)
            .MasRecientesPrimero(beforeDate, beforeId)
            .Take(limit)
            .ToList());
    }

    public Task<Objective?> GetByIdAsync(int id) =>
        Task.FromResult(_objetivos.FirstOrDefault(o => o.Id == id));
    public Task<IEnumerable<Objective>> GetByUserIdAsync(int userId) => throw new NotSupportedException();
    public Task<Objective> CreateAsync(Objective o) => throw new NotSupportedException();
    public Task<Objective> UpdateAsync(Objective o) => throw new NotSupportedException();
    public Task<bool> DeleteAsync(int id) => throw new NotSupportedException();
}
