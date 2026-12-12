import { onlineManager } from '@tanstack/react-query';
import { act, screen } from '@testing-library/react';
import { OfflineBanner } from './OfflineBanner';
import { renderWithProviders } from '@/test/render';

afterEach(() => onlineManager.setOnline(true));

describe('OfflineBanner', () => {
  it('aparece sin conexión y desaparece al reconectar', () => {
    renderWithProviders(<OfflineBanner />);
    expect(screen.queryByText('Sin conexión.')).not.toBeInTheDocument();

    act(() => onlineManager.setOnline(false));
    expect(screen.getByRole('status')).toHaveTextContent('Sin conexión.');
    expect(screen.getByRole('button', { name: 'Reintentar' })).toBeInTheDocument();

    act(() => onlineManager.setOnline(true));
    expect(screen.queryByText('Sin conexión.')).not.toBeInTheDocument();
  });
});
