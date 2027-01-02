import { Plus } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  isTesting,
  permissions,
  useConnectionAction,
  useConnections,
  type FiscalConnection,
  type FiscalProvider,
  type RequestedTest,
} from './api';
import { ConnectionForm } from './ConnectionForm';
import { SimulatedMark } from './FiscalStatus';
import { usePermissions } from '@/shared/auth/me';
import { useFormat } from '@/shared/i18n/useFormat';
import { useActiveOrg, useOrgContext } from '@/shared/layout/org';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import { ConfirmDialog } from '@/shared/ui/confirm-dialog';
import { ErrorState } from '@/shared/ui/ErrorState';
import { Field } from '@/shared/ui/field';
import { FormDialog } from '@/shared/ui/form-dialog';
import { NativeSelect } from '@/shared/ui/input';
import { Badge, Card, PageHeader, Spinner } from '@/shared/ui/misc';
import { toast } from '@/shared/ui/toast-store';

/** Con qué proveedor transmite cada empresa sus documentos electrónicos. */
export function FiscalConnectionsPage() {
  const { t } = useTranslation('fiscal');
  const active = useActiveOrg();
  const context = useOrgContext();
  const companies = context.data?.companies.filter((c) => c.isActive) ?? [];
  const [chosen, setChosen] = useState<string | null>(null);
  const companyId = chosen ?? active?.company.id ?? '';
  usePageTitle(t('connections.title'));

  return (
    <>
      <PageHeader title={t('connections.title')} description={t('connections.description')} />
      {companies.length > 1 ? (
        <div className="mb-4 max-w-sm">
          <Field label={t('connections.company')}>
            {(c) => (
              <NativeSelect {...c} value={companyId} onChange={(e) => setChosen(e.target.value)}>
                {companies.map((company) => (
                  <option key={company.id} value={company.id}>
                    {company.legalName}
                  </option>
                ))}
              </NativeSelect>
            )}
          </Field>
        </div>
      ) : null}
      {context.isPending ? <Spinner label={t('common:table.loading')} /> : null}
      {context.isSuccess && companyId === '' ? <p className="text-sm text-muted-foreground">{t('connections.noCompany')}</p> : null}
      {companyId ? <CompanyConnections key={companyId} companyId={companyId} /> : null}
    </>
  );
}

function CompanyConnections({ companyId }: { companyId: string }) {
  const { t } = useTranslation('fiscal');
  const canManage = usePermissions()(permissions.connectionManage);
  const [editing, setEditing] = useState<FiscalConnection | 'new' | null>(null);
  const [test, setTest] = useState<RequestedTest | null>(null);
  const [closing, setClosing] = useState<FiscalConnection | null>(null);
  const found = useConnections(companyId, test);
  const action = useConnectionAction(companyId);

  if (found.isPending) return <Spinner label={t('common:table.loading')} />;
  if (found.isError) return <ErrorState error={found.error} onRetry={() => void found.refetch()} />;
  const { providers, connections } = found.data;
  const hasActive = connections.some((c) => c.status === 'active');

  return (
    <div className="space-y-4">
      {hasActive ? null : (
        <Card className="text-sm">
          {t(providers.length === 0 ? 'connections.noProviders' : 'connections.noneActive')}
        </Card>
      )}
      {canManage && providers.length > 0 ? (
        <Button onClick={() => setEditing('new')}>
          <Plus aria-hidden />
          {t('connections.new')}
        </Button>
      ) : null}
      <ul className="space-y-4">
        {connections.map((connection) => (
          <li key={connection.id}>
            <ConnectionCard
              connection={connection}
              provider={providers.find((p) => p.code === connection.provider)}
              canManage={canManage}
              isTesting={test?.id === connection.id && isTesting(connections, test)}
              isBusy={action.isPending}
              onEdit={() => setEditing(connection)}
              onTest={() => {
                action.mutate(
                  { id: connection.id, action: 'test' },
                  { onSuccess: () => setTest({ id: connection.id, previous: connection.testedAt }) },
                );
              }}
              onActivate={() =>
                action.mutate(
                  { id: connection.id, action: 'activate' },
                  { onSuccess: () => toast({ variant: 'success', title: t('connections.activated') }) },
                )
              }
              onClose={() => setClosing(connection)}
            />
          </li>
        ))}
      </ul>
      <FormDialog
        open={editing !== null}
        title={t(editing === 'new' ? 'connections.new' : 'connections.edit')}
        description={t('connections.formDescription')}
        onClose={() => setEditing(null)}
      >
        <ConnectionForm
          companyId={companyId}
          providers={providers}
          existing={editing === 'new' ? null : editing}
          onDone={() => {
            // Guardar borra el resultado de la prueba: la que se pidió con los datos anteriores ya no va a contestar.
            if (editing !== 'new' && editing?.id === test?.id) setTest(null);
            setEditing(null);
          }}
        />
      </FormDialog>
      <ConfirmDialog
        open={closing !== null}
        onOpenChange={(open) => !open && setClosing(null)}
        title={t('connections.closeTitle')}
        description={t(closing?.status === 'active' ? 'connections.closeActive' : 'connections.closeDraft')}
        confirmLabel={t('connections.close')}
        destructive
        onConfirm={() => closing && action.mutate({ id: closing.id, action: 'close' })}
      />
    </div>
  );
}

function ConnectionCard({
  connection,
  provider,
  canManage,
  isTesting: testing,
  isBusy,
  onEdit,
  onTest,
  onActivate,
  onClose,
}: {
  connection: FiscalConnection;
  /** Falta si la empresa ya no puede usarlo: se muestra lo guardado, sin sus nombres. */
  provider: FiscalProvider | undefined;
  canManage: boolean;
  isTesting: boolean;
  isBusy: boolean;
  onEdit: () => void;
  onTest: () => void;
  onActivate: () => void;
  onClose: () => void;
}) {
  const { t } = useTranslation('fiscal');
  const format = useFormat();
  const { status, testedAt, testErrorCode, testErrorText } = connection;
  const passed = testedAt !== null && testErrorCode === null;
  const nameOf = (key: string, value: string) => {
    const field = provider?.fields.find((f) => f.key === key);
    return { label: field?.name ?? key, value: field?.options.find((o) => o.value === value)?.name ?? value };
  };
  const test = testing
    ? t('connections.testing')
    : testedAt === null
      ? t('connections.untested')
      : passed
        ? t('connections.testPassed', { date: format.dateTime(testedAt) })
        : t('connections.testFailed', {
            date: format.dateTime(testedAt),
            reason: testErrorText ?? t(`errors:${testErrorCode}`, { defaultValue: t('unknownError', { code: testErrorCode }) }),
          });

  return (
    <Card aria-label={connection.providerName} className="space-y-3">
      <div className="flex flex-wrap items-center gap-2">
        <h2 className="font-semibold">{connection.providerName}</h2>
        <Badge>{t(`connectionStatus.${status}`, { defaultValue: status })}</Badge>
        <Badge>{t(`environments.${connection.environment}`, { defaultValue: connection.environment })}</Badge>
        {connection.environment === 'simulated' ? <SimulatedMark /> : null}
      </div>
      <dl className="grid gap-x-4 gap-y-1 text-sm sm:grid-cols-2">
        <Fact label={t('connections.contract')}>{t(`contracts.${connection.contract}`, { defaultValue: connection.contract })}</Fact>
        {connection.contract === 'own' ? (
          <Fact label={t('connections.secrets')}>{t(connection.hasSecrets ? 'connections.secretsLoaded' : 'connections.secretsMissing')}</Fact>
        ) : null}
        {Object.entries(connection.settings).map(([key, stored]) => {
          const { label, value } = nameOf(key, stored);
          return (
            <Fact key={key} label={label}>
              {value}
            </Fact>
          );
        })}
        {connection.closedAt ? <Fact label={t('connections.closedAt')}>{format.dateTime(connection.closedAt)}</Fact> : null}
      </dl>
      {status === 'closed' ? null : (
        <p role="status" className={testErrorCode && !testing ? 'text-sm text-destructive' : 'text-sm text-muted-foreground'}>
          {test}
        </p>
      )}
      {canManage && status !== 'closed' ? (
        <div className="flex flex-wrap justify-end gap-2">
          <Button variant="outline" disabled={!provider} onClick={onEdit}>
            {t('connections.editAction')}
          </Button>
          <Button variant="outline" disabled={isBusy || testing} onClick={onTest}>
            {t('connections.test')}
          </Button>
          <Button variant="outline" disabled={isBusy} onClick={onClose}>
            {t('connections.close')}
          </Button>
          {status === 'draft' ? (
            <Button disabled={isBusy || testing || !passed} onClick={onActivate}>
              {t('connections.activate')}
            </Button>
          ) : null}
        </div>
      ) : null}
    </Card>
  );
}

function Fact({ label, children }: { label: string; children: string }) {
  return (
    <div>
      <dt className="text-xs text-muted-foreground">{label}</dt>
      <dd className="break-all">{children}</dd>
    </div>
  );
}
