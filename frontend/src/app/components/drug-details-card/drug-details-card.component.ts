import { CommonModule } from '@angular/common';
import { Component, computed, effect, inject, input, output, signal } from '@angular/core';
import { TranslationKey } from '../../core/i18n/translations';
import {
  DrugAvailabilityResponse,
  DrugDetails,
  DrugSideEffect,
  DrugVariant
} from '../../core/models/drug.models';
import { I18nService } from '../../core/services/i18n.service';
import { DosageChipsComponent } from '../ui/dosage-chips/dosage-chips.component';
import { DrugThumbnailComponent } from '../ui/drug-thumbnail/drug-thumbnail.component';
import { DrugAvailabilityPanelComponent } from './drug-availability-panel.component';

export type SideEffectFilter = 'all' | 'Common' | 'Serious';

export interface BodySystemSideEffectGroup {
  bodySystem: string;
  label: string;
  hasSerious: boolean;
  items: DrugSideEffect[];
}

const BODY_SYSTEM_KEY_MAP: Record<string, TranslationKey> = {
  Cardiovascular: 'bodySystem.Cardiovascular',
  Respiratory: 'bodySystem.Respiratory',
  Neurological: 'bodySystem.Neurological',
  Gastrointestinal: 'bodySystem.Gastrointestinal',
  Musculoskeletal: 'bodySystem.Musculoskeletal',
  Dermatological: 'bodySystem.Dermatological',
  ENT: 'bodySystem.ENT',
  Ophthalmic: 'bodySystem.Ophthalmic',
  Genitourinary: 'bodySystem.Genitourinary',
  Endocrine: 'bodySystem.Endocrine',
  Psychiatric: 'bodySystem.Psychiatric',
  Hematologic: 'bodySystem.Hematologic',
  Systemic: 'bodySystem.Systemic'
};

@Component({
  selector: 'app-drug-details-card',
  standalone: true,
  imports: [CommonModule, DrugThumbnailComponent, DosageChipsComponent, DrugAvailabilityPanelComponent],
  templateUrl: './drug-details-card.component.html'
})
export class DrugDetailsCardComponent {
  readonly i18n = inject(I18nService);

  readonly drug = input<DrugDetails | null>(null);
  readonly isLoading = input<boolean>(false);
  readonly isInCart = input<boolean>(false);
  readonly availability = input<DrugAvailabilityResponse | null>(null);
  readonly isCheckingAvailability = input<boolean>(false);
  readonly availabilityError = input<string | null>(null);
  readonly pickupOnly = input<boolean>(false);

  readonly addToCart = output<DrugDetails>();
  readonly forceRefresh = output<void>();
  readonly pickupOnlyChange = output<boolean>();
  readonly locationChanged = output<void>();
  readonly variantSelected = output<number>();

  readonly isDosagesExpanded = signal(false);
  readonly sideEffectsExpanded = signal(false);
  readonly sideEffectFilter = signal<SideEffectFilter>('all');

  constructor() {
    effect(() => {
      // Collapse dosage bar and side effects panel and reset filter when navigating to a different drug/brand
      this.drug()?.id;
      this.isDosagesExpanded.set(false);
      this.sideEffectsExpanded.set(false);
      this.sideEffectFilter.set('all');
    });
  }

  readonly secondaryCommercialName = computed<{ text: string; dir: 'ltr' | null } | null>(() => {
    const d = this.drug();
    if (!d) {
      return null;
    }
    if (this.i18n.isRtl()) {
      return d.baseBrandNameAr && d.commercialNameAr && d.commercialNameAr !== d.baseBrandNameAr
        ? { text: d.commercialNameAr, dir: null }
        : null;
    }
    return d.baseBrandName && d.commercialNameEn !== d.baseBrandName
      ? { text: d.commercialNameEn, dir: 'ltr' }
      : null;
  });

  readonly seriousSideEffectsCount = computed(() => this.drug()?.seriousSideEffects?.length ?? 0);
  readonly commonSideEffectsCount = computed(() => this.drug()?.commonSideEffects?.length ?? 0);
  readonly totalSideEffectsCount = computed(() => this.seriousSideEffectsCount() + this.commonSideEffectsCount());

  readonly hasSideEffects = computed(() => this.totalSideEffectsCount() > 0);

  readonly hasBothSideEffectSeverities = computed(
    () => this.seriousSideEffectsCount() > 0 && this.commonSideEffectsCount() > 0
  );

  readonly groupedSideEffects = computed<BodySystemSideEffectGroup[]>(() => {
    const d = this.drug();
    if (!d) {
      return [];
    }

    const filter = this.sideEffectFilter();
    const serious = filter === 'Common' ? [] : (d.seriousSideEffects ?? []);
    const common = filter === 'Serious' ? [] : (d.commonSideEffects ?? []);
    const all = [...serious, ...common];

    if (all.length === 0) {
      return [];
    }

    const groupsMap = new Map<string, DrugSideEffect[]>();
    for (const effect of all) {
      const system = effect.bodySystem?.trim() || 'Systemic';
      const bucket = groupsMap.get(system);
      if (bucket) {
        bucket.push(effect);
      } else {
        groupsMap.set(system, [effect]);
      }
    }

    const groups: BodySystemSideEffectGroup[] = [];
    for (const [bodySystem, items] of groupsMap.entries()) {
      const sortedItems = [...items].sort((a, b) => {
        if (a.severity !== b.severity) {
          return a.severity === 'Serious' ? -1 : 1;
        }
        const nameA = this.i18n.pickName(a.nameEn, a.nameAr).primary;
        const nameB = this.i18n.pickName(b.nameEn, b.nameAr).primary;
        return nameA.localeCompare(nameB);
      });

      groups.push({
        bodySystem,
        label: this.bodySystemLabel(bodySystem),
        hasSerious: sortedItems.some((item) => item.severity === 'Serious'),
        items: sortedItems
      });
    }

    return groups.sort((a, b) => {
      if (a.hasSerious !== b.hasSerious) {
        return a.hasSerious ? -1 : 1;
      }
      if (a.items.length !== b.items.length) {
        return b.items.length - a.items.length;
      }
      return a.label.localeCompare(b.label);
    });
  });

  setSideEffectFilter(filter: SideEffectFilter): void {
    this.sideEffectFilter.set(filter);
  }

  toggleSideEffectsExpanded(): void {
    this.sideEffectsExpanded.update((v) => !v);
  }

  bodySystemLabel(system: string): string {
    const key = BODY_SYSTEM_KEY_MAP[system];
    return key ? this.i18n.t(key) : system;
  }

  toggleDosagesExpanded(): void {
    this.isDosagesExpanded.update((v) => !v);
  }

  onVariantClick(variant: DrugVariant): void {
    const currentId = this.drug()?.id;
    if (variant.id === currentId) {
      return;
    }
    this.variantSelected.emit(variant.id);
  }

  formatPrice(price: number | null): string {
    return this.i18n.formatPrice(price);
  }
}
