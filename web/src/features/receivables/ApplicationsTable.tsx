import { useTranslation } from 'react-i18next';
import { isPositive, toDecimal } from './amounts';
import type { OpenItem } from './api';
import type { Chosen } from './helpers';
import { useFormat } from '@/shared/i18n/useFormat';
import { Input } from '@/shared/ui/input';

/** Facturas con saldo para marcar cuáles se abonan y con cuánto. */
export function ApplicationsTable({ items, chosen, onChange }: { items: readonly OpenItem[]; chosen: Chosen; onChange: (chosen: Chosen) => void }) {
  const { t } = useTranslation('receivables');
  const format = useFormat();
  const toggle = (id: string, on: boolean) => {
    const { [id]: _removed, ...rest } = chosen;
    onChange(on ? { ...rest, [id]: '' } : rest);
  };
  return (
    <div className="overflow-x-auto">
      <table className="w-full text-sm">
        <caption className="sr-only">{t('apply.caption')}</caption>
        <thead>
          <tr className="text-left text-muted-foreground">
            <th scope="col" className="p-2">{t('apply.document')}</th>
            <th scope="col" className="p-2">{t('items.dueDate')}</th>
            <th scope="col" className="p-2 text-right">{t('items.balance')}</th>
            <th scope="col" className="p-2">{t('apply.amount')}</th>
          </tr>
        </thead>
        <tbody>
          {items.map((item) => {
            const amount = chosen[item.id];
            const number = item.number ?? '—';
            const exceeds = amount !== undefined && isPositive(amount) && Number(toDecimal(amount)) > Number(item.balance);
            return (
              <tr key={item.id} className="border-t border-border">
                <td className="p-2">
                  <label className="flex items-center gap-2">
                    <input type="checkbox" checked={amount !== undefined} onChange={(e) => toggle(item.id, e.target.checked)} />
                    {number}
                  </label>
                </td>
                <td className="p-2">{format.date(item.dueDate)}</td>
                <td className="p-2 text-right tabular-nums">{format.money(item.balance, item.currency)}</td>
                <td className="p-2">
                  <Input
                    aria-label={t('apply.amountOf', { number })}
                    inputMode="decimal"
                    className="w-36"
                    disabled={amount === undefined}
                    placeholder={t('apply.all')}
                    value={amount ?? ''}
                    aria-invalid={exceeds || undefined}
                    onChange={(e) => onChange({ ...chosen, [item.id]: e.target.value })}
                  />
                  {exceeds ? <p className="mt-1 text-xs text-destructive">{t('apply.exceeds')}</p> : null}
                </td>
              </tr>
            );
          })}
        </tbody>
      </table>
      <p className="mt-2 text-xs text-muted-foreground">{t('apply.help')}</p>
    </div>
  );
}
