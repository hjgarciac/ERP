import { Check, Copy, Play, Trash2, X } from 'lucide-react';
import { useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import {
  useSimulate,
  type ConditionTrace,
  type Rule,
  type RuleDefinition,
  type RuleSetVersion,
  type Simulation,
  type SimulationCase,
} from './api';
import { conditionAt, readCondition, writeValue } from './condition';
import { todayIn } from '@/shared/i18n/today';
import type { RuleText } from './useRuleText';
import { ValueInput } from './ValueInput';
import { useFormat } from '@/shared/i18n/useFormat';
import { cn } from '@/shared/lib/cn';
import { Button } from '@/shared/ui/button';
import { ErrorState } from '@/shared/ui/ErrorState';
import { Field } from '@/shared/ui/field';
import { Input } from '@/shared/ui/input';
import { Badge, Card } from '@/shared/ui/misc';

interface DraftCase {
  id: string;
  name: string;
  date: string;
  values: Record<string, string>;
  /** Valor supuesto de las unidades ligadas a una tasa: la simulación no consulta tasas. */
  unitValues: Record<string, string>;
}

/** Unidades cuyo valor pidió alguna evaluación. */
const missingUnits = (simulation: Simulation) =>
  simulation.cases
    .flatMap((c) => [c.draft.error, c.published?.error])
    .flatMap((error) => (error?.code === 'rules.value_unit.rate_missing' ? [String(error.args?.['unit'])] : []));

/** Prueba documentos de ejemplo con esta versión y los compara con la que rige. No guarda nada. */
export function Simulator({ version, definition, text }: { version: RuleSetVersion; definition: RuleDefinition; text: RuleText }) {
  const { t } = useTranslation('rules');
  const { timeZone } = useFormat();
  const simulate = useSimulate(version.id);
  // El resultado es de las reglas de ese momento: si cambian, deja de mostrarse.
  const [result, setResult] = useState<{ simulation: Simulation; rowVersion: RuleSetVersion['rowVersion'] } | null>(null);
  const [cases, setCases] = useState<DraftCase[]>(() => [
    { id: crypto.randomUUID(), name: t('simulator.caseName', { number: 1 }), date: todayIn(timeZone), values: {}, unitValues: {} },
  ]);
  const [linkedUnits, setLinkedUnits] = useState<string[]>([]);
  const update = (id: string, change: Partial<DraftCase>) => setCases((all) => all.map((c) => (c.id === id ? { ...c, ...change } : c)));

  const submit = (event: FormEvent) => {
    event.preventDefault();
    if (simulate.isPending) return;
    setResult(null);
    simulate.mutate(
      cases.map(({ name, date, values, unitValues }) => ({
        name,
        date,
        context: Object.fromEntries(
          definition.attributes.flatMap((a) => (values[a.key] ? [[a.key, writeValue(values[a.key] ?? '', a.kind)]] : [])),
        ),
        ...(Object.values(unitValues).some((value) => value !== '')
          ? { unitValues: Object.fromEntries(Object.entries(unitValues).filter(([, value]) => value !== '')) }
          : {}),
      })),
      {
        onSuccess: (simulation) => {
          setResult({ simulation, rowVersion: version.rowVersion });
          setLinkedUnits((known) => [...new Set([...known, ...missingUnits(simulation)])]);
        },
      },
    );
  };

  const current = result?.rowVersion === version.rowVersion ? result.simulation : null;
  return (
    <Card aria-labelledby="simulator">
      <h2 id="simulator" className="font-semibold">
        {t('simulator.title')}
      </h2>
      <p className="mt-1 mb-4 text-sm text-muted-foreground">{t('simulator.description')}</p>
      <form noValidate onSubmit={submit} className="space-y-4">
        {cases.map((draft, index) => (
          <fieldset key={draft.id} className="rounded-md border border-border p-4">
            <legend className="px-1 text-sm font-medium">{draft.name || t('simulator.caseName', { number: index + 1 })}</legend>
            <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
              <Field label={t('simulator.name')}>
                {(c) => <Input {...c} autoComplete="off" value={draft.name} onChange={(e) => update(draft.id, { name: e.target.value })} />}
              </Field>
              <Field label={t('simulator.date')}>
                {(c) => <Input {...c} type="date" value={draft.date} onChange={(e) => update(draft.id, { date: e.target.value })} />}
              </Field>
              {definition.attributes.map((attribute) => (
                <Field key={attribute.key} label={text.attribute(attribute.key)}>
                  {(c) => (
                    <ValueInput
                      {...c}
                      field={attribute}
                      text={text}
                      optional
                      value={draft.values[attribute.key] ?? ''}
                      onChange={(value) => update(draft.id, { values: { ...draft.values, [attribute.key]: value } })}
                    />
                  )}
                </Field>
              ))}
              {linkedUnits.map((unit) => (
                <Field key={unit} label={t('simulator.unitValue', { unit })}>
                  {(c) => (
                    <Input
                      {...c}
                      type="number"
                      min={0}
                      step="any"
                      value={draft.unitValues[unit] ?? ''}
                      onChange={(e) => update(draft.id, { unitValues: { ...draft.unitValues, [unit]: e.target.value } })}
                    />
                  )}
                </Field>
              ))}
            </div>
            <div className="mt-3 flex gap-2">
              <Button
                type="button"
                variant="ghost"
                size="sm"
                onClick={() =>
                  setCases((all) => [
                    ...all,
                    { ...draft, id: crypto.randomUUID(), name: t('simulator.caseName', { number: all.length + 1 }) },
                  ])
                }
              >
                <Copy aria-hidden />
                {t('simulator.duplicate')}
              </Button>
              {cases.length > 1 ? (
                <Button type="button" variant="ghost" size="sm" onClick={() => setCases((all) => all.filter((c) => c.id !== draft.id))}>
                  <Trash2 aria-hidden />
                  {t('simulator.remove')}
                </Button>
              ) : null}
            </div>
          </fieldset>
        ))}
        <div className="flex justify-end">
          <Button type="submit" disabled={simulate.isPending || version.rules.length === 0}>
            <Play aria-hidden />
            {t('simulator.run')}
          </Button>
        </div>
      </form>
      {simulate.error ? <ErrorState className="mt-4" error={simulate.error} /> : null}
      {current ? (
        <section aria-label={t('simulator.results')} className="mt-6 space-y-4" aria-live="polite">
          <p className="text-sm text-muted-foreground">
            {current.publishedVersion === null
              ? t('simulator.notCompared')
              : version.status === 'published' && current.publishedVersion === version.version
                ? t('simulator.sameVersion')
                : t('simulator.compared', { version: current.publishedVersion })}
          </p>
          {current.cases.map((item, index) => (
            <CaseResult key={index} result={item} rules={version.rules} text={text} compared={current.publishedVersion !== null} />
          ))}
        </section>
      ) : null}
    </Card>
  );
}

function CaseResult({ result, rules, text, compared }: { result: SimulationCase; rules: Rule[]; text: RuleText; compared: boolean }) {
  const { t } = useTranslation('rules');
  const format = useFormat();
  const before = result.published?.error;
  return (
    <article className="rounded-md border border-border p-4" aria-label={result.name}>
      <h3 className="flex flex-wrap items-center gap-2 text-sm font-medium">
        {result.name}
        <span className="font-normal text-muted-foreground">{format.date(result.date)}</span>
        {compared ? <Badge>{t(result.changed ? 'simulator.changed' : 'simulator.unchanged')}</Badge> : null}
      </h3>
      {result.draft.error ? (
        <p className="mt-2 text-sm text-destructive">
          {t(`errors:${result.draft.error.code}`, { ...result.draft.error.args, defaultValue: t('errors:client.unexpected') })}
        </p>
      ) : (
        <ul className="mt-3 divide-y divide-border">
          {result.draft.rules.map((evaluated) => {
            const condition: unknown = rules.find((r) => r.code === evaluated.code)?.condition;
            return (
              <li key={evaluated.code} className="py-2 text-sm">
                <div className="flex flex-wrap items-center gap-2">
                  <span className={cn('font-medium', evaluated.status !== 'applied' && 'text-muted-foreground')}>{evaluated.code}</span>
                  <Badge>{t(`simulator.status.${evaluated.status}`)}</Badge>
                  {evaluated.outcome ? <span>{text.describeOutcome(evaluated.outcome)}</span> : null}
                </div>
                {evaluated.condition && condition ? (
                  <details className="mt-1">
                    <summary className="cursor-pointer text-xs text-muted-foreground">{t('simulator.why', { code: evaluated.code })}</summary>
                    <ul className="mt-1">
                      <Trace trace={evaluated.condition} condition={condition} text={text} />
                    </ul>
                  </details>
                ) : null}
              </li>
            );
          })}
        </ul>
      )}
      {compared && result.changed && !result.draft.error ? (
        <div className="mt-3 rounded-md bg-muted p-3 text-sm">
          <p className="font-medium">{t('simulator.changesTitle')}</p>
          <ul className="mt-1 list-disc pl-5">
            {before ? <li>{t('simulator.publishedFailed')}</li> : null}
            {result.differences.map((difference) => (
              <li key={difference.ruleCode}>
                {t(`simulator.difference.${difference.kind}`, {
                  code: difference.ruleCode,
                  before: text.describeOutcome(difference.before),
                  after: text.describeOutcome(difference.after),
                })}
              </li>
            ))}
            {result.reordered ? <li>{t('simulator.reordered')}</li> : null}
          </ul>
        </div>
      ) : null}
    </article>
  );
}

/** Qué dio cada parte de la condición. Las que no hizo falta mirar no aparecen. */
function Trace({ trace, condition, text }: { trace: ConditionTrace; condition: unknown; text: RuleText }) {
  const { t } = useTranslation('rules');
  const part = trace.attribute === null ? undefined : conditionAt(condition, trace.path);
  const Icon = trace.passed ? Check : X;
  return (
    <li className="py-0.5 text-xs">
      <span className="flex items-center gap-1.5">
        <Icon className={cn('size-3.5 shrink-0', trace.passed ? 'text-primary' : 'text-destructive')} aria-hidden />
        <span className="sr-only">{t(trace.passed ? 'simulator.passed' : 'simulator.failed')}</span>
        {part === undefined ? t(`simulator.trace.${trace.operator}`, { defaultValue: trace.operator }) : text.describe(readCondition(part))}
      </span>
      {trace.children.length > 0 ? (
        <ul className="pl-5">
          {trace.children.map((child) => (
            <Trace key={child.path} trace={child} condition={condition} text={text} />
          ))}
        </ul>
      ) : null}
    </li>
  );
}
