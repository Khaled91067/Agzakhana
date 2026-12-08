import { CommonModule } from '@angular/common';
import { Component, computed, inject, input, output, signal } from '@angular/core';
import { DrugCategory } from '../../core/models/drug.models';
import { I18nService } from '../../core/services/i18n.service';

@Component({
  selector: 'app-category-nav',
  standalone: true,
  imports: [CommonModule],
  template: `
    @if (categories().length > 0) {
      <section [attr.aria-label]="i18n.t('categories.sectionLabel')" class="mt-12">
        <div class="mb-4 flex flex-wrap items-baseline justify-between gap-2">
          <div class="flex flex-wrap items-baseline gap-2">
            <h2 class="text-base font-bold tracking-tight text-[#0F172A] dark:text-slate-100 sm:text-lg">
              {{ i18n.t('categories.title') }}
            </h2>
          </div>
          <span class="text-xs font-medium text-slate-600 dark:text-slate-400">
            {{ i18n.t('categories.count', { count: categories().length }) }}
          </span>
        </div>

        <div class="grid grid-cols-2 gap-3.5 sm:grid-cols-4">
          @for (cat of visibleCategories(); track cat.slug) {
            <button
              type="button"
              (click)="categorySelected.emit(cat)"
              [attr.aria-pressed]="activeCategorySlug() === cat.slug"
              class="group flex min-h-[112px] flex-col justify-between rounded-xl border p-3.5 text-start transition focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[#2563EB]"
              [ngClass]="
                activeCategorySlug() === cat.slug
                  ? 'border-[#0B1F3A] bg-[#0B1F3A] text-white shadow-sm dark:border-white dark:bg-white dark:text-[#0B1F3A]'
                  : 'border-slate-200/90 bg-white text-[#0F172A] shadow-sm shadow-slate-900/[0.04] hover:border-slate-300 hover:shadow-md dark:border-slate-800 dark:bg-slate-900 dark:text-slate-100 dark:shadow-none dark:hover:border-slate-600'
              "
            >
              <div class="flex w-full items-start justify-between gap-2">
                <div
                  class="flex h-9 w-9 shrink-0 items-center justify-center rounded-lg transition"
                  [ngClass]="
                    activeCategorySlug() === cat.slug
                      ? 'bg-white/15 text-white dark:bg-[#0B1F3A]/10 dark:text-[#0B1F3A]'
                      : 'bg-slate-100 text-[#0B1F3A] group-hover:bg-blue-50 group-hover:text-[#2563EB] dark:bg-slate-800 dark:text-blue-300 dark:group-hover:bg-slate-700'
                  "
                >
                  @switch (cat.icon) {
                    @case ('pain') {
                      <svg aria-hidden="true" class="h-4 w-4" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2">
                        <path d="M14 4v10.54a4 4 0 1 1-4 0V4a2 2 0 0 1 4 0Z" />
                      </svg>
                    }
                    @case ('antibiotic') {
                      <svg aria-hidden="true" class="h-4 w-4" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2">
                        <path d="m10.5 20.5 10-10a4.95 4.95 0 1 0-7-7l-10 10a4.95 4.95 0 1 0 7 7Z" />
                        <path d="m8.5 8.5 7 7" />
                      </svg>
                    }
                    @case ('cold') {
                      <svg aria-hidden="true" class="h-4 w-4" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2">
                        <path d="M12 2v20M2 12h20M4.93 4.93l14.14 14.14M19.07 4.93 4.93 19.07" />
                      </svg>
                    }
                    @case ('heart') {
                      <svg aria-hidden="true" class="h-4 w-4" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2">
                        <path d="M19 14c1.49-1.46 3-3.21 3-5.5A5.5 5.5 0 0 0 16.5 3c-1.76 0-3 .5-4.5 2-1.5-1.5-2.74-2-4.5-2A5.5 5.5 0 0 0 2 8.5c0 2.3 1.5 4.05 3 5.5l7 7Z" />
                      </svg>
                    }
                    @case ('diabetes') {
                      <svg aria-hidden="true" class="h-4 w-4" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2">
                        <path d="M12 2.7 6.3 9.9a7 7 0 1 0 11.4 0L12 2.7Z" />
                        <path d="M12 11v6M9 14h6" />
                      </svg>
                    }
                    @case ('stomach') {
                      <svg aria-hidden="true" class="h-4 w-4" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2">
                        <path d="M12 22s8-4 8-10V5l-8-3-8 3v7c0 6 8 10 8 10Z" />
                      </svg>
                    }
                    @case ('vitamins') {
                      <svg aria-hidden="true" class="h-4 w-4" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2">
                        <circle cx="12" cy="12" r="4" />
                        <path d="M12 2v2M12 20v2M4.93 4.93l1.41 1.41M17.66 17.66l1.41 1.41M2 12h2M20 12h2M6.34 17.66l-1.41 1.41M19.07 4.93l-1.41 1.41" />
                      </svg>
                    }
                    @case ('skin') {
                      <svg aria-hidden="true" class="h-4 w-4" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2">
                        <path d="M12 2.7 6.3 9.9a7 7 0 1 0 11.4 0L12 2.7Z" />
                      </svg>
                    }
                    @case ('respiratory') {
                      <svg aria-hidden="true" class="h-4 w-4" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2">
                        <path d="M12 3v9M12 12c-3 0-6 2-6 6a3 3 0 0 0 6 0M12 12c3 0 6 2 6 6a3 3 0 0 1-6 0" />
                      </svg>
                    }
                    @case ('eye') {
                      <svg aria-hidden="true" class="h-4 w-4" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2">
                        <path d="M2 12s3.5-7 10-7 10 7 10 7-3.5 7-10 7-10-7-10-7Z" />
                        <circle cx="12" cy="12" r="3" />
                      </svg>
                    }
                    @case ('neurology') {
                      <svg aria-hidden="true" class="h-4 w-4" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2">
                        <path d="M12 4a4 4 0 0 0-4 4v8a4 4 0 0 0 4 4M12 4a4 4 0 0 1 4 4v8a4 4 0 0 1-4 4M8 9H6a2 2 0 0 0 0 4h2M16 9h2a2 2 0 0 1 0 4h-2" />
                      </svg>
                    }
                    @default {
                      <svg aria-hidden="true" class="h-4 w-4" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2">
                        <rect x="3" y="3" width="7" height="7" rx="1.5" />
                        <rect x="14" y="3" width="7" height="7" rx="1.5" />
                        <rect x="3" y="14" width="7" height="7" rx="1.5" />
                        <rect x="14" y="14" width="7" height="7" rx="1.5" />
                      </svg>
                    }
                  }
                </div>

                @if (cat.drugCount > 0) {
                  <span
                    class="tabular-price inline-flex items-center rounded-md px-2 py-0.5 text-xs font-bold"
                    [ngClass]="
                      activeCategorySlug() === cat.slug
                        ? 'bg-white/20 text-white dark:bg-[#0B1F3A]/15 dark:text-[#0B1F3A]'
                        : 'border border-slate-200/80 bg-slate-100 text-slate-600 dark:border-transparent dark:bg-slate-800 dark:text-slate-300'
                    "
                  >
                    {{ cat.drugCount | number }}
                  </span>
                }
              </div>

              @if (i18n.pickName(cat.nameEn, cat.nameAr); as catName) {
                <div class="mt-3 min-w-0">
                  <p class="line-clamp-2 text-xs font-bold leading-snug sm:text-[13px]">
                    {{ catName.primary }}
                  </p>
                </div>
              }
            </button>
          }
        </div>

        @if (categories().length > collapsedLimit) {
          <div class="mt-4 flex justify-center">
            <button
              type="button"
              (click)="toggleExpanded()"
              [attr.aria-expanded]="showAll()"
              class="inline-flex min-h-[38px] items-center gap-1.5 rounded-xl border border-slate-300/90 bg-white px-4 py-2 text-xs font-semibold text-[#0F172A] shadow-xs transition hover:border-slate-400/70 hover:bg-slate-100 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[#2563EB] dark:border-slate-700 dark:bg-slate-900 dark:text-slate-200 dark:hover:border-slate-500 dark:hover:bg-slate-800"
            >
              <span>
                {{ showAll() ? i18n.t('categories.showLess') : i18n.t('categories.showAll', { count: categories().length }) }}
              </span>
              <svg
                aria-hidden="true"
                class="h-3.5 w-3.5 transition-transform"
                [class.rotate-180]="showAll()"
                viewBox="0 0 24 24"
                fill="none"
                stroke="currentColor"
                stroke-width="2"
              >
                <path d="m6 9 6 6 6-6" />
              </svg>
            </button>
          </div>
        }
      </section>
    }
  `
})
export class CategoryNavComponent {
  readonly i18n = inject(I18nService);
  readonly collapsedLimit = 8;

  readonly categories = input.required<DrugCategory[]>();
  readonly activeCategorySlug = input<string | null>(null);
  readonly categorySelected = output<DrugCategory>();

  private readonly userExpanded = signal(false);

  readonly showAll = computed(() => {
    if (this.userExpanded()) {
      return true;
    }
    const active = this.activeCategorySlug();
    if (!active) {
      return false;
    }
    const idx = this.categories().findIndex((c) => c.slug === active);
    return idx >= this.collapsedLimit;
  });

  readonly visibleCategories = computed(() =>
    this.showAll() ? this.categories() : this.categories().slice(0, this.collapsedLimit)
  );

  toggleExpanded(): void {
    this.userExpanded.set(!this.showAll());
  }
}
