import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useSaveConnection, type FiscalConnection, type FiscalProvider } from './api';
import { Field } from '@/shared/ui/field';
import { FormShell, TextField } from '@/shared/ui/form-dialog';
import { NativeSelect } from '@/shared/ui/input';
import { toast } from '@/shared/ui/toast-store';

/** Solo los campos del proveedor que tienen algo escrito. */
function filled(values: Record<string, string>, keys: string[]): Record<string, string> {
  const result: Record<string, string> = {};
  for (const key of keys) {
    const value = values[key]?.trim();
    if (value) result[key] = value;
  }
  return result;
}

/**
 * Los datos que pide cada proveedor los declara el paquete del país: el formulario solo los pinta. Las credenciales se escriben pero
 * nunca se leen; al editar, las que se dejan en blanco se conservan.
 */
export function ConnectionForm({
  companyId,
  providers,
  existing,
  onDone,
}: {
  companyId: string;
  providers: FiscalProvider[];
  existing: FiscalConnection | null;
  onDone: () => void;
}) {
  const { t } = useTranslation('fiscal');
  const save = useSaveConnection(companyId);
  const [providerCode, setProviderCode] = useState(existing?.provider ?? providers[0]?.code ?? '');
  const provider = providers.find((p) => p.code === providerCode);
  const [chosenEnvironment, setEnvironment] = useState(existing?.environment ?? '');
  const environment = existing || provider?.environments.includes(chosenEnvironment) ? chosenEnvironment : (provider?.environments[0] ?? '');
  const [chosenContract, setContract] = useState(existing?.contract ?? '');
  const contracts = existing ? [existing.contract] : (provider?.contracts ?? []);
  const contract = contracts.includes(chosenContract) ? chosenContract : (contracts[0] ?? 'own');
  const [settings, setSettings] = useState<Record<string, string>>(existing?.settings ?? {});
  const [secrets, setSecrets] = useState<Record<string, string>>({});

  const fields = provider?.fields ?? [];
  const parameters = fields.filter((f) => !f.secret);
  // Con el contrato predeterminado las credenciales son del dueño del ERP: ni se piden ni se aceptan.
  const credentials = contract === 'own' ? fields.filter((f) => f.secret) : [];
  const missing =
    parameters.some((f) => f.required && !settings[f.key]?.trim()) || (!existing?.hasSecrets && credentials.some((f) => f.required && !secrets[f.key]?.trim()));

  const submit = () => {
    const values = {
      settings: filled(settings, parameters.map((f) => f.key)),
      secrets: filled(secrets, credentials.map((f) => f.key)),
    };
    save.mutate(
      existing
        ? { id: existing.id, body: { ...values, rowVersion: existing.rowVersion } }
        : { id: null, body: { ...values, provider: providerCode, environment, contract } },
      {
        onSuccess: () => {
          toast({ variant: 'success', title: t('connections.saved') });
          onDone();
        },
      },
    );
  };

  return (
    <FormShell error={save.error} disabled={save.isPending || !provider || missing} onSubmit={submit}>
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label={t('documents.provider')}>
          {(c) => (
            <NativeSelect {...c} disabled={existing !== null} value={providerCode} onChange={(e) => setProviderCode(e.target.value)}>
              {providers.map((p) => (
                <option key={p.code} value={p.code}>
                  {p.name}
                </option>
              ))}
            </NativeSelect>
          )}
        </Field>
        <Field label={t('documents.environment')}>
          {(c) => (
            <NativeSelect {...c} disabled={existing !== null} value={environment} onChange={(e) => setEnvironment(e.target.value)}>
              {(existing ? [existing.environment] : (provider?.environments ?? [])).map((value) => (
                <option key={value} value={value}>
                  {t(`environments.${value}`, { defaultValue: value })}
                </option>
              ))}
            </NativeSelect>
          )}
        </Field>
      </div>
      <Field label={t('connections.contract')} help={t(`contracts.${contract}Help`)}>
        {(c) => (
          <NativeSelect {...c} disabled={existing !== null} value={contract} onChange={(e) => setContract(e.target.value)}>
            {contracts.map((value) => (
              <option key={value} value={value}>
                {t(`contracts.${value}`, { defaultValue: value })}
              </option>
            ))}
          </NativeSelect>
        )}
      </Field>
      {parameters.map((field) =>
        field.options.length > 0 ? (
          <Field key={field.key} label={field.name}>
            {(c) => (
              <NativeSelect
                {...c}
                required={field.required}
                value={settings[field.key] ?? ''}
                onChange={(e) => setSettings({ ...settings, [field.key]: e.target.value })}
              >
                <option value="">{t(field.required ? 'connections.choose' : 'connections.byDefault')}</option>
                {field.options.map((option) => (
                  <option key={option.value} value={option.value}>
                    {option.name}
                  </option>
                ))}
              </NativeSelect>
            )}
          </Field>
        ) : (
          <TextField
            key={field.key}
            label={field.name}
            required={field.required}
            value={settings[field.key] ?? ''}
            onChange={(value) => setSettings({ ...settings, [field.key]: value })}
          />
        ),
      )}
      {credentials.map((field) => (
        <TextField
          key={field.key}
          type="password"
          label={field.name}
          help={t(existing?.hasSecrets ? 'connections.secretKept' : 'connections.secretHelp')}
          required={field.required && !existing?.hasSecrets}
          value={secrets[field.key] ?? ''}
          onChange={(value) => setSecrets({ ...secrets, [field.key]: value })}
        />
      ))}
      {existing?.status === 'active' ? <p className="text-sm text-muted-foreground">{t('connections.editActive')}</p> : null}
    </FormShell>
  );
}
