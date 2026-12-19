/** Atajos de un filtro de rango de fechas. */
export type DatePreset = 'today' | 'week' | 'month';

export const DATE_PRESETS: readonly DatePreset[] = ['today', 'week', 'month'];

/** Fecha local (no UTC) como la espera un <input type="date">: AAAA-MM-DD. */
export function isoDate(date: Date): string {
  const pad = (n: number) => String(n).padStart(2, '0');
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}`;
}

/** Desde y hasta de un atajo: hoy, la semana (de lunes a hoy) o el mes (del día 1 a hoy). */
export function presetRange(preset: DatePreset, today: Date = new Date()): { from: string; to: string } {
  const start = new Date(today.getFullYear(), today.getMonth(), today.getDate());
  if (preset === 'week') start.setDate(start.getDate() - ((start.getDay() + 6) % 7));
  if (preset === 'month') start.setDate(1);
  return { from: isoDate(start), to: isoDate(today) };
}

/** Claves de un filtro de rango en los filtros de la tabla (y en la dirección de la página). */
export const rangeKeys = (columnId: string) => ({ from: `${columnId}From`, to: `${columnId}To` });
