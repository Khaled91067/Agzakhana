import { CommonModule } from '@angular/common';
import { Component, computed, inject, input, output } from '@angular/core';
import { I18nService } from '../../core/services/i18n.service';

type PageToken = number | 'ellipsis';

@Component({
  selector: 'app-pagination',
  standalone: true,
  imports: [CommonModule],
  template: `
    @if (totalPages() > 1) {
      <nav
        [attr.aria-label]="i18n.t('pagination.label')"
        class="mt-6 flex flex-col items-center justify-between gap-3 border-t border-slate-200/90 pt-4 dark:border-slate-800 sm:flex-row"
      >
        <!-- Compact Range Summary -->
        <p class="tabular-price text-xs font-medium text-slate-600 dark:text-slate-400">
          {{ i18n.t('pagination.showing', { start: rangeStart(), end: rangeEnd(), total: totalCount() }) }}
        </p>

        <!-- Page Controls -->
        <div class="flex flex-wrap items-center justify-center gap-1.5">
          <button
            type="button"
            (click)="goToPage(page() - 1)"
            [disabled]="loading() || page() <= 1"
            [attr.aria-label]="i18n.t('pagination.prevLabel')"
            class="inline-flex min-h-[40px] min-w-[40px] items-center justify-center gap-1 rounded-xl border border-slate-300/90 bg-white px-3 text-xs font-semibold text-[#0F172A] shadow-2xs transition hover:border-slate-400/70 hover:bg-slate-100 disabled:cursor-not-allowed disabled:opacity-45 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[#2563EB] dark:border-slate-700 dark:bg-slate-900 dark:text-slate-200 dark:shadow-none dark:hover:border-slate-500 dark:hover:bg-slate-800"
          >
            <span aria-hidden="true">{{ i18n.isRtl() ? '→' : '←' }}</span>
            {{ i18n.t('common.prev') }}
          </button>

          @for (token of pageTokens(); track $index) {
            @if (token === 'ellipsis') {
              <span class="inline-flex min-h-[40px] min-w-[32px] items-center justify-center text-xs font-semibold text-[#475569] dark:text-slate-400">
                …
              </span>
            } @else {
              <button
                type="button"
                (click)="goToPage(token)"
                [disabled]="loading() || token === page()"
                [attr.aria-current]="token === page() ? 'page' : null"
                class="tabular-price inline-flex min-h-[40px] min-w-[40px] items-center justify-center rounded-xl border px-3 text-xs font-bold transition focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[#2563EB]"
                [ngClass]="
                  token === page()
                    ? 'border-[#0B1F3A] bg-[#0B1F3A] text-white shadow-2xs dark:border-white dark:bg-white dark:text-[#0B1F3A]'
                    : 'border-slate-300/90 bg-white text-[#0F172A] shadow-2xs hover:border-slate-400/70 hover:bg-slate-100 disabled:opacity-50 dark:border-slate-700 dark:bg-slate-900 dark:text-slate-200 dark:shadow-none dark:hover:border-slate-500 dark:hover:bg-slate-800'
                "
              >
                {{ token }}
              </button>
            }
          }

          <button
            type="button"
            (click)="goToPage(page() + 1)"
            [disabled]="loading() || page() >= totalPages()"
            [attr.aria-label]="i18n.t('pagination.nextLabel')"
            class="inline-flex min-h-[40px] min-w-[40px] items-center justify-center gap-1 rounded-xl border border-slate-300/90 bg-white px-3 text-xs font-semibold text-[#0F172A] shadow-2xs transition hover:border-slate-400/70 hover:bg-slate-100 disabled:cursor-not-allowed disabled:opacity-45 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[#2563EB] dark:border-slate-700 dark:bg-slate-900 dark:text-slate-200 dark:shadow-none dark:hover:border-slate-500 dark:hover:bg-slate-800"
          >
            {{ i18n.t('common.next') }}
            <span aria-hidden="true">{{ i18n.isRtl() ? '←' : '→' }}</span>
          </button>
        </div>
      </nav>
    }
  `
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
