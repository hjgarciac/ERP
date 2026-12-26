import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { api, idempotencyHeaders, unwrap } from '@/shared/api/client';
import type { components } from '@/shared/api/schema.gen';
import { useIdempotentMutation } from '@/shared/api/useIdempotentMutation';
import type { ChoiceSource, CursorPage, DataTableQuery } from '@/shared/ui/data-table/types';

type Schemas = components['schemas'];
export type PartyListItem = Schemas['PartyListItemResponse'];
export type Party = Schemas['PartyResponse'];
export type PartyDetail = Schemas['PartyDetailResponse'];
export type PartyRole = Schemas['PartyRoleResponse'];
export type PartyContact = Schemas['PartyContactResponse'];
export type PartyAddress = Schemas['PartyAddressResponse'];
export type PartyOptions = Schemas['PartyOptionsResponse'];
export type TaxAttribute = Schemas['PartyTaxAttributeResponse'];
export type TaxAttributeDefinition = Schemas['TaxAttributeDefinitionResponse'];

export const permissions = {
  read: 'parties.parties.read',
  manage: 'parties.parties.manage',
  creditManage: 'parties.credit.manage',
  taxAttributesManage: 'parties.tax_attributes.manage',
} as const;

const partiesKey = ['parties'] as const;
export const listKey = [...partiesKey, 'list'] as const;
const taxAttributesKey = (partyId: string) => [...partiesKey, 'tax-attributes', partyId] as const;

/** Las listas llegan traducidas: se guardan por idioma. */
export function usePartyOptions() {
  const { i18n } = useTranslation();
  return useQuery({
    queryKey: [...partiesKey, 'options', i18n.language],
    queryFn: ({ signal }) => unwrap(api.GET('/api/v1/parties/options', { signal })),
  });
}

const defined = (values: Record<string, string | undefined>): Record<string, string> =>
  Object.fromEntries(Object.entries(values).filter((e): e is [string, string] => Boolean(e[1])));

/** Los mismos filtros de la tabla, para la exportación completa en el servidor. */
export const partyExport = {
  list: 'parties.parties',
  parameters: (filters: Record<string, string>) =>
    defined({
      search: filters['q'],
      role: filters['roles'],
      isActive: filters['status'] ? String(filters['status'] === 'active') : undefined,
      companyId: filters['company'],
    }),
};

export const fetchParties = ({ cursor, limit, filters }: DataTableQuery, signal: AbortSignal): Promise<CursorPage<PartyListItem>> =>
  unwrap(
    api.GET('/api/v1/parties', {
      signal,
      params: {
        query: {
          Limit: limit,
          ...(cursor ? { Cursor: cursor } : {}),
          ...(filters['q'] ? { search: filters['q'] } : {}),
          ...(filters['roles'] ? { role: filters['roles'] } : {}),
          ...(filters['status'] ? { isActive: filters['status'] === 'active' } : {}),
          ...(filters['company'] ? { companyId: filters['company'] } : {}),
        },
      },
    }),
  );

const partyLabel = (name: string, idNumber: string | null | undefined) => (idNumber ? `${name} · ${idNumber}` : name);

/** Los terceros con un rol, para elegir uno y para filtrar. */
export function partySource(role: 'customer' | 'supplier' | 'salesperson'): ChoiceSource {
  return {
    // Bajo "parties": se refresca cuando cambia un tercero.
    queryKey: [...partiesKey, 'choices', role],
    fetchPage: async (query, signal) => {
      const found = await fetchParties({ ...query, filters: { ...query.filters, roles: role } }, signal);
      return { ...found, items: found.items.map((p) => ({ id: p.id, label: partyLabel(p.displayName, p.idNumber) })) };
    },
    labelOf: async (id, signal) => {
      const { party } = await unwrap(api.GET('/api/v1/parties/{partyId}', { signal, params: { path: { partyId: id } } }));
      return partyLabel(party.displayName, party.idNumber);
    },
  };
}

/** Sin tercero elegido (`undefined`) no consulta. */
export function useParty(partyId: string | undefined) {
  return useQuery({
    queryKey: [...partiesKey, 'detail', partyId],
    enabled: partyId !== undefined,
    queryFn: ({ signal }) => unwrap(api.GET('/api/v1/parties/{partyId}', { signal, params: { path: { partyId: partyId! } } })),
  });
}

/** Todos los vendedores activos: son pocos y se eligen de una lista. */
export function useSalespeople(enabled: boolean) {
  return useQuery({
    queryKey: [...partiesKey, 'salespeople'],
    enabled,
    queryFn: async ({ signal }) => {
      const people: PartyListItem[] = [];
      let cursor: string | null = null;
      do {
        const page = await fetchParties({ cursor, limit: 200, sort: null, filters: { roles: 'salesperson', status: 'active' } }, signal);
        people.push(...page.items);
        cursor = page.nextCursor;
      } while (cursor);
      return people;
    },
  });
}

/** Historial completo, del más reciente al más antiguo. */
export function useTaxAttributes(partyId: string) {
  return useQuery({
    queryKey: taxAttributesKey(partyId),
    queryFn: async ({ signal }) =>
      (await unwrap(api.GET('/api/v1/parties/{partyId}/tax-attributes', { signal, params: { path: { partyId } } }))).items,
  });
}

/** El error lo muestra el formulario. Un contacto principal nuevo cambia también al anterior: se vuelve a leer todo. */
function useSave<TVariables extends object, TData>(
  save: (variables: TVariables, headers: ReturnType<typeof idempotencyHeaders>) => Promise<TData>,
) {
  const queryClient = useQueryClient();
  return useIdempotentMutation({
    mutationFn: (variables: TVariables, key) => save(variables, idempotencyHeaders(key)),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: partiesKey }),
    meta: { suppressErrorToast: true },
  });
}

export const useSaveParty = () =>
  useSave(
    ({ id, companyId, rowVersion, ...body }: { id: string | null; companyId: string | null } & Schemas['UpdatePartyRequest'], headers) =>
      id === null
        ? unwrap(api.POST('/api/v1/parties', { body: { companyId, ...body }, headers }))
        : unwrap(api.PUT('/api/v1/parties/{partyId}', { params: { path: { partyId: id } }, body: { ...body, rowVersion }, headers })),
  );

export const useSaveRole = (partyId: string) =>
  useSave(({ role, ...body }: { role: string } & Schemas['SavePartyRoleRequest'], headers) =>
    unwrap(api.PUT('/api/v1/parties/{partyId}/roles/{role}', { params: { path: { partyId, role } }, body, headers })),
  );

/** Lo vuelve cliente con lo mínimo (sin plazo, lista de precios, cupo ni vendedor): se completa luego en su ficha. */
export const useMakeCustomer = () =>
  useSave(({ partyId }: { partyId: string }, headers) =>
    unwrap(
      api.PUT('/api/v1/parties/{partyId}/roles/{role}', {
        params: { path: { partyId, role: 'customer' } },
        body: {
          isActive: true,
          paymentTermDays: null,
          priceListId: null,
          creditLimit: null,
          creditCurrency: null,
          salespersonId: null,
          rowVersion: null,
        },
        headers,
      }),
    ),
  );

export const useSaveContact = (partyId: string) =>
  useSave(({ id, ...body }: { id: string | null } & Schemas['SavePartyContactRequest'], headers) =>
    id === null
      ? unwrap(api.POST('/api/v1/parties/{partyId}/contacts', { params: { path: { partyId } }, body, headers }))
      : unwrap(api.PUT('/api/v1/parties/{partyId}/contacts/{contactId}', { params: { path: { partyId, contactId: id } }, body, headers })),
  );

export const useSaveAddress = (partyId: string) =>
  useSave(({ id, ...body }: { id: string | null } & Schemas['SavePartyAddressRequest'], headers) =>
    id === null
      ? unwrap(api.POST('/api/v1/parties/{partyId}/addresses', { params: { path: { partyId } }, body, headers }))
      : unwrap(api.PUT('/api/v1/parties/{partyId}/addresses/{addressId}', { params: { path: { partyId, addressId: id } }, body, headers })),
  );

export const useRegisterTaxAttribute = (partyId: string) =>
  useSave((body: Schemas['RegisterTaxAttributeRequest'], headers) =>
    unwrap(api.POST('/api/v1/parties/{partyId}/tax-attributes', { params: { path: { partyId } }, body, headers })),
  );

export const useEndTaxAttribute = (partyId: string) =>
  useSave(({ id, ...body }: { id: string } & Schemas['EndTaxAttributeRequest'], headers) =>
    unwrap(
      api.PUT('/api/v1/parties/{partyId}/tax-attributes/{attributeId}', { params: { path: { partyId, attributeId: id } }, body, headers }),
    ),
  );

export function useVoidTaxAttribute(partyId: string) {
  const queryClient = useQueryClient();
  return useIdempotentMutation({
    mutationFn: ({ id }: { id: string }, key) =>
      unwrap(
        api.DELETE('/api/v1/parties/{partyId}/tax-attributes/{attributeId}', {
          params: { path: { partyId, attributeId: id } },
          headers: idempotencyHeaders(key),
        }),
      ),
    onSettled: () => queryClient.invalidateQueries({ queryKey: taxAttributesKey(partyId) }),
  });
}
