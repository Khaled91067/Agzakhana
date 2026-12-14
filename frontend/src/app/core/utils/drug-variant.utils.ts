import { DrugSearchItem, DrugVariant, GroupedDrugCard } from '../models/drug.models';

export const MAX_COLLAPSED_CHIPS = 4;

export function getSelectedVariant(
  card: GroupedDrugCard,
  selectedVariantByBrand: Record<number, number>
): DrugVariant | null {
  if (!card.variants || card.variants.length === 0) {
    return null;
  }

  const chosenId = selectedVariantByBrand[card.brandId];
  if (chosenId !== undefined) {
    const found = card.variants.find((v) => v.id === chosenId);
    if (found) {
      return found;
    }
  }

  return card.variants.find((v) => v.stockStatus === 'in_stock') ?? card.variants[0];
}

export function getVisibleVariants(
  variants: DrugVariant[],
  activeId: number | null | undefined,
  isExpanded: boolean,
  maxCollapsed = MAX_COLLAPSED_CHIPS
): DrugVariant[] {
  if (isExpanded || variants.length <= maxCollapsed) {
    return variants;
  }

  const head = variants.slice(0, maxCollapsed);
  if (activeId == null || head.some((v) => v.id === activeId)) {
    return head;
  }

  const active = variants.find((v) => v.id === activeId);
  return active ? [...variants.slice(0, maxCollapsed - 1), active] : head;
}

export function getVariantChipClasses(variant: DrugVariant, isSelected: boolean): string {
  if (isSelected) {
    return 'border-[#0B1F3A] bg-[#0B1F3A] text-white shadow-2xs dark:border-white dark:bg-white dark:text-[#0B1F3A]';
  }
  if (variant.stockStatus === 'out_of_stock') {
    return 'border-red-200 bg-red-50 text-red-700 hover:border-red-300 dark:border-red-800/60 dark:bg-red-950/40 dark:text-red-300 dark:hover:border-red-700';
  }
  return 'border-slate-300/80 bg-slate-100/80 text-slate-700 hover:border-slate-400/80 hover:bg-slate-200/70 dark:border-slate-700 dark:bg-slate-800 dark:text-slate-200 dark:hover:border-slate-500 dark:hover:bg-slate-800';
}

export function toDrugSearchItem(card: GroupedDrugCard, variant: DrugVariant): DrugSearchItem {
  return {
    id: variant.id,
    commercialNameEn: variant.fullName,
    commercialNameAr: variant.nameAr ?? card.baseBrandNameAr ?? '',
    concentration: variant.concentration,
    route: variant.route,
    manufacturer: null,
    referencePriceEgp: variant.price,
    imageUrl: variant.imageUrl ?? card.imageUrl ?? null,
    categorySlug: card.categorySlug,
    categoryNameEn: card.categoryNameEn,
    categoryNameAr: card.categoryNameAr
  };
}

export function findNearestPhysicalPharmacyId<
  T extends { pharmacyId: number; isOnlineOnly: boolean; nearestDistanceKm?: number | null }
>(items: readonly T[]): number | null {
  let bestId: number | null = null;
  let bestDist = Number.POSITIVE_INFINITY;
  for (const item of items) {
    if (!item.isOnlineOnly && item.nearestDistanceKm != null && item.nearestDistanceKm < bestDist) {
      bestDist = item.nearestDistanceKm;
      bestId = item.pharmacyId;
    }
  }
  return bestId;
}
