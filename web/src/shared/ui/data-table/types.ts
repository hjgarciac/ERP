import type { ReactNode } from 'react';
import type { CsvValue } from './csv';

export type SortDirection = 'asc' | 'desc';

export interface SortState {
  columnId: string;
  direction: SortDirection;
}

/** Parámetros de una página: paginación por cursor (keyset), nunca OFFSET (CLAUDE.md, "API"). */
export interface DataTableQuery {
  /** Cursor opaco devuelto por la página anterior; null = primera página. */
  cursor: string | null;
  limit: number;
  sort: SortState | null;
  /** Filtros activos por id de columna (o "q" para la búsqueda general). Valores vacíos no se envían. */
  filters: Record<string, string>;
}

export interface CursorPage<T> {
  items: T[];
  /** null = no hay más páginas. */
  nextCursor: string | null;
}

export type ColumnFilter =
  | { type: 'text'; placeholder?: string }
  | { type: 'select'; options: { value: string; label: string }[] }
  /** Dos fechas, desde y hasta (incluidas), con atajos; van en los filtros como `<id>From` y `<id>To` (AAAA-MM-DD). */
  | { type: 'dateRange' }
  /** Uno de un maestro grande, buscándolo por lo escrito; en los filtros va su id. */
  | { type: 'choice'; source: ChoiceSource };

/** Algo que se puede elegir en un filtro: su id y cómo se muestra. */
export interface TableChoice {
  id: string;
  label: string;
}

/** De dónde salen las opciones de un filtro "choice". */
export interface ChoiceSource {
  queryKey: readonly unknown[];
  /** Las que coinciden con lo escrito (en el filtro "q"). */
  fetchPage: (query: DataTableQuery, signal: AbortSignal) => Promise<CursorPage<TableChoice>>;
  /** Cómo se muestra el elegido cuando solo se tiene su id. */
  labelOf: (id: string, signal: AbortSignal) => Promise<string>;
}

export interface DataTableColumn<T> {
  id: string;
  /** Texto ya traducido. */
  header: string;
  cell: (row: T) => ReactNode;
  sortable?: boolean;
  filter?: ColumnFilter;
  align?: 'start' | 'end';
  /** Valor exportado a CSV; sin él la columna no se exporta. */
  csv?: (row: T) => CsvValue;
  className?: string;
}
