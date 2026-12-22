import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { Plus } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import type { CursorPage, DataTableQuery } from '@/shared/ui/data-table/types';
import { Button } from '@/shared/ui/button';
import { useDebouncedValue } from '@/shared/ui/data-table/useDebouncedValue';
import { ErrorState } from '@/shared/ui/ErrorState';
import { Field } from '@/shared/ui/field';
import { TextField } from '@/shared/ui/form-dialog';
import { NativeSelect } from '@/shared/ui/input';

export interface Choice {
  id: string;
  label: string;
}

const MAX_RESULTS = 20;

/** Dar de alta uno que no está, sin salir de la pantalla. */
export interface SearchSelectCreate {
  label: string;
  /** Aviso cuando lo buscado no aparece. */
  notFound: (text: string) => string;
  /** Recibe lo escrito en la búsqueda, para no volver a teclearlo. */
  onCreate: (text: string) => void;
}

/** Elegir uno de un maestro que no cabe en una lista: lo escrito la acota y la elección sigue a la vista. */
export function SearchSelect({
  label,
  searchLabel,
  emptyOption,
  queryKey,
  fetchPage,
  value,
  onChange,
  create,
}: {
  label: string;
  searchLabel: string;
  /** Qué significa no elegir ninguno. */
  emptyOption: string;
  queryKey: readonly unknown[];
  fetchPage: (query: DataTableQuery, signal: AbortSignal) => Promise<CursorPage<Choice>>;
  value: Choice | null;
  onChange: (value: Choice | null) => void;
  create?: SearchSelectCreate;
}) {
  const { t } = useTranslation();
  const [text, setText] = useState('');
  const search = useDebouncedValue(text.trim(), 300);
  const page = useQuery({
    queryKey: [...queryKey, 'choices', search],
    queryFn: ({ signal }) =>
      fetchPage({ cursor: null, limit: MAX_RESULTS, sort: null, filters: search ? { q: search } : {} }, signal),
    placeholderData: keepPreviousData,
  });

  const found = page.data?.items ?? [];
  const nothingFound = search !== '' && page.isSuccess && !page.isPlaceholderData && found.length === 0;
  const choices = value && found.every((c) => c.id !== value.id) ? [value, ...found] : found;
  return (
    <>
      {page.isError ? <ErrorState error={page.error} onRetry={() => void page.refetch()} /> : null}
      <div className="grid gap-4 sm:grid-cols-2">
        <TextField label={searchLabel} value={text} onChange={setText} />
        <Field label={label} help={page.data?.nextCursor ? t('table.moreResults', { count: MAX_RESULTS }) : undefined}>
          {(c) => (
            <NativeSelect {...c} value={value?.id ?? ''} onChange={(e) => onChange(choices.find((o) => o.id === e.target.value) ?? null)}>
              <option value="">{emptyOption}</option>
              {choices.map((choice) => (
                <option key={choice.id} value={choice.id}>
                  {choice.label}
                </option>
              ))}
            </NativeSelect>
          )}
        </Field>
      </div>
      {create ? (
        <div className="flex flex-wrap items-center gap-3">
          {nothingFound ? (
            <p role="status" className="text-sm text-muted-foreground">
              {create.notFound(search)}
            </p>
          ) : null}
          <Button variant={nothingFound ? 'default' : 'outline'} size="sm" onClick={() => create.onCreate(text.trim())}>
            <Plus aria-hidden />
            {create.label}
          </Button>
        </div>
      ) : null}
    </>
  );
}
