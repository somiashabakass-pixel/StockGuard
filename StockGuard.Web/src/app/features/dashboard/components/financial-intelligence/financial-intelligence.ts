import { formatMoney } from '../../format-money';

import {
  Component,
  computed,
  inject,
} from '@angular/core';

import { DecimalPipe } from '@angular/common';
import { MatCardModule } from '@angular/material/card';

import {
  AnalyticsStateService,
} from '../../../../core/analytics/analytics-state.service';

@Component({
  selector: 'sg-financial-intelligence',
  imports: [
    DecimalPipe,
    MatCardModule,
  ],
  templateUrl: './financial-intelligence.html',
  styleUrl: './financial-intelligence.scss',
})
export class FinancialIntelligence {
  protected readonly analytics =
    inject(AnalyticsStateService);

  protected readonly financial = computed(
    () => this.analytics.summary()?.financial ?? null,
  );

  protected readonly financialCharts = computed(() =>
    (this.financial()?.currencies ?? []).map(currency => {
      const amounts = [
        {
          label: 'Estimated exposure',
          amount: currency.estimatedExposureAmount,
          tone: 'exposure',
          coverage: `${currency.valuedExposureCount} valued exposures`
        },
        {
          label: 'Potential loss',
          amount: currency.potentialLossAmount,
          tone: 'potential',
          coverage: `${currency.casesWithPotentialLoss} of ${currency.financialCaseCount} cases`
        },
        {
          label: 'Confirmed loss',
          amount: currency.confirmedLossAmount,
          tone: 'confirmed',
          coverage: `${currency.casesWithConfirmedLoss} of ${currency.financialCaseCount} cases`
        },
        {
          label: 'Recoverable amount',
          amount: currency.recoverableAmount,
          tone: 'recoverable',
          coverage: `${currency.casesWithRecoverableAmount} of ${currency.financialCaseCount} cases`
        },
        {
          label: 'Verified recovery',
          amount: currency.recoveredAmount,
          tone: 'recovered',
          coverage: `${currency.verifiedRecoveryTransactionCount} verified transactions`
        }
      ];

      const maximum = Math.max(
        0,
        ...amounts.map(item => item.amount ?? 0)
      );

      return {
        ...currency,
        amounts: amounts.map(item => ({
          ...item,
          percentage:
            item.amount !== null && maximum > 0
              ? item.amount / maximum * 100
              : 0
        }))
      };
    })
  );

  protected readonly formatMoney = formatMoney;
}
