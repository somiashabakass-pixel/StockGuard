import { Component } from '@angular/core';
import { MatCardModule } from '@angular/material/card';

@Component({
  selector: 'sg-overview',
  imports: [MatCardModule],
  templateUrl: './overview.html',
  styleUrl: './overview.scss',
})
export class Overview {
  protected readonly metrics = [
    {
      label: 'Potential loss',
      description: 'Awaiting inventory analysis',
      tone: 'warning',
    },
    {
      label: 'Confirmed loss',
      description: 'Awaiting verified evidence',
      tone: 'danger',
    },
    {
      label: 'Money recovered',
      description: 'Awaiting confirmed recovery',
      tone: 'success',
    },
    {
      label: 'Inventory accuracy',
      description: 'Awaiting audit results',
      tone: 'neutral',
    },
  ] as const;
}
