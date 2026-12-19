import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { X } from 'lucide-react';
import { useId, useState, type KeyboardEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { Input } from '../input';
import type { ChoiceSource } from './types';
import { useDebouncedValue } from './useDebouncedValue';
import { cn } from '@/shared/lib/cn';

const MAX_RESULTS = 10;

/**
 * Filtro por uno de un maestro grande (un cliente, un producto): se escribe, se elige de la lista y queda el nombre a la vista.
 * Combobox ARIA: flechas para recorrer, Enter para elegir, Escape para cerrar.
 */
export function ChoiceFilter({
  id,
  label,
  source,
  value,
  onChange,
}: {
  id: string;
  label: string;
  source: ChoiceSource;
  /** Id elegido; vacío = ninguno. */
  value: string;
  onChange: (id: string) => void;
}) {
  const { t } = useTranslation();
  const listId = useId();
  const [text, setText] = useState('');
  const [open, setOpen] = useState(false);
  const [active, setActive] = useState(0);
  const search = useDebouncedValue(text.trim(), 300);

  const found = useQuery({
    queryKey: [...source.queryKey, 'choices', search],
    queryFn: ({ signal }) =>
      source.fetchPage({ cursor: null, limit: MAX_RESULTS, sort: null, filters: search ? { q: search } : {} }, signal),
    enabled: open,
    placeholderData: keepPreviousData,
  });
  // El elegido llega solo con su id (por ejemplo, desde la dirección de la página): su nombre se busca aparte.
  const chosen = useQuery({
    queryKey: [...source.queryKey, 'label', value],
    queryFn: ({ signal }) => source.labelOf(value, signal),
    enabled: value !== '',
    staleTime: Infinity,
  });

  const choices = found.data?.items ?? [];
  const choose = (choiceId: string) => {
    onChange(choiceId);
    setText('');
    setOpen(false);
  };
  const onKeyDown = (e: KeyboardEvent<HTMLInputElement>) => {
    if (e.key === 'ArrowDown') {
      e.preventDefault();
      setOpen(true);
      setActive((i) => Math.min(i + 1, choices.length - 1));
    } else if (e.key === 'ArrowUp') {
      e.preventDefault();
      setActive((i) => Math.max(i - 1, 0));
    } else if (e.key === 'Enter' && open && choices[active]) {
      e.preventDefault();
      choose(choices[active].id);
    } else if (e.key === 'Escape') {
      setOpen(false);
    }
  };

  if (value) {
    return (
      <div className="w-64">
        <span className="mb-1 block text-xs text-muted-foreground" id={`${id}-label`}>
          {label}
        </span>
        <div className="flex h-9 items-center justify-between gap-2 rounded-md border border-input bg-background px-3 text-sm">
          <span className="truncate" aria-labelledby={`${id}-label`}>
            {chosen.data ?? t('table.loading')}
          </span>
          <button
            type="button"
            className="rounded text-muted-foreground hover:text-foreground"
            aria-label={t('table.clearChoice', { column: label })}
            onClick={() => onChange('')}
          >
            <X className="size-4" aria-hidden />
          </button>
        </div>
      </div>
    );
  }

  return (
    <div className="relative w-64">
      <label htmlFor={id} className="mb-1 block text-xs text-muted-foreground">
        {label}
      </label>
      <Input
        id={id}
        role="combobox"
        aria-expanded={open}
        aria-controls={listId}
        aria-autocomplete="list"
        aria-activedescendant={open && choices[active] ? `${listId}-${active}` : undefined}
        autoComplete="off"
        placeholder={t('table.choicePlaceholder')}
        value={text}
        onChange={(e) => {
          setText(e.target.value);
          setActive(0);
          setOpen(true);
        }}
        onFocus={() => setOpen(true)}
        onBlur={() => setOpen(false)}
        onKeyDown={onKeyDown}
      />
      {open ? (
        <ul
          id={listId}
          role="listbox"
          aria-label={label}
          className="absolute z-20 mt-1 max-h-64 w-full overflow-y-auto rounded-md border border-border bg-background py-1 text-sm shadow-md"
        >
          {choices.length === 0 ? (
            <li className="px-3 py-1.5 text-muted-foreground">{found.isFetching ? t('table.loading') : t('table.noChoices')}</li>
          ) : (
            choices.map((choice, index) => (
              <li
                key={choice.id}
                id={`${listId}-${index}`}
                role="option"
                aria-selected={index === active}
                className={cn('cursor-pointer px-3 py-1.5', index === active && 'bg-accent text-accent-foreground')}
                // Antes del blur del campo, para que la elección no se pierda.
                onMouseDown={(e) => {
                  e.preventDefault();
                  choose(choice.id);
                }}
                onMouseEnter={() => setActive(index)}
              >
                {choice.label}
              </li>
            ))
          )}
        </ul>
      ) : null}
    </div>
  );
}
