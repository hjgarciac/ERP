import { useParams } from '@tanstack/react-router';
import { CountPage } from './CountsPage';

/** La hoja de conteo de la dirección. */
export function CountRoute() {
  const { countId } = useParams({ from: '/app/inventory/counts/$countId' });
  return <CountPage countId={countId} />;
}
