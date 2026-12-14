export const partyTabs = ['general', 'roles', 'contacts', 'addresses', 'tax'] as const;

export type PartyTab = (typeof partyTabs)[number];

/** La pestaña va en la dirección: se conserva al recargar y se puede compartir. La primera no se escribe. */
export function toPartyTab(value: unknown): { tab?: PartyTab } {
  const tab = partyTabs.find((name) => name === value);
  return tab && tab !== partyTabs[0] ? { tab } : {};
}
