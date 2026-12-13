import { useMemo } from 'react';
import { useTranslation } from 'react-i18next';
import type { RuleDefinition, RuleField } from './api';
import { isList, isNegated, type ConditionNode, type Operand } from './condition';
import { useFormat } from '@/shared/i18n/useFormat';

/** Más de los que admite cualquier número del sistema: se muestran todos. */
const MAX_DECIMALS = 10;

/**
 * Textos de un tipo de reglas. Cada módulo traduce los suyos en `rules:definitions.<clave>`; si falta la traducción se
 * muestra la clave.
 */
export function useRuleText(definition: Pick<RuleDefinition, 'key' | 'attributes' | 'outcome'>) {
  const { t } = useTranslation('rules');
  const format = useFormat();
  return useMemo(() => {
    const base = `definitions.${definition.key}`;
    const attributes = new Map(definition.attributes.map((field) => [field.key, field]));
    const outcomes = new Map(definition.outcome.map((field) => [field.key, field]));
    const attribute = (key: string) => t(`${base}.attributes.${key}`, { defaultValue: key });
    const outcome = (key: string) => t(`${base}.outcome.${key}`, { defaultValue: key });
    const option = (field: string, value: string) => t(`${base}.options.${field}.${value}`, { defaultValue: value });

    const value = (field: RuleField | undefined, raw: string): string => {
      if (raw === '') return '—';
      switch (field?.kind) {
        case 'number':
          return format.quantity(raw, MAX_DECIMALS);
        case 'date':
          return format.date(raw);
        case 'boolean':
          return t(raw === 'true' ? 'yes' : 'no');
        default:
          return field && field.options.length > 0 ? option(field.key, raw) : `«${raw}»`;
      }
    };

    const operand = (field: RuleField | undefined, { text, unit }: Operand) =>
      unit === null ? value(field, text) : t('describe.units', { quantity: format.quantity(text || 0, MAX_DECIMALS), unit });

    /** La condición en una frase. Los grupos internos van entre paréntesis. */
    const describe = (node: ConditionNode, nested = false): string => {
      if (node.type === 'comparison') {
        const field = attributes.get(node.attribute);
        const values = node.operands.map((o) => operand(field, o));
        const text = isList(node.operator) ? values.join(', ') : values.join(` ${t('describe.and')} `);
        return `${attribute(node.attribute)} ${t(`operators.${node.operator}`)} ${text}`.trim();
      }
      const separator = ` ${t(node.mode === 'all' || node.mode === 'not_all' ? 'describe.and' : 'describe.or')} `;
      const inner = node.children.map((child) => describe(child, node.children.length > 1)).join(separator);
      if (isNegated(node.mode)) return t('describe.not', { condition: inner });
      return nested && node.children.length > 1 ? `(${inner})` : inner;
    };

    /** Resultado guardado de una regla, en el orden de la definición. */
    const describeOutcome = (json: unknown): string =>
      [...outcomes.values()]
        .flatMap((field) => {
          const raw = (json as Record<string, string | boolean | null> | null)?.[field.key];
          return raw === undefined || raw === null ? [] : `${outcome(field.key)}: ${value(field, String(raw))}`;
        })
        .join(' · ');

    return { name: t(`${base}.name`, { defaultValue: definition.key }), attribute, outcome, option, describe, describeOutcome };
  }, [definition, format, t]);
}

export type RuleText = ReturnType<typeof useRuleText>;
