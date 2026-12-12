import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, type RenderResult } from '@testing-library/react';
import type { ReactElement, ReactNode } from 'react';
import { ShortcutsProvider } from '@/shared/shortcuts/ShortcutsProvider';

export function createTestQueryClient(): QueryClient {
  return new QueryClient({ defaultOptions: { queries: { retry: false }, mutations: { retry: false } } });
}

export function Providers({ children, queryClient }: { children: ReactNode; queryClient: QueryClient }) {
  return (
    <QueryClientProvider client={queryClient}>
      <ShortcutsProvider>{children}</ShortcutsProvider>
    </QueryClientProvider>
  );
}

export function renderWithProviders(ui: ReactElement, queryClient = createTestQueryClient()): RenderResult & { queryClient: QueryClient } {
  return { ...render(<Providers queryClient={queryClient}>{ui}</Providers>), queryClient };
}
