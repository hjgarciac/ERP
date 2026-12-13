import { conditionAt, newComparison, readCondition, readRoot, withOperator, writeRoot } from './condition';

const kinds: Record<string, string> = { total: 'number', date: 'date', category: 'text', isNew: 'boolean' };
const roundTrip = (json: unknown) => writeRoot(readRoot(json), (key) => kinds[key] ?? 'text');

describe('condición en edición', () => {
  it('guardar sin cambios devuelve lo mismo, con todos los decimales', () => {
    const json = {
      op: 'and',
      conditions: [
        { op: 'gt', attribute: 'total', value: '123456789012345.6789' },
        { op: 'gte', attribute: 'total', value: { units: '27.5', of: 'REF' } },
        { op: 'between', attribute: 'date', from: '2026-01-01', to: '2026-12-31' },
        { op: 'not', condition: { op: 'exists', attribute: 'category' } },
        { op: 'exists', attribute: 'category' },
        { op: 'not', condition: { op: 'or', conditions: [{ op: 'eq', attribute: 'isNew', value: true }, { op: 'in', attribute: 'category', values: ['a', 'b'] }] } },
      ],
    };
    expect(roundTrip(json)).toEqual(json);
  });

  it('sin condición sigue siendo siempre, y una sola queda dentro de un grupo', () => {
    expect(roundTrip(null)).toBeNull();
    const single = { op: 'eq', attribute: 'isNew', value: false };
    expect(roundTrip(single)).toEqual({ op: 'and', conditions: [single] });
  });

  it('una comparación negada conserva su sentido', () => {
    const json = { op: 'not', condition: { op: 'eq', attribute: 'category', value: 'a' } };
    expect(roundTrip(json)).toEqual({ op: 'not', condition: { op: 'and', conditions: [json.condition] } });
    expect(roundTrip({ op: 'not', condition: { op: 'not', condition: json.condition } })).toEqual({ op: 'and', conditions: [json.condition] });
  });

  it('al cambiar la comparación se conservan los valores que sirven', () => {
    const field = { key: 'total', kind: 'number', options: [] };
    const node = { ...newComparison(field), operands: [{ text: '5', unit: 'REF' }] };
    const between = withOperator(node, 'between', field);
    expect(between.operands).toEqual([{ text: '5', unit: 'REF' }, { text: '', unit: null }]);
    expect(withOperator(between, 'lt', field).operands).toEqual([{ text: '5', unit: 'REF' }]);
    expect(withOperator(between, 'in', field).operands[0]).toEqual({ text: '5', unit: null });
    expect(withOperator(withOperator(node, 'exists', field), 'eq', field).operands).toEqual([{ text: '', unit: null }]);
  });

  it('encuentra la parte que señala una ruta de la Api', () => {
    const leaf = { op: 'exists', attribute: 'total' };
    const json = { op: 'and', conditions: [{ op: 'eq', attribute: 'isNew', value: true }, { op: 'not', condition: { op: 'or', conditions: [leaf] } }] };
    expect(conditionAt(json, '$')).toBe(json);
    expect(conditionAt(json, '$.conditions[1].condition.conditions[0]')).toBe(leaf);
    expect(conditionAt(json, '$.conditions[7]')).toBeUndefined();
    expect(readCondition(leaf)).toMatchObject({ operator: 'exists', operands: [] });
  });
});
