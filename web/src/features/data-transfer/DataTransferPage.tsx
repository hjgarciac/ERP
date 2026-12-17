import { useQuery } from '@tanstack/react-query';
import { Download, FileUp, RotateCcw } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  count,
  downloadExport,
  downloadTemplate,
  exportsKey,
  fetchDefinitions,
  fetchExportLists,
  fetchExports,
  fetchImports,
  definitionsKey,
  importsKey,
  runningExport,
  runningImport,
  useUploadImport,
  type ExportJob,
  type ImportJob,
  type UploadedImport,
} from './api';
import { ImportJobView } from './ImportJobView';
import { notifyError } from '@/shared/api/queryClient';
import { useFormat } from '@/shared/i18n/useFormat';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import { ErrorState } from '@/shared/ui/ErrorState';
import { Field } from '@/shared/ui/field';
import { Input, NativeSelect } from '@/shared/ui/input';
import { Badge, Card, PageHeader, Spinner } from '@/shared/ui/misc';
import { Tabs, TabsContent, TabsList, TabsTrigger } from '@/shared/ui/tabs';

const POLL_MS = 1500;

/**
 * Importación por plantilla o con mapeo de columnas, en un trabajo del worker: subir, simular (no escribe), revisar
 * errores por fila y columna, confirmar y cargar por lotes. Y las exportaciones pedidas desde cualquier lista.
 */
export function DataTransferPage() {
  const { t } = useTranslation('transfer');
  usePageTitle(t('title'));
  const [tab, setTab] = useState('import');
  const [opened, setOpened] = useState<{ jobId: string; upload: UploadedImport | null } | null>(null);
  const open = (jobId: string, upload: UploadedImport | null = null) => {
    setOpened({ jobId, upload });
    setTab('import');
  };

  return (
    <>
      <PageHeader title={t('title')} description={t('description')} />
      <Tabs value={tab} onValueChange={setTab}>
        <TabsList>
          <TabsTrigger value="import">{t('tabs.import')}</TabsTrigger>
          <TabsTrigger value="imports">{t('tabs.imports')}</TabsTrigger>
          <TabsTrigger value="exports">{t('tabs.exports')}</TabsTrigger>
        </TabsList>
        <TabsContent value="import" className="mt-4 space-y-4">
          {opened ? (
            <>
              <Button variant="outline" onClick={() => setOpened(null)}>
                <RotateCcw aria-hidden />
                {t('import.another')}
              </Button>
              <ImportJobView key={opened.jobId} jobId={opened.jobId} upload={opened.upload} />
            </>
          ) : (
            <StartImport onUploaded={(upload) => open(upload.job.id, upload)} />
          )}
        </TabsContent>
        <TabsContent value="imports" className="mt-4">
          <ImportList onOpen={(job) => open(job.id)} active={tab === 'imports'} />
        </TabsContent>
        <TabsContent value="exports" className="mt-4">
          <ExportList active={tab === 'exports'} />
        </TabsContent>
      </Tabs>
    </>
  );
}

function StartImport({ onUploaded }: { onUploaded: (upload: UploadedImport) => void }) {
  const { t } = useTranslation('transfer');
  const definitions = useQuery({ queryKey: definitionsKey, queryFn: ({ signal }) => fetchDefinitions(signal) });
  const [definition, setDefinition] = useState('');
  const [file, setFile] = useState<File | null>(null);
  const upload = useUploadImport();

  if (definitions.isPending) return <Spinner label={t('common:table.loading')} />;
  if (definitions.isError) return <ErrorState error={definitions.error} onRetry={() => void definitions.refetch()} />;
  if (definitions.data.length === 0) return <Card>{t('import.noDefinitions')}</Card>;
  const chosen = definitions.data.find((d) => d.key === definition);

  return (
    <Card className="space-y-4">
      <h2 className="text-lg font-semibold">{t('import.start')}</h2>
      <Field label={t('import.what')}>
        {(control) => (
          <NativeSelect {...control} value={definition} onChange={(e) => setDefinition(e.target.value)}>
            <option value="">{t('import.choose')}</option>
            {definitions.data.map((d) => (
              <option key={d.key} value={d.key}>
                {d.name}
              </option>
            ))}
          </NativeSelect>
        )}
      </Field>
      {chosen ? (
        <>
          <p className="text-sm text-muted-foreground">
            {t('import.fields', { fields: chosen.fields.map((f) => f.title).join(', ') })}
          </p>
          <Button variant="outline" onClick={() => void downloadTemplate(chosen.key).catch(notifyError)}>
            <Download aria-hidden />
            {t('import.template')}
          </Button>
          <Field label={t('import.file')} help={t('import.fileHelp')}>
            {(control) => (
              <Input
                {...control}
                type="file"
                accept=".xlsx,.csv,text/csv,application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
                onChange={(e) => setFile(e.target.files?.[0] ?? null)}
              />
            )}
          </Field>
          <Button
            disabled={!file || upload.isPending}
            onClick={() => file && upload.mutate({ definition: chosen.key, file }, { onSuccess: onUploaded })}
          >
            <FileUp aria-hidden />
            {upload.isPending ? t('import.uploading') : t('import.upload')}
          </Button>
        </>
      ) : null}
    </Card>
  );
}

function ImportList({ onOpen, active }: { onOpen: (job: ImportJob) => void; active: boolean }) {
  const { t } = useTranslation('transfer');
  const format = useFormat();
  const definitions = useQuery({ queryKey: definitionsKey, queryFn: ({ signal }) => fetchDefinitions(signal) });
  const jobs = useQuery({
    queryKey: [...importsKey, 'list'],
    queryFn: ({ signal }) => fetchImports(signal),
    enabled: active,
    refetchInterval: (query) => (query.state.data?.items.some((j) => runningImport.has(j.status)) ? POLL_MS * 2 : false),
  });
  if (jobs.isPending) return <Spinner label={t('common:table.loading')} />;
  if (jobs.isError) return <ErrorState error={jobs.error} onRetry={() => void jobs.refetch()} />;
  if (jobs.data.items.length === 0) return <Card>{t('imports.empty')}</Card>;
  const name = (key: string) => definitions.data?.find((d) => d.key === key)?.name ?? key;

  return (
    <Card className="overflow-x-auto">
      <table className="w-full text-sm">
        <caption className="sr-only">{t('tabs.imports')}</caption>
        <thead className="border-b border-border text-left">
          <tr>
            <th scope="col" className="py-2 pr-4 font-medium">{t('imports.createdAt')}</th>
            <th scope="col" className="py-2 pr-4 font-medium">{t('imports.definition')}</th>
            <th scope="col" className="py-2 pr-4 font-medium">{t('imports.file')}</th>
            <th scope="col" className="py-2 pr-4 font-medium">{t('imports.status')}</th>
            <th scope="col" className="py-2 pr-4 text-right font-medium">{t('imports.applied')}</th>
            <th scope="col" className="py-2 pr-4 text-right font-medium">{t('imports.errors')}</th>
            <th scope="col" className="py-2 pr-4 font-medium">
              <span className="sr-only">{t('imports.actions')}</span>
            </th>
          </tr>
        </thead>
        <tbody>
          {jobs.data.items.map((job) => (
            <tr key={job.id} className="border-b border-border last:border-0">
              <td className="py-2 pr-4">{format.dateTime(job.createdAt)}</td>
              <td className="py-2 pr-4">{name(job.definition)}</td>
              <td className="py-2 pr-4">{job.fileName}</td>
              <td className="py-2 pr-4">
                <Badge>{t(`status.${job.status}`)}</Badge>
              </td>
              <td className="py-2 pr-4 text-right tabular-nums">{format.number(count(job.appliedRows))}</td>
              <td className="py-2 pr-4 text-right tabular-nums">{format.number(count(job.errorRows))}</td>
              <td className="py-2 pr-4 text-right">
                <Button variant="outline" size="sm" onClick={() => onOpen(job)}>
                  {t('imports.open')}
                </Button>
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </Card>
  );
}

function ExportList({ active }: { active: boolean }) {
  const { t } = useTranslation('transfer');
  const format = useFormat();
  const jobs = useQuery({
    queryKey: [...exportsKey, 'list'],
    queryFn: ({ signal }) => fetchExports(signal),
    enabled: active,
    refetchInterval: (query) => (query.state.data?.items.some((j) => runningExport.has(j.status)) ? POLL_MS : false),
  });
  const lists = useQuery({ queryKey: [...exportsKey, 'lists'], queryFn: ({ signal }) => fetchExportLists(signal), enabled: active });
  if (jobs.isPending) return <Spinner label={t('common:table.loading')} />;
  if (jobs.isError) return <ErrorState error={jobs.error} onRetry={() => void jobs.refetch()} />;
  if (jobs.data.items.length === 0) return <Card>{t('exports.empty')}</Card>;

  return (
    <Card className="overflow-x-auto">
      <table className="w-full text-sm">
        <caption className="sr-only">{t('tabs.exports')}</caption>
        <thead className="border-b border-border text-left">
          <tr>
            <th scope="col" className="py-2 pr-4 font-medium">{t('exports.createdAt')}</th>
            <th scope="col" className="py-2 pr-4 font-medium">{t('exports.list')}</th>
            <th scope="col" className="py-2 pr-4 font-medium">{t('exports.format')}</th>
            <th scope="col" className="py-2 pr-4 font-medium">{t('exports.status')}</th>
            <th scope="col" className="py-2 pr-4 text-right font-medium">{t('exports.rows')}</th>
            <th scope="col" className="py-2 pr-4 font-medium">
              <span className="sr-only">{t('exports.actions')}</span>
            </th>
          </tr>
        </thead>
        <tbody>
          {jobs.data.items.map((job: ExportJob) => (
            <tr key={job.id} className="border-b border-border last:border-0">
              <td className="py-2 pr-4">{format.dateTime(job.createdAt)}</td>
              <td className="py-2 pr-4">{lists.data?.find((l) => l.key === job.list)?.name ?? job.list}</td>
              <td className="py-2 pr-4 uppercase">{job.format}</td>
              <td className="py-2 pr-4">
                <Badge>{t(`exportStatus.${job.status}`)}</Badge>
                {job.failure ? <p className="mt-1 text-xs text-destructive">{job.failure}</p> : null}
              </td>
              <td className="py-2 pr-4 text-right tabular-nums">{format.number(count(job.processedRows))}</td>
              <td className="py-2 pr-4 text-right">
                {job.status === 'completed' ? (
                  <Button variant="outline" size="sm" onClick={() => void downloadExport(job).catch(notifyError)}>
                    <Download aria-hidden />
                    {t('exports.download')}
                  </Button>
                ) : null}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </Card>
  );
}
