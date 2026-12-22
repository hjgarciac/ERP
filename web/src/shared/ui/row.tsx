import type { ReactNode } from 'react';

/** Dato con su nombre, dentro de un `<dl>` de dos columnas. */
export function Row({ label, children }: { label: string; children: ReactNode }) {
  return (
    <>
      <dt className="text-muted-foreground">{label}</dt>
      <dd>{children}</dd>
    </>
  );
}
