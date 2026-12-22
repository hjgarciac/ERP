import { useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { fetchPartyItems, itemsKey, useApplyCredit, useReverseAllocation, type Allocation, type OpenItem, type Side } from './api';
import { ApplicationsTable } from './ApplicationsTable';
import { isValidChoice, toApplications, type Chosen } from './helpers';
import { useFormat } from '@/shared/i18n/useFormat';
import { Button } from '@/shared/ui/button';
import { ErrorState } from '@/shared/ui/ErrorState';
import { TextField } from '@/shared/ui/form-dialog';
import { Badge, Card, Spinner } from '@/shared/ui/misc';
import { toast } from '@/shared/ui/toast-store';

/** Qué se ha aplicado contra una partida, con su diferencia en cambio; lo manual se puede desaplicar. */
export function Allocations({
  side,
  item,
  allocations,
  canReverse,
}: {
  side: Side;
  /** La partida desde la que se miran: sus importes se muestran en su moneda. */
  item: OpenItem;
  allocations: readonly Allocation[];
  canReverse: boolean;
}) {
  const { t } = useTranslation('receivables');
  const format = useFormat();
  const reverse = useReverseAllocation(side);
  const [reversing, setReversing] = useState<string | null>(null);
  const [reason, setReason] = useState('');
  if (allocations.length === 0) return <p className="text-sm text-muted-foreground">{t('allocations.none')}</p>;
  return (
    <section className="space-y-2 text-sm">
      <h3 className="font-medium">{t('allocations.title')}</h3>
      {reverse.error ? <ErrorState error={reverse.error} /> : null}
      <div className="overflow-x-auto">
        <table className="w-full">
          <caption className="sr-only">{t('allocations.title')}</caption>
          <thead>
            <tr className="text-left text-muted-foreground">
              <th scope="col" className="py-1 pr-2">{t('allocations.document')}</th>
              <th scope="col" className="py-1 pr-2">{t('allocations.date')}</th>
              <th scope="col" className="py-1 pr-2 text-right">{t('allocations.amount')}</th>
              <th scope="col" className="py-1 pr-2 text-right">{t('allocations.fx')}</th>
              <th scope="col" className="py-1">
                <span className="sr-only">{t('allocations.actions')}</span>
              </th>
            </tr>
          </thead>
          <tbody>
            {allocations.map((a) => {
              const number = a.otherNumber ?? '—';
              return (
                <tr key={a.id} className="border-t border-border">
                  <td className="py-1 pr-2">
                    {number} <span className="text-muted-foreground">{t(`sources.${a.otherSourceType}`, { defaultValue: a.otherSourceType })}</span>
                  </td>
                  <td className="py-1 pr-2">{format.date(a.appliedOn)}</td>
                  <td className="py-1 pr-2 text-right tabular-nums">
                    {format.money(a.chargeItemId === item.id ? a.chargeAmount : a.creditAmount, item.currency)}
                  </td>
                  <td className="py-1 pr-2 text-right tabular-nums">
                    {Number(a.fxDifference) === 0 ? '—' : format.money(a.fxDifference, item.baseCurrency)}
                  </td>
                  <td className="py-1 text-right">
                    {a.reversedOn ? (
                      <Badge>{t('allocations.reversed', { date: format.date(a.reversedOn) })}</Badge>
                    ) : a.automatic ? (
                      <Badge>{t('allocations.automatic')}</Badge>
                    ) : canReverse ? (
                      <Button
                        size="sm"
                        variant="outline"
                        aria-label={t('allocations.reverseOne', { number })}
                        onClick={() => {
                          reverse.reset();
                          setReason('');
                          setReversing(a.id);
                        }}
                      >
                        {t('allocations.reverse')}
                      </Button>
                    ) : null}
                  </td>
                </tr>
              );
            })}
          </tbody>
        </table>
      </div>
      {reversing ? (
        <Card className="space-y-3">
          <p>{t('allocations.reverseHelp')}</p>
          <TextField label={t('allocations.reason')} value={reason} maxLength={500} onChange={setReason} />
          <div className="flex justify-end gap-2">
            <Button variant="outline" onClick={() => setReversing(null)}>
              {t('common:actions.cancel')}
            </Button>
            <Button
              variant="destructive"
              disabled={reverse.isPending}
              onClick={() =>
                reverse.mutate(
                  { id: reversing, reason: reason.trim() || null },
                  {
                    onSuccess: () => {
                      setReversing(null);
                      toast({ variant: 'success', title: t('allocations.done') });
                    },
                  },
                )
              }
            >
              {t('allocations.confirm')}
            </Button>
          </div>
        </Card>
      ) : null}
    </section>
  );
}

/** Usar un anticipo o saldo a favor en las facturas abiertas del mismo tercero. */
export function ApplyCredit({ side, credit }: { side: Side; credit: OpenItem }) {
  const { t } = useTranslation('receivables');
  const [chosen, setChosen] = useState<Chosen>({});
  const apply = useApplyCredit(side);
  const open = useQuery({
    queryKey: [...itemsKey(side), 'party', credit.companyId, credit.partyId],
    queryFn: ({ signal }) => fetchPartyItems(side, credit.companyId, credit.partyId, signal),
  });
  const charges = open.data?.items.filter((i) => i.nature === 'charge') ?? [];
  const applications = toApplications(charges, chosen);
  return (
    <section className="space-y-2">
      <h3 className="text-sm font-medium">{t('apply.title')}</h3>
      {open.isPending ? <Spinner label={t('common:table.loading')} /> : null}
      {open.isError ? <ErrorState error={open.error} onRetry={() => void open.refetch()} /> : null}
      {open.isSuccess && charges.length === 0 ? <p className="text-sm text-muted-foreground">{t('apply.none')}</p> : null}
      {charges.length > 0 ? (
        <>
          <ApplicationsTable items={charges} chosen={chosen} onChange={setChosen} />
          {apply.error ? <ErrorState error={apply.error} /> : null}
          <div className="flex justify-end">
            <Button
              disabled={applications.length === 0 || !isValidChoice(charges, chosen) || apply.isPending}
              onClick={() =>
                apply.mutate(
                  { id: credit.id, applications },
                  {
                    onSuccess: () => {
                      setChosen({});
                      toast({ variant: 'success', title: t('apply.done') });
                    },
                  },
                )
              }
            >
              {t('apply.submit')}
            </Button>
          </div>
        </>
      ) : null}
    </section>
  );
}
