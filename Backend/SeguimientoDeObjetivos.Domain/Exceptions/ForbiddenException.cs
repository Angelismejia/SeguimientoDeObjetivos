namespace Domain.Exceptions
{
    /// <summary>
    /// Lo que se pide existe, pero no es de quien lo pide ni se le permite verlo:
    /// el objetivo privado de otra persona, el de alguien a quien no sigue, un
    /// comentario ajeno que quiere borrar.
    ///
    /// Se separa de <see cref="BusinessRuleException"/> porque no es lo mismo: esa
    /// es "lo que pediste no se puede hacer" (400) y esta es "no te toca a ti"
    /// (403). Y se separa de <see cref="NotFoundException"/> a proposito, aunque
    /// un 404 esconderia mejor que el recurso existe: dentro de la app el id sale
    /// siempre de una lista que el propio backend filtro, asi que un 403 aqui
    /// significa que algo se pidio por fuera de la interfaz.
    ///
    /// Existe para que la regla de visibilidad pueda vivir en el SERVICIO. Antes
    /// vivia solo en el controller, que devolvia Forbid() a mano; el servicio
    /// aceptaba cualquier objectiveId, asi que el dia que alguien lo llamara desde
    /// otro sitio —el hub, un job, un controller nuevo— la privacidad se perdia
    /// sin que nada fallara.
    /// </summary>
    public class ForbiddenException : Exception
    {
        public ForbiddenException(string message) : base(message) { }
    }
}
