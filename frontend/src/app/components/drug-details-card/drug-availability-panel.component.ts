import { CommonModule } from '@angular/common';
import { Component, computed, inject, input, output } from '@angular/core';
import { DrugAvailabilityResponse, PharmacyAvailabilityItem } from '../../core/models/drug.models';
import { I18nService } from '../../core/services/i18n.service';
import { ToastService } from '../../core/services/toast.service';
import { UserLocationService } from '../../core/services/user-location.service';
import { findNearestPhysicalPharmacyId } from '../../core/utils/drug-variant.utils';

@Component({
  selector: 'app-drug-availability-panel',
  standalone: true,
  imports: [CommonModule],
  templateUrl: './drug-availability-panel.component.html'
})
export class DrugAvailabilityPanelComponent {
  readonly i18n = inject(I18nService);
  readonly userLocation = inject(UserLocationService);
  private readonly toast = inject(ToastService);

  readonly availability = input<DrugAvailabilityResponse | null>(null);
  readonly isChecking = input<boolean>(false);
  readonly error = input<string | null>(null);
  readonly pickupOnly = input<boolean>(false);

  readonly forceRefresh = output<void>();
  readonly pickupOnlyChange = output<boolean>();
  readonly locationChanged = output<void>();

  readonly inStockPharmacies = computed<PharmacyAvailabilityItem[]>(() => {
    const avail = this.availability();
    if (!avail) {
      return [];
    }
    const onlyPhysical = this.pickupOnly();
    return avail.pharmacies
      .filter(
        (p) =>
          p.isAvailable &&
          p.statusNote !== 'ScrapeFailed' &&
          p.livePriceEgp !== null &&
          p.livePriceEgp !== undefined &&
          p.livePriceEgp > 0 &&
          (!onlyPhysical || !p.isOnlineOnly)
      )
      .sort((a, b) => {
        const priceDiff = (a.livePriceEgp ?? Number.POSITIVE_INFINITY) - (b.livePriceEgp ?? Number.POSITIVE_INFINITY);
        if (priceDiff !== 0) {
          return priceDiff;
        }
        const tierA = a.isOnlineOnly ? 2 : (a.nearestDistanceKm != null ? 0 : 1);
        const tierB = b.isOnlineOnly ? 2 : (b.nearestDistanceKm != null ? 0 : 1);
        if (tierA !== tierB) {
          return tierA - tierB;
        }
        const distDiff = (a.nearestDistanceKm ?? Number.POSITIVE_INFINITY) - (b.nearestDistanceKm ?? Number.POSITIVE_INFINITY);
        if (distDiff !== 0) {
          return distDiff;
        }
        return a.pharmacyName.localeCompare(b.pharmacyName);
      });
  });

  readonly lowestInStockPrice = computed<number | null>(() => {
    const list = this.inStockPharmacies();
    return list.length > 0 ? (list[0].livePriceEgp ?? null) : null;
  });

  readonly hasPriceSpread = computed<boolean>(() => {
    const list = this.inStockPharmacies();
    if (list.length < 2) {
      return false;
    }
    return list[0].livePriceEgp! < list[list.length - 1].livePriceEgp!;
  });

  readonly nearestPhysicalPharmacyId = computed<number | null>(() =>
    findNearestPhysicalPharmacyId(this.inStockPharmacies())
  );

  async onToggleSortByNearest(): Promise<void> {
    if (this.userLocation.hasLocation()) {
      this.userLocation.clearLocation();
      this.locationChanged.emit();
      return;
    }

    const granted = await this.userLocation.requestLocation();
    if (granted) {
      this.locationChanged.emit();
      return;
    }

    const key = this.userLocation.status() === 'unsupported' ? 'location.unsupported' : 'location.denied';
    this.toast.show(this.i18n.t(key), 'warning');
  }

  getStatusBadge(item: PharmacyAvailabilityItem): { label: string; classes: string } {
    if (item.statusNote === 'ScrapeFailed') {
      return {
        label: this.i18n.t('details.statusUnavailable'),
        classes: 'bg-amber-50 text-amber-800 ring-1 ring-amber-200 dark:bg-amber-950/50 dark:text-amber-300 dark:ring-amber-800/60'
      };
    }
    if (item.isAvailable) {
      return {
        label: this.i18n.t('details.statusInStock'),
        classes: 'bg-emerald-50 text-emerald-800 ring-1 ring-emerald-200 dark:bg-emerald-950/50 dark:text-emerald-300 dark:ring-emerald-800/70'
      };
    }
    return {
      label: this.i18n.t('details.statusOutOfStock'),
      classes: 'bg-rose-50 text-rose-700 ring-1 ring-rose-200 dark:bg-rose-950/50 dark:text-rose-300 dark:ring-rose-800/60'
    };
  }

  formatDistanceKm(km: number | null | undefined): string {
    if (km == null) {
      return '';
    }
    return this.i18n.t('location.distanceKm', { km: km.toFixed(1) });
  }

  formatPrice(price: number | null): string {
    return this.i18n.formatPrice(price);
  }

  formatCheckedAt(isoDate: string): string {
    return this.i18n.formatDate(isoDate);
  }
}
