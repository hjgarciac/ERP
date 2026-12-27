import { useQuery } from '@tanstack/react-query';
import { documentDebtsKey, fetchDocumentDebts, permissions, type OpenItem } from '@/features/receivables/api';
import { usePermissions } from '@/shared/auth/me';

const byDocument = (items: OpenItem[]): ReadonlyMap<string, OpenItem> => new Map(items.map((item) => [item.sourceId, item]));
const none = byDocument([]);

/** Lo que falta por cobrar de estos documentos, por id de documento; los saldados y los que no se pueden ver no están. */
export function useDebts(documentIds: readonly string[], enabled = true): ReadonlyMap<string, OpenItem> {
  const can = usePermissions();
  const { data } = useQuery({
    queryKey: documentDebtsKey(documentIds),
    queryFn: ({ signal }) => fetchDocumentDebts(documentIds, signal),
    select: byDocument,
    enabled: enabled && documentIds.length > 0 && can(permissions.receivableRead),
  });
  return data ?? none;
}
