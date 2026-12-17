import { useQueryClient } from '@tanstack/react-query';
import { api, authFetch, idempotencyHeaders, unwrap } from '@/shared/api/client';
import { toApiError } from '@/shared/api/problem';
import type { components } from '@/shared/api/schema.gen';
import { useIdempotentMutation } from '@/shared/api/useIdempotentMutation';
import { env } from '@/shared/config/env';

type Schemas = components['schemas'];

export type ImportDefinition = Schemas['ImportDefinitionResponse'];
export type ImportField = Schemas['ImportFieldResponse'];
export type ImportJob = Schemas['ImportJobResponse'];
export type ImportRowError = Schemas['ImportRowErrorResponse'];
export type ImportMapping = Schemas['ImportMappingResponse'];
export type UploadedImport = Schemas['UploadImportResponse'];
export type ExportList = Schemas['ExportListResponse'];
export type ExportJob = Schemas['ExportJobResponse'];
export type FileFormat = 'xlsx' | 'csv';

/** Estados en que el worker todavía trabaja: la pantalla consulta el avance mientras dure. */
export const runningImport = new Set(['validation_queued', 'validating', 'import_queued', 'importing']);
export const runningExport = new Set(['queued', 'running']);

export const transferKey = ['data-transfer'] as const;
export const definitionsKey = [...transferKey, 'definitions'] as const;
export const importsKey = [...transferKey, 'imports'] as const;
export const exportsKey = [...transferKey, 'exports'] as const;
const mappingsKey = (definition: string) => [...transferKey, 'mappings', definition] as const;

/** Los números grandes llegan como texto en el OpenAPI (int64): aquí siempre son number. */
export const count = (value: number | string | null | undefined): number => Number(value ?? 0);

export const fetchDefinitions = (signal: AbortSignal) => unwrap(api.GET('/api/v1/imports/definitions', { signal }));

export const fetchMappings = (definition: string, signal: AbortSignal) =>
  unwrap(api.GET('/api/v1/imports/definitions/{definition}/mappings', { signal, params: { path: { definition } } }));
export const mappingsQuery = (definition: string) => ({
  queryKey: mappingsKey(definition),
  queryFn: ({ signal }: { signal: AbortSignal }) => fetchMappings(definition, signal),
});

export const fetchImport = (jobId: string, signal: AbortSignal) =>
  unwrap(api.GET('/api/v1/imports/{jobId}', { signal, params: { path: { jobId } } }));

export const fetchImports = (signal: AbortSignal) => unwrap(api.GET('/api/v1/imports', { signal, params: { query: { Limit: 50 } } }));

export const fetchImportErrors = (jobId: string, cursor: string | null, signal: AbortSignal) =>
  unwrap(
    api.GET('/api/v1/imports/{jobId}/errors', {
      signal,
      params: { path: { jobId }, query: { Limit: 100, ...(cursor ? { Cursor: cursor } : {}) } },
    }),
  );

export const fetchExportLists = (signal: AbortSignal) => unwrap(api.GET('/api/v1/exports/lists', { signal }));
export const fetchExports = (signal: AbortSignal) => unwrap(api.GET('/api/v1/exports', { signal, params: { query: { Limit: 50 } } }));

/** Descarga un archivo de la Api con la sesión del usuario y lo entrega al navegador. */
export async function downloadFile(path: string, fallbackName: string): Promise<void> {
  const response = await authFetch(new Request(new URL(path, env.apiBaseUrl || window.location.origin)));
  if (!response.ok) {
    const text = await response.text();
    let body: unknown = text;
    try {
      body = JSON.parse(text);
    } catch {
      // No es ProblemDetails: se usa el texto.
    }
    throw toApiError(response.status, body);
  }
  const name = /filename\*=UTF-8''([^;]+)/i.exec(response.headers.get('Content-Disposition') ?? '')?.[1];
  const url = URL.createObjectURL(await response.blob());
  const link = document.createElement('a');
  link.href = url;
  link.download = name ? decodeURIComponent(name) : fallbackName;
  link.click();
  URL.revokeObjectURL(url);
}

export const downloadTemplate = (definition: string) =>
  downloadFile(`/api/v1/imports/definitions/${encodeURIComponent(definition)}/template`, `${definition}.xlsx`);
export const downloadErrorReport = (jobId: string, format: FileFormat) =>
  downloadFile(`/api/v1/imports/${jobId}/errors/file?format=${format}`, `errores.${format}`);
export const downloadExport = (job: ExportJob) => downloadFile(`/api/v1/exports/${job.id}/file`, job.fileName ?? `export.${job.format}`);

export function useUploadImport() {
  return useIdempotentMutation({
    mutationFn: ({ definition, file }: { definition: string; file: File }, key: string) =>
      unwrap(
        api.POST('/api/v1/imports/definitions/{definition}/files', {
          params: { path: { definition }, query: { FileName: file.name } },
          headers: { ...idempotencyHeaders(key), 'Content-Type': 'application/octet-stream' },
          body: file as never,
          // El archivo va tal cual, sin pasar por JSON.
          bodySerializer: (body: unknown) => body as File,
        }),
      ),
  });
}

export interface ValidateInput {
  jobId: string;
  mapping: Record<string, string> | null;
  options: Record<string, string>;
  decimalSeparator: string;
  saveMappingAs: string | null;
}

export function useValidateImport() {
  const queryClient = useQueryClient();
  return useIdempotentMutation({
    mutationFn: ({ jobId, ...body }: ValidateInput, key: string) =>
      unwrap(api.POST('/api/v1/imports/{jobId}/validation', { params: { path: { jobId } }, headers: idempotencyHeaders(key), body })),
    onSuccess: (job) => {
      queryClient.setQueryData([...importsKey, job.id], job);
      void queryClient.invalidateQueries({ queryKey: [...transferKey, 'mappings', job.definition] });
    },
  });
}

export function useConfirmImport() {
  const queryClient = useQueryClient();
  return useIdempotentMutation({
    mutationFn: ({ jobId, skipInvalid }: { jobId: string; skipInvalid: boolean }, key: string) =>
      unwrap(
        api.POST('/api/v1/imports/{jobId}/confirmation', {
          params: { path: { jobId } },
          headers: idempotencyHeaders(key),
          body: { skipInvalid },
        }),
      ),
    onSuccess: (job) => queryClient.setQueryData([...importsKey, job.id], job),
  });
}

export function useCancelImport() {
  const queryClient = useQueryClient();
  return useIdempotentMutation({
    mutationFn: ({ jobId }: { jobId: string }, key: string) =>
      unwrap(api.POST('/api/v1/imports/{jobId}/cancellation', { params: { path: { jobId } }, headers: idempotencyHeaders(key) })),
    onSuccess: (job) => {
      queryClient.setQueryData([...importsKey, job.id], job);
      void queryClient.invalidateQueries({ queryKey: importsKey });
    },
  });
}

export function useDeleteMapping() {
  const queryClient = useQueryClient();
  return useIdempotentMutation({
    mutationFn: ({ id }: { id: string; definition: string }, key: string) =>
      unwrap(api.DELETE('/api/v1/imports/mappings/{mappingId}', { params: { path: { mappingId: id } }, headers: idempotencyHeaders(key) })),
    onSuccess: (_, { definition }) => queryClient.invalidateQueries({ queryKey: mappingsKey(definition) }),
  });
}

export interface ExportInput {
  list: string;
  format: FileFormat;
  parameters: Record<string, string>;
}

export function useCreateExport() {
  const queryClient = useQueryClient();
  return useIdempotentMutation({
    mutationFn: (body: ExportInput, key: string) => unwrap(api.POST('/api/v1/exports', { headers: idempotencyHeaders(key), body })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: exportsKey }),
  });
}
