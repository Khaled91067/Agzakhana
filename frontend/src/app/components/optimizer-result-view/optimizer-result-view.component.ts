import { CommonModule } from '@angular/common';
import { Component, computed, inject } from '@angular/core';
import { I18nService } from '../../core/services/i18n.service';
import { NavigationService } from '../../core/services/navigation.service';
import { UserLocationService } from '../../core/services/user-location.service';
import { PrescriptionCartStore } from '../../core/stores/prescription-cart.store';
import { findNearestPhysicalPharmacyId } from '../../core/utils/drug-variant.utils';

@Component({
  selector: 'app-optimizer-result-view',
  standalone: true,
  imports: [CommonModule],
  templateUrl: './optimizer-result-view.component.html'
})
export class OptimizerResultViewComponent {
  readonly i18n = inject(I18nService);
  readonly cart = inject(PrescriptionCartStore);
  readonly nav = inject(NavigationService);
  readonly userLocation = inject(UserLocationService);

  readonly nearestPhysicalPharmacyId = computed<number | null>(() =>
    findNearestPhysicalPharmacyId(this.cart.optimizationResult()?.pharmacyOrders ?? [])
  );

  formatDistanceKm(km: number | null | undefined): string {
    if (km == null) {
      return '';
    }
    return this.i18n.t('location.distanceKm', { km: km.toFixed(1) });
  }

  getPharmacyHeaderClasses(name: string): string {
    const lower = name.toLowerCase();
    if (lower.includes('seif')) {
      return 'border-slate-200/90 bg-slate-100/80 dark:border-slate-800 dark:bg-slate-800/60';
    }
    if (lower.includes('chefaa')) {
      return 'border-blue-200/80 bg-blue-50/75 dark:border-blue-900/50 dark:bg-blue-950/30';
    }
    return 'border-slate-200/90 bg-slate-100/80 dark:border-slate-800 dark:bg-slate-800/60';
  }

  formatPrice(price: number | null): string {
    return this.i18n.formatPrice(price);
  }
}
