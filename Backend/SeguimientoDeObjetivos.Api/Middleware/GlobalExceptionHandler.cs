using Domain.Exceptions;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace Api.Middleware
{
    public class GlobalExceptionHandler : IExceptionHandler
    {
        private readonly ILogger<GlobalExceptionHandler> _logger;

        public GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger)
        {
            _logger = logger;
        }

        public async ValueTask<bool> TryHandleAsync(
            HttpContext httpContext,
            Exception exception,
            CancellationToken cancellationToken)
        {
            if (exception is NotFoundException notFound)
            {
                httpContext.Response.StatusCode = StatusCodes.Status404NotFound;
                await httpContext.Response.WriteAsJsonAsync(new ProblemDetails
                {
                    Status = StatusCodes.Status404NotFound,
                    Title = "Not Found",
                    Detail = notFound.Message
                }, cancellationToken);
                return true;
            }

            // 403, no 400: el recurso existe y la peticion esta bien formada, lo que
            // falla es que no le toca a quien pregunta. El mensaje tambien esta
            // escrito para leerse, asi que viaja igual que el de una regla.
            if (exception is ForbiddenException forbidden)
            {
                httpContext.Response.StatusCode = StatusCodes.Status403Forbidden;
                await httpContext.Response.WriteAsJsonAsync(new ProblemDetails
                {
                    Status = StatusCodes.Status403Forbidden,
                    Title = "Forbidden",
                    Detail = forbidden.Message
                }, cancellationToken);
                return true;
            }

            // Solo el mensaje de una regla de negocio se le devuelve al cliente:
            // esta escrito para que lo lea una persona. Antes esta rama atrapaba
            // cualquier InvalidOperationException, y como EF Core lanza una
            // cuando SQL Server no responde, un arranque en frio de la BD
            // contestaba 400 con el texto interno de EF metido en el Detail.
            if (exception is BusinessRuleException businessError)
            {
                httpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
                await httpContext.Response.WriteAsJsonAsync(new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = "Bad Request",
                    Detail = businessError.Message
                }, cancellationToken);
                return true;
            }

            _logger.LogError(exception, "Error no manejado: {Message}", exception.Message);

            httpContext.Response.StatusCode = StatusCodes.Status500InternalServerError;
            await httpContext.Response.WriteAsJsonAsync(new ProblemDetails
            {
                Status = StatusCodes.Status500InternalServerError,
                Title = "Internal Server Error",
                Detail = "Ocurrio un error inesperado. Intenta de nuevo mas tarde."
            }, cancellationToken);

            return true;
        }
    }
}
