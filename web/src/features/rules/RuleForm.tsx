import { useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { useChangeVersion, useUnitCodes, type Rule, type RuleDefinition, type RuleField, type RuleSetVersion } from './api';
import { readRoot, writeRoot, writeValue } from './condition';
import { ConditionEditor } from './ConditionEditor';
import { todayIn } from '@/shared/i18n/today';
import type { RuleText } from './useRuleText';
import { ValueInput } from './ValueInput';
import type { ApiError } from '@/shared/api/problem';
import { fieldErrorMessage } from '@/shared/api/queryClient';
import { useFormat } from '@/shared/i18n/useFormat';
import { Button } from '@/shared/ui/button';
import { ErrorState } from '@/shared/ui/ErrorState';
import { Field } from '@/shared/ui/field';
import { Input, NativeSelect } from '@/shared/ui/input';
import { Card } from '@/shared/ui/misc';
import { toast } from '@/shared/ui/toast-store';

const PRIORITY_STEP = 10;

/** Código y argumentos de un error del motor: dicen qué campo o qué parte de la condición está mal. */
function ruleError(error: ApiError | null) {
  const args = (error?.problem['args'] ?? {}) as { path?: string; field?: string };
  const isOutcome = error !== null && args.path === undefined && args.field !== undefined;
  return { path: args.path, outcomeField: isOutcome ? args.field : undefined };
}

/** Crea una regla o, con `rule`, la edita. */
export function RuleForm({
  version,
  definition,
  text,
  rule,
  onDone,
  onReload,
}: {
  version: RuleSetVersion;
  definition: RuleDefinition;
  text: RuleText;
  rule: Rule | null;
  onDone: () => void;
  onReload: () => void;
}) {
  const { t } = useTranslation('rules');
  const { timeZone } = useFormat();
  const save = useChangeVersion(version);
  const unitCodes = useUnitCodes().data ?? [];
  const [form, setForm] = useState({
    code: rule?.code ?? '',
    description: rule?.description ?? '',
    priority: String(rule?.priority ?? Math.max(0, ...version.rules.map((r) => Number(r.priority))) + PRIORITY_STEP),
    combination: rule?.combination ?? 'cumulative',
    validFrom: rule?.validFrom ?? todayIn(timeZone),
    validTo: rule?.validTo ?? '',
  });
  const [root, setRoot] = useState(() => readRoot(rule?.condition));
  const [outcome, setOutcome] = useState<Record<string, string>>(() => {
    const saved = (rule?.outcome ?? {}) as Record<string, unknown>;
    return Object.fromEntries(definition.outcome.map((f) => [f.key, saved[f.key] == null ? '' : String(saved[f.key])]));
  });
  const set = (change: Partial<typeof form>) => setForm((current) => ({ ...current, ...change }));

  const error = save.error;
  const { path, outcomeField } = ruleError(error);
  const unit = (error?.problem['args'] as { unit?: string } | undefined)?.unit;
  const message = error ? t(`errors:${error.code}`, { field: text.outcome(outcomeField ?? ''), unit, defaultValue: t('errors:validation.invalid') }) : '';
  // Los campos que dicen en qué unidad está otro se eligen entre las unidades que hay.
  const unitFields = new Set(definition.outcome.map((f) => f.unitField));
  const withUnits = (field: RuleField): RuleField => {
    if (!unitFields.has(field.key)) return field;
    const current = outcome[field.key] ?? '';
    return { ...field, options: current === '' || unitCodes.includes(current) ? [...unitCodes] : [current, ...unitCodes] };
  };
  const isInline = path !== undefined || outcomeField !== undefined || Object.keys(error?.fieldErrors ?? {}).length > 0;

  const submit = (event: FormEvent) => {
    event.preventDefault();
    if (save.isPending) return;
    const kinds = new Map(definition.attributes.map((a) => [a.key, a.kind]));
    save.mutate(
      {
        kind: 'saveRule',
        ruleId: rule?.id ?? null,
        rule: {
          code: form.code.trim(),
          description: form.description.trim() || null,
          priority: form.priority === '' ? null : Number(form.priority),
          combination: form.combination,
          validFrom: form.validFrom || null,
          validTo: form.validTo || null,
          condition: writeRoot(root, (attribute) => kinds.get(attribute) ?? 'text'),
          outcome: Object.fromEntries(
            definition.outcome.flatMap((f) => (outcome[f.key] ? [[f.key, writeValue(outcome[f.key] ?? '', f.kind)]] : [])),
          ),
        },
      },
      {
        onSuccess: () => {
          toast({ variant: 'success', title: t('rule.saved', { code: form.code.trim() }) });
          onDone();
        },
      },
    );
  };

  return (
    <Card aria-label={rule ? t('rule.edit', { code: rule.code }) : t('rule.new')}>
      <form noValidate onSubmit={submit} className="space-y-6">
        <h3 className="font-semibold">{rule ? t('rule.edit', { code: rule.code }) : t('rule.new')}</h3>
        <div className="grid gap-4 sm:grid-cols-2">
          <Field label={t('rule.code')} help={t('rule.codeHelp')} error={fieldErrorMessage(error, 'code')}>
            {(c) => <Input {...c} required maxLength={100} autoComplete="off" value={form.code} onChange={(e) => set({ code: e.target.value })} />}
          </Field>
          <Field label={t('rule.description')} error={fieldErrorMessage(error, 'description')}>
            {(c) => <Input {...c} autoComplete="off" value={form.description} onChange={(e) => set({ description: e.target.value })} />}
          </Field>
        </div>

        <section className="space-y-2">
          <h4 className="text-sm font-medium">{t('condition.title')}</h4>
          <ConditionEditor
            definition={definition}
            text={text}
            unitCodes={unitCodes}
            root={root}
            error={path === undefined ? null : { path, message }}
            onChange={setRoot}
          />
          {root.children.length > 0 ? (
            <p className="text-sm text-muted-foreground" aria-live="polite">
              {t('condition.summary', { condition: text.describe(root) })}
            </p>
          ) : null}
        </section>

        <fieldset>
          <legend className="mb-2 text-sm font-medium">{t('rule.outcome')}</legend>
          <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
            {definition.outcome.map((field) => (
              <Field
                key={field.key}
                label={field.required ? text.outcome(field.key) : t('rule.optional', { field: text.outcome(field.key) })}
                error={outcomeField === field.key ? message : undefined}
              >
                {(c) => (
                  <ValueInput
                    {...c}
                    field={withUnits(field)}
                    text={text}
                    optional={!field.required}
                    value={outcome[field.key] ?? ''}
                    onChange={(value) => setOutcome((current) => ({ ...current, [field.key]: value }))}
                  />
                )}
              </Field>
            ))}
          </div>
        </fieldset>

        <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
          <Field label={t('rule.validFrom')} error={fieldErrorMessage(error, 'validFrom')}>
            {(c) => <Input {...c} type="date" required value={form.validFrom} onChange={(e) => set({ validFrom: e.target.value })} />}
          </Field>
          <Field label={t('rule.validTo')} help={t('rule.validToHelp')}>
            {(c) => <Input {...c} type="date" value={form.validTo} onChange={(e) => set({ validTo: e.target.value })} />}
          </Field>
          <Field label={t('rule.priority')} help={t('rule.priorityHelp')} error={fieldErrorMessage(error, 'priority')}>
            {(c) => <Input {...c} type="number" step={1} required value={form.priority} onChange={(e) => set({ priority: e.target.value })} />}
          </Field>
          <Field label={t('rule.combination')} help={t(`rule.combinationHelp.${form.combination}`)}>
            {(c) => (
              <NativeSelect {...c} value={form.combination} onChange={(e) => set({ combination: e.target.value })}>
                <option value="cumulative">{t('combinations.cumulative')}</option>
                <option value="exclusive">{t('combinations.exclusive')}</option>
              </NativeSelect>
            )}
          </Field>
        </div>

        {error && !isInline ? <ErrorState error={error} {...(error.status === 409 ? { onRetry: onReload } : {})} /> : null}
        <div className="flex justify-end gap-2">
          <Button type="button" variant="outline" onClick={onDone}>
            {t('common:actions.cancel')}
          </Button>
          <Button type="submit" disabled={save.isPending}>
            {t('rule.save')}
          </Button>
        </div>
      </form>
    </Card>
  );
}
