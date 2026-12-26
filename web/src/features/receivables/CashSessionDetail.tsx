import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import type { CashSession, CashSessionSummary } from './cash';
import { useFormat } from '@/shared/i18n/useFormat';
import { useOrgContext } from '@/shared/layout/org';
import { cn } from '@/shared/lib/cn';
import { Badge } from '@/shared/ui/misc';

export function SessionStatus({ status }: { status: CashSessionSummary['status'] }) {
  const { t } = useTranslation('receivables');
  return <Badge className={status === 'pending_review' ? 'border-destructive text-destructive' : ''}>{t(`cash.status.${status}`)}</Badge>;
}

const head = 'py-1.5 pr-4 text-left font-medium text-muted-foreground';
const cell = 'py-1.5 pr-4 align-top';

/** Tabla sencilla, desplazable en pantallas estrechas. */
function Table({ caption, headers, children }: { caption: string; headers: { label: string; end?: boolean }[]; children: ReactNode }) {
  return (
    <div className="overflow-x-auto">
      <table className="w-full text-sm">
        <caption className="pb-1 text-left font-medium">{caption}</caption>
        <thead>
          <tr className="border-b border-border">
            {headers.map((h) => (
              <th key={h.label} scope="col" className={cn(head, h.end && 'text-right')}>
                {h.label}
              </th>
            ))}
          </tr>
        </thead>
        <tbody>{children}</tbody>
      </table>
    </div>
  );
}

export function CashMovements({ movements }: { movements: CashSession['movements'] }) {
  const { t } = useTranslation('receivables');
  const format = useFormat();
  if (movements.length === 0) return <p className="text-sm text-muted-foreground">{t('cash.noMovements')}</p>;
  return (
    <Table caption={t('cash.movements')} headers={[{ label: t('cash.concept') }, { label: t('cash.note') }, { label: t('entry.amount'), end: true }]}>
      {movements.map((m) => (
        <tr key={m.id} className="border-b border-border last:border-0">
          <td className={cell}>{m.kind === 'opening' ? t('cash.opening') : `${t(`cash.${m.kind as 'in' | 'out'}.label`)} · ${t(`cash.concepts.${m.concept}`, { defaultValue: m.concept })}`}</td>
          <td className={cell}>{m.note ?? '—'}</td>
          <td className={cn(cell, 'text-right whitespace-nowrap tabular-nums')}>{`${m.kind === 'out' ? '-' : ''}${format.money(m.amount, m.currency)}`}</td>
        </tr>
      ))}
    </Table>
  );
}

/** El arqueo de un turno cerrado: lo contado frente a lo que debía haber. Mientras está abierto solo hay movimientos. */
export function CashSessionDetail({ detail }: { detail: CashSession }) {
  const { t } = useTranslation('receivables');
  const format = useFormat();
  const context = useOrgContext().data;
  const { session, movements, counts, collected } = detail;
  const baseCurrency = context?.companies.find((c) => c.id === session.companyId)?.baseCurrency;
  return (
    <div className="space-y-5 text-sm">
      <div className="flex flex-wrap items-center gap-x-3 gap-y-1">
        <span className="font-medium">{`${session.registerCode} · ${session.registerName}`}</span>
        <SessionStatus status={session.status} />
        <span className="text-muted-foreground">
          {[session.cashierName ?? '—', `${t('cash.openedAt')} ${format.dateTime(session.openedAt)}`, session.closedAt ? `${t('cash.closedAt')} ${format.dateTime(session.closedAt)}` : null]
            .filter(Boolean)
            .join(' · ')}
        </span>
      </div>

      {session.status === 'open' ? <p className="text-muted-foreground">{t('cash.blind')}</p> : null}
      {counts.length > 0 ? (
        <Table
          caption={t('cash.count')}
          headers={[
            { label: t('items.currency') },
            { label: t('cash.expected'), end: true },
            { label: t('cash.counted'), end: true },
            { label: t('cash.difference'), end: true },
          ]}
        >
          {counts.map((c) => {
            const difference = Number(c.difference);
            return (
              <tr key={c.currency} className="border-b border-border last:border-0">
                <th scope="row" className={cn(cell, 'text-left font-normal')}>
                  {c.currency}
                </th>
                <td className={cn(cell, 'text-right whitespace-nowrap tabular-nums')}>{format.money(c.expected, c.currency)}</td>
                <td className={cn(cell, 'text-right whitespace-nowrap tabular-nums')}>{format.money(c.counted, c.currency)}</td>
                <td className={cn(cell, 'text-right whitespace-nowrap tabular-nums', difference < 0 && 'text-destructive')}>
                  {difference === 0 ? t('cash.exact') : `${t(difference > 0 ? 'cash.over' : 'cash.short')} ${format.money(String(c.difference).replace('-', ''), c.currency)}`}
                  {difference !== 0 && baseCurrency && baseCurrency !== c.currency ? (
                    <span className="block text-xs text-muted-foreground">{`= ${format.money(String(c.differenceBase).replace('-', ''), baseCurrency)}`}</span>
                  ) : null}
                </td>
              </tr>
            );
          })}
        </Table>
      ) : null}

      {collected.length > 0 ? (
        <Table caption={t('cash.collected')} headers={[{ label: t('entry.method') }, { label: t('cash.receipts'), end: true }, { label: t('entry.amount'), end: true }]}>
          {collected.map((c) => (
            <tr key={`${c.method}-${c.currency}`} className="border-b border-border last:border-0">
              <td className={cell}>{t(`methods.${c.method}`, { defaultValue: c.method })}</td>
              <td className={cn(cell, 'text-right whitespace-nowrap tabular-nums')}>{format.number(c.receipts)}</td>
              <td className={cn(cell, 'text-right whitespace-nowrap tabular-nums')}>{format.money(c.amount, c.currency)}</td>
            </tr>
          ))}
        </Table>
      ) : null}

      <CashMovements movements={movements} />

      {detail.closingNote || detail.reviewedAt ? (
        <dl className="space-y-2">
          {detail.closingNote ? (
            <div>
              <dt className="text-muted-foreground">{t('cash.closingNote')}</dt>
              <dd>{detail.closingNote}</dd>
            </div>
          ) : null}
          {detail.reviewedAt ? (
            <div>
              <dt className="text-muted-foreground">{t('cash.reviewedBy', { name: detail.reviewerName ?? '—', date: format.dateTime(detail.reviewedAt) })}</dt>
              <dd>{detail.reviewNote}</dd>
            </div>
          ) : null}
        </dl>
      ) : null}
    </div>
  );
}
