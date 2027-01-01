import { FolderPlus, Plus, X } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import type { RuleDefinition, RuleField } from './api';
import {
  childPath,
  innerPath,
  isList,
  isNegated,
  MAX_GROUP_LEVELS,
  newComparison,
  newGroup,
  operatorsFor,
  ROOT_PATH,
  withOperator,
  type Comparison,
  type ConditionNode,
  type Group,
  type GroupMode,
  type Operand,
  type Operator,
} from './condition';
import type { RuleText } from './useRuleText';
import { ValueInput } from './ValueInput';
import { cn } from '@/shared/lib/cn';
import { Button } from '@/shared/ui/button';
import { NativeSelect } from '@/shared/ui/input';

const modes: readonly GroupMode[] = ['all', 'any', 'none', 'not_all'];

interface Shared {
  definition: RuleDefinition;
  text: RuleText;
  unitCodes: readonly string[];
  /** Parte de la condición que rechazó la Api. */
  error: { path: string; message: string } | null;
}

/** Arma una condición eligiendo atributos, comparaciones y valores de listas: no hay que escribir ninguna sintaxis. */
export function ConditionEditor({ root, onChange, ...shared }: Shared & { root: Group; onChange: (root: Group) => void }) {
  return <GroupEditor {...shared} group={root} path={ROOT_PATH} level={1} onChange={onChange} />;
}

function NodeError({ error, paths }: { error: Shared['error']; paths: string[] }) {
  return error && paths.includes(error.path) ? (
    <p role="alert" className="mt-1 text-xs text-destructive">
      {error.message}
    </p>
  ) : null;
}

function GroupEditor({
  group,
  path,
  level,
  onChange,
  onRemove,
  ...shared
}: Shared & { group: Group; path: string; level: number; onChange: (group: Group) => void; onRemove?: () => void }) {
  const { t } = useTranslation('rules');
  const inner = innerPath(path, isNegated(group.mode));
  const replace = (index: number, node: ConditionNode) =>
    onChange({ ...group, children: group.children.map((child, i) => (i === index ? node : child)) });
  const remove = (index: number) => onChange({ ...group, children: group.children.filter((_, i) => i !== index) });
  const add = (node: ConditionNode) => onChange({ ...group, children: [...group.children, node] });
  const first = shared.definition.attributes[0];
  if (!first) return null;

  return (
    <div
      role="group"
      aria-label={level === 1 ? t('condition.title') : t('condition.group')}
      className={cn('space-y-3 rounded-md border border-border p-3', level > 1 && 'bg-muted/40')}
    >
      {group.children.length === 0 && level === 1 ? (
        <p className="text-sm text-muted-foreground">{t('condition.always')}</p>
      ) : (
        <div className="flex items-center gap-2">
          <NativeSelect
            className="w-auto"
            aria-label={t('condition.mode')}
            value={group.mode}
            onChange={(e) => onChange({ ...group, mode: e.target.value as GroupMode })}
          >
            {modes.map((mode) => (
              <option key={mode} value={mode}>
                {t(`condition.modes.${mode}`)}
              </option>
            ))}
          </NativeSelect>
          {onRemove ? (
            <Button type="button" variant="ghost" size="icon" aria-label={t('condition.removeGroup')} onClick={onRemove}>
              <X aria-hidden />
            </Button>
          ) : null}
        </div>
      )}
      <NodeError error={shared.error} paths={[path, inner]} />
      <ul className="space-y-2">
        {group.children.map((child, index) => (
          <li key={child.id}>
            {child.type === 'group' ? (
              <GroupEditor
                {...shared}
                group={child}
                path={childPath(inner, index)}
                level={level + 1}
                onChange={(node) => replace(index, node)}
                onRemove={() => remove(index)}
              />
            ) : (
              <ComparisonEditor
                {...shared}
                node={child}
                number={index + 1}
                path={childPath(inner, index)}
                onChange={(node) => replace(index, node)}
                onRemove={() => remove(index)}
              />
            )}
          </li>
        ))}
      </ul>
      <div className="flex flex-wrap gap-2">
        <Button type="button" variant="outline" size="sm" onClick={() => add(newComparison(first))}>
          <Plus aria-hidden />
          {t('condition.add')}
        </Button>
        {level < MAX_GROUP_LEVELS ? (
          <Button type="button" variant="ghost" size="sm" onClick={() => add(newGroup('any', [newComparison(first)]))}>
            <FolderPlus aria-hidden />
            {t('condition.addGroup')}
          </Button>
        ) : null}
      </div>
    </div>
  );
}

function ComparisonEditor({
  node,
  number,
  path,
  onChange,
  onRemove,
  definition,
  text,
  unitCodes,
  error,
}: Shared & { node: Comparison; number: number; path: string; onChange: (node: Comparison) => void; onRemove: () => void }) {
  const { t } = useTranslation('rules');
  // Un atributo que el módulo ya no declara: se ve su clave y la Api lo rechaza al guardar.
  const field = definition.attributes.find((a) => a.key === node.attribute) ?? { key: node.attribute, kind: 'text', required: false, options: [], unitField: null };
  const setOperand = (index: number, operand: Operand) =>
    onChange({ ...node, operands: node.operands.map((o, i) => (i === index ? operand : o)) });

  return (
    <div role="group" aria-label={t('condition.number', { number })}>
      <div className="flex flex-wrap items-start gap-2">
        <NativeSelect
          className="w-auto max-w-full"
          aria-label={t('condition.attribute')}
          value={node.attribute}
          onChange={(e) => {
            const next = definition.attributes.find((a) => a.key === e.target.value);
            if (next) onChange({ ...newComparison(next), id: node.id });
          }}
        >
          {definition.attributes.some((a) => a.key === node.attribute) ? null : <option value={node.attribute}>{node.attribute}</option>}
          {definition.attributes.map((a) => (
            <option key={a.key} value={a.key}>
              {text.attribute(a.key)}
            </option>
          ))}
        </NativeSelect>
        <NativeSelect
          className="w-auto"
          aria-label={t('condition.operator')}
          value={node.operator}
          onChange={(e) => onChange(withOperator(node, e.target.value as Operator, field))}
        >
          {operatorsFor(field.kind).map((operator) => (
            <option key={operator} value={operator}>
              {t(`operators.${operator}`)}
            </option>
          ))}
        </NativeSelect>
        {isList(node.operator) ? (
          <ListInput field={field} text={text} operands={node.operands} onChange={(operands) => onChange({ ...node, operands })} />
        ) : (
          node.operands.map((operand, index) => (
            <OperandInput
              // Son uno o dos y no cambian de sitio.
              key={index}
              label={t(node.operator === 'between' ? (index === 0 ? 'condition.from' : 'condition.to') : 'condition.value')}
              field={field}
              text={text}
              unitCodes={unitCodes}
              operand={operand}
              onChange={(next) => setOperand(index, next)}
            />
          ))
        )}
        <Button type="button" variant="ghost" size="icon" aria-label={t('condition.remove', { number })} onClick={onRemove}>
          <X aria-hidden />
        </Button>
      </div>
      <NodeError error={error} paths={[path, innerPath(path, node.operator === 'not_exists')]} />
    </div>
  );
}

function OperandInput({
  label,
  field,
  text,
  unitCodes,
  operand,
  onChange,
}: {
  label: string;
  field: RuleField;
  text: RuleText;
  unitCodes: readonly string[];
  operand: Operand;
  onChange: (operand: Operand) => void;
}) {
  const { t } = useTranslation('rules');
  // La que ya usa se ofrece aunque la hayan borrado: si no, el selector mostraría otra cosa.
  const units = operand.unit !== null && !unitCodes.includes(operand.unit) ? [operand.unit, ...unitCodes] : unitCodes;
  return (
    <div className="flex gap-1">
      <div className="w-40">
        <ValueInput aria-label={label} field={field} text={text} value={operand.text} onChange={(value) => onChange({ ...operand, text: value })} />
      </div>
      {field.kind === 'number' && units.length > 0 ? (
        <NativeSelect
          className="w-auto"
          aria-label={t('condition.unit', { value: label })}
          value={operand.unit ?? ''}
          onChange={(e) => onChange({ ...operand, unit: e.target.value || null })}
        >
          <option value="">{t('condition.noUnit')}</option>
          {units.map((unit) => (
            <option key={unit} value={unit}>
              × {unit}
            </option>
          ))}
        </NativeSelect>
      ) : null}
    </div>
  );
}

/** Varios valores: casillas si el atributo tiene una lista cerrada; si no, uno por línea. */
function ListInput({
  field,
  text,
  operands,
  onChange,
}: {
  field: RuleField;
  text: RuleText;
  operands: Operand[];
  onChange: (operands: Operand[]) => void;
}) {
  const { t } = useTranslation('rules');
  const values = operands.map((o) => o.text);
  const set = (next: string[]) => onChange(next.map((value) => ({ text: value, unit: null })));
  if (field.options.length > 0) {
    return (
      <fieldset className="flex min-h-9 flex-wrap items-center gap-3 text-sm">
        <legend className="sr-only">{t('condition.values')}</legend>
        {field.options.map((option) => (
          <label key={option} className="flex items-center gap-1.5">
            <input
              type="checkbox"
              className="size-4"
              checked={values.includes(option)}
              onChange={(e) => set(e.target.checked ? [...values, option] : values.filter((v) => v !== option))}
            />
            {text.option(field.key, option)}
          </label>
        ))}
      </fieldset>
    );
  }
  return (
    <textarea
      aria-label={t('condition.values')}
      className="min-h-18 w-56 rounded-md border border-input bg-background px-3 py-1.5 text-sm placeholder:text-muted-foreground"
      placeholder={t(`condition.valuesHint.${field.kind}`)}
      value={values.join('\n')}
      onChange={(e) => set(e.target.value.split('\n'))}
    />
  );
}
