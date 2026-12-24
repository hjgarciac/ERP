import { Plus, Trash2 } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { type FiscalValues, isDated } from './company-fiscal-data';
import type { CompanyAttribute } from './api';
import { Button } from '@/shared/ui/button';
import { Field } from '@/shared/ui/field';
import { TextField } from '@/shared/ui/form-dialog';
import { NativeSelect } from '@/shared/ui/input';

/**
 * Datos que el paquete de país pide a la empresa: uno para siempre, o varios con las fechas en que rige cada uno. Los que admiten
 * varios a la vez pueden repetirse sin fechas.
 */
export function CompanyFiscalData({
  attributes,
  values,
  onChange,
}: {
  attributes: CompanyAttribute[];
  values: FiscalValues;
  onChange: (values: FiscalValues) => void;
}) {
  const { t } = useTranslation('organization');
  return (
    <fieldset className="space-y-4">
      <legend className="text-sm font-medium">{t('companies.fiscalData')}</legend>
      <p className="text-xs text-muted-foreground">{t('companies.fiscalDataHelp')}</p>
      {attributes.map((attribute) => (
        <Attribute
          key={attribute.code}
          attribute={attribute}
          periods={values[attribute.code] ?? [{ value: '', from: '', to: '' }]}
          onChange={(periods) => onChange({ ...values, [attribute.code]: periods })}
        />
      ))}
    </fieldset>
  );
}

function Attribute({
  attribute,
  periods,
  onChange,
}: {
  attribute: CompanyAttribute;
  periods: FiscalValues[string];
  onChange: (periods: FiscalValues[string]) => void;
}) {
  const { t } = useTranslation('organization');
  const dated = isDated(periods);
  const change = (index: number, patch: Partial<FiscalValues[string][number]>) =>
    onChange(periods.map((period, i) => (i === index ? { ...period, ...patch } : period)));
  return (
    <div className="space-y-2">
      {periods.map((period, index) => {
        const number = index + 1;
        const name = periods.length > 1 ? t('companies.fiscalNumbered', { name: attribute.name, number }) : attribute.name;
        const setValue = (value: string) => change(index, { value });
        return (
          <div key={index} className={dated ? 'grid items-end gap-2 sm:grid-cols-[2fr_1fr_1fr_auto]' : undefined}>
            {attribute.options.length > 0 ? (
              <Field label={name}>
                {(c) => (
                  <NativeSelect {...c} required={attribute.required} value={period.value} onChange={(e) => setValue(e.target.value)}>
                    <option value="">{t('choose')}</option>
                    {attribute.options.map((option) => (
                      <option key={option.code} value={option.code}>
                        {option.name}
                      </option>
                    ))}
                  </NativeSelect>
                )}
              </Field>
            ) : (
              <TextField label={name} required={attribute.required} maxLength={200} value={period.value} onChange={setValue} />
            )}
            {dated ? (
              <>
                <TextField label={t('companies.fiscalFrom', { name })} type="date" value={period.from} onChange={(from) => change(index, { from })} />
                <TextField label={t('companies.fiscalTo', { name })} type="date" value={period.to} onChange={(to) => change(index, { to })} />
                {periods.length > 1 ? (
                  <Button
                    variant="ghost"
                    size="sm"
                    aria-label={t('companies.removeFiscalPeriod', { name: attribute.name, number })}
                    onClick={() => onChange(periods.filter((_, i) => i !== index))}
                  >
                    <Trash2 aria-hidden />
                  </Button>
                ) : null}
              </>
            ) : null}
          </div>
        );
      })}
      {periods.at(-1)?.value ? (
        <Button
          variant="ghost"
          size="sm"
          aria-label={t(attribute.multiple ? 'companies.addFiscalValueFor' : 'companies.addFiscalPeriodFor', { name: attribute.name })}
          onClick={() => onChange([...periods, { value: '', from: '', to: '' }])}
        >
          <Plus aria-hidden />
          {t(attribute.multiple ? 'companies.addFiscalValue' : 'companies.addFiscalPeriod')}
        </Button>
      ) : null}
    </div>
  );
}
