export const orNull = (value: string) => value.trim() || null;

/** Decimal de la Api ("12.0000000000") como lo escribiría una persona ("12"), para editarlo sin pasar por number. */
export const plainDecimal = (value: number | string) => String(value).replace(/(\.\d*?)0+$/, '$1').replace(/\.$/, '');
