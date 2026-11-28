using System.Globalization;
using Domain.Entities;
using Domain.Exceptions;

namespace Application.Common
{
    // El orden del feed de Comunidad y su cursor, en un solo lugar.
    //
    // Antes el feed ordenaba por estado (los logrados primero) y solo despues por
    // fecha. Con eso un logro de hace tres meses quedaba fijo arriba para siempre
    // y lo de hoy se enterraba debajo; peor aun, el tope de la pagina se gastaba
    // en logros viejos, asi que los objetivos en marcha de la gente que sigues no
    // aparecian NUNCA. Ahora el orden es cronologico puro y "Logrado" es solo una
    // insignia en la tarjeta.
    //
    // El filtro y el orden se arman como extension de IQueryable para que la MISMA
    // expresion corra en SQL (EF la traduce a COALESCE + ORDER BY, con el tope
    // dentro de la consulta) y en memoria en los tests, sin copiar la regla.
    public static class FeedDeComunidad
    {
        // Cuando "paso" algo con el objetivo: su ultima edicion o, si nunca se
        // edito, cuando se creo. No hay columna de "logrado el dia X", pero dar un
        // objetivo por terminado es un PUT, asi que mueve UpdatedAt y el logro
        // sube al tope, que es justo lo que se quiere mostrar.
        public static DateTime FechaDeActividad(Objective o) => o.UpdatedAt ?? o.CreatedAt;

        public static IQueryable<Objective> MasRecientesPrimero(
            this IQueryable<Objective> objetivos, DateTime? beforeDate, int? beforeId)
        {
            // El cursor es el par (fecha, id): dos objetivos pueden compartir la
            // misma fecha de actividad, y el id desempata para que entre una
            // pagina y la siguiente ninguno se repita ni se salte.
            if (beforeDate is not null && beforeId is not null)
                objetivos = objetivos.Where(o =>
                    (o.UpdatedAt ?? o.CreatedAt) < beforeDate
                    || ((o.UpdatedAt ?? o.CreatedAt) == beforeDate && o.Id < beforeId));

            return objetivos
                .OrderByDescending(o => o.UpdatedAt ?? o.CreatedAt)
                .ThenByDescending(o => o.Id);
        }

        // El cursor viaja como texto ISO y se interpreta SIEMPRE en UTC. Son dos
        // razones distintas: las columnas de instante son timestamptz y Npgsql
        // rechaza un DateTime que no sea Utc; y el JSON del backend puede salir
        // sin la Z final (ver fecha.util.ts en el front), asi que el texto que el
        // front nos devuelve tal cual lo recibio tiene que leerse como UTC y no
        // como hora local, que lo correria por el desfase de la zona.
        public static DateTime? CursorUtc(string? texto)
        {
            if (string.IsNullOrWhiteSpace(texto)) return null;

            if (!DateTime.TryParse(texto, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var fecha))
                throw new BusinessRuleException("El cursor del feed no es una fecha válida.");

            return DateTime.SpecifyKind(fecha, DateTimeKind.Utc);
        }
    }
}
