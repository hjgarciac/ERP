import { Link, useNavigate } from '@tanstack/react-router';
import { Plus } from 'lucide-react';
import { useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { fetchParties, listKey, partyExport, permissions, usePartyOptions, type PartyListItem } from './api';
import { PartyForm } from './PartyForm';
import { usePermissions } from '@/shared/auth/me';
import { useOrgContext } from '@/shared/layout/org';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import { DataTable } from '@/shared/ui/data-table/DataTable';
import type { DataTableColumn } from '@/shared/ui/data-table/types';
import { FormDialog } from '@/shared/ui/form-dialog';
import { Badge, PageHeader } from '@/shared/ui/misc';

export function PartiesPage() {
  const { t } = useTranslation('parties');
  const canManage = usePermissions()(permissions.manage);
  const navigate = useNavigate();
  const options = usePartyOptions().data;
  const companies = useOrgContext().data?.companies;
  const [creating, setCreating] = useState(false);
  usePageTitle(t('title'));

  const columns = useMemo<DataTableColumn<PartyListItem>[]>(() => {
    const identification = (p: PartyListItem) => `${p.idNumber}${p.idCheckDigit ? `-${p.idCheckDigit}` : ''}`;
    const typeOf = (p: PartyListItem) => options?.idTypes.find((type) => type.code === p.idType)?.name ?? p.idType;
    const companyOf = (p: PartyListItem) =>
      p.companyId ? (companies?.find((c) => c.id === p.companyId)?.legalName ?? '—') : t('fields.allCompanies');
    const rolesOf = (p: PartyListItem) => p.roles.map((role) => t(`roles.names.${role}`, { defaultValue: role })).join(', ');
    return [
      {
        id: 'displayName',
        header: t('fields.name'),
        cell: (p) => (
          <>
            <Link to="/parties/$partyId" params={{ partyId: p.id }} className="font-medium text-primary hover:underline">
              {p.displayName}
            </Link>
            {p.tradeName ? <span className="block text-xs text-muted-foreground">{p.tradeName}</span> : null}
          </>
        ),
        csv: (p) => p.displayName,
      },
      {
        id: 'idNumber',
        header: t('fields.identification'),
        cell: (p) => (
          <>
            {identification(p)}
            <span className="block text-xs text-muted-foreground">{typeOf(p)}</span>
          </>
        ),
        csv: identification,
      },
      {
        id: 'roles',
        header: t('tabs.roles'),
        cell: (p) => rolesOf(p) || '—',
        csv: rolesOf,
        filter: {
          type: 'select',
          options: (options?.roles ?? []).map((role) => ({ value: role, label: t(`roles.names.${role}`, { defaultValue: role }) })),
        },
      },
      // Solo si cada empresa lleva los suyos dice algo.
      ...(options?.perCompany
        ? [
            {
              id: 'company',
              header: t('fields.company'),
              cell: companyOf,
              csv: companyOf,
              filter: { type: 'select' as const, options: (companies ?? []).map((c) => ({ value: c.id, label: c.legalName })) },
            },
          ]
        : []),
      {
        id: 'status',
        header: t('fields.status'),
        cell: (p) => <Badge>{t(p.isActive ? 'status.active' : 'status.inactive')}</Badge>,
        csv: (p) => t(p.isActive ? 'status.active' : 'status.inactive'),
        filter: {
          type: 'select',
          options: [
            { value: 'active', label: t('status.active') },
            { value: 'inactive', label: t('status.inactive') },
          ],
        },
      },
    ];
  }, [t, options, companies]);

  return (
    <>
      <PageHeader
        title={t('title')}
        description={t('description')}
        actions={
          canManage ? (
            <Button onClick={() => setCreating(true)}>
              <Plus aria-hidden />
              {t('new')}
            </Button>
          ) : null
        }
      />
      <DataTable
        caption={t('title')}
        columns={columns}
        queryKey={listKey}
        fetchPage={fetchParties}
        getRowId={(p) => p.id}
        exportFileName={t('exportFileName')}
        serverExport={partyExport}
      />
      <FormDialog open={creating} title={t('new')} description={t('form.description')} onClose={() => setCreating(false)}>
        <PartyForm existing={null} onDone={(party) => void navigate({ to: '/parties/$partyId', params: { partyId: party.id } })} />
      </FormDialog>
    </>
  );
}
