/** Acceso a localStorage tolerante a navegadores que lo bloquean (modo privado, políticas). */
export const storage = {
  get(key: string): string | null {
    try {
      return window.localStorage.getItem(key);
    } catch {
      return null;
    }
  },
  set(key: string, value: string): void {
    try {
      window.localStorage.setItem(key, value);
    } catch {
      // Sin persistencia: la preferencia dura lo que la pestaña.
    }
  },
  remove(key: string): void {
    try {
      window.localStorage.removeItem(key);
    } catch {
      // ignorado
    }
  },
};
