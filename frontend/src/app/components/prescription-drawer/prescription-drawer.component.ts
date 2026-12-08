import { CommonModule } from '@angular/common';
import { Component, ElementRef, HostListener, OnDestroy, effect, inject, viewChild } from '@angular/core';
import {
  InteractionSeverity,
  OverallInteractionRisk
} from '../../core/models/drug.models';
import { I18nService } from '../../core/services/i18n.service';
import { PrescriptionCartStore } from '../../core/stores/prescription-cart.store';
import { DrugThumbnailComponent } from '../drug-thumbnail/drug-thumbnail.component';

@Component({
  selector: 'app-prescription-drawer',
  standalone: true,
  imports: [CommonModule, DrugThumbnailComponent],
  templateUrl: './prescription-drawer.component.html'
})
export class PrescriptionDrawerComponent implements OnDestroy {
  readonly i18n = inject(I18nService);
  readonly cart = inject(PrescriptionCartStore);

  private readonly drawerPanel = viewChild<ElementRef<HTMLElement>>('drawerPanel');
  private isScrollLocked = false;

  constructor() {
    effect(() => {
      const open = this.cart.isDrawerOpen();
      this.setBodyScrollLock(open);
      if (open) {
        setTimeout(() => this.drawerPanel()?.nativeElement.focus(), 0);
      }
    });
  }

  ngOnDestroy(): void {
    this.setBodyScrollLock(false);
  }

  private setBodyScrollLock(lock: boolean): void {
    if (typeof document === 'undefined' || this.isScrollLocked === lock) {
      return;
    }
    this.isScrollLocked = lock;
    const current = Number(document.body.dataset['scrollLockCount'] || '0');
    const next = Math.max(0, current + (lock ? 1 : -1));
    document.body.dataset['scrollLockCount'] = String(next);
    document.body.style.overflow = next > 0 ? 'hidden' : '';
  }

  @HostListener('document:keydown.escape')
  onEscape(): void {
    if (this.cart.isDrawerOpen()) {
      this.cart.closeDrawer();
    }
  }

  getRiskBadgeClasses(risk: OverallInteractionRisk): string {
    switch (risk) {
      case 'high':
        return 'bg-rose-100 text-rose-800 ring-1 ring-rose-300 dark:bg-rose-950/60 dark:text-rose-300 dark:ring-rose-800/70';
      case 'moderate':
        return 'bg-amber-100 text-amber-900 ring-1 ring-amber-300 dark:bg-amber-950/60 dark:text-amber-300 dark:ring-amber-800/70';
      case 'low':
        return 'bg-blue-50 text-[#0B1F3A] ring-1 ring-blue-200 dark:bg-blue-950/60 dark:text-blue-200 dark:ring-blue-800/70';
      case 'none':
      default:
        return 'bg-slate-100 text-[#0B1F3A] ring-1 ring-slate-200 dark:bg-slate-800 dark:text-slate-200 dark:ring-slate-700';
    }
  }

  getSeverityBadgeClasses(severity: InteractionSeverity): string {
    switch (severity) {
      case 'high':
        return 'bg-rose-100 text-rose-800 dark:bg-rose-950/60 dark:text-rose-300';
      case 'moderate':
        return 'bg-amber-100 text-amber-900 dark:bg-amber-950/60 dark:text-amber-300';
      case 'low':
      default:
        return 'bg-blue-50 text-[#0B1F3A] dark:bg-blue-950/60 dark:text-blue-200';
    }
  }

  getSeverityCardClasses(severity: InteractionSeverity): string {
    switch (severity) {
      case 'high':
        return 'border-rose-200 border-s-4 border-s-rose-600 bg-rose-50/80 dark:border-s-rose-500';
      case 'moderate':
        return 'border-amber-200 border-s-4 border-s-amber-500 bg-amber-50/80 dark:border-s-amber-400';
      case 'low':
      default:
        return 'border-slate-200/90 border-s-4 border-s-blue-500 bg-white dark:border-s-blue-400';
    }
  }

  getRiskLabel(level: OverallInteractionRisk | InteractionSeverity): string {
    switch (level) {
      case 'high':
        return this.i18n.t('drawer.riskHigh');
      case 'moderate':
        return this.i18n.t('drawer.riskModerate');
      case 'low':
        return this.i18n.t('drawer.riskLow');
      case 'none':
      default:
        return this.i18n.t('drawer.riskNone');
    }
  }

  localizeDrugName(rawName: string): string {
    const trimmed = rawName?.trim();
    if (!trimmed) {
      return rawName;
    }

    const lower = trimmed.toLowerCase();
    const match = this.cart.items().find(
      (item) =>
        item.commercialNameEn.toLowerCase() === lower ||
        item.commercialNameAr.trim() === trimmed ||
        item.commercialNameEn.toLowerCase().includes(lower) ||
        lower.includes(item.commercialNameEn.toLowerCase())
    );

    if (!match) {
      return trimmed;
    }

    return this.i18n.pickName(match.commercialNameEn, match.commercialNameAr).primary;
  }

  formatPrice(price: number | null): string {
    return this.i18n.formatPrice(price);
  }
}
