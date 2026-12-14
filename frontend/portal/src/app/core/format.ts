import { Pipe, PipeTransform } from '@angular/core';

const LOCALE = 'sl-SI';

/** 857.9 or "857.90" -> "857,90 €" */
export const money = (v: string | number): string =>
  Number(v).toLocaleString(LOCALE, { minimumFractionDigits: 2, maximumFractionDigits: 2 }) + ' €';

export const date = (v: string): string =>
  new Date(v).toLocaleDateString(LOCALE, { day: 'numeric', month: 'numeric', year: 'numeric' });

export const dateLong = (v: string): string =>
  new Date(v).toLocaleDateString(LOCALE, { weekday: 'long', day: 'numeric', month: 'long' });

export const dateTime = (v: string): string =>
  new Date(v).toLocaleString(LOCALE, {
    day: 'numeric',
    month: 'numeric',
    year: 'numeric',
    hour: '2-digit',
    minute: '2-digit',
  });

export const size = (bytes: number): string =>
  bytes > 1024 * 1024
    ? (bytes / 1048576).toFixed(1) + ' MB'
    : Math.max(1, Math.round(bytes / 1024)) + ' KB';

export const daysLeft = (iso: string, now = new Date()): number =>
  Math.max(0, Math.ceil((new Date(iso).getTime() - now.getTime()) / 86400000));

export const daysText = (iso: string, now = new Date()): string => {
  const n = daysLeft(iso, now);
  if (n === 0) return 'še danes';
  if (n === 1) return 'še 1 dan';
  if (n === 2) return 'še 2 dneva';
  if (n === 3 || n === 4) return `še ${n} dnevi`;
  return `še ${n} dni`;
};

@Pipe({ name: 'money' })
export class MoneyPipe implements PipeTransform {
  transform = money;
}

@Pipe({ name: 'date' })
export class DatePipe implements PipeTransform {
  transform(v: string, style: 'short' | 'long' | 'time' = 'short'): string {
    return style === 'long' ? dateLong(v) : style === 'time' ? dateTime(v) : date(v);
  }
}

@Pipe({ name: 'size' })
export class SizePipe implements PipeTransform {
  transform = size;
}

@Pipe({ name: 'daysLeft' })
export class DaysLeftPipe implements PipeTransform {
  transform(v: string): string {
    return daysText(v);
  }
}

export const FORMAT_PIPES = [MoneyPipe, DatePipe, SizePipe, DaysLeftPipe] as const;
