import { useQuery } from '@tanstack/react-query';
import { useNavigate } from '@tanstack/react-router';
import { Plus, Trash2 } from 'lucide-react';
import { useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { isPositive, subtractDecimals, sumDecimals, toDecimal } from './amounts';
import { fetchPartyItems, itemsKey, partyChoices, paymentMethods, readPermission, sideOf, useCreatePayment, type PaymentKind } from './api';
import { ApplicationsTable } from './ApplicationsTable';
import { isValidChoice, toApplications, type Chosen } from './helpers';
import { permissions as currencyPermissions, useRateTypes } from '@/features/currencies/api';
import { usePermissions } from '@/shared/auth/me';
import { todayIn } from '@/shared/i18n/today';
import { useFormat } from '@/shared/i18n/useFormat';
import { useActiveOrg, type OrgBranch, type OrgCompany } from '@/shared/layout/org';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import { ErrorState } from '@/shared/ui/ErrorState';
import { Field } from '@/shared/ui/field';
import { TextField } from '@/shared/ui/form-dialog';
import { Input, NativeSelect } from '@/shared/ui/input';
import { Card, PageHeader, Spinner } from '@/shared/ui/misc';
import { SearchSelect, type Choice } from '@/shared/ui/search-select';
import { toast } from '@/shared/ui/toast-store';

export const NewReceiptPage = () => <PaymentEntryPage kind="receipts" />;
export const NewDisbursementPage = () => <PaymentEntryPage kind="disbursements" />;

function PaymentEntryPage({ kind }: { kind: PaymentKind }) {
  const { t } = useTranslation('receivables');
  usePageTitle(t(`${kind}.new`));
  const org = useActiveOrg();
  return (
    <>
      <PageHeader title={t(`${kind}.new`)} description={t(`${kind}.newDescription`)} />
      {org?.branch ? (
        // Otra sucursal u otra empresa: otro recibo.
        <PaymentForm key={org.branch.id} kind={kind} company={org.company} branch={org.branch} />
      ) : (
        <p className="text-sm text-muted-foreground">{t('entry.noBranch')}</p>
      )}
    </>
  );
}

interface Line {
  key: number;
  method: string;
  amount: string;
  currency: string;
  rate: string;
  reference: string;
}

/** Un pago con sus medios (en la moneda que sea) y las facturas que cancela; lo que sobre queda como anticipo. */
function PaymentForm({ kind, company, branch }: { kind: PaymentKind; company: OrgCompany; branch: OrgBranch }) {
  const { t } = useTranslation('receivables');
  const format = useFormat();
  const navigate = useNavigate();
  const can = usePermissions();
  const side = sideOf[kind];
  const rateTypes = useRateTypes(can(currencyPermissions.ratesRead));
  const currencies = [...new Set([company.baseCurrency, ...(rateTypes.data?.currencies ?? [])])];
  const [party, setParty] = useState<Choice | null>(null);
  const [date, setDate] = useState(() => todayIn(branch.timeZone));
  const [currency, setCurrency] = useState(company.baseCurrency);
  const [lines, setLines] = useState<Line[]>([{ key: 1, method: 'cash', amount: '', currency: company.baseCurrency, rate: '', reference: '' }]);
  const [chosen, setChosen] = useState<Chosen>({});
  const [notes, setNotes] = useState('');
  const create = useCreatePayment(kind);

  const canRead = can(readPermission[side]);
  const open = useQuery({
    queryKey: [...itemsKey(side), 'party', company.id, party?.id ?? null],
    queryFn: ({ signal }) => fetchPartyItems(side, company.id, party!.id, signal),
    enabled: party !== null && canRead,
  });
  const charges = open.data?.items.filter((i) => i.nature === 'charge') ?? [];

  const change = (key: number, patch: Partial<Line>) => setLines((all) => all.map((l) => (l.key === key ? { ...l, ...patch } : l)));
  const add = () =>
    setLines((all) => [...all, { key: Math.max(...all.map((l) => l.key)) + 1, method: 'transfer', amount: '', currency, rate: '', reference: '' }]);
  const changeCurrency = (next: string) => {
    // Las líneas que seguían la moneda del pago la siguen también ahora.
    setLines((all) => all.map((l) => (l.currency === currency ? { ...l, currency: next, rate: '' } : l)));
    setCurrency(next);
  };

  const validLines = lines.every((l) => isPositive(l.amount) && (l.currency === currency || l.rate.trim() === '' || isPositive(l.rate)));
  const complete = party !== null && date !== '' && validLines && isValidChoice(charges, chosen);

  // Con una sola moneda se puede decir cuánto sobra; con varias lo calcula la Api con la tasa del día.
  const marked = charges.filter((i) => chosen[i.id] !== undefined);
  const oneCurrency = lines.every((l) => l.currency === currency) && marked.every((i) => i.currency === currency);
  const received = oneCurrency ? sumDecimals(lines.filter((l) => isPositive(l.amount)).map((l) => toDecimal(l.amount))) : null;
  const toApply = sumDecimals(marked.map((i) => (isPositive(chosen[i.id]!) ? toDecimal(chosen[i.id]!) : i.balance)));
  const left = received === null ? null : subtractDecimals(received, toApply);

  const submit = (event: FormEvent) => {
    event.preventDefault();
    if (!complete || create.isPending) return;
    create.mutate(
      {
        branchId: branch.id,
        partyId: party.id,
        currency,
        date,
        lines: lines.map((l) => ({
          method: l.method,
          amount: toDecimal(l.amount),
          currency: l.currency,
          rate: l.currency !== currency && l.rate.trim() ? toDecimal(l.rate) : null,
          reference: l.reference.trim() || null,
        })),
        applications: toApplications(charges, chosen),
        notes: notes.trim() || null,
      },
      {
        onSuccess: ({ payment }) => {
          toast({ variant: 'success', title: t(`${kind}.issued`, { number: payment.number }), description: format.money(payment.amount, payment.currency) });
          void navigate({ to: kind === 'receipts' ? '/receivables/receipts' : '/receivables/disbursements' });
        },
      },
    );
  };

  return (
    <form noValidate onSubmit={submit} className="space-y-4">
      <Card className="space-y-4">
        <SearchSelect
          label={t(`${side}.party`)}
          searchLabel={t(`${side}.partySearch`)}
          emptyOption={t(`${side}.noParty`)}
          queryKey={partyChoices[side].queryKey}
          fetchPage={partyChoices[side].fetchPage}
          value={party}
          onChange={(value) => {
            setParty(value);
            setChosen({});
          }}
        />
        <div className="grid gap-4 sm:grid-cols-2">
          <TextField label={t('payments.date')} type="date" value={date} onChange={setDate} />
          <Field label={t('entry.currency')} help={t('entry.currencyHelp')}>
            {(c) => (
              <NativeSelect {...c} value={currency} onChange={(e) => changeCurrency(e.target.value)}>
                {currencies.map((code) => (
                  <option key={code}>{code}</option>
                ))}
              </NativeSelect>
            )}
          </Field>
        </div>
      </Card>

      <Card className="space-y-3">
        <h2 className="text-sm font-medium">{t('entry.methods')}</h2>
        {lines.map((l, index) => (
          <fieldset key={l.key} className="grid items-start gap-3 sm:grid-cols-6">
            <legend className="sr-only">{t('entry.line', { line: index + 1 })}</legend>
            <Field label={t('entry.method')}>
              {(c) => (
                <NativeSelect {...c} value={l.method} onChange={(e) => change(l.key, { method: e.target.value })}>
                  {paymentMethods.map((m) => (
                    <option key={m} value={m}>
                      {t(`methods.${m}`)}
                    </option>
                  ))}
                </NativeSelect>
              )}
            </Field>
            <Field label={t('entry.amount')} error={l.amount.trim() !== '' && !isPositive(l.amount) ? t('entry.amountInvalid') : undefined}>
              {(c) => <Input {...c} inputMode="decimal" autoComplete="off" value={l.amount} onChange={(e) => change(l.key, { amount: e.target.value })} />}
            </Field>
            <Field label={t('entry.lineCurrency')}>
              {(c) => (
                <NativeSelect {...c} value={l.currency} onChange={(e) => change(l.key, { currency: e.target.value, rate: '' })}>
                  {currencies.map((code) => (
                    <option key={code}>{code}</option>
                  ))}
                </NativeSelect>
              )}
            </Field>
            {l.currency !== currency ? (
              <Field label={t('entry.rate')} help={t('entry.rateHelp', { from: l.currency, to: currency })}>
                {(c) => <Input {...c} inputMode="decimal" autoComplete="off" value={l.rate} onChange={(e) => change(l.key, { rate: e.target.value })} />}
              </Field>
            ) : null}
            <Field label={t('entry.reference')}>
              {(c) => <Input {...c} maxLength={100} autoComplete="off" value={l.reference} onChange={(e) => change(l.key, { reference: e.target.value })} />}
            </Field>
            {lines.length > 1 ? (
              <Button
                variant="ghost"
                size="icon"
                className="sm:mt-6"
                aria-label={t('entry.removeLine', { line: index + 1 })}
                onClick={() => setLines((all) => all.filter((x) => x.key !== l.key))}
              >
                <Trash2 aria-hidden />
              </Button>
            ) : null}
          </fieldset>
        ))}
        <Button variant="outline" size="sm" onClick={add}>
          <Plus aria-hidden />
          {t('entry.addLine')}
        </Button>
      </Card>

      {party ? (
        <Card className="space-y-2">
          <h2 className="text-sm font-medium">{t('entry.invoices')}</h2>
          {!canRead ? <p className="text-sm text-muted-foreground">{t('entry.cannotRead')}</p> : null}
          {open.isLoading ? <Spinner label={t('common:table.loading')} /> : null}
          {open.isError ? <ErrorState error={open.error} onRetry={() => void open.refetch()} /> : null}
          {open.isSuccess && charges.length === 0 ? <p className="text-sm text-muted-foreground">{t('entry.noInvoices')}</p> : null}
          {charges.length > 0 ? <ApplicationsTable items={charges} chosen={chosen} onChange={setChosen} /> : null}
        </Card>
      ) : null}

      <Card className="space-y-4">
        <Field label={t('entry.notes')}>
          {(c) => <Input {...c} maxLength={1000} value={notes} onChange={(e) => setNotes(e.target.value)} />}
        </Field>
        {received !== null && left !== null ? (
          <dl className="ml-auto grid max-w-sm grid-cols-2 gap-x-4 gap-y-1 text-sm" aria-live="polite">
            <dt className="text-muted-foreground">{t('payments.total')}</dt>
            <dd className="text-right tabular-nums">{format.money(received, currency)}</dd>
            <dt className="text-muted-foreground">{t('entry.marked')}</dt>
            <dd className="text-right tabular-nums">{format.money(toApply, currency)}</dd>
            {left.startsWith('-') ? null : (
              <>
                <dt className="text-muted-foreground">{t('entry.left')}</dt>
                <dd className="text-right tabular-nums">{format.money(left, currency)}</dd>
              </>
            )}
          </dl>
        ) : (
          <p className="text-right text-sm text-muted-foreground">{t('entry.converted')}</p>
        )}
      </Card>

      {create.error ? <ErrorState error={create.error} /> : null}
      <div className="flex justify-end">
        <Button type="submit" disabled={!complete || create.isPending}>
          {t(`${kind}.submit`)}
        </Button>
      </div>
    </form>
  );
}
