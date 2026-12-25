import { useQuery } from '@tanstack/react-query';
import { Link } from '@tanstack/react-router';
import { Plus } from 'lucide-react';
import { useCallback, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Allocations, ApplyCredit } from './Allocations';
import { createPermission, fetchPayment, fetchPayments, partyChoices, paymentsKey, permissions, sideOf, type PaymentKind, type PaymentSummary } from './api';
import { usePermissions } from '@/shared/auth/me';
import { useFormat } from '@/shared/i18n/useFormat';
import { useActiveOrg, useOrgReady } from '@/shared/layout/org';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import { DataTable } from '@/shared/ui/data-table/DataTable';
import type { DataTableColumn, DataTableQuery } from '@/shared/ui/data-table/types';
import { ErrorState } from '@/shared/ui/ErrorState';
import { FormDialog } from '@/shared/ui/form-dialog';
import { PageHeader, Spinner } from '@/shared/ui/misc';

/** Recibos de caja de la sucursal: lo que pagaron los clientes. */
export const ReceiptsPage = () => <PaymentsPage kind="receipts" />;
/** Comprobantes de egreso de la sucursal: lo que se pagó a los proveedores. */
export const DisbursementsPage = () => <PaymentsPage kind="disbursements" />;

function PaymentsPage({ kind }: { kind: PaymentKind }) {
  const { t } = useTranslation('receivables');
  usePageTitle(t(`${kind}.title`));
  const format = useFormat();
  const can = usePermissions();
  const branchId = useActiveOrg()?.branch?.id;
  const orgReady = useOrgReady();
  const side = sideOf[kind];
  const [open, setOpen] = useState<string | null>(null);
  const fetchPage = useCallback((query: DataTableQuery, signal: AbortSignal) => fetchPayments(kind, branchId, query, signal), [kind, branchId]);
  const columns = useMemo<DataTableColumn<PaymentSummary>[]>(
    () => [
      {
        id: 'number',
        header: t('payments.number'),
        cell: (p) => (
          <button type="button" className="text-primary underline-offset-4 hover:underline" onClick={() => setOpen(p.id)}>
            {p.number}
          </button>
        ),
        csv: (p) => p.number,
      },
      { id: 'date', header: t('payments.date'), cell: (p) => format.date(p.date), csv: (p) => p.date, filter: { type: 'dateRange' } },
      { id: 'party', header: t(`${side}.party`), cell: (p) => p.partyName ?? '—', csv: (p) => p.partyName ?? '', filter: { type: 'choice', source: partyChoices[side] } },
      { id: 'amount', header: t('payments.amount'), align: 'end', cell: (p) => format.money(p.amount, p.currency), csv: (p) => String(p.amount) },
      { id: 'currency', header: t('items.currency'), cell: (p) => p.currency, csv: (p) => p.currency },
    ],
    [t, format, side],
  );

  return (
    <>
      <PageHeader
        title={t(`${kind}.title`)}
        description={t(`${kind}.description`)}
        actions={
          can(createPermission[kind]) ? (
            <Button asChild>
              <Link to={kind === 'receipts' ? '/receivables/receipts/new' : '/receivables/disbursements/new'}>
                <Plus aria-hidden />
                {t(`${kind}.new`)}
              </Link>
            </Button>
          ) : undefined
        }
      />
      <DataTable
        key={branchId ?? ''}
        waiting={!orgReady}
        caption={t(`${kind}.title`)}
        columns={columns}
        queryKey={[...paymentsKey(kind), branchId ?? null]}
        fetchPage={fetchPage}
        getRowId={(p) => p.id}
        searchable={false}
        exportFileName={kind === 'receipts' ? 'recibos-de-caja' : 'comprobantes-de-egreso'}
        onRowClick={(p) => setOpen(p.id)}
      />
      <FormDialog open={open !== null} title={t(`${kind}.detail`)} description={t('payments.immutable')} onClose={() => setOpen(null)} wide>
        {open ? <PaymentDetail kind={kind} id={open} /> : null}
      </FormDialog>
    </>
  );
}

/** Los medios de pago, los impuestos que pidieron las reglas y a qué se aplicó; lo que quedó a favor se aplica desde aquí. */
function PaymentDetail({ kind, id }: { kind: PaymentKind; id: string }) {
  const { t } = useTranslation('receivables');
  const format = useFormat();
  const canApply = usePermissions()(permissions.applicationCreate);
  const side = sideOf[kind];
  const found = useQuery({ queryKey: [...paymentsKey(kind), 'detail', id], queryFn: ({ signal }) => fetchPayment(kind, id, signal) });
  if (found.isPending) return <Spinner label={t('common:table.loading')} />;
  if (found.isError) return <ErrorState error={found.error} onRetry={() => void found.refetch()} />;
  const { payment, lines, taxes, credit, allocations, notes } = found.data;
  const currencyOf = (lineNumber: number | string) => lines.find((l) => Number(l.lineNumber) === Number(lineNumber))?.currency ?? payment.currency;
  return (
    <div className="space-y-5 text-sm">
      <p className="font-medium">{`${payment.number} · ${format.date(payment.date)} · ${payment.partyName ?? '—'}`}</p>
      <ul className="space-y-1">
        {lines.map((l) => (
          <li key={l.lineNumber} className="flex justify-between gap-4">
            <span>
              {t(`methods.${l.method}`, { defaultValue: l.method })}
              {l.reference ? <span className="text-muted-foreground">{` · ${l.reference}`}</span> : null}
            </span>
            <span className="tabular-nums">
              {format.money(l.amount, l.currency)}
              {l.currency !== payment.currency ? ` = ${format.money(l.paymentAmount, payment.currency)}` : ''}
            </span>
          </li>
        ))}
        {taxes.map((x) => (
          <li key={`${x.lineNumber}-${x.taxCode}`} className="flex justify-between gap-4 text-muted-foreground">
            <span>{`${x.taxCode} ${format.number(x.rate)} %`}</span>
            <span className="tabular-nums">{format.money(x.amount, currencyOf(x.lineNumber))}</span>
          </li>
        ))}
        <li className="flex justify-between gap-4 border-t border-border pt-1 font-medium">
          <span>{t('payments.total')}</span>
          <span className="tabular-nums">{format.money(payment.amount, payment.currency)}</span>
        </li>
        <li className="flex justify-between gap-4">
          <span>{t('payments.unapplied')}</span>
          <span className="tabular-nums">{format.money(credit.balance, credit.currency)}</span>
        </li>
      </ul>
      {notes ? <p className="text-muted-foreground">{notes}</p> : null}
      <Allocations side={side} item={credit} allocations={allocations} canReverse={canApply} />
      {Number(credit.balance) > 0 && canApply ? <ApplyCredit side={side} credit={credit} /> : null}
    </div>
  );
}
