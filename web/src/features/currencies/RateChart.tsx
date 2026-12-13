import { useLayoutEffect, useRef, useState, type KeyboardEvent, type PointerEvent } from 'react';
import { useTranslation } from 'react-i18next';
import type { ExchangeRate } from './api';
import { ticksBetween } from './ticks';
import { useCurrencyText } from './useCurrencyText';
import { useFormat } from '@/shared/i18n/useFormat';

const HEIGHT = 220;
const MARGIN = { top: 12, right: 16, bottom: 28, left: 76 };

const instant = (rate: ExchangeRate) => Date.parse(`${rate.valueDate}T${rate.valueTime}Z`);

/**
 * Evolución de una tasa. Escalonado: cada una rige hasta la siguiente. Los números solo sitúan los puntos; los valores que se
 * leen son los textos exactos de la Api. La tabla de la página tiene los mismos datos.
 */
export function RateChart({ rates, label }: { rates: ExchangeRate[]; label: string }) {
  const { t } = useTranslation('currencies');
  const text = useCurrencyText();
  const format = useFormat();
  const container = useRef<HTMLDivElement>(null);
  const [width, setWidth] = useState(640);
  const [active, setActive] = useState<number | null>(null);
  useLayoutEffect(() => {
    const element = container.current;
    if (!element || typeof ResizeObserver === 'undefined') return;
    const observer = new ResizeObserver(([entry]) => entry && setWidth(Math.max(entry.contentRect.width, 280)));
    observer.observe(element);
    return () => observer.disconnect();
  }, []);

  const points = [...rates].sort((a, b) => instant(a) - instant(b));
  const first = points[0];
  const last = points.at(-1);
  if (!first || !last) return null;

  const values = points.map((p) => Number(p.rate));
  const low = Math.min(...values);
  const high = Math.max(...values);
  const padding = (high - low || Math.abs(high) * 0.02) * 0.15;
  const [min, max] = [low - padding, high + padding];
  const [start, end] = [instant(first), instant(last)];
  const right = width - MARGIN.right;
  const bottom = HEIGHT - MARGIN.bottom;
  const x = (time: number) => (end === start ? (MARGIN.left + right) / 2 : MARGIN.left + ((time - start) / (end - start)) * (right - MARGIN.left));
  const y = (value: number) => bottom - ((value - min) / (max - min)) * (bottom - MARGIN.top);
  const spots = points.map((p, i) => ({ rate: p, x: x(instant(p)), y: y(values[i] ?? 0) }));
  const path = spots.map((s, i) => (i === 0 ? `M${s.x},${s.y}` : `H${s.x}V${s.y}`)).join('');
  const shown = active === null ? null : (spots[active] ?? null);

  const onPointerMove = (event: PointerEvent<SVGSVGElement>) => {
    const at = event.clientX - event.currentTarget.getBoundingClientRect().left;
    let nearest = 0;
    spots.forEach((s, i) => {
      if (Math.abs(s.x - at) < Math.abs((spots[nearest]?.x ?? 0) - at)) nearest = i;
    });
    setActive(nearest);
  };
  const onKeyDown = (event: KeyboardEvent) => {
    const step = { ArrowLeft: -1, ArrowRight: 1 }[event.key];
    if (!step) return;
    event.preventDefault();
    setActive(Math.min(Math.max((active ?? spots.length) + step, 0), spots.length - 1));
  };

  return (
    <div ref={container} className="relative">
      <svg
        width="100%"
        height={HEIGHT}
        role="img"
        tabIndex={0}
        aria-label={t('chart.summary', {
          label,
          count: points.length,
          from: format.date(first.valueDate),
          to: format.date(last.valueDate),
          last: text.rate(last.rate),
        })}
        onPointerMove={onPointerMove}
        onPointerLeave={() => setActive(null)}
        onBlur={() => setActive(null)}
        onKeyDown={onKeyDown}
      >
        {ticksBetween(min, max).map((tick) => (
          <g key={tick}>
            <line x1={MARGIN.left} x2={right} y1={y(tick)} y2={y(tick)} className="stroke-border" />
            <text x={MARGIN.left - 8} y={y(tick)} dy="0.32em" textAnchor="end" className="fill-muted-foreground text-xs">
              {format.number(tick, { maximumSignificantDigits: 7 })}
            </text>
          </g>
        ))}
        {start === end ? null : (
          <text x={MARGIN.left} y={HEIGHT - 8} className="fill-muted-foreground text-xs">
            {format.date(first.valueDate)}
          </text>
        )}
        <text x={start === end ? x(end) : right} y={HEIGHT - 8} textAnchor={start === end ? 'middle' : 'end'} className="fill-muted-foreground text-xs">
          {format.date(last.valueDate)}
        </text>
        <path d={path} fill="none" strokeWidth={2} strokeLinejoin="round" className="stroke-primary" />
        {shown ? <line x1={shown.x} x2={shown.x} y1={MARGIN.top} y2={bottom} className="stroke-muted-foreground" /> : null}
        {[shown ?? spots.at(-1)].map((s) => (s ? <circle key="spot" cx={s.x} cy={s.y} r={4} strokeWidth={2} className="fill-primary stroke-card" /> : null))}
      </svg>
      <div aria-live="polite">
        {shown ? (
          <div
            className="pointer-events-none absolute top-2 rounded-md border border-border bg-card px-3 py-2 text-sm shadow-md"
            style={shown.x > width / 2 ? { right: width - shown.x + 10 } : { left: shown.x + 10 }}
          >
            <p className="font-semibold">{text.rate(shown.rate.rate)}</p>
            <p className="text-xs text-muted-foreground">{text.moment(shown.rate.valueDate, shown.rate.valueTime)}</p>
          </div>
        ) : null}
      </div>
    </div>
  );
}
