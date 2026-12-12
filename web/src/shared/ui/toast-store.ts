import { createStore } from '@/shared/lib/createStore';

export type ToastVariant = 'default' | 'success' | 'error';

export interface ToastItem {
  id: string;
  variant: ToastVariant;
  /** Texto ya traducido. */
  title: string;
  description?: string;
}

export const toastStore = createStore<ToastItem[]>([]);

export function toast(item: Omit<ToastItem, 'id'> & { id?: string }): string {
  const id = item.id ?? crypto.randomUUID();
  // Mismo id = misma notificación (p. ej. el mismo error repetido): se reemplaza en vez de apilarse.
  toastStore.set((list) => [...list.filter((t) => t.id !== id), { ...item, id }].slice(-5));
  return id;
}

export function dismissToast(id: string): void {
  toastStore.set((list) => list.filter((t) => t.id !== id));
}
