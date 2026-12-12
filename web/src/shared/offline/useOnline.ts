import { onlineManager, useMutationState } from '@tanstack/react-query';
import { useSyncExternalStore } from 'react';

/** Estado de conexión según TanStack Query (eventos online/offline del navegador). */
export function useOnline(): boolean {
  return useSyncExternalStore(
    (listener) => onlineManager.subscribe(listener),
    () => onlineManager.isOnline(),
    () => true,
  );
}

/** Mutaciones en pausa esperando conexión (se reenviarán con la misma Idempotency-Key). */
export function usePausedMutationCount(): number {
  return useMutationState({ filters: { status: 'pending', predicate: (m) => m.state.isPaused } }).length;
}
