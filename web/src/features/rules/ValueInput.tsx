import { useTranslation } from 'react-i18next';
import type { RuleField } from './api';
import type { RuleText } from './useRuleText';
import { Input, NativeSelect } from '@/shared/ui/input';

interface ControlProps {
  id?: string;
  'aria-label'?: string;
  'aria-invalid'?: true;
  'aria-describedby'?: string;
}

/** Control para un valor según el tipo de su campo. Trabaja siempre con texto. */
export function ValueInput({
  field,
  text,
  value,
  optional = false,
  onChange,
  ...control
}: ControlProps & {
  field: RuleField;
  text: RuleText;
  value: string;
  /** Se puede dejar sin valor. */
  optional?: boolean;
  onChange: (value: string) => void;
}) {
  const { t } = useTranslation('rules');
  const options =
    field.kind === 'boolean'
      ? [
          { value: 'true', label: t('yes') },
          { value: 'false', label: t('no') },
        ]
      : field.options.map((option) => ({ value: option, label: text.option(field.key, option) }));

  if (options.length > 0) {
    return (
      <NativeSelect {...control} value={value} onChange={(e) => onChange(e.target.value)}>
        {optional || value === '' ? <option value="">{t('noValue')}</option> : null}
        {options.map((option) => (
          <option key={option.value} value={option.value}>
            {option.label}
          </option>
        ))}
      </NativeSelect>
    );
  }
  return (
    <Input
      {...control}
      type={field.kind === 'number' || field.kind === 'date' ? field.kind : 'text'}
      {...(field.kind === 'number' ? { step: 'any' } : {})}
      autoComplete="off"
      value={value}
      onChange={(e) => onChange(e.target.value)}
    />
  );
}
