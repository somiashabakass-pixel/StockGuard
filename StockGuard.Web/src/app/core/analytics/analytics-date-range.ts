import { AnalyticsFilters } from './analytics.models';

export type AnalyticsDatePreset =
  | 'last7Days'
  | 'last30Days'
  | 'last90Days'
  | 'last12Months'
  | 'allTime'
  | 'custom';

export interface AnalyticsDateRange {
  readonly fromUtc?: string;
  readonly toUtcExclusive?: string;
}

function parseUtcDate(value: string): Date {
  if (!/^\d{4}-\d{2}-\d{2}$/.test(value)) {
    throw new RangeError('Enter a valid date.');
  }

  const date = new Date(`${value}T00:00:00.000Z`);

  if (
    !Number.isFinite(date.getTime()) ||
    date.toISOString().slice(0, 10) !== value
  ) {
    throw new RangeError('Enter a valid calendar date.');
  }

  return date;
}

export function resolveAnalyticsDateRange(
  preset: AnalyticsDatePreset,
  customStart?: string,
  customEnd?: string,
  now: Date = new Date(),
): AnalyticsDateRange {
  if (preset === 'allTime') {
    return {};
  }

  const today = new Date(now.getTime());

  today.setUTCHours(0, 0, 0, 0);

  const end = new Date(today.getTime());

  end.setUTCDate(end.getUTCDate() + 1);

  if (preset === 'custom') {
    if (!customStart || !customEnd) {
      throw new RangeError(
        'Select both a start date and an end date.',
      );
    }

    const start = parseUtcDate(customStart);
    const inclusiveEnd = parseUtcDate(customEnd);

    if (start > inclusiveEnd) {
      throw new RangeError(
        'The start date must not follow the end date.',
      );
    }

    if (inclusiveEnd > today) {
      throw new RangeError(
        'The end date must not be in the future.',
      );
    }

    inclusiveEnd.setUTCDate(
      inclusiveEnd.getUTCDate() + 1,
    );

    return {
      fromUtc: start.toISOString(),
      toUtcExclusive: inclusiveEnd.toISOString(),
    };
  }

  const start = new Date(end.getTime());

  switch (preset) {
    case 'last7Days':
      start.setUTCDate(start.getUTCDate() - 7);
      break;

    case 'last30Days':
      start.setUTCDate(start.getUTCDate() - 30);
      break;

    case 'last90Days':
      start.setUTCDate(start.getUTCDate() - 90);
      break;

    case 'last12Months': {
      const originalDay = start.getUTCDate();

      start.setUTCDate(1);
      start.setUTCMonth(start.getUTCMonth() - 12);

      const lastDay = new Date(start.getTime());

      lastDay.setUTCMonth(lastDay.getUTCMonth() + 1);
      lastDay.setUTCDate(0);

      start.setUTCDate(
        Math.min(originalDay, lastDay.getUTCDate()),
      );

      break;
    }

    default:
      throw new RangeError('Unsupported reporting period.');
  }

  return {
    fromUtc: start.toISOString(),
    toUtcExclusive: end.toISOString(),
  };
}

export function withAnalyticsDateRange(
  filters: AnalyticsFilters,
  range: AnalyticsDateRange,
): AnalyticsFilters {
  return {
    ...filters,
    fromUtc: range.fromUtc,
    toUtcExclusive: range.toUtcExclusive,
  };
}
