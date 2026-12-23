import type { CompanyAttribute } from './api';

/** Un valor y las fechas en que rige, ambas incluidas; vacías = desde siempre o sin fin. */
export interface FiscalPeriod {
  value: string;
  from: string;
  to: string;
}

/** Por código de atributo. */
export type FiscalValues = Record<string, FiscalPeriod[]>;

const text = (value: unknown) => (typeof value === 'string' ? value : '');

function readPeriods(field: unknown): FiscalPeriod[] {
  if (typeof field === 'string') return [{ value: field, from: '', to: '' }];
  if (!Array.isArray(field)) return [];
  return field.map((item: unknown) => {
    const { value, from, to } = (item ?? {}) as Record<string, unknown>;
    return { value: text(value), from: text(from), to: text(to) };
  });
}

/** Lee los campos de país de la empresa: cada uno es un texto, o una lista de `{ value, from, to }` si cambia con el tiempo. */
export function readFiscalValues(ext: unknown): FiscalValues {
  const fields = typeof ext === 'object' && ext !== null ? Object.entries(ext) : [];
  return Object.fromEntries(fields.map(([code, field]) => [code, readPeriods(field)] as const).filter(([, periods]) => periods.length > 0));
}

export const isDated = (periods: FiscalPeriod[]) => periods.length > 1 || periods.some((p) => p.from !== '' || p.to !== '');

const filled = (values: FiscalValues, code: string) =>
  (values[code] ?? []).map((p) => ({ ...p, value: p.value.trim() })).filter((p) => p.value !== '');

/** Lo que se guarda: solo los atributos del paquete que tienen valor. */
export function writeFiscalValues(attributes: CompanyAttribute[], values: FiscalValues): Record<string, unknown> {
  return Object.fromEntries(
    attributes.flatMap(({ code }) => {
      const periods = filled(values, code);
      if (periods.length === 0) return [];
      return [[code, isDated(periods) ? periods.map((p) => ({ value: p.value, from: p.from || null, to: p.to || null })) : periods[0]?.value]];
    }),
  );
}

export const hasRequiredValues = (attributes: CompanyAttribute[], values: FiscalValues) =>
  attributes.every((a) => !a.required || filled(values, a.code).length > 0);
