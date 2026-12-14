import { CommonModule } from '@angular/common';
import { Component, computed, inject, input, output } from '@angular/core';
import { DrugVariant } from '../../../core/models/drug.models';
import { I18nService } from '../../../core/services/i18n.service';
import {
  MAX_COLLAPSED_CHIPS,
  getVariantChipClasses,
  getVisibleVariants
} from '../../../core/utils/drug-variant.utils';

@Component({
  selector: 'app-dosage-chips',
  standalone: true,
  imports: [CommonModule],
  templateUrl: './dosage-chips.component.html'
})
export class DosageChipsComponent {
  readonly i18n = inject(I18nService);

  readonly variants = input.required<DrugVariant[]>();
  readonly activeId = input<number | null | undefined>(null);
  readonly expanded = input<boolean>(false);
  readonly maxCollapsed = input<number>(MAX_COLLAPSED_CHIPS);
  readonly ariaLabel = input<string>('');
  readonly size = input<'compact' | 'card' | 'detail'>('card');
  readonly stopPropagation = input<boolean>(false);

  readonly variantSelected = output<DrugVariant>();
  readonly toggleExpand = output<void>();

  readonly visibleVariants = computed(() =>
    getVisibleVariants(this.variants(), this.activeId(), this.expanded(), this.maxCollapsed())
  );

  readonly containerClass = computed(() => (this.size() === 'detail' ? 'gap-2' : 'gap-1.5'));

  readonly chipBaseClass = computed(() => {
    switch (this.size()) {
      case 'compact':
        return 'inline-flex items-center gap-1 rounded-md border px-2 py-0.5 text-[11px] font-semibold transition';
      case 'detail':
        return 'inline-flex min-h-[34px] items-center gap-1.5 rounded-lg border px-3 py-1.5 text-xs font-semibold transition focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[#2563EB]';
      case 'card':
      default:
        return 'inline-flex min-h-[34px] items-center gap-1.5 rounded-lg border px-2.5 py-1 text-xs font-semibold transition focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[#2563EB] sm:min-h-[30px] sm:text-[11px]';
    }
  });

  readonly labelClass = computed(() => {
    switch (this.size()) {
      case 'compact':
        return 'truncate max-w-[140px]';
      case 'detail':
        return '';
      case 'card':
      default:
        return 'truncate max-w-[155px]';
    }
  });

  readonly expandButtonClass = computed(() => {
    if (this.size() === 'compact') {
      return 'inline-flex items-center rounded-md px-1.5 py-0.5 text-[11px] font-semibold text-[#2563EB] transition hover:bg-blue-50 dark:text-blue-400 dark:hover:bg-blue-950/60';
    }
    return 'inline-flex min-h-[34px] items-center rounded-lg border border-blue-200 bg-blue-50/70 px-2.5 py-1 text-xs font-semibold text-[#2563EB] transition hover:border-[#2563EB]/50 hover:bg-blue-50 dark:border-blue-800/70 dark:bg-blue-950/50 dark:text-blue-300 dark:hover:bg-blue-950 sm:min-h-[30px] sm:text-[11px]';
  });

  chipClasses(variant: DrugVariant, isSelected: boolean): string {
    return getVariantChipClasses(variant, isSelected);
  }

  onSelect(variant: DrugVariant, event: Event): void {
    if (this.stopPropagation()) {
      event.stopPropagation();
    }
    this.variantSelected.emit(variant);
  }

  onToggleExpand(event: Event): void {
    if (this.stopPropagation()) {
      event.stopPropagation();
    }
    this.toggleExpand.emit();
  }
}
