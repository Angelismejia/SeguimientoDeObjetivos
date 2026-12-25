import { describe, it, expect } from 'vitest';
import { dias } from './plural.util';

describe('dias', () => {
  // El bug real: el primer dia de una racha la pantalla decia "1 días".
  it('usa el singular cuando es un solo dia', () => {
    expect(dias(1)).toBe('1 día');
  });

  it('usa el plural para cero, que es lo que se ve sin racha', () => {
    expect(dias(0)).toBe('0 días');
  });

  it('usa el plural a partir de dos', () => {
    expect(dias(2)).toBe('2 días');
    expect(dias(30)).toBe('30 días');
  });
});
