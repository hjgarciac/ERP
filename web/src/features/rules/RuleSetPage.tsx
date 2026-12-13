import { Link, useNavigate, useParams } from '@tanstack/react-router';
import { ArrowLeft, Pencil, Plus, Trash2 } from 'lucide-react';
import { useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import {
  permissions,
  useChangeVersion,
  useCreateDraft,
  useDefinitions,
  useDiscardDraft,
  useHistory,
  useRuleSetVersion,
  type Rule,
  type RuleDefinition,
  type RuleSetVersion,
} from './api';
import { readRoot } from './condition';
import { RuleForm } from './RuleForm';
import { Simulator } from './Simulator';
import { useRuleText, type RuleText } from './useRuleText';
import { fieldErrorMessage } from '@/shared/api/queryClient';
import { usePermissions } from '@/shared/auth/me';
import { useFormat } from '@/shared/i18n/useFormat';
import { usePageTitle } from '@/shared/lib/usePageTitle';
import { Button } from '@/shared/ui/button';
import { ConfirmDialog } from '@/shared/ui/confirm-dialog';
import { Dialog, DialogClose, DialogContent, DialogDescription, DialogTitle } from '@/shared/ui/dialog';
import { ErrorState } from '@/shared/ui/ErrorState';
import { Field } from '@/shared/ui/field';
import { Input } from '@/shared/ui/input';
import { Badge, Card, PageHeader, Spinner } from '@/shared/ui/misc';
import { toast } from '@/shared/ui/toast-store';

/** Una versión de un conjunto: sus reglas, el simulador, la publicación y el historial. */
export function RuleSetPage() {
  const { versionId } = useParams({ from: '/app/admin/rules/$versionId' });
  const { t } = useTranslation('rules');
  const version = useRuleSetVersion(versionId);
  const definitions = useDefinitions();
  const failed = version.isError && !version.data ? version : definitions.isError ? definitions : null;
  return (
    <>
      <Link to="/admin/rules" className="mb-4 inline-flex items-center gap-1 text-sm text-muted-foreground hover:text-foreground">
        <ArrowLeft className="size-4" aria-hidden />
        {t('sets.back')}
      </Link>
      {failed ? (
        <ErrorState error={failed.error} onRetry={() => void failed.refetch()} />
      ) : version.data && definitions.data ? (
        <VersionView
          // Otra versión empieza de cero; un cambio en la misma, no.
          key={version.data.id}
          version={version.data}
          definition={definitions.data.find((d) => d.key === version.data.definitionKey)}
          onReload={() => void version.refetch()}
        />
      ) : (
        <Spinner label={t('common:table.loading')} />
      )}
    </>
  );
}

type Panel = 'rename' | 'publish' | 'discard';

function VersionView({
  version,
  definition,
  onReload,
}: {
  version: RuleSetVersion;
  definition: RuleDefinition | undefined;
  onReload: () => void;
}) {
  const { t } = useTranslation('rules');
  const can = usePermissions();
  const navigate = useNavigate();
  const history = useHistory(version.code);
  const createDraft = useCreateDraft();
  const discard = useDiscardDraft(version);
  const text = useRuleText(definition ?? { key: version.definitionKey, attributes: [], outcome: [] });
  const [panel, setPanel] = useState<Panel | null>(null);
  const [editing, setEditing] = useState<{ rule: Rule | null; base: RuleSetVersion } | null>(null);
  usePageTitle(version.name);

  const isDraft = version.status === 'draft';
  const canEdit = isDraft && can(permissions.manage) && definition !== undefined;
  const latest = history.data?.[0];
  const open = (versionId: string) => void navigate({ to: '/admin/rules/$versionId', params: { versionId } });
  const close = () => setPanel(null);
  const reload = () => {
    setEditing(null);
    onReload();
  };

  return (
    <>
      <PageHeader
        title={version.name}
        description={`${text.name} · ${version.code}`}
        actions={
          isDraft ? (
            <>
              {can(permissions.manage) ? (
                <>
                  <Button variant="outline" disabled={editing !== null} onClick={() => setPanel('rename')}>
                    {t('version.rename')}
                  </Button>
                  <Button variant="outline" disabled={discard.isPending || editing !== null} onClick={() => setPanel('discard')}>
                    {t('version.discard')}
                  </Button>
                </>
              ) : null}
              {can(permissions.publish) ? (
                <Button disabled={editing !== null || version.rules.length === 0} onClick={() => setPanel('publish')}>
                  {t('version.publish')}
                </Button>
              ) : null}
            </>
          ) : latest?.status === 'draft' ? (
            <Button variant="outline" onClick={() => open(latest.id)}>
              {t('version.openDraft')}
            </Button>
          ) : can(permissions.manage) ? (
            <Button
              disabled={createDraft.isPending}
              onClick={() => createDraft.mutate({ code: version.code }, { onSuccess: (draft) => open(draft.id) })}
            >
              {t('version.createDraft')}
            </Button>
          ) : null
        }
      />
      <div className="space-y-6">
        <VersionStatus version={version} inForce={history.data?.find((v) => v.status === 'published')?.id === version.id} />
        {definition ? null : (
          <p role="alert" className="rounded-md border border-destructive/60 px-3 py-2 text-sm">
            {t('version.definitionMissing')}
          </p>
        )}
        <RulesSection
          version={version}
          text={text}
          canEdit={canEdit}
          editing={editing?.rule?.id ?? (editing ? 'new' : null)}
          onEdit={(rule) => setEditing({ rule, base: version })}
          onReload={reload}
          form={
            editing && definition ? (
              <RuleForm
                key={editing.rule?.id ?? 'new'}
                // La versión que se tenía delante al abrir: un refresco en segundo plano no debe saltarse el aviso de conflicto.
                version={editing.base}
                definition={definition}
                text={text}
                rule={editing.rule}
                onDone={() => setEditing(null)}
                onReload={reload}
              />
            ) : null
          }
        />
        {definition ? <Simulator version={version} definition={definition} text={text} /> : null}
        <History code={version.code} currentId={version.id} />
      </div>

      <Dialog open={panel === 'rename'} onOpenChange={close}>
        <DialogContent>
          <DialogTitle>{t('version.rename')}</DialogTitle>
          <DialogDescription className="mt-1 mb-4">{t('version.renameDescription')}</DialogDescription>
          <RenameForm version={version} onDone={close} />
        </DialogContent>
      </Dialog>
      <Dialog open={panel === 'publish'} onOpenChange={close}>
        <DialogContent>
          <DialogTitle>{t('publish.title', { name: version.name, version: version.version })}</DialogTitle>
          <DialogDescription className="mt-1 mb-4">{t('publish.description')}</DialogDescription>
          <PublishForm version={version} onDone={close} />
        </DialogContent>
      </Dialog>
      <ConfirmDialog
        open={panel === 'discard'}
        onOpenChange={close}
        title={t('discard.title', { version: version.version })}
        description={t(Number(version.version) === 1 ? 'discard.descriptionFirst' : 'discard.description')}
        confirmLabel={t('version.discard')}
        destructive
        onConfirm={() =>
          discard.mutate(
            {},
            {
              onSuccess: () => {
                toast({ variant: 'success', title: t('discard.done') });
                void navigate({ to: '/admin/rules' });
              },
            },
          )
        }
      />
    </>
  );
}

function VersionStatus({ version, inForce }: { version: RuleSetVersion; inForce: boolean }) {
  const { t } = useTranslation('rules');
  const format = useFormat();
  return (
    <div className="flex flex-wrap items-center gap-2 text-sm">
      <span className="font-medium">{t('version.number', { version: version.version })}</span>
      <Badge>{t(version.status === 'draft' ? 'status.draft' : inForce ? 'status.inForce' : 'status.replaced')}</Badge>
      {version.publishedAt ? (
        <span className="text-muted-foreground">
          {t('version.publishedBy', {
            name: version.publishedBy ?? t('version.unknownUser'),
            date: format.dateTime(version.publishedAt),
            reason: version.publishReason,
          })}
        </span>
      ) : (
        <span className="text-muted-foreground">{t('version.draftHelp')}</span>
      )}
    </div>
  );
}

function RulesSection({
  version,
  text,
  canEdit,
  editing,
  onEdit,
  onReload,
  form,
}: {
  version: RuleSetVersion;
  text: RuleText;
  canEdit: boolean;
  /** Id de la regla abierta, `new`, o `null`. */
  editing: string | null;
  onEdit: (rule: Rule | null) => void;
  onReload: () => void;
  form: React.ReactNode;
}) {
  const { t } = useTranslation('rules');
  const format = useFormat();
  const remove = useChangeVersion(version);
  const [removing, setRemoving] = useState<Rule | null>(null);
  return (
    <section aria-labelledby="rules">
      <div className="mb-3 flex flex-wrap items-end justify-between gap-2">
        <div>
          <h2 id="rules" className="font-semibold">
            {t('rules.title')}
          </h2>
          <p className="text-sm text-muted-foreground">{t('rules.description')}</p>
        </div>
        {canEdit && editing === null ? (
          <Button variant="outline" size="sm" onClick={() => onEdit(null)}>
            <Plus aria-hidden />
            {t('rule.new')}
          </Button>
        ) : null}
      </div>
      {remove.error ? <ErrorState className="mb-3" error={remove.error} onRetry={onReload} /> : null}
      {version.rules.length === 0 && editing === null ? <p className="text-sm text-muted-foreground">{t('rules.empty')}</p> : null}
      <ol className="space-y-3">
        {version.rules.map((rule) =>
          rule.id === editing ? (
            <li key={rule.id}>{form}</li>
          ) : (
            <li key={rule.id}>
              <Card aria-label={rule.code} className="flex items-start justify-between gap-3 p-4">
                <div className="min-w-0 space-y-1 text-sm">
                  <p className="flex flex-wrap items-center gap-2">
                    <span className="font-medium">{rule.code}</span>
                    <Badge>{t('rule.priorityBadge', { priority: rule.priority })}</Badge>
                    <Badge>{t(`combinations.${rule.combination}`)}</Badge>
                  </p>
                  {rule.description ? <p className="text-muted-foreground">{rule.description}</p> : null}
                  <p>{rule.condition ? t('rules.when', { condition: text.describe(readRoot(rule.condition)) }) : t('rules.always')}</p>
                  <p>{t('rules.then', { outcome: text.describeOutcome(rule.outcome) })}</p>
                  <p className="text-xs text-muted-foreground">
                    {rule.validTo
                      ? t('rules.validity', { from: format.date(rule.validFrom), to: format.date(rule.validTo) })
                      : t('rules.validityOpen', { from: format.date(rule.validFrom) })}
                  </p>
                </div>
                {canEdit && editing === null ? (
                  <div className="flex gap-1">
                    <Button variant="ghost" size="icon" aria-label={t('rule.edit', { code: rule.code })} onClick={() => onEdit(rule)}>
                      <Pencil aria-hidden />
                    </Button>
                    <Button
                      variant="ghost"
                      size="icon"
                      disabled={remove.isPending}
                      aria-label={t('rule.remove', { code: rule.code })}
                      onClick={() => setRemoving(rule)}
                    >
                      <Trash2 aria-hidden />
                    </Button>
                  </div>
                ) : null}
              </Card>
            </li>
          ),
        )}
        {editing === 'new' ? <li>{form}</li> : null}
      </ol>
      <ConfirmDialog
        open={removing !== null}
        onOpenChange={() => setRemoving(null)}
        title={t('rule.removeTitle', { code: removing?.code ?? '' })}
        description={t('rule.removeDescription')}
        confirmLabel={t('rule.removeConfirm')}
        destructive
        onConfirm={() => {
          if (removing) {
            remove.mutate(
              { kind: 'removeRule', ruleId: removing.id },
              { onSuccess: () => toast({ variant: 'success', title: t('rule.removed', { code: removing.code }) }) },
            );
          }
        }}
      />
    </section>
  );
}

function FormActions({ pending, label }: { pending: boolean; label: string }) {
  const { t } = useTranslation();
  return (
    <div className="flex justify-end gap-2 pt-2">
      <DialogClose asChild>
        <Button variant="outline">{t('actions.cancel')}</Button>
      </DialogClose>
      <Button type="submit" disabled={pending}>
        {label}
      </Button>
    </div>
  );
}

function RenameForm({ version, onDone }: { version: RuleSetVersion; onDone: () => void }) {
  const { t } = useTranslation('rules');
  const rename = useChangeVersion(version);
  const [name, setName] = useState(version.name);
  const nameError = fieldErrorMessage(rename.error, 'name');
  const submit = (event: FormEvent) => {
    event.preventDefault();
    if (!rename.isPending) rename.mutate({ kind: 'rename', name }, { onSuccess: onDone });
  };
  return (
    <form noValidate onSubmit={submit} className="space-y-4">
      {rename.error && !nameError ? <ErrorState error={rename.error} /> : null}
      <Field label={t('sets.name')} error={nameError}>
        {(c) => <Input {...c} required maxLength={200} value={name} onChange={(e) => setName(e.target.value)} />}
      </Field>
      <FormActions pending={rename.isPending} label={t('common:actions.save')} />
    </form>
  );
}

function PublishForm({ version, onDone }: { version: RuleSetVersion; onDone: () => void }) {
  const { t } = useTranslation('rules');
  const publish = useChangeVersion(version);
  const [reason, setReason] = useState('');
  const reasonError = fieldErrorMessage(publish.error, 'reason');
  const submit = (event: FormEvent) => {
    event.preventDefault();
    if (publish.isPending) return;
    publish.mutate(
      { kind: 'publish', reason },
      {
        onSuccess: () => {
          toast({ variant: 'success', title: t('publish.done', { version: version.version }) });
          onDone();
        },
      },
    );
  };
  return (
    <form noValidate onSubmit={submit} className="space-y-4">
      {publish.error && !reasonError ? <ErrorState error={publish.error} /> : null}
      <Field label={t('publish.reason')} help={t('publish.reasonHelp')} error={reasonError}>
        {(c) => <Input {...c} required maxLength={500} autoComplete="off" value={reason} onChange={(e) => setReason(e.target.value)} />}
      </Field>
      <FormActions pending={publish.isPending} label={t('version.publish')} />
    </form>
  );
}

function History({ code, currentId }: { code: string; currentId: string }) {
  const { t } = useTranslation('rules');
  const format = useFormat();
  const history = useHistory(code);
  return (
    <Card aria-labelledby="history">
      <h2 id="history" className="mb-3 font-semibold">
        {t('history.title')}
      </h2>
      {history.isError && !history.data ? (
        <ErrorState error={history.error} onRetry={() => void history.refetch()} />
      ) : history.data ? (
        <ol className="space-y-3 text-sm">
          {history.data.map((item) => (
            <li key={item.id}>
              <p className="flex flex-wrap items-center gap-2">
                {item.id === currentId ? (
                  <span aria-current="true" className="font-medium">
                    {t('version.number', { version: item.version })}
                  </span>
                ) : (
                  <Link to="/admin/rules/$versionId" params={{ versionId: item.id }} className="font-medium text-primary hover:underline">
                    {t('version.number', { version: item.version })}
                  </Link>
                )}
                <Badge>{t(`status.${item.status}`)}</Badge>
              </p>
              {item.publishedAt ? (
                <p className="text-xs text-muted-foreground">
                  {t('version.publishedBy', {
                    name: item.publishedBy ?? t('version.unknownUser'),
                    date: format.dateTime(item.publishedAt),
                    reason: item.publishReason,
                  })}
                </p>
              ) : null}
            </li>
          ))}
        </ol>
      ) : (
        <Spinner label={t('common:table.loading')} />
      )}
    </Card>
  );
}
