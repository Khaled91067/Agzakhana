import { CommonModule } from '@angular/common';
import { Component, computed, input, signal } from '@angular/core';
import { environment } from '../../../../environments/environment';

@Component({
  selector: 'app-drug-thumbnail',
  standalone: true,
  imports: [CommonModule],
  templateUrl: './drug-thumbnail.component.html'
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
