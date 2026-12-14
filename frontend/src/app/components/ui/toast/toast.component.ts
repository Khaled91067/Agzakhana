import { CommonModule } from '@angular/common';
import { Component, inject } from '@angular/core';
import { I18nService } from '../../../core/services/i18n.service';
import { ToastService } from '../../../core/services/toast.service';

@Component({
  selector: 'app-toast-stack',
  standalone: true,
  imports: [CommonModule],
  template: `
    <div
      aria-live="polite"
      aria-atomic="false"
      class="pointer-events-none fixed inset-x-4 bottom-20 z-50 flex flex-col gap-2 sm:start-auto sm:end-4 sm:w-full sm:max-w-sm md:bottom-5"
    >
      @for (toast of toastService.toasts(); track toast.id) {
        <div
          class="animate-scale-in pointer-events-auto flex items-center justify-between gap-3 rounded-xl border px-4 py-3 text-sm font-medium shadow-lg backdrop-blur-md transition"
          [ngClass]="
            toast.variant === 'warning'
              ? 'border-amber-200 bg-amber-50/95 text-amber-900 dark:border-amber-700/60 dark:bg-amber-950/90 dark:text-amber-200'
              : toast.variant === 'info'
                ? 'border-[#E2E8F0] bg-white/95 text-[#0F172A] dark:border-slate-700 dark:bg-slate-900/95 dark:text-slate-100'
                : 'border-emerald-200 bg-emerald-50/95 text-emerald-900 dark:border-emerald-800/70 dark:bg-emerald-950/90 dark:text-emerald-200'
          "
        >
          <div class="flex items-center gap-2.5">
            <span
              class="h-2 w-2 shrink-0 rounded-full"
              [ngClass]="
                toast.variant === 'warning'
                  ? 'bg-amber-500'
                  : toast.variant === 'info'
                    ? 'bg-[#2563EB]'
                    : 'bg-emerald-500'
              "
            ></span>
            <span>{{ toast.text }}</span>
          </div>
          <button
            type="button"
            (click)="toastService.dismiss(toast.id)"
            [attr.aria-label]="i18n.t('toast.dismiss')"
            class="flex h-8 w-8 shrink-0 items-center justify-center rounded-md opacity-75 transition hover:opacity-100 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-current"
          >
            <svg aria-hidden="true" class="h-3.5 w-3.5" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.2">
              <path d="M18 6 6 18" />
              <path d="m6 6 12 12" />
            </svg>
          </button>
        </div>
      }
    </div>
  `
})
export class ToastComponent {
  readonly toastService = inject(ToastService);
  readonly i18n = inject(I18nService);
}
