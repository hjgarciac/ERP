import { Link, useNavigate, useParams, useSearch } from '@tanstack/react-router';
import { ArrowLeft, Pencil } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { permissions, useParty, usePartyOptions, type Party, type PartyDetail } from './api';
import { PartyAddresses } from './PartyAddresses';
import { PartyContacts } from './PartyContacts';
import { PartyForm } from './PartyForm';
import { PartyRoles } from './PartyRoles';
import { PartyTaxAttributes } from './PartyTaxAttributes';
import { partyTabs, toPartyTab } from './tabs';
import { Row } from '@/shared/ui/row';
import { usePermissions } from '@/shared/auth/me';
import { useOrgContext } from '@/shared/layout/org';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import { ErrorState } from '@/shared/ui/ErrorState';
import { FormDialog } from '@/shared/ui/form-dialog';
import { Badge, Card, PageHeader, Spinner } from '@/shared/ui/misc';
import { Tabs, TabsContent, TabsList, TabsTrigger } from '@/shared/ui/tabs';

const route = '/app/parties/$partyId';

export function PartyPage() {
  const { t } = useTranslation('parties');
  const { partyId } = useParams({ from: route });
  const party = useParty(partyId);
  usePageTitle(party.data?.party.displayName ?? t('title'));

  return (
    <>
      <Link to="/parties" className="mb-4 inline-flex items-center gap-1 text-sm text-muted-foreground hover:text-foreground">
        <ArrowLeft className="size-4" aria-hidden />
        {t('back')}
      </Link>
      {party.isPending ? (
        <Spinner label={t('common:table.loading')} />
      ) : party.isError && !party.data ? (
        <ErrorState error={party.error} onRetry={() => void party.refetch()} />
      ) : (
        <PartyFile detail={party.data} />
      )}
    </>
  );
}

function PartyFile({ detail }: { detail: PartyDetail }) {
  const { t } = useTranslation('parties');
  const { party, roles, contacts, addresses } = detail;
  const { tab = partyTabs[0] } = useSearch({ from: route });
  const navigate = useNavigate();

  return (
    <>
      <PageHeader title={party.displayName} {...(party.tradeName ? { description: party.tradeName } : {})} actions={<EditParty party={party} />} />
      <Tabs
        value={tab}
        onValueChange={(value) =>
          void navigate({ to: '/parties/$partyId', params: { partyId: party.id }, search: toPartyTab(value), replace: true })
        }
      >
        <TabsList aria-label={t('tabs.label', { name: party.displayName })}>
          {partyTabs.map((value) => (
            <TabsTrigger key={value} value={value}>
              {t(`tabs.${value}`)}
            </TabsTrigger>
          ))}
        </TabsList>
        <TabsContent value="general">
          <General party={party} />
        </TabsContent>
        <TabsContent value="roles">
          <PartyRoles party={party} roles={roles} />
        </TabsContent>
        <TabsContent value="contacts">
          <PartyContacts partyId={party.id} contacts={contacts} />
        </TabsContent>
        <TabsContent value="addresses">
          <PartyAddresses partyId={party.id} addresses={addresses} />
        </TabsContent>
        <TabsContent value="tax">
          <PartyTaxAttributes partyId={party.id} />
        </TabsContent>
      </Tabs>
    </>
  );
}

function EditParty({ party }: { party: Party }) {
  const { t } = useTranslation('parties');
  const canManage = usePermissions()(permissions.manage);
  const [editing, setEditing] = useState(false);
  if (!canManage) return null;
  return (
    <>
      <Button variant="outline" onClick={() => setEditing(true)}>
        <Pencil aria-hidden />
        {t('change')}
      </Button>
      <FormDialog
        open={editing}
        title={t('edit', { name: party.displayName })}
        description={t('form.description')}
        onClose={() => setEditing(false)}
      >
        <PartyForm existing={party} onDone={() => setEditing(false)} />
      </FormDialog>
    </>
  );
}

function General({ party }: { party: Party }) {
  const { t } = useTranslation('parties');
  const options = usePartyOptions().data;
  const company = useOrgContext().data?.companies.find((c) => c.id === party.companyId)?.legalName;
  return (
    <Card>
      <dl className="grid grid-cols-[auto_1fr] gap-x-6 gap-y-2 text-sm">
        <Row label={t('fields.status')}>
          <Badge>{t(party.isActive ? 'status.active' : 'status.inactive')}</Badge>
        </Row>
        <Row label={t('fields.kind')}>{t(`kinds.${party.kind}`, { defaultValue: party.kind })}</Row>
        <Row label={t('fields.idType')}>{options?.idTypes.find((type) => type.code === party.idType)?.name ?? party.idType}</Row>
        <Row label={t('fields.idNumber')}>{party.idNumber}</Row>
        {party.idCheckDigit ? <Row label={t('fields.checkDigit')}>{party.idCheckDigit}</Row> : null}
        {party.legalName ? (
          <Row label={t('fields.legalName')}>{party.legalName}</Row>
        ) : (
          <>
            <Row label={t('fields.givenNames')}>{[party.firstName, party.middleName].filter(Boolean).join(' ')}</Row>
            <Row label={t('fields.familyNames')}>{[party.lastName, party.secondLastName].filter(Boolean).join(' ')}</Row>
          </>
        )}
        {party.tradeName ? <Row label={t('fields.tradeName')}>{party.tradeName}</Row> : null}
        <Row label={t('fields.company')}>{party.companyId ? (company ?? '—') : t('fields.allCompanies')}</Row>
      </dl>
    </Card>
  );
}
