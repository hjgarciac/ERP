import { Pencil, Plus } from 'lucide-react';
import { useCallback, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { fetchBranches, fetchCompanies, keys, permissions, type Branch, type Company } from './api';
import { FormDialog } from '@/shared/ui/form-dialog';
import { BranchForm, CompanyForm } from './StructureForms';
import { usePermissions } from '@/shared/auth/me';
import { useActiveOrg, useOrgContext } from '@/shared/layout/org';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import { DataTable } from '@/shared/ui/data-table/DataTable';
import type { DataTableColumn, DataTableQuery } from '@/shared/ui/data-table/types';
import { Field } from '@/shared/ui/field';
import { NativeSelect } from '@/shared/ui/input';
import { Badge, PageHeader } from '@/shared/ui/misc';

export function CompaniesPage() {
  const { t } = useTranslation('organization');
  const canManage = usePermissions()(permissions.companiesManage);
  const [editing, setEditing] = useState<Company | 'new' | null>(null);
  usePageTitle(t('companies.title'));

  const columns = useMemo<DataTableColumn<Company>[]>(
    () => [
      { id: 'legalName', header: t('companies.legalName'), cell: (c) => c.legalName, csv: (c) => c.legalName },
      { id: 'country', header: t('companies.country'), cell: (c) => c.countryCode, csv: (c) => c.countryCode },
      {
        id: 'taxId',
        header: t('companies.taxId'),
        cell: (c) => (c.taxId ? `${c.taxIdType ?? ''} ${c.taxId}${c.taxIdCheckDigit ? `-${c.taxIdCheckDigit}` : ''}` : '—'),
        csv: (c) => c.taxId,
      },
      { id: 'currency', header: t('companies.baseCurrency'), cell: (c) => c.baseCurrency, csv: (c) => c.baseCurrency },
      { id: 'status', header: t('status'), cell: (c) => <Badge>{t(c.isActive ? 'isActive' : 'isInactive')}</Badge> },
      ...(canManage
        ? [
            {
              id: 'actions',
              header: t('actions'),
              align: 'end' as const,
              cell: (c: Company) => (
                <Button variant="ghost" size="icon" aria-label={t('edit', { name: c.legalName })} onClick={() => setEditing(c)}>
                  <Pencil aria-hidden />
                </Button>
              ),
            },
          ]
        : []),
    ],
    [t, canManage],
  );

  return (
    <>
      <PageHeader
        title={t('companies.title')}
        description={t('companies.description')}
        actions={
          canManage ? (
            <Button onClick={() => setEditing('new')}>
              <Plus aria-hidden />
              {t('companies.new')}
            </Button>
          ) : null
        }
      />
      <DataTable
        caption={t('companies.tableTitle')}
        columns={columns}
        queryKey={keys.companies}
        fetchPage={fetchCompanies}
        getRowId={(c) => c.id}
        searchable={false}
        enableShortcuts={false}
        exportFileName={t('companies.exportFileName')}
      />
      <Branches />
      <FormDialog
        open={editing !== null}
        title={editing && editing !== 'new' ? t('edit', { name: editing.legalName }) : t('companies.new')}
        description={t('companies.formDescription')}
        onClose={() => setEditing(null)}
      >
        <CompanyForm existing={editing === 'new' ? null : editing} onDone={() => setEditing(null)} />
      </FormDialog>
    </>
  );
}

function Branches() {
  const { t } = useTranslation('organization');
  const canManage = usePermissions()(permissions.branchesManage);
  const context = useOrgContext().data;
  const active = useActiveOrg();
  const [companyId, setCompanyId] = useState('');
  const [editing, setEditing] = useState<Branch | 'new' | null>(null);
  const fetchPage = useCallback((query: DataTableQuery, signal: AbortSignal) => fetchBranches(companyId, query, signal), [companyId]);

  const columns = useMemo<DataTableColumn<Branch>[]>(() => {
    const companyOf = (b: Branch) => context?.companies.find((c) => c.id === b.companyId)?.legalName ?? '—';
    return [
      { id: 'code', header: t('code'), cell: (b) => b.code, csv: (b) => b.code },
      { id: 'name', header: t('name'), cell: (b) => b.name, csv: (b) => b.name },
      { id: 'company', header: t('branches.company'), cell: companyOf, csv: companyOf },
      { id: 'timeZone', header: t('branches.timeZone'), cell: (b) => b.timeZone, csv: (b) => b.timeZone },
      { id: 'status', header: t('status'), cell: (b) => <Badge>{t(b.isActive ? 'isActive' : 'isInactive')}</Badge> },
      ...(canManage
        ? [
            {
              id: 'actions',
              header: t('actions'),
              align: 'end' as const,
              cell: (b: Branch) => (
                <Button variant="ghost" size="icon" aria-label={t('edit', { name: b.name })} onClick={() => setEditing(b)}>
                  <Pencil aria-hidden />
                </Button>
              ),
            },
          ]
        : []),
    ];
  }, [t, canManage, context]);

  return (
    <section aria-labelledby="branches" className="mt-10">
      <div className="mb-4 flex flex-wrap items-end justify-between gap-4">
        <div>
          <h2 id="branches" className="text-lg font-semibold">
            {t('branches.title')}
          </h2>
          <p className="mt-1 text-sm text-muted-foreground">{t('branches.description')}</p>
        </div>
        {canManage ? (
          <Button variant="outline" onClick={() => setEditing('new')}>
            <Plus aria-hidden />
            {t('branches.new')}
          </Button>
        ) : null}
      </div>
      {context && context.companies.length > 1 ? (
        <div className="mb-4 max-w-sm">
          <Field label={t('branches.company')}>
            {(c) => (
              <NativeSelect {...c} value={companyId} onChange={(e) => setCompanyId(e.target.value)}>
                <option value="">{t('branches.allCompanies')}</option>
                {context.companies.map((company) => (
                  <option key={company.id} value={company.id}>
                    {company.legalName}
                  </option>
                ))}
              </NativeSelect>
            )}
          </Field>
        </div>
      ) : null}
      <DataTable
        key={companyId}
        caption={t('branches.title')}
        columns={columns}
        queryKey={[...keys.branches, companyId]}
        fetchPage={fetchPage}
        getRowId={(b) => b.id}
        searchable={false}
        enableShortcuts={false}
        exportFileName={t('branches.exportFileName')}
      />
      <FormDialog
        open={editing !== null}
        title={editing && editing !== 'new' ? t('edit', { name: editing.name }) : t('branches.new')}
        description={t('branches.formDescription')}
        onClose={() => setEditing(null)}
      >
        <BranchForm
          existing={editing === 'new' ? null : editing}
          companyId={companyId || (active?.company.id ?? '')}
          onDone={() => setEditing(null)}
        />
      </FormDialog>
    </section>
  );
}
