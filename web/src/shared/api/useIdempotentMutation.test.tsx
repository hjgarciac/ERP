import { onlineManager, QueryClientProvider } from '@tanstack/react-query';
import { act, renderHook, waitFor } from '@testing-library/react';
import type { ReactNode } from 'react';
import { vi } from 'vitest';
import { ApiError } from './problem';
import { useIdempotentMutation } from './useIdempotentMutation';
import { createTestQueryClient } from '@/test/render';

function setup(mutationFn: (vars: { sku: string }, key: string) => Promise<string>) {
  const queryClient = createTestQueryClient();
  const wrapper = ({ children }: { children: ReactNode }) => <QueryClientProvider client={queryClient}>{children}</QueryClientProvider>;
  return renderHook(() => useIdempotentMutation({ mutationFn, retryDelay: 0 }), { wrapper });
}

afterEach(() => onlineManager.setOnline(true));

describe('useIdempotentMutation', () => {
  it('reintenta errores transitorios con la MISMA Idempotency-Key', async () => {
    const keys: string[] = [];
    const mutationFn = vi.fn((_vars: { sku: string }, key: string) => {
      keys.push(key);
      return keys.length < 3 ? Promise.reject(ApiError.network()) : Promise.resolve('ok');
    });
    const { result } = setup(mutationFn);
    act(() => result.current.mutate({ sku: 'A' }));
    await waitFor(() => expect(result.current.isSuccess).toBe(true));
    expect(keys).toHaveLength(3);
    expect(new Set(keys).size).toBe(1);
    expect(keys[0]).toMatch(/^[0-9a-f-]{36}$/);
  });

  it('cada envío nuevo usa una clave distinta', async () => {
    const keys: string[] = [];
    const { result } = setup((_vars, key) => {
      keys.push(key);
      return Promise.resolve('ok');
    });
    await act(() => result.current.mutateAsync({ sku: 'A' }));
    await act(() => result.current.mutateAsync({ sku: 'A' }));
    expect(keys[0]).not.toBe(keys[1]);
  });

  it('no reintenta errores de negocio (4xx): repetirlos no cambiaría el resultado', async () => {
    const mutationFn = vi.fn(() => Promise.reject(new ApiError(409, { code: 'http.conflict' })));
    const { result } = setup(mutationFn);
    act(() => result.current.mutate({ sku: 'A' }));
    await waitFor(() => expect(result.current.isError).toBe(true));
    expect(mutationFn).toHaveBeenCalledTimes(1);
  });

  it('si se cae la red a mitad del envío, queda en pausa y al reconectar reintenta con la misma clave', async () => {
    const keys: string[] = [];
    const { result } = setup((_vars, key) => {
      keys.push(key);
      if (keys.length === 1) {
        onlineManager.setOnline(false);
        return Promise.reject(ApiError.network());
      }
      return Promise.resolve('ok');
    });
    act(() => result.current.mutate({ sku: 'A' }));
    await waitFor(() => expect(result.current.isPaused).toBe(true));
    expect(keys).toHaveLength(1);
    act(() => onlineManager.setOnline(true));
    await waitFor(() => expect(result.current.isSuccess).toBe(true));
    expect(keys).toEqual([keys[0], keys[0]]);
  });
});
