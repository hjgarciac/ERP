import { decimalSeparator } from '@/shared/i18n/format';

/** Valor de celda para CSV. `{ decimal }` = número decimal exacto como string ("1234.5000"), nunca float. */
export type CsvValue = string | number | boolean | null | undefined | { decimal: string };

export interface CsvOptions {
  /** Idioma: define el separador decimal y, con él, el de columnas (";" si el decimal es ","), como espera Excel. */
  locale: string;
}

export function csvSeparator(locale: string): ',' | ';' {
  return decimalSeparator(locale) === ',' ? ';' : ',';
}

// Celdas que una hoja de cálculo interpretaría como fórmula (inyección CSV / DDE): se prefijan con apóstrofo.
const FORMULA_START = /^[=+\-@\t\r]/;

function cellText(value: CsvValue, decimal: string): string {
  if (value === null || value === undefined) return '';
  if (typeof value === 'object') return value.decimal.replace('.', decimal);
  if (typeof value === 'number') return String(value).replace('.', decimal);
  if (typeof value === 'boolean') return value ? 'true' : 'false';
  return FORMULA_START.test(value) ? `'${value}` : value;
}

function escapeCell(text: string, separator: string): string {
  return /["\r\n]/.test(text) || text.includes(separator) ? `"${text.replaceAll('"', '""')}"` : text;
}

/** CSV con BOM UTF-8 (Excel reconoce las tildes) y fin de línea CRLF (RFC 4180). */
export function toCsv(header: readonly string[], rows: readonly (readonly CsvValue[])[], { locale }: CsvOptions): string {
  const separator = csvSeparator(locale);
  const decimal = decimalSeparator(locale);
  const lines = [header, ...rows].map((row) =>
    row.map((value) => escapeCell(cellText(value, decimal), separator)).join(separator),
  );
  return `\uFEFF${lines.join('\r\n')}\r\n`;
}

export function downloadCsv(fileName: string, content: string): void {
  const url = URL.createObjectURL(new Blob([content], { type: 'text/csv;charset=utf-8' }));
  const link = document.createElement('a');
  link.href = url;
  link.download = fileName.endsWith('.csv') ? fileName : `${fileName}.csv`;
  document.body.append(link);
  link.click();
  link.remove();
  URL.revokeObjectURL(url);
}
