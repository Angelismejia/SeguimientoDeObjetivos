using Application.DTOs.Users;
using Application.Interfaces.Repositories;
using Application.Services;
using Domain.Entities;
using Domain.Exceptions;
using Infrastructure.Common;
using Microsoft.Extensions.Configuration;

namespace SeguimientoDeObjetivos.Tests;

// Antes toda la app usaba UNA zona (AppTimeZone) para decidir que dia es "hoy":
// a alguien en otra zona la racha se le cortaba o estiraba un dia y los
// recordatorios le llegaban a la hora de la app, no a la suya.
public class ZonaHorariaDelUsuarioTests
{
    private static AppClock Reloj() => new(new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["AppTimeZone"] = "America/Guatemala" })
        .Build());

    [Fact]
    public void Cada_usuario_tiene_su_propio_hoy()
    {
        // UTC+14 y UTC-11: 25 horas de diferencia, asi que siempre estan en dias distintos.
        var reloj = Reloj();

        var kiribati = reloj.TodayIn("Pacific/Kiritimati");
        var samoa = reloj.TodayIn("Pacific/Pago_Pago");

        Assert.Equal(TimeSpan.FromDays(1), kiribati - samoa);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Zona/Inventada")]
    public void Sin_zona_o_con_una_que_no_existe_se_usa_la_de_la_app(string? zona)
    {
        var reloj = Reloj();

        Assert.Equal(reloj.Today, reloj.TodayIn(zona));
    }

    [Fact]
    public void El_inicio_del_dia_del_usuario_se_pasa_a_UTC_con_su_zona()
    {
        // Argentina no tiene horario de verano: siempre UTC-3.
        var medianoche = new DateTime(2026, 11, 10);

        var utc = Reloj().ToUtc(medianoche, "America/Argentina/Buenos_Aires");

        Assert.Equal(new DateTime(2026, 11, 10, 3, 0, 0), utc);
    }

    [Fact]
    public async Task Se_guarda_una_zona_valida()
    {
        var repo = new AjustesEnMemoria();
        var servicio = new UserSettingService(repo, new UnitOfWorkFalso());

        await servicio.UpdateTimeZoneAsync(1, new TimeZoneDto { TimeZone = "Europe/Madrid" });

        Assert.Equal("Europe/Madrid", repo.Guardado?.TimeZone);
    }

    [Fact]
    public async Task Una_zona_inventada_se_rechaza()
    {
        var repo = new AjustesEnMemoria();
        var servicio = new UserSettingService(repo, new UnitOfWorkFalso());

        await Assert.ThrowsAsync<BusinessRuleException>(
            () => servicio.UpdateTimeZoneAsync(1, new TimeZoneDto { TimeZone = "Marte/Olympus" }));
        Assert.Null(repo.Guardado?.TimeZone);
    }

    private sealed class AjustesEnMemoria : IUserSettingRepository
    {
        public UserSetting? Guardado { get; private set; }

        public Task<UserSetting?> GetByUserIdAsync(int userId) => Task.FromResult(Guardado);

        public Task<UserSetting> CreateAsync(UserSetting setting)
        {
            Guardado = setting;
            return Task.FromResult(setting);
        }

        public Task<UserSetting> UpdateAsync(UserSetting setting)
        {
            Guardado = setting;
            return Task.FromResult(setting);
        }
    }
}
