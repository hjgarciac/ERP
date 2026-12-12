import { useNavigate } from '@tanstack/react-router';
import { useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { useInviteUser } from './api';
import { fieldErrorMessage } from '@/shared/api/queryClient';
import type { CurrentIdentity } from '@/shared/auth/me';
import { matchLanguage } from '@/shared/i18n/languages';
import { Button } from '@/shared/ui/button';
import { Dialog, DialogClose, DialogContent, DialogDescription, DialogTitle } from '@/shared/ui/dialog';
import { ErrorState } from '@/shared/ui/ErrorState';
import { CheckboxField, Field } from '@/shared/ui/field';
import { Input } from '@/shared/ui/input';
import { LanguageSelect, TimeZoneSelect } from '@/shared/ui/regional-selects';
import { toast } from '@/shared/ui/toast-store';

export function InviteUserDialog({ open, onOpenChange, me }: { open: boolean; onOpenChange: (open: boolean) => void; me: CurrentIdentity }) {
  const { t } = useTranslation('identity');
  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent className="max-h-[80vh] overflow-y-auto">
        <DialogTitle>{t('invite.title')}</DialogTitle>
        <DialogDescription className="mt-1 mb-4">{t('invite.description')}</DialogDescription>
        <InviteForm me={me} onDone={() => onOpenChange(false)} />
      </DialogContent>
    </Dialog>
  );
}

interface InviteFormState {
  email: string;
  firstName: string;
  lastName: string;
  language: string;
  timeZone: string;
  isAdministrator: boolean;
}

function InviteForm({ me, onDone }: { me: CurrentIdentity; onDone: () => void }) {
  const { t } = useTranslation('identity');
  const navigate = useNavigate();
  const invite = useInviteUser();
  const [form, setForm] = useState<InviteFormState>({
    email: '',
    firstName: '',
    lastName: '',
    language: matchLanguage([me.language]),
    timeZone: me.timeZone,
    isAdministrator: false,
  });
  const set = (change: Partial<InviteFormState>) => setForm((f) => ({ ...f, ...change }));

  const submit = (event: FormEvent) => {
    event.preventDefault();
    if (invite.isPending) return;
    invite.mutate(
      { ...form },
      {
        onSuccess: (user) => {
          toast({ variant: 'success', title: t('invite.sent', { email: user.email }) });
          onDone();
          void navigate({ to: '/admin/users/$userId', params: { userId: user.id } });
        },
      },
    );
  };

  const errorOf = (field: string) => fieldErrorMessage(invite.error, field);
  const isFieldError = invite.error !== null && Object.keys(invite.error.fieldErrors).length > 0;
  return (
    // noValidate: los mensajes son los de la Api, traducidos y junto a cada campo.
    <form noValidate onSubmit={submit} className="space-y-4">
      {invite.error && !isFieldError ? <ErrorState error={invite.error} /> : null}
      <Field label={t('fields.email')} error={errorOf('email')}>
        {(c) => <Input {...c} type="email" autoComplete="off" required value={form.email} onChange={(e) => set({ email: e.target.value })} />}
      </Field>
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label={t('fields.firstName')} error={errorOf('firstName')}>
          {(c) => <Input {...c} autoComplete="off" required value={form.firstName} onChange={(e) => set({ firstName: e.target.value })} />}
        </Field>
        <Field label={t('fields.lastName')} error={errorOf('lastName')}>
          {(c) => <Input {...c} autoComplete="off" required value={form.lastName} onChange={(e) => set({ lastName: e.target.value })} />}
        </Field>
        <Field label={t('fields.language')} error={errorOf('language')}>
          {(c) => <LanguageSelect {...c} value={form.language} onChange={(language) => set({ language })} />}
        </Field>
        <Field label={t('fields.timeZone')} error={errorOf('timeZone')}>
          {(c) => <TimeZoneSelect {...c} value={form.timeZone} onChange={(timeZone) => set({ timeZone })} />}
        </Field>
      </div>
      <CheckboxField
        label={t('fields.administrator')}
        help={t('invite.administratorHelp')}
        checked={form.isAdministrator}
        onChange={(isAdministrator) => set({ isAdministrator })}
      />
      <div className="flex justify-end gap-2 pt-2">
        <DialogClose asChild>
          <Button variant="outline">{t('common:actions.cancel')}</Button>
        </DialogClose>
        <Button type="submit" disabled={invite.isPending}>
          {invite.isPending ? t('invite.sending') : t('invite.submit')}
        </Button>
      </div>
    </form>
  );
}
