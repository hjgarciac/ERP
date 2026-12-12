/** Inicio del día elegido en un `<input type="date">`, en la zona del operador; vacío = null. */
export function startOfDay(date: string): string | null {
  return date ? new Date(`${date}T00:00:00`).toISOString() : null;
}

/** Fin del día elegido, incluido: la Api espera el primer instante en que ya no rige. */
export function endOfDay(date: string): string | null {
  if (!date) return null;
  const next = new Date(`${date}T00:00:00`);
  next.setDate(next.getDate() + 1);
  return next.toISOString();
}
