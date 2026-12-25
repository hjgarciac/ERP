import { Download } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { reportPath, useLegalReports } from './api';
import { downloadFile } from '@/features/data-transfer/api';
import { useIdempotentMutation } from '@/shared/api/useIdempotentMutation';
import { todayIn } from '@/shared/i18n/today';
import { useFormat } from '@/shared/i18n/useFormat';
import { useActiveOrg } from '@/shared/layout/org';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import { ErrorState } from '@/shared/ui/ErrorState';
import { Field } from '@/shared/ui/field';
import { TextField } from '@/shared/ui/form-dialog';
import { NativeSelect } from '@/shared/ui/input';
import { Card, PageHeader, Spinner } from '@/shared/ui/misc';
import { toast } from '@/shared/ui/toast-store';

const YEARS_BACK = 6;

export function LegalReportsPage() {
  const { t } = useTranslation('fiscal');
  usePageTitle(t('reports.title'));
  const company = useActiveOrg()?.company;
  return (
    <>
      <PageHeader title={t('reports.title')} description={t('reports.description')} />
      {company ? <Reports key={company.id} companyId={company.id} /> : <p className="text-sm text-muted-foreground">{t('reports.noCompany')}</p>}
    </>
  );
}

function Reports({ companyId }: { companyId: string }) {
  const { t } = useTranslation('fiscal');
  const format = useFormat();
  const today = todayIn(format.timeZone);
  const thisYear = Number(today.slice(0, 4));
  const [year, setYear] = useState(thisYear);
  const [range, setRange] = useState({ from: `${today.slice(0, 7)}-01`, to: today });
  const [chosenReport, setReport] = useState('');
  const [chosenFormat, setFormat] = useState('');
  const { from, to } = range;
  // Los formatos dependen del año: el elegido o, en un reporte por fechas, el de la última.
  const [yearly, setYearly] = useState(false);
  const rangeYear = to === '' ? thisYear : Number(to.slice(0, 4));
  const reports = useLegalReports(companyId, yearly ? year : rangeYear);
  const report = reports.data?.find((r) => r.code === chosenReport) ?? reports.data?.[0];
  const isYearly = report?.period === 'year';
  // El primer reporte puede ser anual sin que nadie lo haya elegido: se ajusta al saberlo.
  if (report && isYearly !== yearly) setYearly(isYearly);
  const chosen = report?.formats.find((f) => f.code === chosenFormat) ?? report?.formats[0];
  const download = useIdempotentMutation({
    meta: { suppressErrorToast: true },
    mutationFn: ({ path, name }: { path: string; name: string }) => downloadFile(path, name),
    onSuccess: () => toast({ variant: 'success', title: t('reports.downloaded') }),
  });
  if (reports.isError) return <ErrorState error={reports.error} onRetry={() => void reports.refetch()} />;
  if (reports.data?.length === 0) return <p className="text-sm text-muted-foreground">{t('reports.none')}</p>;
  const missing = report !== undefined && isYearly && chosen === undefined;
  return (
    <Card className="space-y-4">
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label={t('reports.report')}>
          {(c) => (
            <NativeSelect {...c} value={report?.code ?? ''} onChange={(e) => setReport(e.target.value)}>
              {reports.data?.map((r) => (
                <option key={r.code} value={r.code}>
                  {r.name}
                </option>
              ))}
            </NativeSelect>
          )}
        </Field>
        <Field label={t('reports.format')}>
          {(c) => (
            <NativeSelect {...c} value={chosen?.code ?? ''} onChange={(e) => setFormat(e.target.value)}>
              {report?.formats.map((f) => (
                <option key={f.code} value={f.code}>
                  {isYearly ? t('reports.formatOption', { name: f.name, version: f.version }) : f.name}
                </option>
              ))}
            </NativeSelect>
          )}
        </Field>
        {isYearly ? (
          <Field label={t('reports.year')}>
            {(c) => (
              <NativeSelect {...c} value={year} onChange={(e) => setYear(Number(e.target.value))}>
                {Array.from({ length: YEARS_BACK }, (_, i) => thisYear - i).map((y) => (
                  <option key={y} value={y}>
                    {y}
                  </option>
                ))}
              </NativeSelect>
            )}
          </Field>
        ) : (
          <>
            <TextField label={t('reports.from')} type="date" value={from} onChange={(value) => setRange({ ...range, from: value })} />
            <TextField label={t('reports.to')} type="date" value={to} onChange={(value) => setRange({ ...range, to: value })} />
          </>
        )}
      </div>
      {reports.isLoading ? <Spinner label={t('common:table.loading')} /> : null}
      {missing ? <p role="status" className="text-sm">{t('reports.noFormats', { year })}</p> : null}
      {download.error ? <ErrorState error={download.error} /> : null}
      <div className="flex justify-end">
        <Button
          disabled={!report || missing || reports.isPlaceholderData || download.isPending || (!isYearly && (from === '' || to === '' || from > to))}
          onClick={() => {
            if (!report) return;
            const formatCode = chosen?.code ?? '';
            download.mutate({
              path: reportPath({ companyId, code: report.code, format: formatCode, period: isYearly ? { year } : { from, to } }),
              name: `${[report.code, formatCode, isYearly ? year : `${from}-${to}`].filter(Boolean).join('-')}.csv`,
            });
          }}
        >
          <Download aria-hidden />
          {t('reports.download')}
        </Button>
      </div>
    </Card>
  );
}
