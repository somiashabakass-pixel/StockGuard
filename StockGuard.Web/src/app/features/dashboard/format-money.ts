export function formatMoney(
  amount: number | null,
  currency: string,
): string {
  if (amount === null || !Number.isFinite(amount)) {
    return 'Unavailable';
  }

  return new Intl.NumberFormat(undefined, {
    style: 'currency',
    currency,
    currencyDisplay: 'code',
  }).format(amount);
}
