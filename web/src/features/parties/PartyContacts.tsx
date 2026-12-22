import { Pencil, Plus } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { permissions, useSaveContact, type PartyContact } from './api';
import { ItemList } from './ItemList';
import { orNull } from '@/shared/lib/text';
import { usePermissions } from '@/shared/auth/me';
import { Button } from '@/shared/ui/button';
import { CheckboxField } from '@/shared/ui/field';
import { FormDialog, FormShell, TextField } from '@/shared/ui/form-dialog';
import { toast } from '@/shared/ui/toast-store';

export function PartyContacts({ partyId, contacts }: { partyId: string; contacts: PartyContact[] }) {
  const { t } = useTranslation('parties');
  const canManage = usePermissions()(permissions.manage);
  const [editing, setEditing] = useState<PartyContact | 'new' | null>(null);
  const existing = editing === 'new' ? null : editing;
  return (
    <>
      {canManage ? (
        <Button className="mb-4" onClick={() => setEditing('new')}>
          <Plus aria-hidden />
          {t('contacts.new')}
        </Button>
      ) : null}
      <ItemList
        label={t('tabs.contacts')}
        empty={t('contacts.empty')}
        items={contacts}
        render={(contact) => (
          <>
            {contact.position ? <p className="text-muted-foreground">{contact.position}</p> : null}
            {contact.email ? (
              <p>
                <a href={`mailto:${contact.email}`} className="text-primary hover:underline">
                  {contact.email}
                </a>
              </p>
            ) : null}
            {contact.phone ? <p>{contact.phone}</p> : null}
          </>
        )}
        action={(contact) =>
          canManage ? (
            <Button variant="ghost" size="icon" aria-label={t('edit', { name: contact.name })} onClick={() => setEditing(contact)}>
              <Pencil aria-hidden />
            </Button>
          ) : null
        }
      />
      <FormDialog
        open={editing !== null}
        title={existing ? t('edit', { name: existing.name }) : t('contacts.new')}
        description={t('contacts.formDescription')}
        onClose={() => setEditing(null)}
      >
        <ContactForm partyId={partyId} existing={existing} isFirst={contacts.length === 0} onDone={() => setEditing(null)} />
      </FormDialog>
    </>
  );
}

function ContactForm({
  partyId,
  existing,
  isFirst,
  onDone,
}: {
  partyId: string;
  existing: PartyContact | null;
  isFirst: boolean;
  onDone: () => void;
}) {
  const { t } = useTranslation('parties');
  const save = useSaveContact(partyId);
  const [form, setForm] = useState({
    name: existing?.name ?? '',
    position: existing?.position ?? '',
    email: existing?.email ?? '',
    phone: existing?.phone ?? '',
    isPrimary: existing?.isPrimary ?? isFirst,
    isActive: existing?.isActive ?? true,
  });
  const set = (change: Partial<typeof form>) => setForm({ ...form, ...change });
  return (
    <FormShell
      error={save.error}
      disabled={save.isPending || !form.name.trim()}
      onSubmit={() =>
        save.mutate(
          {
            id: existing?.id ?? null,
            ...form,
            position: orNull(form.position),
            email: orNull(form.email),
            phone: orNull(form.phone),
            rowVersion: existing?.rowVersion ?? null,
          },
          {
            onSuccess: () => {
              toast({ variant: 'success', title: t('saved', { name: form.name.trim() }) });
              onDone();
            },
          },
        )
      }
    >
      <TextField label={t('fields.name')} required maxLength={150} value={form.name} onChange={(name) => set({ name })} />
      <TextField label={t('contacts.position')} maxLength={100} value={form.position} onChange={(position) => set({ position })} />
      <div className="grid gap-4 sm:grid-cols-2">
        <TextField label={t('contacts.email')} type="email" maxLength={254} value={form.email} onChange={(email) => set({ email })} />
        <TextField label={t('contacts.phone')} maxLength={40} value={form.phone} onChange={(phone) => set({ phone })} />
      </div>
      <CheckboxField label={t('primary')} help={t('contacts.primaryHelp')} checked={form.isPrimary} onChange={(isPrimary) => set({ isPrimary })} />
      <CheckboxField label={t('status.active')} help={t('itemActiveHelp')} checked={form.isActive} onChange={(isActive) => set({ isActive })} />
    </FormShell>
  );
}
