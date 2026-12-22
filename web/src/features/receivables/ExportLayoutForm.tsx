import { Plus, Trash2 } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useSaveLayout, type ExportLayout } from './api';
import { parseAccounts } from './helpers';
import { Button } from '@/shared/ui/button';
import { CheckboxField, Field } from '@/shared/ui/field';
import { FormShell, TextField } from '@/shared/ui/form-dialog';
import { Input, NativeSelect } from '@/shared/ui/input';

/** Datos que puede llevar una columna (los que acepta la Api). */
const fields = [
  'date', 'source', 'document_type', 'document_id', 'number', 'party_id', 'party_identification', 'party_name', 'category', 'account',
  'debit', 'credit', 'currency', 'amount', 'rate', 'description', 'constant',
] as const;
const initialColumns = ['date', 'number', 'party_identification', 'party_name', 'account', 'debit', 'credit', 'description'];
const delimiters = { ',': 'comma', ';': 'semicolon', '|': 'pipe', '\t': 'tab' } as const;
const dateFormats = ['yyyy-MM-dd', 'dd/MM/yyyy', 'MM/dd/yyyy', 'yyyyMMdd'];

interface Column {
  key: number;
  field: string;
  header: string;
  value: string;
}

/** Formato del archivo que pide el software contable: columnas, separadores y la cuenta de cada categoría. */
export function ExportLayoutForm({ layout, onSaved }: { layout: ExportLayout | null; onSaved: (saved: ExportLayout) => void }) {
  const { t } = useTranslation('receivables');
  const [code, setCode] = useState(layout?.code ?? '');
  const [name, setName] = useState(layout?.name ?? '');
  const [delimiter, setDelimiter] = useState(layout?.delimiter ?? ';');
  const [dateFormat, setDateFormat] = useState(layout?.dateFormat ?? 'dd/MM/yyyy');
  const [decimalSeparator, setDecimalSeparator] = useState(layout?.decimalSeparator ?? ',');
  const [includeHeader, setIncludeHeader] = useState(layout?.includeHeader ?? true);
  const [columns, setColumns] = useState<Column[]>(() =>
    (layout?.columns ?? initialColumns.map((field) => ({ field, header: null, value: null }))).map((c, key) => ({
      key,
      field: c.field,
      header: c.header ?? '',
      value: c.value ?? '',
    })),
  );
  const [accounts, setAccounts] = useState(() =>
    Object.entries(layout?.accounts ?? {})
      .map(([category, account]) => `${category} = ${account}`)
      .join('\n'),
  );
  const save = useSaveLayout();
  const parsed = parseAccounts(accounts);
  const change = (key: number, patch: Partial<Column>) => setColumns((all) => all.map((c) => (c.key === key ? { ...c, ...patch } : c)));
  const codeValid = /^[A-Za-z0-9_-]{1,40}$/.test(code);
  const same = delimiter === decimalSeparator;
  const valid = codeValid && name.trim() !== '' && columns.length > 0 && !same && parsed.invalid.length === 0;

  return (
    <FormShell
      error={save.error}
      disabled={!valid || save.isPending}
      onSubmit={() =>
        save.mutate(
          {
            code,
            body: {
              name: name.trim(),
              delimiter,
              dateFormat,
              decimalSeparator,
              includeHeader,
              columns: columns.map((c) => ({ field: c.field, header: c.header.trim() || null, value: c.field === 'constant' ? c.value : null })),
              accounts: parsed.accounts,
            },
          },
          { onSuccess: onSaved },
        )
      }
    >
      <div className="grid gap-4 sm:grid-cols-2">
        <TextField label={t('layout.name')} value={name} maxLength={120} onChange={setName} required />
        <TextField label={t('layout.code')} help={t('layout.codeHelp')} value={code} maxLength={40} disabled={layout !== null} onChange={setCode} required />
        <Field label={t('layout.delimiter')} error={same ? t('layout.sameSeparator') : undefined}>
          {(c) => (
            <NativeSelect {...c} value={delimiter} onChange={(e) => setDelimiter(e.target.value)}>
              {Object.entries(delimiters).map(([value, key]) => (
                <option key={key} value={value}>
                  {t(`layout.delimiters.${key}`)}
                </option>
              ))}
            </NativeSelect>
          )}
        </Field>
        <Field label={t('layout.decimalSeparator')}>
          {(c) => (
            <NativeSelect {...c} value={decimalSeparator} onChange={(e) => setDecimalSeparator(e.target.value)}>
              <option value=",">{t('layout.delimiters.comma')}</option>
              <option value=".">{t('layout.delimiters.point')}</option>
            </NativeSelect>
          )}
        </Field>
        <Field label={t('layout.dateFormat')}>
          {(c) => (
            <NativeSelect {...c} value={dateFormat} onChange={(e) => setDateFormat(e.target.value)}>
              {[...new Set([dateFormat, ...dateFormats])].map((f) => (
                <option key={f}>{f}</option>
              ))}
            </NativeSelect>
          )}
        </Field>
        <CheckboxField label={t('layout.includeHeader')} help={t('layout.includeHeaderHelp')} checked={includeHeader} onChange={setIncludeHeader} />
      </div>
      <section className="space-y-2">
        <h3 className="text-sm font-medium">{t('layout.columns')}</h3>
        {columns.map((c, index) => (
          <div key={c.key} className="flex flex-wrap items-center gap-2">
            <NativeSelect className="w-52" aria-label={t('layout.fieldOf', { column: index + 1 })} value={c.field} onChange={(e) => change(c.key, { field: e.target.value })}>
              {fields.map((f) => (
                <option key={f} value={f}>
                  {t(`layout.fields.${f}`)}
                </option>
              ))}
            </NativeSelect>
            <Input className="w-44" aria-label={t('layout.headerOf', { column: index + 1 })} placeholder={t('layout.header')} maxLength={60} value={c.header}
              onChange={(e) => change(c.key, { header: e.target.value })} />
            {c.field === 'constant' ? (
              <Input className="w-36" aria-label={t('layout.valueOf', { column: index + 1 })} placeholder={t('layout.value')} maxLength={60} value={c.value}
                onChange={(e) => change(c.key, { value: e.target.value })} />
            ) : null}
            <Button variant="ghost" size="icon" aria-label={t('layout.removeColumn', { column: index + 1 })} onClick={() => setColumns((all) => all.filter((x) => x.key !== c.key))}>
              <Trash2 aria-hidden />
            </Button>
          </div>
        ))}
        <Button variant="outline" size="sm" onClick={() => setColumns((all) => [...all, { key: Math.max(-1, ...all.map((c) => c.key)) + 1, field: 'constant', header: '', value: '' }])}>
          <Plus aria-hidden />
          {t('layout.addColumn')}
        </Button>
      </section>
      <Field
        label={t('layout.accounts')}
        help={t('layout.accountsHelp')}
        error={parsed.invalid.length > 0 ? t('layout.accountsInvalid', { line: parsed.invalid[0] }) : undefined}
      >
        {(c) => (
          <textarea {...c} rows={8} spellCheck={false} value={accounts} onChange={(e) => setAccounts(e.target.value)}
            className="w-full rounded-md border border-input bg-background px-3 py-2 font-mono text-sm" />
        )}
      </Field>
    </FormShell>
  );
}
