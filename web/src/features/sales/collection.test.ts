import { settle, type CollectionLine } from './collection';

const line = (amount: string, over: Partial<CollectionLine> = {}): CollectionLine => ({ key: 1, method: 'cash', currency: 'COP', amount, reference: '', ...over });
const none = new Map<number, string>();

describe('Reparto de lo que entrega el cliente', () => {
  it.each([
    ['en blanco cobra justo el total', '', { status: 'ready', payments: [{ method: 'cash', amount: '9900' }], change: '0' }],
    ['exacto no da vuelto', '9900', { status: 'ready', payments: [{ method: 'cash', amount: '9900' }], change: '0' }],
    ['de más da vuelto y registra solo lo que se queda', '20000', { status: 'ready', payments: [{ method: 'cash', amount: '9900' }], change: '10100' }],
    ['de menos dice cuánto falta', '9000,5', { status: 'missing', amount: '899.5' }],
    ['mal escrito no se cobra', '9.900,00', { status: 'incomplete' }],
    ['cero no es un pago', '0', { status: 'incomplete' }],
  ])('efectivo %s', (_, amount, expected) => {
    expect(settle([line(amount)], '9900.0000', 'COP', none)).toEqual(expected);
  });

  it('con tarjeta y efectivo, el vuelto sale del efectivo', () => {
    const card = line('5000', { key: 2, method: 'card', reference: ' V-7 ' });
    expect(settle([line('10000'), card], '9900', 'COP', none)).toEqual({
      status: 'ready',
      payments: [{ method: 'cash', amount: '4900' }, { method: 'card', amount: '5000', reference: 'V-7' }],
      change: '5100',
    });
    expect(settle([line('4000'), { ...card, amount: '' }], '9900', 'COP', none)).toMatchObject({ payments: [{ amount: '4000' }, { amount: '5900' }], change: '0' });
  });

  it('no da vuelto de una tarjeta ni de un efectivo que sobra entero', () => {
    expect(settle([line('10000', { method: 'card' })], '9900', 'COP', none)).toEqual({ status: 'over', amount: '100' });
    expect(settle([line('5000'), line('9900', { key: 2, method: 'card' })], '9900', 'COP', none)).toEqual({ status: 'over', amount: '5000' });
    expect(settle([line(''), line('10000', { key: 2, method: 'card' })], '9900', 'COP', none)).toEqual({ status: 'over', amount: '100' });
  });

  it('dos líneas de efectivo son un solo pago, y una en blanco que no hace falta se omite', () => {
    expect(settle([line('5000'), line('6000', { key: 2 })], '9900', 'COP', none)).toEqual({ status: 'ready', payments: [{ method: 'cash', amount: '9900' }], change: '1100' });
    expect(settle([line(''), line('9900', { key: 2, method: 'transfer' })], '9900', 'COP', none)).toEqual({
      status: 'ready', payments: [{ method: 'transfer', amount: '9900' }], change: '0',
    });
    expect(settle([line(''), line('', { key: 2, method: 'card' })], '9900', 'COP', none)).toEqual({ status: 'incomplete' });
  });

  it('en divisas espera a saber cuánto valen, completa el resto y no da vuelto de ellas', () => {
    const dollars = line('2', { currency: 'USD' });
    expect(settle([dollars], '9900', 'COP', none)).toEqual({ status: 'incomplete' });
    expect(settle([{ ...dollars, amount: '' }], '9900', 'COP', none)).toEqual({ status: 'incomplete' });
    const worth = new Map([[1, '8246.91']]);
    expect(settle([dollars], '9900', 'COP', worth)).toEqual({ status: 'missing', amount: '1653.09' });
    expect(settle([dollars, line('', { key: 2 })], '9900', 'COP', worth)).toEqual({
      status: 'ready',
      payments: [{ method: 'cash', amount: '1653.09' }, { method: 'cash', amount: '2', currency: 'USD' }],
      change: '0',
    });
    expect(settle([dollars], '8000', 'COP', worth)).toEqual({ status: 'over', amount: '246.91' });
  });
});
