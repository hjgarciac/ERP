import { useQuery } from '@tanstack/react-query';
import { CheckCircle2, Download, PlayCircle, ShieldCheck, Trash2, XCircle } from 'lucide-react';
import { useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  count,
  definitionsKey,
  downloadErrorReport,
  fetchDefinitions,
  fetchImport,
  fetchImportErrors,
  importsKey,
  mappingsQuery,
  runningImport,
  useCancelImport,
  useConfirmImport,
  useDeleteMapping,
  useValidateImport,
  type ImportDefinition,
  type ImportJob,
  type UploadedImport,
} from './api';
import { notifyError } from '@/shared/api/queryClient';
import { useFormat } from '@/shared/i18n/useFormat';
import { Button } from '@/shared/ui/button';
import { ErrorState } from '@/shared/ui/ErrorState';
import { CheckboxField, Field } from '@/shared/ui/field';
import { Input, NativeSelect } from '@/shared/ui/input';
import { Badge, Card, Spinner } from '@/shared/ui/misc';

const POLL_MS = 1500;

/** Un trabajo de importación de principio a fin; el avance lo consulta mientras el worker trabaja, sin bloquear la pantalla. */
export function ImportJobView({ jobId, upload }: { jobId: string; upload: UploadedImport | null }) {
  const { t } = useTranslation('transfer');
  const definitions = useQuery({ queryKey: definitionsKey, queryFn: ({ signal }) => fetchDefinitions(signal) });
  const job = useQuery({
    queryKey: [...importsKey, jobId],
    queryFn: ({ signal }) => fetchImport(jobId, signal),
    ...(upload ? { initialData: upload.job } : {}),
    refetchInterval: (query) => (query.state.data && runningImport.has(query.state.data.status) ? POLL_MS : false),
  });
  if (job.isPending || definitions.isPending) return <Spinner label={t('common:table.loading')} />;
  if (job.isError) return <ErrorState error={job.error} onRetry={() => void job.refetch()} />;
  if (definitions.isError) return <ErrorState error={definitions.error} onRetry={() => void definitions.refetch()} />;
  const definition = definitions.data.find((d) => d.key === job.data.definition);
  if (!definition) return <Card>{t('import.noDefinitions')}</Card>;
  const current = job.data;

  return (
    <div className="space-y-4">
      <JobSummary job={current} definition={definition} />
      {current.status === 'uploaded' || current.status === 'failed' || current.status === 'validated' ? (
        <SetupStep key={current.status} job={current} definition={definition} upload={upload} />
      ) : null}
      {runningImport.has(current.status) ? <Progress job={current} /> : null}
      {current.status === 'validated' ? <ConfirmStep job={current} definition={definition} /> : null}
      {count(current.errorCount) > 0 && !runningImport.has(current.status) ? <ErrorList job={current} definition={definition} /> : null}
    </div>
  );
}

function JobSummary({ job, definition }: { job: ImportJob; definition: ImportDefinition }) {
  const { t } = useTranslation('transfer');
  const format = useFormat();
  const done = job.status === 'completed' || job.status === 'completed_with_errors';
  return (
    <Card className="space-y-2">
      <div className="flex flex-wrap items-center gap-3">
        <h2 className="text-lg font-semibold">{definition.name}</h2>
        <Badge>{t(`status.${job.status}`)}</Badge>
        <span className="text-sm text-muted-foreground">{job.fileName}</span>
      </div>
      <p className="text-sm text-muted-foreground">{t(`statusHelp.${job.status}`)}</p>
      {job.failure ? <p className="text-sm text-destructive">{job.failure}</p> : null}
      {job.totalRows !== null || done ? (
        <dl className="grid grid-cols-2 gap-2 text-sm sm:grid-cols-4">
          <Stat label={t('summary.rows')} value={format.number(count(job.totalRows))} />
          <Stat label={t('summary.errorRows')} value={format.number(count(job.errorRows))} />
          <Stat label={t('summary.applied')} value={format.number(count(job.appliedRows))} />
          <Stat label={t('summary.skipped')} value={format.number(count(job.skippedRows))} />
        </dl>
      ) : null}
      {done ? (
        <p className="flex items-center gap-2 text-sm">
          <CheckCircle2 className="size-4 text-green-600" aria-hidden />
          {t('summary.done', { count: count(job.appliedRows) })}
        </p>
      ) : null}
    </Card>
  );
}

function Stat({ label, value }: { label: string; value: string }) {
  return (
    <div>
      <dt className="text-muted-foreground">{label}</dt>
      <dd className="text-base font-semibold tabular-nums">{value}</dd>
    </div>
  );
}

function Progress({ job }: { job: ImportJob }) {
  const { t } = useTranslation('transfer');
  const format = useFormat();
  const importing = job.status === 'import_queued' || job.status === 'importing';
  const total = count(job.totalRows);
  const done = importing ? count(job.appliedRows) + count(job.skippedRows) : count(job.processedRows);
  const percent = total > 0 ? Math.min(100, Math.round((done / total) * 100)) : null;
  return (
    <Card className="space-y-2">
      <label className="text-sm font-medium" htmlFor={`progress-${job.id}`}>
        {importing ? t('progress.importing') : t('progress.validating')}
      </label>
      <progress id={`progress-${job.id}`} className="h-2 w-full" max={total || undefined} value={total ? done : undefined} />
      <p className="text-sm text-muted-foreground" aria-live="polite">
        {percent === null
          ? t('progress.rowsSoFar', { rows: format.number(done) })
          : t('progress.rowsOf', { rows: format.number(done), total: format.number(total), percent })}
      </p>
      <p className="text-xs text-muted-foreground">{t('progress.background')}</p>
    </Card>
  );
}

/** Columnas del archivo para cada campo, opciones de la importación y simulación. */
function SetupStep({ job, definition, upload }: { job: ImportJob; definition: ImportDefinition; upload: UploadedImport | null }) {
  const { t } = useTranslation('transfer');
  const mappings = useQuery(mappingsQuery(definition.key));
  const initial = useMemo(
    () => job.mapping ?? upload?.suggestedMapping ?? {},
    [job.mapping, upload?.suggestedMapping],
  );
  const [mapping, setMapping] = useState<Record<string, string>>(initial);
  const [options, setOptions] = useState<Record<string, string>>(job.options ?? {});
  const [separator, setSeparator] = useState(job.decimalSeparator || '.');
  const [saveAs, setSaveAs] = useState('');
  const validate = useValidateImport();
  const removeMapping = useDeleteMapping();
  const isTemplate = upload?.isTemplate ?? definition.fields.every((f) => job.headers.includes(f.name) || !f.required);
  const [showMapping, setShowMapping] = useState(!isTemplate);
  const missing = definition.fields.filter((f) => f.required && !(mapping[f.name] ?? (isTemplate ? f.name : '')));

  const submit = () =>
    validate.mutate({
      jobId: job.id,
      mapping: showMapping ? Object.fromEntries(Object.entries(mapping).filter(([, column]) => column)) : null,
      options: Object.fromEntries(Object.entries(options).filter(([, value]) => value.trim() !== '')),
      decimalSeparator: separator,
      saveMappingAs: showMapping && saveAs.trim() ? saveAs.trim() : null,
    });

  return (
    <Card className="space-y-4">
      <h3 className="font-semibold">{t('setup.title')}</h3>
      {upload?.preview.length ? <Preview headers={job.headers} rows={upload.preview} /> : null}

      {isTemplate ? (
        <CheckboxField label={t('setup.customMapping')} help={t('setup.customMappingHelp')} checked={showMapping} onChange={setShowMapping} />
      ) : (
        <p className="text-sm">{t('setup.notTemplate')}</p>
      )}

      {showMapping ? (
        <fieldset className="space-y-3">
          <legend className="text-sm font-medium">{t('setup.mapping')}</legend>
          {mappings.data?.length ? (
            <div className="flex flex-wrap items-end gap-2">
              <Field label={t('setup.savedMappings')}>
                {(control) => (
                  <NativeSelect
                    {...control}
                    defaultValue=""
                    onChange={(e) => {
                      const saved = mappings.data.find((m) => m.id === e.target.value);
                      if (saved) setMapping(saved.mapping);
                    }}
                  >
                    <option value="">{t('setup.chooseMapping')}</option>
                    {mappings.data.map((m) => (
                      <option key={m.id} value={m.id}>
                        {m.name}
                      </option>
                    ))}
                  </NativeSelect>
                )}
              </Field>
              {mappings.data.map((m) => (
                <Button
                  key={m.id}
                  variant="ghost"
                  size="sm"
                  aria-label={t('setup.deleteMapping', { name: m.name })}
                  onClick={() => removeMapping.mutate({ id: m.id, definition: definition.key })}
                >
                  <Trash2 aria-hidden />
                  {m.name}
                </Button>
              ))}
            </div>
          ) : null}
          <div className="grid gap-3 sm:grid-cols-2">
            {definition.fields.map((field) => (
              <Field key={field.name} label={`${field.title}${field.required ? ' *' : ''}`} help={field.help}>
                {(control) => (
                  <NativeSelect
                    {...control}
                    value={mapping[field.name] ?? ''}
                    onChange={(e) => setMapping((m) => ({ ...m, [field.name]: e.target.value }))}
                  >
                    <option value="">{t('setup.noColumn')}</option>
                    {job.headers.map((header) => (
                      <option key={header} value={header}>
                        {header}
                      </option>
                    ))}
                  </NativeSelect>
                )}
              </Field>
            ))}
          </div>
          <Field label={t('setup.saveAs')} help={t('setup.saveAsHelp')}>
            {(control) => <Input {...control} value={saveAs} maxLength={100} onChange={(e) => setSaveAs(e.target.value)} />}
          </Field>
        </fieldset>
      ) : null}

      <div className="grid gap-3 sm:grid-cols-2">
        {definition.options.map((option) => (
          <Field key={option.name} label={`${option.title}${option.required ? ' *' : ''}`} help={option.help}>
            {(control) => (
              <Input
                {...control}
                type={option.kind === 'date' ? 'date' : 'text'}
                value={options[option.name] ?? ''}
                onChange={(e) => setOptions((o) => ({ ...o, [option.name]: e.target.value }))}
              />
            )}
          </Field>
        ))}
        <Field label={t('setup.decimalSeparator')} help={t('setup.decimalSeparatorHelp')}>
          {(control) => (
            <NativeSelect {...control} value={separator} onChange={(e) => setSeparator(e.target.value)}>
              <option value=".">{t('setup.point')}</option>
              <option value=",">{t('setup.comma')}</option>
            </NativeSelect>
          )}
        </Field>
      </div>

      {showMapping && missing.length > 0 ? (
        <p className="text-sm text-destructive">{t('setup.missing', { fields: missing.map((f) => f.title).join(', ') })}</p>
      ) : null}
      <Button disabled={validate.isPending || (showMapping && missing.length > 0)} onClick={submit}>
        <ShieldCheck aria-hidden />
        {job.status === 'validated' ? t('setup.revalidate') : t('setup.validate')}
      </Button>
      <p className="text-xs text-muted-foreground">{t('setup.simulationHelp')}</p>
    </Card>
  );
}

function Preview({ headers, rows }: { headers: string[]; rows: string[][] }) {
  const { t } = useTranslation('transfer');
  return (
    <div className="overflow-x-auto rounded border border-border">
      <table className="w-full text-xs">
        <caption className="sr-only">{t('setup.preview')}</caption>
        <thead className="bg-muted text-left">
          <tr>
            {headers.map((h) => (
              <th key={h} scope="col" className="px-2 py-1 font-medium">
                {h}
              </th>
            ))}
          </tr>
        </thead>
        <tbody>
          {rows.map((row, i) => (
            <tr key={i} className="border-t border-border">
              {headers.map((h, j) => (
                <td key={h} className="px-2 py-1">
                  {row[j]}
                </td>
              ))}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

function ConfirmStep({ job, definition }: { job: ImportJob; definition: ImportDefinition }) {
  const { t } = useTranslation('transfer');
  const confirm = useConfirmImport();
  const cancel = useCancelImport();
  const errors = count(job.errorRows);
  const valid = count(job.totalRows) - errors;
  const [skipInvalid, setSkipInvalid] = useState(false);
  const blocked = errors > 0 && (!definition.allowPartial || !skipInvalid);
  return (
    <Card className="space-y-3">
      <h3 className="font-semibold">{t('confirm.title')}</h3>
      {errors === 0 ? (
        <p className="text-sm">{t('confirm.clean', { count: valid })}</p>
      ) : definition.allowPartial ? (
        <CheckboxField
          label={t('confirm.skipInvalid', { count: errors })}
          help={t('confirm.skipInvalidHelp', { count: valid })}
          checked={skipInvalid}
          onChange={setSkipInvalid}
        />
      ) : (
        <p className="text-sm text-destructive">{t('confirm.allOrNothing')}</p>
      )}
      <div className="flex flex-wrap gap-2">
        <Button disabled={blocked || valid <= 0 || confirm.isPending} onClick={() => confirm.mutate({ jobId: job.id, skipInvalid })}>
          <PlayCircle aria-hidden />
          {t('confirm.load', { count: valid })}
        </Button>
        <Button variant="outline" disabled={cancel.isPending} onClick={() => cancel.mutate({ jobId: job.id })}>
          <XCircle aria-hidden />
          {t('confirm.cancel')}
        </Button>
      </div>
    </Card>
  );
}

function ErrorList({ job, definition }: { job: ImportJob; definition: ImportDefinition }) {
  const { t } = useTranslation('transfer');
  const [cursors, setCursors] = useState<(string | null)[]>([null]);
  const cursor = cursors[cursors.length - 1] ?? null;
  const errors = useQuery({
    queryKey: [...importsKey, job.id, 'errors', job.errorCount, cursor],
    queryFn: ({ signal }) => fetchImportErrors(job.id, cursor, signal),
  });
  const title = (field: string | null) => definition.fields.find((f) => f.name === field)?.title ?? field ?? '';

  return (
    <Card className="space-y-3">
      <div className="flex flex-wrap items-center gap-2">
        <h3 className="mr-auto font-semibold">{t('errors.title', { count: count(job.errorCount) })}</h3>
        <Button variant="outline" size="sm" onClick={() => void downloadErrorReport(job.id, 'xlsx').catch(notifyError)}>
          <Download aria-hidden />
          {t('errors.downloadXlsx')}
        </Button>
        <Button variant="outline" size="sm" onClick={() => void downloadErrorReport(job.id, 'csv').catch(notifyError)}>
          <Download aria-hidden />
          {t('errors.downloadCsv')}
        </Button>
      </div>
      {job.errorsTruncated ? <p className="text-sm text-muted-foreground">{t('errors.truncated')}</p> : null}
      {errors.isPending ? (
        <Spinner label={t('common:table.loading')} />
      ) : errors.isError ? (
        <ErrorState error={errors.error} onRetry={() => void errors.refetch()} />
      ) : (
        <div className="overflow-x-auto">
          <table className="w-full text-sm">
            <caption className="sr-only">{t('errors.caption')}</caption>
            <thead className="border-b border-border text-left">
              <tr>
                <th scope="col" className="py-2 pr-4 font-medium">{t('errors.row')}</th>
                <th scope="col" className="py-2 pr-4 font-medium">{t('errors.column')}</th>
                <th scope="col" className="py-2 pr-4 font-medium">{t('errors.value')}</th>
                <th scope="col" className="py-2 pr-4 font-medium">{t('errors.message')}</th>
              </tr>
            </thead>
            <tbody>
              {errors.data.items.map((e, i) => (
                <tr key={`${e.row}-${i}`} className="border-b border-border last:border-0">
                  <td className="py-2 pr-4 tabular-nums">{count(e.row) === 0 ? t('errors.file') : count(e.row)}</td>
                  <td className="py-2 pr-4">{e.column ?? title(e.field)}</td>
                  <td className="py-2 pr-4 font-mono text-xs">{e.value}</td>
                  <td className="py-2 pr-4">
                    {t(`errors:${e.code}`, { defaultValue: e.message, ...(e.args as Record<string, unknown> | null) })}
                    {e.phase === 'import' ? <Badge className="ml-2">{t('errors.phaseImport')}</Badge> : null}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          <div className="mt-2 flex justify-end gap-2">
            <Button variant="outline" size="sm" disabled={cursors.length <= 1} onClick={() => setCursors((c) => c.slice(0, -1))}>
              {t('common:table.previous')}
            </Button>
            <Button
              variant="outline"
              size="sm"
              disabled={!errors.data.nextCursor}
              onClick={() => setCursors((c) => [...c, errors.data.nextCursor])}
            >
              {t('common:table.next')}
            </Button>
          </div>
        </div>
      )}
    </Card>
  );
}
