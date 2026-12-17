export const productTabs = ['general', 'units', 'variants', 'components', 'prices'] as const;

export type ProductTab = (typeof productTabs)[number];

/** La pestaña va en la dirección: se conserva al recargar y se puede compartir. La primera no se escribe. */
export function toProductTab(value: unknown): { tab?: ProductTab } {
  const tab = productTabs.find((name) => name === value);
  return tab && tab !== productTabs[0] ? { tab } : {};
}
