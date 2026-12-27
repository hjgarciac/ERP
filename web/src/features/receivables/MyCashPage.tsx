import { useQuery } from '@tanstack/react-query';
import { Link } from '@tanstack/react-router';
import { ArrowDownToLine, ArrowUpFromLine, LockKeyhole, Plus } from 'lucide-react';
import { useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { isAmount, isPositive, toDecimal } from './amounts';
import { permissions } from './api';
import {
  cashConcepts,
  cashLines,
  currentSessionKey,
  fetchCurrentSession,
  fetchRegisters,
  registersKey,
  toCashAmounts,
  useCloseSession,
  useMoveCash,
  useOpenSession,
  type CashDirection,
  type CashLine,
  type CashSession,
} from './cash';
import { CashAmountField, CashAmounts } from './CashAmounts';
import { CashMovements, CashSessionDetail } from './CashSessionDetail';
import { permissions as currencyPermissions, useRateTypes } from '@/features/currencies/api';
import { usePermissions } from '@/shared/auth/me';
import { useFormat } from '@/shared/i18n/useFormat';
import { useActiveOrg, useOrgContext, useOrgReady, type OrgBranch } from '@/shared/layout/org';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import { ErrorState } from '@/shared/ui/ErrorState';
import { Field } from '@/shared/ui/field';
import { FormDialog, FormShell, TextField } from '@/shared/ui/form-dialog';
import { NativeSelect } from '@/shared/ui/input';
import { Card, PageHeader, Spinner } from '@/shared/ui/misc';
import { toast } from '@/shared/ui/toast-store';

/** La moneda de la empresa primero y después las demás con las que trabaja. */
function useCashCurrencies(baseCurrency: string): string[] {
  const rateTypes = useRateTypes(usePermissions()(currencyPermissions.ratesRead));
  return [...new Set([baseCurrency, ...(rateTypes.data?.currencies ?? [])])];
}

/** El turno propio: abrirlo, registrar lo que entra o sale sin ser un cobro, contar y cerrar. */
export function MyCashPage() {
  const { t } = useTranslation('receivables');
  usePageTitle(t('cash.mine.title'));
  const branch = useActiveOrg()?.branch;
  const orgReady = useOrgReady();
  const current = useQuery({ queryKey: currentSessionKey, queryFn: ({ signal }) => fetchCurrentSession(signal) });
  // El arqueo del turno que se acaba de cerrar: después, el cajero ya no lo puede volver a pedir.
  const [closed, setClosed] = useState<CashSession | null>(null);

  let content;
  if (closed) {
    content = (
      <Card className="space-y-4">
        <h2 className="font-medium">{t('cash.mine.closed')}</h2>
        {closed.session.status === 'pending_review' ? <p className="text-sm">{t('cash.mine.pendingReview')}</p> : null}
        <CashSessionDetail detail={closed} />
        <div className="flex justify-end">
          <Button onClick={() => setClosed(null)}>{t('cash.mine.done')}</Button>
        </div>
      </Card>
    );
  } else if (current.isPending || !orgReady) {
    content = <Spinner label={t('common:table.loading')} />;
  } else if (current.isError) {
    content = <ErrorState error={current.error} onRetry={() => void current.refetch()} />;
  } else if (current.data) {
    content = <OpenSession key={current.data.session.id} detail={current.data} onClosed={setClosed} />;
  } else if (branch) {
    content = <OpenForm key={branch.id} branch={branch} />;
  } else {
    content = <p className="text-sm text-muted-foreground">{t('cash.mine.noBranch')}</p>;
  }

  return (
    <>
      <PageHeader title={t('cash.mine.title')} description={t('cash.mine.description')} />
      {content}
    </>
  );
}

function OpenForm({ branch }: { branch: OrgBranch }) {
  const { t } = useTranslation('receivables');
  const company = useActiveOrg()!.company;
  const currencies = useCashCurrencies(company.baseCurrency);
  const registers = useQuery({
    queryKey: [...registersKey, branch.id, 'active'],
    queryFn: ({ signal }) => fetchRegisters(branch.id, { cursor: null, limit: 100, active: true }, signal),
  });
  const [registerId, setRegisterId] = useState('');
  const [lines, setLines] = useState<CashLine[]>(() => cashLines([company.baseCurrency]));
  const open = useOpenSession();

  if (registers.isPending) return <Spinner label={t('common:table.loading')} />;
  if (registers.isError) return <ErrorState error={registers.error} onRetry={() => void registers.refetch()} />;
  if (registers.data.items.length === 0) return <p className="text-sm text-muted-foreground">{t('cash.mine.noRegisters', { branch: branch.name })}</p>;

  const free = registers.data.items.some((r) => r.id === registerId && !r.inUse);
  // Una moneda en blanco es que no hay base en ella.
  const declared = lines.filter((l) => l.amount.trim() !== '');
  const complete = free && declared.every((l) => isAmount(l.amount));
  const submit = (event: FormEvent) => {
    event.preventDefault();
    if (!complete || open.isPending) return;
    open.mutate(
      { registerId, opening: toCashAmounts(declared.filter((l) => isPositive(l.amount))) },
      { onSuccess: ({ session }) => toast({ variant: 'success', title: t('cash.mine.opened', { register: session.registerCode }) }) },
    );
  };
  return (
    <Card className="max-w-2xl">
      <form noValidate onSubmit={submit} className="space-y-4">
        <h2 className="font-medium">{t('cash.mine.open')}</h2>
        <Field label={t('cash.register')} help={t('cash.mine.registerHelp', { branch: branch.name })}>
          {(c) => (
            <NativeSelect {...c} required value={registerId} onChange={(e) => setRegisterId(e.target.value)}>
              <option value="">{t('cash.mine.choose')}</option>
              {registers.data.items.map((r) => (
                <option key={r.id} value={r.id} disabled={r.inUse}>
                  {`${r.code} · ${r.name}${r.inUse ? ` (${t('cash.inUse')})` : ''}`}
                </option>
              ))}
            </NativeSelect>
          )}
        </Field>
        <fieldset className="space-y-2">
          <legend className="text-sm font-medium">{t('cash.opening')}</legend>
          <p className="text-xs text-muted-foreground">{t('cash.mine.openingHelp')}</p>
          <CashAmounts lines={lines} currencies={currencies} allowZero onChange={setLines} />
        </fieldset>
        {open.error ? <ErrorState error={open.error} /> : null}
        <div className="flex justify-end">
          <Button type="submit" disabled={!complete || open.isPending}>
            {t('cash.mine.open')}
          </Button>
        </div>
      </form>
    </Card>
  );
}

function OpenSession({ detail, onClosed }: { detail: CashSession; onClosed: (closed: CashSession) => void }) {
  const { t } = useTranslation('receivables');
  const format = useFormat();
  const can = usePermissions();
  const active = useActiveOrg()?.branch?.id;
  const context = useOrgContext().data;
  const { session, movements } = detail;
  const branch = context?.branches.find((b) => b.id === session.branchId)?.name ?? '—';
  const baseCurrency = context?.companies.find((c) => c.id === session.companyId)?.baseCurrency ?? '';
  const [dialog, setDialog] = useState<CashDirection | 'close' | null>(null);
  const done = () => setDialog(null);
  return (
    <div className="space-y-4">
      <Card className="space-y-4">
        <div>
          <h2 className="font-medium">{`${session.registerCode} · ${session.registerName}`}</h2>
          <p className="text-sm text-muted-foreground">{`${branch} · ${t('cash.openedAt')} ${format.dateTime(session.openedAt)}`}</p>
        </div>
        {active !== undefined && active !== session.branchId ? <p className="text-sm text-destructive">{t('cash.mine.otherBranch', { branch })}</p> : null}
        <div className="flex flex-wrap gap-2">
          {can(permissions.receiptCreate) ? (
            <Button asChild>
              <Link to="/receivables/receipts/new">
                <Plus aria-hidden />
                {t('receipts.new')}
              </Link>
            </Button>
          ) : null}
          <Button variant="outline" onClick={() => setDialog('in')}>
            <ArrowDownToLine aria-hidden />
            {t('cash.in.new')}
          </Button>
          <Button variant="outline" onClick={() => setDialog('out')}>
            <ArrowUpFromLine aria-hidden />
            {t('cash.out.new')}
          </Button>
          <Button variant="outline" onClick={() => setDialog('close')}>
            <LockKeyhole aria-hidden />
            {t('cash.mine.close')}
          </Button>
        </div>
      </Card>
      <Card>
        <CashMovements movements={movements} />
      </Card>
      <FormDialog
        open={dialog === 'in' || dialog === 'out'}
        title={dialog === 'out' ? t('cash.out.new') : t('cash.in.new')}
        description={dialog === 'out' ? t('cash.out.description') : t('cash.in.description')}
        onClose={done}
      >
        {dialog === 'in' || dialog === 'out' ? <MovementForm sessionId={session.id} direction={dialog} baseCurrency={baseCurrency} onDone={done} /> : null}
      </FormDialog>
      <FormDialog open={dialog === 'close'} title={t('cash.mine.close')} description={t('cash.mine.closeDescription')} onClose={done}>
        <CloseForm detail={detail} baseCurrency={baseCurrency} onClosed={onClosed} />
      </FormDialog>
    </div>
  );
}

function MovementForm({ sessionId, direction, baseCurrency, onDone }: { sessionId: string; direction: CashDirection; baseCurrency: string; onDone: () => void }) {
  const { t } = useTranslation('receivables');
  const currencies = useCashCurrencies(baseCurrency);
  const move = useMoveCash(sessionId);
  const [form, setForm] = useState<{ concept: string; currency: string; amount: string; note: string }>({ concept: cashConcepts[direction][0], currency: baseCurrency, amount: '', note: '' });
  const set = (change: Partial<typeof form>) => setForm({ ...form, ...change });
  return (
    <FormShell
      error={move.error}
      disabled={move.isPending || !isPositive(form.amount) || !form.note.trim()}
      submitLabel={t(`cash.${direction}.submit`)}
      onSubmit={() =>
        move.mutate(
          { kind: direction, concept: form.concept, currency: form.currency, amount: toDecimal(form.amount), note: form.note.trim() },
          {
            onSuccess: () => {
              toast({ variant: 'success', title: t(`cash.${direction}.saved`) });
              onDone();
            },
          },
        )
      }
    >
      <Field label={t('cash.concept')}>
        {(c) => (
          <NativeSelect {...c} value={form.concept} onChange={(e) => set({ concept: e.target.value })}>
            {cashConcepts[direction].map((concept) => (
              <option key={concept} value={concept}>
                {t(`cash.concepts.${concept}`)}
              </option>
            ))}
          </NativeSelect>
        )}
      </Field>
      <div className="grid grid-cols-[7rem_1fr] gap-3">
        <Field label={t('items.currency')}>
          {(c) => (
            <NativeSelect {...c} value={form.currency} onChange={(e) => set({ currency: e.target.value })}>
              {currencies.map((code) => (
                <option key={code}>{code}</option>
              ))}
            </NativeSelect>
          )}
        </Field>
        <CashAmountField label={t('entry.amount')} currency={form.currency} value={form.amount} onChange={(amount) => set({ amount })} />
      </div>
      <TextField label={t('cash.note')} help={t('cash.noteHelp')} required maxLength={500} value={form.note} onChange={(note) => set({ note })} />
    </FormShell>
  );
}

/** Dos pasos: contar y confirmar. Ni aquí ni en los errores aparece cuánto debería haber. */
function CloseForm({ detail, baseCurrency, onClosed }: { detail: CashSession; baseCurrency: string; onClosed: (closed: CashSession) => void }) {
  const { t } = useTranslation('receivables');
  const format = useFormat();
  const known = useCashCurrencies(baseCurrency);
  const moved = [...new Set([baseCurrency, ...detail.movements.map((m) => m.currency)])];
  const [lines, setLines] = useState<CashLine[]>(() => cashLines(moved));
  const [note, setNote] = useState('');
  const [confirming, setConfirming] = useState(false);
  const close = useCloseSession(detail.session.id);

  if (!confirming) {
    return (
      <FormShell error={null} disabled={!lines.every((l) => isAmount(l.amount))} submitLabel={t('cash.mine.continue')} onSubmit={() => setConfirming(true)}>
        <CashAmounts lines={lines} currencies={[...new Set([...moved, ...known])]} allowZero onChange={setLines} />
        <p className="text-xs text-muted-foreground">{t('cash.mine.countHelp')}</p>
        <TextField label={t('cash.mine.closingNote')} maxLength={500} value={note} onChange={setNote} />
      </FormShell>
    );
  }
  return (
    <div className="space-y-4">
      <p className="text-sm">{t('cash.mine.confirm')}</p>
      <dl className="grid grid-cols-2 gap-x-4 gap-y-1 text-sm">
        {lines.map((l) => (
          <div key={l.key} className="contents">
            <dt className="text-muted-foreground">{l.currency}</dt>
            <dd className="text-right font-medium tabular-nums">{format.money(toDecimal(l.amount), l.currency)}</dd>
          </div>
        ))}
      </dl>
      {close.error ? <ErrorState error={close.error} /> : null}
      <div className="flex justify-end gap-2 pt-2">
        <Button
          variant="outline"
          disabled={close.isPending}
          onClick={() => {
            close.reset();
            setConfirming(false);
          }}
        >
          {t('cash.mine.recount')}
        </Button>
        <Button disabled={close.isPending} onClick={() => close.mutate({ counts: toCashAmounts(lines), note: note.trim() || null }, { onSuccess: onClosed })}>
          {t('cash.mine.confirmClose')}
        </Button>
      </div>
    </div>
  );
}
