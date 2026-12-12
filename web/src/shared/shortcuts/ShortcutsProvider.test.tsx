import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { vi } from 'vitest';
import type { ShortcutId } from './catalog';
import { useShortcut } from './context';
import { ShortcutsProvider } from './ShortcutsProvider';

function Bind({ id, onFire }: { id: ShortcutId; onFire: () => void }) {
  useShortcut(id, onFire);
  return null;
}

function setup(id: ShortcutId) {
  const onFire = vi.fn();
  render(
    <ShortcutsProvider>
      <Bind id={id} onFire={onFire} />
      <label>
        campo
        <input />
      </label>
    </ShortcutsProvider>,
  );
  return onFire;
}

describe('ShortcutsProvider', () => {
  it('dispara secuencias ("g h")', async () => {
    const onFire = setup('nav.home');
    await userEvent.keyboard('g');
    expect(onFire).not.toHaveBeenCalled();
    await userEvent.keyboard('h');
    expect(onFire).toHaveBeenCalledTimes(1);
  });

  it('no dispara atajos de una tecla mientras se escribe en un campo', async () => {
    const onFire = setup('help.open');
    await userEvent.click(screen.getByLabelText('campo'));
    await userEvent.keyboard('?');
    expect(onFire).not.toHaveBeenCalled();
    expect(screen.getByLabelText('campo')).toHaveValue('?');
  });

  it('Ctrl+K funciona también desde un campo', async () => {
    const onFire = setup('palette.open');
    await userEvent.click(screen.getByLabelText('campo'));
    await userEvent.keyboard('{Control>}k{/Control}');
    expect(onFire).toHaveBeenCalledTimes(1);
  });
});
