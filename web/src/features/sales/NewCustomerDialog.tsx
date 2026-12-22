import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { customerChoice } from './api';
import { useMakeCustomer, type Party } from '@/features/parties/api';
import { PartyForm } from '@/features/parties/PartyForm';
import { ErrorState } from '@/shared/ui/ErrorState';
import { FormDialog } from '@/shared/ui/form-dialog';
import { Spinner } from '@/shared/ui/misc';
import type { Choice } from '@/shared/ui/search-select';

/** Lo buscado con cifras es su identificación; lo demás, su nombre. */
function prefillOf(search: string) {
  if (!search) return undefined;
  return /^[\d.\-\s]+$/.test(search) ? { idNumber: search.replace(/[^0-9]/g, '') } : { name: search };
}

/**
 * Alta del cliente que no existe sin dejar el documento: se crea el tercero y se le da el rol de cliente.
 * Si el rol falla, el tercero ya existe: se reintenta solo el rol (crearlo otra vez chocaría con su identificación).
 */
export function NewCustomerDialog({
  open,
  search,
  onClose,
  onCreated,
}: {
  open: boolean;
  search: string;
  onClose: () => void;
  onCreated: (customer: Choice) => void;
}) {
  const { t } = useTranslation('sales');
  return (
    <FormDialog open={open} title={t('quick.newCustomer')} description={t('quick.newCustomerHelp')} onClose={onClose}>
      <NewCustomer search={search} onCreated={onCreated} />
    </FormDialog>
  );
}

function NewCustomer({ search, onCreated }: { search: string; onCreated: (customer: Choice) => void }) {
  const { t } = useTranslation('sales');
  const makeCustomer = useMakeCustomer();
  const [party, setParty] = useState<Party | null>(null);
  const assign = (created: Party) => makeCustomer.mutate({ partyId: created.id }, { onSuccess: () => onCreated(customerChoice(created)) });

  if (!party) {
    return (
      <PartyForm
        existing={null}
        prefill={prefillOf(search)}
        onDone={(created) => {
          setParty(created);
          assign(created);
        }}
      />
    );
  }
  return makeCustomer.isError ? (
    <ErrorState error={makeCustomer.error} onRetry={() => assign(party)} />
  ) : (
    <Spinner label={t('quick.makingCustomer', { name: party.displayName })} />
  );
}
