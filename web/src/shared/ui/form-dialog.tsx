import type { FormEvent, ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Button } from '@/shared/ui/button';
import { Dialog, DialogClose, DialogContent, DialogDescription, DialogTitle } from '@/shared/ui/dialog';
import { ErrorState } from '@/shared/ui/ErrorState';
import { Field } from '@/shared/ui/field';
import { Input } from '@/shared/ui/input';

/** Diálogo de edición. El formulario se monta al abrir: empieza siempre con los datos actuales. */
export function FormDialog({
  open,
  title,
  description,
  onClose,
  children,
  wide = false,
}: {
  open: boolean;
  title: string;
  description: string;
  onClose: () => void;
  children: ReactNode;
  /** Para formularios con líneas: deja ver varios campos en una fila. */
  wide?: boolean;
}) {
  return (
    <Dialog open={open} onOpenChange={onClose}>
      <DialogContent className={wide ? 'max-h-[90vh] overflow-y-auto sm:max-w-4xl' : 'max-h-[90vh] overflow-y-auto'}>
        <DialogTitle>{title}</DialogTitle>
        <DialogDescription className="mt-1 mb-4">{description}</DialogDescription>
        {open ? children : null}
      </DialogContent>
    </Dialog>
  );
}

export function FormShell({
  error,
  disabled,
  onSubmit,
  children,
  submitLabel,
}: {
  error: unknown;
  disabled: boolean;
  onSubmit: () => void;
  children: ReactNode;
  /** Por defecto «Guardar»; un formulario que emite o anula lo dice. */
  submitLabel?: string;
}) {
  const { t } = useTranslation();
  const submit = (event: FormEvent) => {
    event.preventDefault();
    if (!disabled) onSubmit();
  };
  return (
    <form noValidate onSubmit={submit} className="space-y-4">
      {error ? <ErrorState error={error} /> : null}
      {children}
      <div className="flex justify-end gap-2 pt-2">
        <DialogClose asChild>
          <Button variant="outline">{t('actions.cancel')}</Button>
        </DialogClose>
        <Button type="submit" disabled={disabled}>
          {submitLabel ?? t('actions.save')}
        </Button>
      </div>
    </form>
  );
}

export function TextField({
  label,
  help,
  value,
  onChange,
  ...input
}: {
  label: string;
  help?: string;
  value: string;
  onChange: (value: string) => void;
  required?: boolean;
  disabled?: boolean;
  maxLength?: number;
  type?: 'text' | 'date' | 'number' | 'email' | 'password';
  min?: number;
  step?: 'any';
  inputMode?: 'numeric';
}) {
  return (
    <Field label={label} help={help}>
      {/* Con una contraseña, «off» no impide que el navegador ofrezca o guarde la del usuario. */}
      {(c) => <Input {...c} {...input} autoComplete={input.type === 'password' ? 'new-password' : 'off'} value={value} onChange={(e) => onChange(e.target.value)} />}
    </Field>
  );
}
