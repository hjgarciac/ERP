import { Link } from '@tanstack/react-router';
import { Ban, History, Pencil, Plus, Upload } from 'lucide-react';
import { useCallback, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  fetchRates,
  permissions,
  ratesKey,
  useLatestRate,
  useRateSeries,
  useRateTypes,
  type ExchangeRate,
  type RateFilter,
} from './api';
import { RateChart } from './RateChart';
import { ImportForm, RateHistory, RegisterForm, ReplaceForm } from './RateDialogs';
import { useCurrencyText } from './useCurrencyText';
import { usePermissions } from '@/shared/auth/me';
import { useFormat } from '@/shared/i18n/useFormat';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import { DataTable } from '@/shared/ui/data-table/DataTable';
import type { DataTableColumn, DataTableQuery } from '@/shared/ui/data-table/types';
import { Dialog, DialogContent, DialogDescription, DialogTitle } from '@/shared/ui/dialog';
import { ErrorState } from '@/shared/ui/ErrorState';
import { Field } from '@/shared/ui/field';
import { Input, NativeSelect } from '@/shared/ui/input';
import { Card, PageHeader, Spinner } from '@/shared/ui/misc';

const DEFAULT_DAYS = 30;

type Open = { kind: 'register' } | { kind: 'import' } | { kind: 'correct' | 'annul' | 'history'; rate: ExchangeRate };

/** Hoy en la zona de la sucursal, menos unos días; como lo espera un `<input type="date">`. */
const dayIn = (timeZone: string, daysAgo = 0) =>
  new Intl.DateTimeFormat('sv-SE', { timeZone }).format(new Date(Date.now() - daysAgo * 86_400_000));

export function ExchangeRatesPage() {
  const { t } = useTranslation('currencies');
  const text = useCurrencyText();
  const { timeZone } = useFormat();
  const canManage = usePermissions()(permissions.ratesManage);
  const types = useRateTypes();
  const latest = useLatestRate();
  const [changes, setChanges] = useState<Partial<RateFilter>>({});
  const [open, setOpen] = useState<Open | null>(null);
  usePageTitle(t('rates.title'));

  const currencies = useMemo(() => types.data?.currencies ?? [], [types.data]);
  const filter = useMemo<RateFilter>(
    () => ({
      from: latest.data?.from ?? currencies[0] ?? '',
      to: latest.data?.to ?? currencies[1] ?? '',
      rateType: latest.data?.rateType ?? 'official',
      dateFrom: dayIn(timeZone, DEFAULT_DAYS),
      // Sin fecha final: las fuentes publican tasas por adelantado.
      dateTo: '',
      ...changes,
    }),
    [latest.data, currencies, timeZone, changes],
  );
  const isReady = latest.isSuccess && currencies.length > 1;
  const series = useRateSeries(isReady ? filter : null);
  const fetchPage = useCallback((query: DataTableQuery, signal: AbortSignal) => fetchRates(filter, query, signal), [filter]);

  const columns = useMemo<DataTableColumn<ExchangeRate>[]>(() => {
    const moment = (rate: ExchangeRate) => ({ date: text.moment(rate.valueDate, rate.valueTime) });
    return [
      {
        id: 'date',
        header: t('rates.moment'),
        cell: (rate) => text.moment(rate.valueDate, rate.valueTime),
        csv: (rate) => `${rate.valueDate} ${rate.valueTime}`,
      },
      { id: 'rate', header: t('rates.rate'), align: 'end', cell: (rate) => text.rate(rate.rate), csv: (rate) => String(rate.rate) },
      {
        id: 'source',
        header: t('rates.source'),
        cell: (rate) => (rate.providerCode ? text.provider(rate.providerCode) : t('rates.manual', { name: rate.createdBy ?? '—' })),
        csv: (rate) => rate.providerCode ?? rate.createdBy,
      },
      {
        id: 'actions',
        header: t('settings.actions'),
        align: 'end',
        cell: (rate) => (
          <div className="flex justify-end gap-1">
            <Button variant="ghost" size="icon" aria-label={t('history.open', moment(rate))} onClick={() => setOpen({ kind: 'history', rate })}>
              <History aria-hidden />
            </Button>
            {canManage ? (
              <>
                <Button variant="ghost" size="icon" aria-label={t('correct.open', moment(rate))} onClick={() => setOpen({ kind: 'correct', rate })}>
                  <Pencil aria-hidden />
                </Button>
                <Button variant="ghost" size="icon" aria-label={t('annul.open', moment(rate))} onClick={() => setOpen({ kind: 'annul', rate })}>
                  <Ban aria-hidden />
                </Button>
              </>
            ) : null}
          </div>
        ),
      },
    ];
  }, [t, text, canManage]);

  if (types.isError) return <ErrorState error={types.error} onRetry={() => void types.refetch()} />;
  if (latest.isError) return <ErrorState error={latest.error} onRetry={() => void latest.refetch()} />;
  if (!types.data || !latest.isSuccess) return <Spinner label={t('common:table.loading')} />;

  const label = `${filter.from}/${filter.to} · ${text.rateType(filter.rateType, types.data.items)}`;
  const close = () => setOpen(null);
  return (
    <>
      <PageHeader
        title={t('rates.title')}
        description={t('rates.description')}
        actions={
          canManage && isReady ? (
            <>
              <Button variant="outline" onClick={() => setOpen({ kind: 'import' })}>
                <Upload aria-hidden />
                {t('import.open')}
              </Button>
              <Button onClick={() => setOpen({ kind: 'register' })}>
                <Plus aria-hidden />
                {t('rates.new')}
              </Button>
            </>
          ) : null
        }
      />
      {isReady ? (
        <>
          <Filters filter={filter} currencies={currencies} types={types.data.items} onChange={(change) => setChanges({ ...changes, ...change })} />
          <Card className="mb-6">
            <h2 className="mb-3 text-sm font-semibold">{label}</h2>
            {series.isError ? <ErrorState error={series.error} onRetry={() => void series.refetch()} /> : null}
            {series.isPending ? <Spinner label={t('common:table.loading')} /> : null}
            {series.data?.items.length === 0 ? <p className="py-8 text-center text-sm text-muted-foreground">{t('chart.empty')}</p> : null}
            {series.data?.items.length ? <RateChart rates={series.data.items} label={label} /> : null}
            {series.data?.nextCursor ? <p className="mt-2 text-xs text-muted-foreground">{t('chart.partial')}</p> : null}
          </Card>
          <DataTable
            key={JSON.stringify(filter)}
            caption={t('rates.title')}
            columns={columns}
            queryKey={[...ratesKey, 'list', filter]}
            fetchPage={fetchPage}
            getRowId={(rate) => rate.id}
            searchable={false}
            exportFileName={t('rates.exportFileName')}
          />
        </>
      ) : (
        <Card>
          <p className="text-sm">{t('rates.needCurrencies')}</p>
          <Link to="/admin/currencies" className="mt-2 inline-block text-sm font-medium text-primary hover:underline">
            {t('settings.title')}
          </Link>
        </Card>
      )}
      <Dialog open={open !== null} onOpenChange={close}>
        {open ? (
          <DialogContent>
            <DialogTitle>{open.kind === 'register' ? t('rates.new') : t(`${open.kind}.title`)}</DialogTitle>
            <DialogDescription className="mt-1 mb-4">
              {'rate' in open
                ? t(`${open.kind}.description`, {
                    pair: `${open.rate.from}/${open.rate.to}`,
                    date: text.moment(open.rate.valueDate, open.rate.valueTime),
                    rate: text.rate(open.rate.rate),
                  })
                : t(open.kind === 'import' ? 'import.description' : 'rates.newDescription')}
            </DialogDescription>
            {open.kind === 'register' ? (
              <RegisterForm
                currencies={currencies}
                types={types.data.items}
                initial={{ from: filter.from, to: filter.to, rateType: filter.rateType, valueDate: dayIn(timeZone) }}
                onDone={close}
              />
            ) : null}
            {open.kind === 'import' ? <ImportForm onDone={close} /> : null}
            {open.kind === 'correct' || open.kind === 'annul' ? <ReplaceForm rate={open.rate} mode={open.kind} onDone={close} /> : null}
            {open.kind === 'history' ? <RateHistory rate={open.rate} /> : null}
          </DialogContent>
        ) : null}
      </Dialog>
    </>
  );
}

function Filters({
  filter,
  currencies,
  types,
  onChange,
}: {
  filter: RateFilter;
  currencies: string[];
  types: Parameters<ReturnType<typeof useCurrencyText>['rateType']>[1] & object;
  onChange: (change: Partial<RateFilter>) => void;
}) {
  const { t } = useTranslation('currencies');
  const text = useCurrencyText();
  return (
    <div role="search" aria-label={t('rates.filters')} className="mb-4 grid gap-3 sm:grid-cols-3 lg:grid-cols-5">
      {(['from', 'to'] as const).map((side) => (
        <Field key={side} label={t(`rates.${side}`)}>
          {(c) => (
            <NativeSelect {...c} value={filter[side]} onChange={(e) => onChange({ from: filter.from, to: filter.to, [side]: e.target.value })}>
              {[...new Set([...currencies, filter[side]])].map((code) => (
                <option key={code} value={code}>
                  {text.currency(code)}
                </option>
              ))}
            </NativeSelect>
          )}
        </Field>
      ))}
      <Field label={t('rates.type')}>
        {(c) => (
          <NativeSelect {...c} value={filter.rateType} onChange={(e) => onChange({ rateType: e.target.value })}>
            {types.map(({ code }) => (
              <option key={code} value={code}>
                {text.rateType(code, types)}
              </option>
            ))}
          </NativeSelect>
        )}
      </Field>
      {(['dateFrom', 'dateTo'] as const).map((name) => (
        <Field key={name} label={t(`rates.${name}`)}>
          {(c) => <Input {...c} type="date" value={filter[name]} onChange={(e) => onChange({ [name]: e.target.value })} />}
        </Field>
      ))}
    </div>
  );
}
