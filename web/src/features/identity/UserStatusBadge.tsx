import { useTranslation } from 'react-i18next';
import type { User } from './api';
import { Badge } from '@/shared/ui/misc';

const classes: Record<string, string> = {
  active: 'border-success/50 text-success',
  blocked: 'border-destructive/60 text-destructive',
};

export function UserStatusBadge({ status }: Pick<User, 'status'>) {
  const { t } = useTranslation('identity');
  return <Badge className={classes[status] ?? 'text-muted-foreground'}>{t(`users.status.${status}`)}</Badge>;
}
