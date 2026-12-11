import { csvSeparator, toCsv } from './csv';

const body = (csv: string) => csv.replace(/^\uFEFF/, '');

describe('toCsv', () => {
  it('incluye BOM UTF-8 y usa CRLF', () => {
    const csv = toCsv(['a'], [['x']], { locale: 'en-US' });
    expect(csv.startsWith('\uFEFF')).toBe(true);
    expect(body(csv)).toBe('a\r\nx\r\n');
  });

  it('separa columnas con ";" cuando el decimal del idioma es "," (es-CO) y con "," en en-US', () => {
    expect(csvSeparator('es-CO')).toBe(';');
    expect(csvSeparator('en-US')).toBe(',');
    expect(body(toCsv(['Precio'], [[{ decimal: '1234.5000' }]], { locale: 'es-CO' }))).toBe('Precio\r\n1234,5000\r\n');
  });

  it('escapa comillas, separadores y saltos de línea', () => {
    expect(body(toCsv(['n'], [['Tornillo "grande", 3/8\nx']], { locale: 'en-US' }))).toBe(
      'n\r\n"Tornillo ""grande"", 3/8\nx"\r\n',
    );
  });

  it('neutraliza fórmulas (inyección CSV)', () => {
    expect(body(toCsv(['n'], [['=HYPERLINK("x")'], ['+1'], ['@SUM(A1)']], { locale: 'en-US' }))).toBe(
      `n\r\n"'=HYPERLINK(""x"")"\r\n'+1\r\n'@SUM(A1)\r\n`,
    );
  });

  it('celdas vacías para null y undefined', () => {
    expect(body(toCsv(['a', 'b'], [[null, undefined]], { locale: 'en-US' }))).toBe('a,b\r\n,\r\n');
  });
});
