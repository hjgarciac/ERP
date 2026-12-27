import { useQueries } from '@tanstack/react-query';
import { settle, type CollectionLine, type Settlement } from './collection';
import { isPositive, toDecimal } from '@/features/receivables/amounts';
import { fetchReceiptWorth, worthKey } from '@/features/receivables/worth';

/** Lo que vale un pago en la moneda de la venta. */
export interface Worth {
  amount: string;
  rate: string;
}

/** Lo que vale cada pago en otra moneda y cómo queda el cobro. El valor en divisas lo calcula la Api, con la tasa del recibo. */
export function useSettlement(lines: readonly CollectionLine[], total: string | number | null, currency: string, branchId: string | undefined) {
  const foreign = lines.filter((l) => l.currency !== currency && isPositive(l.amount));
  const queries = useQueries({
    queries: foreign.map((line) => {
      const request = { branchId: branchId ?? '', from: line.currency, to: currency, amount: toDecimal(line.amount) };
      return {
        queryKey: worthKey(request),
        queryFn: ({ signal }: { signal: AbortSignal }) => fetchReceiptWorth(request, signal),
        enabled: branchId !== undefined,
        meta: { suppressErrorToast: true },
      };
    }),
  });
  const worth = new Map<number, Worth>();
  foreign.forEach((line, index) => {
    const found = queries[index]?.data;
    if (found) worth.set(line.key, { amount: String(found.amount), rate: String(found.rate) });
  });
  const settlement: Settlement =
    total === null ? { status: 'incomplete' } : settle(lines, total, currency, new Map([...worth].map(([key, w]) => [key, w.amount])));
  return { settlement, worth, error: queries.find((q) => q.isError)?.error ?? null };
}
