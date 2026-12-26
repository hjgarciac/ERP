import { FileSpreadsheet } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { Button } from '../button';
import { toast } from '../toast-store';
import { api, idempotencyHeaders, unwrap } from '@/shared/api/client';
import { useIdempotentMutation } from '@/shared/api/useIdempotentMutation';

/** Pide la exportación al servidor; el worker la genera aunque se cierre la pantalla. */
export function ServerExportButtons({ list, parameters }: { list: string; parameters: () => Record<string, string> }) {
  const { t } = useTranslation();
  const request = useIdempotentMutation({
    mutationFn: (body: { list: string; format: 'xlsx' | 'csv'; parameters: Record<string, string> }, key: string) =>
      unwrap(api.POST('/api/v1/exports', { headers: idempotencyHeaders(key), body })),
    onSuccess: () => toast({ variant: 'success', title: t('table.exportQueued'), description: t('table.exportQueuedHelp') }),
  });
  return (
    <div className="ml-auto flex gap-2">
      {(['xlsx', 'csv'] as const).map((format) => (
        <Button key={format} variant="outline" disabled={request.isPending} onClick={() => request.mutate({ list, format, parameters: parameters() })}>
          <FileSpreadsheet aria-hidden />
          {t(format === 'xlsx' ? 'table.exportAllXlsx' : 'table.exportAllCsv')}
        </Button>
      ))}
    </div>
  );
}
