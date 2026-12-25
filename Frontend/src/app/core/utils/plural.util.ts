/**
 * Texto de una cantidad de dias, con el singular puesto.
 *
 * La racha se pintaba como `{{ streak() }} días` en cuatro sitios (el panel y
 * estadisticas, dos veces cada uno), asi que el primer dia de una racha decia
 * "1 días". Es el detalle que delata que nadie miro la pantalla con los datos
 * en el caso de uno.
 *
 * Vive aqui y no como ternario repetido en las plantillas porque son cuatro
 * copias de la misma regla: la quinta vez que se escriba a mano, una se
 * olvidara.
 */
export function dias(cantidad: number): string {
  return cantidad === 1 ? '1 día' : `${cantidad} días`;
}
