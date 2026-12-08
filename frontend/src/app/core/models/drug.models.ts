export interface DrugSearchItem {
  id: number;
  commercialNameEn: string;
  commercialNameAr: string;
  concentration: string | null;
  route: string | null;
  manufacturer: string | null;
  referencePriceEgp: number | null;
  imageUrl?: string | null;
  categorySlug?: string | null;
  categoryNameEn?: string | null;
  categoryNameAr?: string | null;
  baseBrandName?: string | null;
  baseBrandNameAr?: string | null;
  dosageLabel?: string | null;
  siblingVariants?: DrugVariant[] | null;
}

export interface DrugCategory {
  id: number;
  slug: string;
  nameEn: string;
  nameAr: string;
  icon: string;
  displayOrder: number;
  drugCount: number;
}

export interface PagedResult<T> {
  items: T[];
  page: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
  hasPreviousPage: boolean;
  hasNextPage: boolean;
}

export type VariantStockStatus = 'in_stock' | 'out_of_stock' | 'unknown';

export interface DrugVariant {
  id: number;
  fullName: string;
  nameAr: string | null;
  dosageLabel: string;
  concentration: string | null;
  route: string | null;
  price: number | null;
  imageUrl?: string | null;
  stockStatus: VariantStockStatus;
  savingsAmount?: number | null;
}

export interface GroupedDrugCard {
  brandId: number;
  baseBrandName: string;
  baseBrandNameAr: string | null;
  scientificNameRaw: string | null;
  categorySlug: string | null;
  categoryNameEn: string | null;
  categoryNameAr: string | null;
  imageUrl?: string | null;
  minPrice: number | null;
  maxPrice: number | null;
  variants: DrugVariant[];
}

export interface CategoryDrugsResponse {
  category: DrugCategory;
  drugs: PagedResult<GroupedDrugCard>;
}

export interface DrugDetails {
  id: number;
  commercialNameEn: string;
  commercialNameAr: string;
  scientificNameRaw: string | null;
  concentration: string | null;
  route: string | null;
  manufacturer: string | null;
  drugClass: string | null;
  referencePriceEgp: number | null;
  hasActiveIngredients: boolean;
  activeIngredients: string[];
  imageUrl?: string | null;
  categorySlug?: string | null;
  categoryNameEn?: string | null;
  categoryNameAr?: string | null;
  baseBrandName?: string | null;
  baseBrandNameAr?: string | null;
  dosageLabel?: string | null;
  siblingVariants?: DrugVariant[] | null;
}

export interface DrugAlternativeItem {
  id: number;
  commercialNameEn: string;
  commercialNameAr: string;
  concentration: string | null;
  route: string | null;
  manufacturer: string | null;
  referencePriceEgp: number | null;
  priceDifferenceEgp: number | null;
  imageUrl?: string | null;
}

export type AlternativeMatchType = 'Exact' | 'IngredientAndRouteFallback' | 'None';

export interface DrugAlternativesResponse {
  targetDrug: DrugDetails;
  matchType: AlternativeMatchType;
  note: string | null;
  alternatives: PagedResult<GroupedDrugCard>;
}

export type AvailabilityStatusNote = 'Live' | 'Cached' | 'ScrapeFailed';

export interface PharmacyAvailabilityItem {
  pharmacyId: number;
  pharmacyName: string;
  deliveryFeeEgp: number;
  isAvailable: boolean;
  livePriceEgp: number | null;
  productUrl: string | null;
  lastCheckedAt: string;
  fromCache: boolean;
  statusNote: AvailabilityStatusNote;
  errorDetails?: string | null;
  matchedProductName?: string | null;
}

export interface DrugAvailabilityResponse {
  drugId: number;
  commercialNameEn: string;
  commercialNameAr: string;
  searchQueryUsed: string;
  referencePriceEgp: number | null;
  pharmacies: PharmacyAvailabilityItem[];
  imageUrl?: string | null;
}

export type ExtractionConfidence = 'high' | 'medium' | 'low';

export interface ExtractedPrescriptionItem {
  rawText: string;
  extractedName: string;
  dosage: string | null;
  frequency: string | null;
  confidence: ExtractionConfidence;
  matchedDrugs: DrugSearchItem[];
}

export interface PrescriptionScanResponse {
  items: ExtractedPrescriptionItem[];
  notes: string | null;
  disclaimer: string;
}

export type InteractionSeverity = 'low' | 'moderate' | 'high';
export type OverallInteractionRisk = 'none' | 'low' | 'moderate' | 'high';

export interface DrugInteraction {
  drugA: string;
  drugB: string;
  severity: InteractionSeverity;
  descriptionEn: string;
  descriptionAr: string;
  recommendationEn: string;
  recommendationAr: string;
}

export interface InteractionCheckResponse {
  overallRisk: OverallInteractionRisk;
  interactions: DrugInteraction[];
  summaryEn: string;
  summaryAr: string;
  disclaimer: string;
}
