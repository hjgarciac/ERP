import { Link } from '@tanstack/react-router';
import { TriangleAlert } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { permissions, useTransmissionOf, type FiscalDocument } from './api';
import { usePermissions } from '@/shared/auth/me';
import { Badge, Card } from '@/shared/ui/misc';

const isProblem = (status: string) => status === 'rejected' || status === 'failed' || status === 'blocked';

export function FiscalStatusBadge({ status, inContingency }: { status: string; inContingency: boolean }) {
  const { t } = useTranslation('fiscal');
  // La contingencia importa mientras no haya resultado; después, manda el resultado.
  const shown = inContingency && !['accepted', 'rejected', 'cancelled'].includes(status) ? 'contingency' : status;
  return (
    <Badge className={isProblem(shown) || shown === 'contingency' ? 'border-destructive text-destructive' : ''}>
      {t(`status.${shown}`, { defaultValue: shown })}
    </Badge>
  );
}

/** Va en todo lo que pasó por el simulador, para que nadie lo tome por un documento con validez. */
export function SimulatedMark() {
  const { t } = useTranslation('fiscal');
  return (
    <strong className="inline-flex items-center gap-1 rounded border border-destructive px-2 py-0.5 text-xs font-semibold text-destructive">
      <TriangleAlert className="size-3.5" aria-hidden />
      {t('simulated')}
    </strong>
  );
}

/** Por qué no avanza o por qué lo rechazaron, con las palabras del proveedor si las hay. */
export function FiscalReason({ document }: { document: Pick<FiscalDocument, 'messages' | 'errorCode' | 'errorText'> }) {
  const { t } = useTranslation('fiscal');
  const { messages, errorCode, errorText } = document;
  if (messages.length === 0 && !errorCode) return null;
  return (
    <div className="space-y-1 text-sm">
      {errorCode ? <p>{errorText ?? t(`errors:${errorCode}`, { defaultValue: t('unknownError', { code: errorCode }) })}</p> : null}
      {messages.length > 0 ? (
        <ul className="list-disc space-y-1 pl-5">
          {messages.map((message) => (
            <li key={message}>{message}</li>
          ))}
        </ul>
      ) : null}
    </div>
  );
}

/** Estado fiscal dentro del detalle de un documento emitido. No muestra nada si no se transmite o el usuario no puede verlo. */
export function DocumentTransmission({ documentId }: { documentId: string }) {
  const { t } = useTranslation('fiscal');
  const canRead = usePermissions()(permissions.documentRead);
  const { data } = useTransmissionOf(documentId, canRead);
  if (!canRead || !data) return null;
  return (
    <Card className="space-y-2 p-3" aria-label={t('transmission')}>
      <div className="flex flex-wrap items-center gap-2 text-sm">
        <span className="font-medium">{t('transmission')}</span>
        <FiscalStatusBadge status={data.status} inContingency={data.inContingency} />
        {data.simulated ? <SimulatedMark /> : null}
        <Link
          to="/fiscal/documents"
          search={data.number ? { number: data.number } : {}}
          className="ml-auto text-primary underline-offset-4 hover:underline"
        >
          {t('seeInInbox')}
        </Link>
      </div>
      <FiscalReason document={data} />
    </Card>
  );
}
