import { CommonModule } from '@angular/common';
import { Component, computed, inject, input, output } from '@angular/core';
import { I18nService } from '../../../core/services/i18n.service';

type PageToken = number | 'ellipsis';

@Component({
  selector: 'app-pagination',
  standalone: true,
  imports: [CommonModule],
  templateUrl: './pagination.component.html'
})
export class PaginationComponent {
  readonly i18n = inject(I18nService);

  readonly page = input.required<number>();
  readonly pageSize = input.required<number>();
  readonly totalCount = input.required<number>();
  readonly totalPages = input.required<number>();
  readonly loading = input<boolean>(false);

  readonly pageChange = output<number>();

  readonly rangeStart = computed(() => {
    const total = this.totalCount();
    if (total <= 0) {
      return 0;
    }
    return Math.min((this.page() - 1) * this.pageSize() + 1, total);
  });

  readonly rangeEnd = computed(() => {
    const total = this.totalCount();
    if (total <= 0) {
      return 0;
    }
    return Math.min(this.page() * this.pageSize(), total);
  });

  readonly pageTokens = computed<PageToken[]>(() => {
    const total = this.totalPages();
    const current = this.page();

    if (total <= 7) {
      return Array.from({ length: total }, (_, i) => i + 1);
    }

    const tokens: PageToken[] = [1];
    const windowStart = Math.max(2, current - 1);
    const windowEnd = Math.min(total - 1, current + 1);

    if (windowStart > 2) {
      tokens.push('ellipsis');
    }

    for (let p = windowStart; p <= windowEnd; p++) {
      tokens.push(p);
    }

    if (windowEnd < total - 1) {
      tokens.push('ellipsis');
    }

    tokens.push(total);
    return tokens;
  });

  goToPage(target: number): void {
    if (this.loading() || target < 1 || target > this.totalPages() || target === this.page()) {
      return;
    }
    this.pageChange.emit(target);
  }
}
