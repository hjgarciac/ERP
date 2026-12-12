import { Toast } from 'radix-ui';
import { CircleAlert, CircleCheck, X } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { dismissToast, toastStore } from './toast-store';
import { cn } from '@/shared/lib/cn';
import { useStore } from '@/shared/lib/createStore';

/** Notificaciones accesibles (región en vivo de Radix; F8 lleva el foco a ellas). */
export function Toaster() {
  const { t } = useTranslation();
  const toasts = useStore(toastStore);
  return (
    <Toast.Provider swipeDirection="right" duration={6000} label={t('toast.region')}>
      {toasts.map((item) => (
        <Toast.Root
          key={item.id}
          type={item.variant === 'error' ? 'foreground' : 'background'}
          onOpenChange={(open) => !open && dismissToast(item.id)}
          className={cn(
            'grid grid-cols-[auto_1fr_auto] items-start gap-3 rounded-lg border bg-card p-4 shadow-lg',
            item.variant === 'error' ? 'border-destructive' : 'border-border',
          )}
        >
          {item.variant === 'error' ? (
            <CircleAlert className="mt-0.5 size-5 text-destructive" aria-hidden />
          ) : (
            <CircleCheck className="mt-0.5 size-5 text-success" aria-hidden />
          )}
          <div>
            <Toast.Title className="text-sm font-medium">{item.title}</Toast.Title>
            {item.description ? (
              <Toast.Description className="mt-1 text-xs text-muted-foreground">{item.description}</Toast.Description>
            ) : null}
          </div>
          <Toast.Close className="rounded p-1 text-muted-foreground hover:bg-accent" aria-label={t('actions.close')}>
            <X className="size-4" aria-hidden />
          </Toast.Close>
        </Toast.Root>
      ))}
      <Toast.Viewport className="fixed right-0 bottom-0 z-[100] flex w-full max-w-sm flex-col gap-2 p-4 outline-none" />
    </Toast.Provider>
  );
}
