import { env } from '@/shared/config/env';
import { createStore, useStore } from '@/shared/lib/createStore';
import { storage } from '@/shared/lib/storage';

const KEY = 'erp.regional';

/**
 * Preferencias regionales de formato. La zona horaria es la del perfil del usuario (ver shared/auth/profile.ts); se
 * recuerda aquí para la carga siguiente. Las fechas contables no la usan: siguen la zona de la sucursal.
 */
export interface RegionalSettings {
  timeZone: string;
}

export function isValidTimeZone(timeZone: string): boolean {
  try {
    new Intl.DateTimeFormat('en', { timeZone });
    return true;
  } catch {
    return false;
  }
}

function load(): RegionalSettings {
  try {
    const parsed = JSON.parse(storage.get(KEY) ?? '{}') as Partial<RegionalSettings>;
    if (typeof parsed.timeZone === 'string' && isValidTimeZone(parsed.timeZone)) return { timeZone: parsed.timeZone };
  } catch {
    // valor corrupto: se ignora
  }
  return { timeZone: env.defaultTimeZone };
}

export const regionalStore = createStore<RegionalSettings>(load());

export function setRegionalSettings(next: RegionalSettings): void {
  if (!isValidTimeZone(next.timeZone)) return;
  regionalStore.set(next);
  storage.set(KEY, JSON.stringify(next));
}

export function useRegionalSettings(): RegionalSettings {
  return useStore(regionalStore);
}
