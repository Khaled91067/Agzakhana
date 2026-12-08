import { CommonModule } from '@angular/common';
import { Component, computed, input, signal } from '@angular/core';
import { environment } from '../../../environments/environment';

@Component({
  selector: 'app-drug-thumbnail',
  standalone: true,
  imports: [CommonModule],
  template: `
    <div
      class="flex shrink-0 items-center justify-center overflow-hidden border border-slate-200/90 bg-slate-50/70 dark:border-slate-700/80 dark:bg-slate-800/80"
      [ngClass]="containerClasses()"
    >
      @if (showImage()) {
        <img
          [src]="resolvedSrc()!"
          [alt]="alt()"
          loading="lazy"
          referrerpolicy="no-referrer"
          (error)="markFailed()"
          class="h-full w-full object-contain"
        />
      } @else {
        @switch (routeIconKind()) {
          @case ('oral') {
            <svg
              aria-hidden="true"
              class="text-[#0B1F3A] dark:text-blue-300"
              [ngClass]="iconClasses()"
              viewBox="0 0 24 24"
              fill="none"
              stroke="currentColor"
              stroke-width="1.8"
              stroke-linecap="round"
              stroke-linejoin="round"
            >
              <circle cx="12" cy="12" r="9" />
              <path d="M5.6 5.6 18.4 18.4" />
            </svg>
          }
          @case ('injection') {
            <svg
              aria-hidden="true"
              class="text-[#2563EB]"
              [ngClass]="iconClasses()"
              viewBox="0 0 24 24"
              fill="none"
              stroke="currentColor"
              stroke-width="1.8"
              stroke-linecap="round"
              stroke-linejoin="round"
            >
              <path d="m18 2 4 4" />
              <path d="m17 7 3-3" />
              <path d="M19 9 8.7 19.3c-1 1-2.5 1-3.4 0l-.6-.6c-1-1-1-2.5 0-3.4L15 5" />
              <path d="m9 11 4 4" />
              <path d="m5 19-3 3" />
              <path d="m14 4 6 6" />
            </svg>
          }
          @case ('topical') {
            <svg
              aria-hidden="true"
              class="text-[#16325B] dark:text-blue-300"
              [ngClass]="iconClasses()"
              viewBox="0 0 24 24"
              fill="none"
              stroke="currentColor"
              stroke-width="1.8"
              stroke-linecap="round"
              stroke-linejoin="round"
            >
              <path d="M9 3h6l1 13a4 4 0 0 1-8 0L9 3Z" />
              <path d="M7 3h10" />
              <path d="M10 20h4" />
              <path d="M11 10h2" />
            </svg>
          }
          @case ('ophthalmic') {
            <svg
              aria-hidden="true"
              class="text-[#2563EB]"
              [ngClass]="iconClasses()"
              viewBox="0 0 24 24"
              fill="none"
              stroke="currentColor"
              stroke-width="1.8"
              stroke-linecap="round"
              stroke-linejoin="round"
            >
              <path d="M12 2.7 6.3 9.9a7 7 0 1 0 11.4 0L12 2.7Z" />
              <path d="M10 14a2 2 0 0 0 2 2" />
            </svg>
          }
          @default {
            <svg
              aria-hidden="true"
              class="text-[#0B1F3A] dark:text-blue-300"
              [ngClass]="iconClasses()"
              viewBox="0 0 24 24"
              fill="none"
              stroke="currentColor"
              stroke-width="1.8"
              stroke-linecap="round"
              stroke-linejoin="round"
            >
              <path d="m10.5 20.5 10-10a4.95 4.95 0 1 0-7-7l-10 10a4.95 4.95 0 1 0 7 7Z" />
              <path d="m8.5 8.5 7 7" />
            </svg>
          }
        }
      }
    </div>
  `
})
export class DrugThumbnailComponent {
  readonly drugId = input<number | null | undefined>(null);
  readonly imageUrl = input<string | null | undefined>(null);
  readonly route = input<string | null | undefined>(null);
  readonly alt = input<string>('Medication');
  readonly size = input<'sm' | 'md' | 'lg'>('md');

  private readonly failedUrl = signal<string | null>(null);

  readonly resolvedSrc = computed<string | null>(() => {
    const url = this.imageUrl()?.trim();
    if (!url) {
      return null;
    }

    const id = this.drugId();
    if (id !== null && id !== undefined && id > 0) {
      return `${environment.apiBaseUrl}/api/drugs/${id}/image`;
    }

    return url;
  });

  readonly showImage = computed(() => {
    const src = this.resolvedSrc();
    return !!src && this.failedUrl() !== src;
  });

  readonly containerClasses = computed(() => {
    switch (this.size()) {
      case 'lg':
        return 'h-28 w-28 sm:h-32 sm:w-32 p-2.5 rounded-xl';
      case 'sm':
        return 'h-11 w-11 p-1.5 rounded-lg';
      case 'md':
      default:
        return 'h-20 w-20 sm:h-24 sm:w-24 p-2 rounded-xl';
    }
  });

  readonly iconClasses = computed(() => {
    switch (this.size()) {
      case 'lg':
        return 'h-12 w-12';
      case 'sm':
        return 'h-5 w-5';
      case 'md':
      default:
        return 'h-8 w-8';
    }
  });

  readonly routeIconKind = computed<'oral' | 'injection' | 'topical' | 'ophthalmic' | 'default'>(() => {
    const normalized = (this.route() ?? '').toUpperCase();
    if (
      normalized.includes('INJ') ||
      normalized.includes('PARENTER') ||
      normalized.includes('IV') ||
      normalized.includes('IM') ||
      normalized.includes('VIAL') ||
      normalized.includes('AMP')
    ) {
      return 'injection';
    }
    if (
      normalized.includes('TOPICAL') ||
      normalized.includes('DERM') ||
      normalized.includes('CREAM') ||
      normalized.includes('OINT') ||
      normalized.includes('GEL') ||
      normalized.includes('SKIN')
    ) {
      return 'topical';
    }
    if (
      normalized.includes('OPHTH') ||
      normalized.includes('EYE') ||
      normalized.includes('OTIC') ||
      normalized.includes('EAR') ||
      normalized.includes('NASAL') ||
      normalized.includes('DROP')
    ) {
      return 'ophthalmic';
    }
    if (normalized.includes('ORAL')) {
      return 'oral';
    }
    return 'default';
  });

  markFailed(): void {
    this.failedUrl.set(this.resolvedSrc());
  }
}
