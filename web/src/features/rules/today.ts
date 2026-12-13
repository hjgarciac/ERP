/** Hoy en esa zona horaria, como lo espera un `<input type="date">`. */
export const todayIn = (timeZone: string) => new Intl.DateTimeFormat('sv-SE', { timeZone }).format(new Date());
