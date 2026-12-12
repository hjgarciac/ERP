import { useMemo, type ComponentProps } from 'react';
import { NativeSelect } from './input';
import { supportedLanguages } from '@/shared/i18n/languages';

type SelectProps = Omit<ComponentProps<'select'>, 'value' | 'onChange' | 'children'> & {
  value: string;
  onChange: (value: string) => void;
};

export function LanguageSelect({ value, onChange, ...props }: SelectProps) {
  return (
    <NativeSelect value={value} onChange={(e) => onChange(e.target.value)} {...props}>
      {supportedLanguages.map((l) => (
        <option key={l.code} value={l.code} lang={l.code}>
          {l.nativeName}
        </option>
      ))}
    </NativeSelect>
  );
}

export function TimeZoneSelect({ value, onChange, ...props }: SelectProps) {
  const timeZones = useMemo(() => {
    const all = Intl.supportedValuesOf('timeZone');
    return all.includes(value) ? all : [value, ...all];
  }, [value]);
  return (
    <NativeSelect value={value} onChange={(e) => onChange(e.target.value)} {...props}>
      {timeZones.map((tz) => (
        <option key={tz} value={tz}>
          {tz}
        </option>
      ))}
    </NativeSelect>
  );
}
