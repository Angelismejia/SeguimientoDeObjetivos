import { fechaDelBackend, tiempoRelativo } from './fecha.util';

describe('fechaDelBackend', () => {
  it('lee como UTC una marca de tiempo sin zona, que es como la manda el backend', () => {
    const fecha = fechaDelBackend('2026-09-30T20:40:05');

    expect(fecha.toISOString()).toBe('2026-09-30T20:40:05.000Z');
  });

  it('respeta la zona cuando el texto ya la trae', () => {
    expect(fechaDelBackend('2026-09-30T20:40:05Z').toISOString())
      .toBe('2026-09-30T20:40:05.000Z');

    expect(fechaDelBackend('2026-09-30T16:40:05-04:00').toISOString())
      .toBe('2026-09-30T20:40:05.000Z');
  });

  // Una fecha suelta es un dia, no un instante: si le agregaramos zona se correria.
  it('no toca una fecha sin hora', () => {
    expect(fechaDelBackend('2026-09-30').toISOString())
      .toBe('2026-09-30T00:00:00.000Z');
  });

  it('deja pasar un Date que ya viene armado', () => {
    const original = new Date('2026-09-30T20:40:05Z');

    expect(fechaDelBackend(original)).toBe(original);
  });
});

describe('tiempoRelativo', () => {
  const ahora = new Date('2026-11-20T12:00:00Z');
  const hace = (ms: number) => new Date(ahora.getTime() - ms);

  const SEGUNDO = 1000;
  const MINUTO = 60 * SEGUNDO;
  const HORA = 60 * MINUTO;
  const DIA = 24 * HORA;

  it('dice "ahora mismo" en el primer minuto', () => {
    expect(tiempoRelativo(hace(0), ahora)).toBe('ahora mismo');
    expect(tiempoRelativo(hace(59 * SEGUNDO), ahora)).toBe('ahora mismo');
  });

  // El reloj del navegador puede ir detras del del servidor.
  it('trata una fecha futura como recien pasada', () => {
    expect(tiempoRelativo(new Date(ahora.getTime() + 5 * SEGUNDO), ahora)).toBe('ahora mismo');
  });

  it('cuenta minutos y horas en singular y plural', () => {
    expect(tiempoRelativo(hace(MINUTO), ahora)).toBe('hace 1 minuto');
    expect(tiempoRelativo(hace(5 * MINUTO), ahora)).toBe('hace 5 minutos');
    expect(tiempoRelativo(hace(HORA), ahora)).toBe('hace 1 hora');
    expect(tiempoRelativo(hace(3 * HORA), ahora)).toBe('hace 3 horas');
  });

  it('usa "ayer" para el dia anterior', () => {
    expect(tiempoRelativo(hace(DIA), ahora)).toBe('ayer');
    expect(tiempoRelativo(hace(2 * DIA), ahora)).toBe('hace 2 días');
  });

  // A partir de una semana el relativo no orienta: la tarjeta muestra la fecha.
  it('devuelve null a partir de los 7 dias', () => {
    expect(tiempoRelativo(hace(6 * DIA), ahora)).toBe('hace 6 días');
    expect(tiempoRelativo(hace(7 * DIA), ahora)).toBeNull();
    expect(tiempoRelativo(hace(60 * DIA), ahora)).toBeNull();
  });
});
