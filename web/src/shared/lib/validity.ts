export type Validity = 'current' | 'future' | 'past' | 'voided';

/** Situación de un valor en una fecha contable; las fechas ISO se comparan como texto y los dos extremos cuentan. */
export function validityOn(attribute: { validFrom: string; validTo: string | null; isVoided: boolean }, date: string): Validity {
  if (attribute.isVoided) return 'voided';
  if (attribute.validFrom > date) return 'future';
  return attribute.validTo !== null && attribute.validTo < date ? 'past' : 'current';
}
