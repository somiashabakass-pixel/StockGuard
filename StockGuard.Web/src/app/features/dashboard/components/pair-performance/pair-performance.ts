import { Component, inject } from '@angular/core';

import { DecimalPipe, DatePipe } from '@angular/common';
import { MatCardModule } from '@angular/material/card';

import {
  AnalyticsStateService,
} from '../../../../core/analytics/analytics-state.service';

@Component({
  selector: 'sg-pair-performance',
  imports: [
    DecimalPipe,
    DatePipe,
    MatCardModule,
  ],
  templateUrl: './pair-performance.html',
  styleUrl: './pair-performance.scss',
})
export class PairPerformance {
  protected readonly analytics =
    inject(AnalyticsStateService);
}
