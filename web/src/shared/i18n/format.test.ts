import { decimalSeparator, formatDate, formatDateTime, formatMoney, formatNumber, formatQuantity } from './format';

// Intl usa espacios especiales (U+00A0, U+202F) según el idioma: se normalizan para comparar.
const n = (s: string) => s.replace(/[\u00a0\u202f]/g, ' ');

describe('formatMoney', () => {
  it('formatea montos decimales como string sin perder precisión (nunca float)', () => {
    // 0.1 + 0.2 en float sería 0.30000000000000004; como string decimal se respeta exactamente.
    expect(n(formatMoney('en-US', '12345678901234.5678', 'USD', { maximumFractionDigits: 4 }))).toBe('$12,345,678,901,234.5678');
  });

  it('usa los separadores del idioma: es-CO con coma decimal y punto de miles', () => {
    expect(n(formatMoney('es-CO', '1234567.5', 'USD', { currencyDisplay: 'code' }))).toBe('USD 1.234.567,50');
  });

  it('redondea a los decimales de la moneda cuando no se indican otros', () => {
    expect(n(formatMoney('en-US', '10.005', 'EUR'))).toBe('€10.01');
  });

  it.each([
    ['COP', 'COP 1,000.25'],
    ['LBP', 'LBP 1,000.25'],
    ['JPY', 'JPY 1,000'],
    ['IQD', 'IQD 1,000.250'],
    ['CLF', 'CLF 1,000.2500'],
  ])('los decimales de %s son los de ISO 4217, no los que elija el navegador', (currency, expected) => {
    expect(n(formatMoney('en-US', '1000.25', currency, { currencyDisplay: 'code' }))).toBe(expected);
  });

  it('se pueden pedir más o menos decimales que los de la moneda', () => {
    expect(n(formatMoney('en-US', '1000.25', 'USD', { maximumFractionDigits: 0 }))).toBe('$1,000');
    expect(n(formatMoney('en-US', '1000.2', 'USD', { maximumFractionDigits: 8 }))).toBe('$1,000.20');
    expect(n(formatMoney('en-US', '1000.2', 'USD', { minimumFractionDigits: 4 }))).toBe('$1,000.2000');
  });
});

describe('formatNumber y formatQuantity', () => {
  it('cantidades con hasta 6 decimales y sin ceros sobrantes', () => {
    expect(formatQuantity('en-US', '2.500000')).toBe('2.5');
    expect(formatQuantity('en-US', '0.1234567')).toBe('0.123457');
  });

  it('números según el idioma', () => {
    expect(formatNumber('es-CO', '1234.5')).toBe('1.234,5');
    expect(formatNumber('en-US', '1234.5')).toBe('1,234.5');
  });
});

describe('formatDate (fechas contables)', () => {
  it('no corre el día por la zona horaria del navegador', () => {
    expect(formatDate('en-US', '2026-01-01', { dateStyle: 'long' })).toBe('January 1, 2026');
    expect(formatDate('en-US', '2026-12-31', { dateStyle: 'short' })).toBe('12/31/26');
  });

  it('rechaza valores que no son fechas ISO', () => {
    expect(() => formatDate('en-US', '31/12/2026')).toThrow(RangeError);
  });
});

describe('formatDateTime (instantes)', () => {
  const instant = '2026-01-01T03:30:00Z';

  it('muestra el instante en la zona horaria de la sucursal', () => {
    const options: Intl.DateTimeFormatOptions = { year: 'numeric', month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit', hourCycle: 'h23' };
    expect(formatDateTime('en-US', instant, 'UTC', options)).toBe('01/01/2026, 03:30');
    // UTC-5: aún es 31 de diciembre en la sucursal.
    expect(formatDateTime('en-US', instant, 'Etc/GMT+5', options)).toBe('12/31/2025, 22:30');
  });

  it('rechaza instantes inválidos', () => {
    expect(() => formatDateTime('en-US', 'no-es-fecha', 'UTC')).toThrow(RangeError);
  });
});

describe('decimalSeparator', () => {
  it.each([
    ['es-CO', ','],
    ['en-US', '.'],
  ])('%s usa "%s"', (locale, expected) => {
    expect(decimalSeparator(locale)).toBe(expected);
  });
});
