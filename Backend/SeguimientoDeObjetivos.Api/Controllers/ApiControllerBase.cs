using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers
{
    /// <summary>
    /// Lo que todo controller de la API necesita saber: quien esta pidiendo.
    ///
    /// Estaba copiado en diez controllers, y en MessagesController ni siquiera
    /// como propiedad, sino repetido dentro de tres endpoints. Es la linea de la
    /// que cuelga toda la comprobacion de propiedad —"¿estos datos son tuyos?"—,
    /// asi que tenerla en un solo sitio importa bastante mas que el tecleo que
    /// ahorra: si algun dia hay que cambiar el claim, se cambia una vez.
    ///
    /// No lleva [Authorize] a proposito, aunque los atributos se heredan. Cada
    /// controller declara el suyo para que se vea al abrirlo, y para que
    /// ControllersProtegenPropiedadTests siga contando los [Authorize] de los
    /// controllers de verdad en vez de darlos por buenos desde aca.
    /// </summary>
    public abstract class ApiControllerBase : ControllerBase
    {
        /// <summary>
        /// El id del usuario que manda el token.
        ///
        /// Se parsea sin red: el claim lo pone AuthService al firmar, y cuando la
        /// peticion llega hasta aca el middleware ya comprobo la firma, la fecha y
        /// el sello de sesion (ver Program.cs). Si no hubiera claim, no habria
        /// peticion.
        /// </summary>
        protected int RequesterId => int.Parse(User.FindFirst(ClaimTypes.NameIdentifier)!.Value);
    }
}
