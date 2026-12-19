import { isoDate, presetRange } from './dates';

describe('atajos de fecha', () => {
  it('usa la fecha local, no la UTC', () => {
    expect(isoDate(new Date(2026, 0, 5, 23, 30))).toBe('2026-01-05');
  });

  it('la semana va de lunes a hoy, también cuando hoy es domingo o lunes', () => {
    expect(presetRange('week', new Date(2026, 11, 20))).toEqual({ from: '2026-12-14', to: '2026-12-20' });
    expect(presetRange('week', new Date(2026, 11, 14))).toEqual({ from: '2026-12-14', to: '2026-12-14' });
  });

  it('el mes empieza el día 1, aunque la semana cruce de mes', () => {
    expect(presetRange('month', new Date(2026, 11, 3))).toEqual({ from: '2026-12-01', to: '2026-12-03' });
    expect(presetRange('week', new Date(2026, 11, 3))).toEqual({ from: '2026-11-30', to: '2026-12-03' });
    expect(presetRange('today', new Date(2026, 11, 3))).toEqual({ from: '2026-12-03', to: '2026-12-03' });
  });
});
