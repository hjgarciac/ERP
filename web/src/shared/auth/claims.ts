import type { User } from 'oidc-client-ts';

/** Datos de presentación del usuario a partir del id token (el tenant real lo resuelve la Api desde el access token). */
export interface UserDisplay {
  name: string;
  email: string | null;
  username: string | null;
  tenantId: string | null;
  initials: string;
}

export function userDisplay(user: User | null | undefined): UserDisplay {
  const p = user?.profile;
  const given = typeof p?.given_name === 'string' ? p.given_name : '';
  const family = typeof p?.family_name === 'string' ? p.family_name : '';
  const username = typeof p?.preferred_username === 'string' ? p.preferred_username : null;
  const full = typeof p?.name === 'string' && p.name ? p.name : `${given} ${family}`.trim();
  const name = full || username || '';
  const initials =
    name
      .split(/\s+/)
      .filter(Boolean)
      .slice(0, 2)
      .map((s) => s[0]?.toUpperCase() ?? '')
      .join('') || '?';
  const tenant = p?.['tenant_id'];
  return {
    name,
    email: typeof p?.email === 'string' ? p.email : null,
    username,
    tenantId: typeof tenant === 'string' ? tenant : null,
    initials,
  };
}
