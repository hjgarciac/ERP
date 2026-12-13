/**
 * Condición de una regla mientras se edita, y su paso desde y hacia el JSON de la Api (Erp.Rules, RuleConditionJson).
 * Los números son siempre texto: pasarlos por number les quitaría decimales.
 */
export type ValueKind = 'text' | 'number' | 'boolean' | 'date';

/** `not_all` y `none` son «todas» y «alguna» negadas. */
export type GroupMode = 'all' | 'any' | 'none' | 'not_all';

export type Operator =
  | 'eq'
  | 'neq'
  | 'in'
  | 'not_in'
  | 'gt'
  | 'gte'
  | 'lt'
  | 'lte'
  | 'between'
  | 'exists'
  | 'not_exists';

/** Valor fijo o, con `unit`, tantas unidades de valor. */
export interface Operand {
  text: string;
  unit: string | null;
}

export interface Comparison {
  type: 'comparison';
  id: string;
  attribute: string;
  operator: Operator;
  operands: Operand[];
}

export interface Group {
  type: 'group';
  id: string;
  mode: GroupMode;
  children: ConditionNode[];
}

export type ConditionNode = Comparison | Group;

/** Lo que hace falta saber de un atributo o campo del resultado. */
export interface FieldInfo {
  key: string;
  kind: string;
  options: readonly string[];
}

export const ROOT_PATH = '$';
/** Niveles que se ofrecen; el motor admite diez, pero más de tres no se entienden en pantalla. */
export const MAX_GROUP_LEVELS = 3;

const operatorsByKind: Readonly<Record<string, readonly Operator[]>> = {
  text: ['eq', 'neq', 'in', 'not_in', 'exists', 'not_exists'],
  number: ['eq', 'neq', 'gt', 'gte', 'lt', 'lte', 'between', 'in', 'not_in', 'exists', 'not_exists'],
  date: ['eq', 'neq', 'gt', 'gte', 'lt', 'lte', 'between', 'in', 'not_in', 'exists', 'not_exists'],
  boolean: ['eq', 'neq', 'exists', 'not_exists'],
};

export const operatorsFor = (kind: string): readonly Operator[] => operatorsByKind[kind] ?? [];

export const isList = (operator: Operator) => operator === 'in' || operator === 'not_in';
const isPresence = (operator: Operator) => operator === 'exists' || operator === 'not_exists';
export const isNegated = (mode: GroupMode) => mode === 'none' || mode === 'not_all';

const defaultText = (field: FieldInfo) => (field.kind === 'boolean' ? 'true' : (field.options[0] ?? ''));

export function newComparison(field: FieldInfo): Comparison {
  return {
    type: 'comparison',
    id: crypto.randomUUID(),
    attribute: field.key,
    operator: 'eq',
    operands: [{ text: defaultText(field), unit: null }],
  };
}

export const newGroup = (mode: GroupMode, children: ConditionNode[] = []): Group => ({
  type: 'group',
  id: crypto.randomUUID(),
  mode,
  children,
});

/** Cambia el operador conservando los valores que sigan sirviendo. */
export function withOperator(node: Comparison, operator: Operator, field: FieldInfo): Comparison {
  const empty: Operand = { text: defaultText(field), unit: null };
  const [first = empty, second = { text: '', unit: null }] = node.operands;
  const operands = isPresence(operator)
    ? []
    : isList(operator)
      ? node.operands.map(({ text }) => ({ text, unit: null }))
      : operator === 'between'
        ? [first, second]
        : [first];
  return { ...node, operator, operands };
}

// ---- JSON ----

const isRecord = (value: unknown): value is Record<string, unknown> =>
  typeof value === 'object' && value !== null && !Array.isArray(value);

function readOperand(value: unknown): Operand {
  return isRecord(value) ? { text: String(value['units']), unit: String(value['of']) } : { text: String(value), unit: null };
}

function readComparison(json: Record<string, unknown>): Comparison {
  const operator = json['op'] as Operator;
  const values = isPresence(operator)
    ? []
    : isList(operator)
      ? (json['values'] as unknown[])
      : operator === 'between'
        ? [json['from'], json['to']]
        : [json['value']];
  return { type: 'comparison', id: crypto.randomUUID(), attribute: String(json['attribute']), operator, operands: values.map(readOperand) };
}

const negatedMode: Readonly<Record<GroupMode, GroupMode>> = { all: 'not_all', not_all: 'all', any: 'none', none: 'any' };

/** Condición que devolvió la Api: ya es válida. */
export function readCondition(json: unknown): ConditionNode {
  if (!isRecord(json)) throw new TypeError('Condición inválida.');
  if (json['op'] === 'and' || json['op'] === 'or') {
    return newGroup(json['op'] === 'and' ? 'all' : 'any', (json['conditions'] as unknown[]).map(readCondition));
  }
  if (json['op'] !== 'not') return readComparison(json);
  const inner = readCondition(json['condition']);
  if (inner.type === 'group') return { ...inner, mode: negatedMode[inner.mode] };
  if (inner.operator === 'exists') return { ...inner, operator: 'not_exists' };
  if (inner.operator === 'not_exists') return { ...inner, operator: 'exists' };
  // Una sola comparación negada: el editor la muestra como un grupo que no se cumple.
  return newGroup('not_all', [inner]);
}

/** La raíz del editor siempre es un grupo, para poder añadirle condiciones. Sin condición, vacío. */
export function readRoot(json: unknown): Group {
  if (json === null || json === undefined) return newGroup('all');
  const node = readCondition(json);
  return node.type === 'group' ? node : newGroup('all', [node]);
}

/** Sin condiciones la regla se cumple siempre: `null`. */
export const writeRoot = (root: Group, kindOf: (attribute: string) => string): unknown =>
  root.children.length === 0 ? null : writeCondition(root, kindOf);

export function writeValue(text: string, kind: string): unknown {
  return kind === 'boolean' ? text === 'true' : text;
}

function writeCondition(node: ConditionNode, kindOf: (attribute: string) => string): unknown {
  if (node.type === 'group') {
    const positive = {
      op: node.mode === 'all' || node.mode === 'not_all' ? 'and' : 'or',
      conditions: node.children.map((child) => writeCondition(child, kindOf)),
    };
    return isNegated(node.mode) ? { op: 'not', condition: positive } : positive;
  }
  const { attribute, operator } = node;
  if (operator === 'not_exists') return { op: 'not', condition: { op: 'exists', attribute } };
  if (operator === 'exists') return { op: 'exists', attribute };
  const operand = ({ text, unit }: Operand) => (unit === null ? writeValue(text, kindOf(attribute)) : { units: text, of: unit });
  if (isList(operator)) {
    return { op: operator, attribute, values: node.operands.filter((o) => o.text.trim() !== '').map((o) => operand({ ...o, text: o.text.trim() })) };
  }
  const values = node.operands.map(operand);
  return operator === 'between'
    ? { op: operator, attribute, from: values[0], to: values[1] }
    : { op: operator, attribute, value: values[0] };
}

// ---- Rutas: dónde dice la Api que está un error, o qué parte explica la traza ----

/** Ruta del contenido de un nodo: la negación ocupa su propio nivel en el JSON. */
export const innerPath = (path: string, negated: boolean) => (negated ? `${path}.condition` : path);
export const childPath = (path: string, index: number) => `${path}.conditions[${index}]`;

/** Parte de la condición (JSON) que está en una ruta. */
export function conditionAt(json: unknown, path: string): unknown {
  let current = json;
  for (const [, index] of path.slice(ROOT_PATH.length).matchAll(/\.condition(?:s\[(\d+)\])?/g)) {
    if (!isRecord(current)) return undefined;
    current = index === undefined ? current['condition'] : (current['conditions'] as unknown[] | undefined)?.[Number(index)];
  }
  return current;
}
