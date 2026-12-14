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
  commonSideEffects?: DrugSideEffect[] | null;
  seriousSideEffects?: DrugSideEffect[] | null;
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
  scraperKey: string;
  isOnlineOnly: boolean;
  isAvailable: boolean;
  livePriceEgp: number | null;
  productUrl: string | null;
  lastCheckedAt: string;
  fromCache: boolean;
  statusNote: AvailabilityStatusNote;
  errorDetails?: string | null;
  matchedProductName?: string | null;
  nearestDistanceKm?: number | null;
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

export type TriageUrgencyLevel = 'routine' | 'soon' | 'emergency';
export type TriageGender = 'male' | 'female';
export type TriageOnset = 'sudden' | 'gradual';
export type TriageDuration = 'less_than_24h' | 'few_days' | 'week_or_more' | 'chronic';
export type TriageSeverity = 'mild' | 'moderate' | 'severe';
export type TriageConfidenceLevel = 'high' | 'medium' | 'low';

export interface FollowUpAnswer {
  questionId: string;
  questionText: string;
  selectedAnswer: string;
  additionalNote: string | null;
}

export interface FollowUpQuestion {
  id: string;
  questionEn: string;
  questionAr: string;
  optionsEn: string[];
  optionsAr: string[];
}

export type SideEffectSeverity = 'Common' | 'Serious';

export interface SymptomSearchItem {
  id: number;
  code: string;
  nameEn: string;
  nameAr: string;
  bodySystem: string;
  isCriticalRedFlag: boolean;
}

export interface DrugSideEffect {
  symptomId: number;
  code: string;
  nameEn: string;
  nameAr: string;
  severity: SideEffectSeverity;
  bodySystem: string;
}

export interface DrugSideEffectAlert {
  drugId: number;
  drugNameEn: string;
  drugNameAr: string;
  activeIngredientName: string;
  symptomId: number;
  symptomCode: string;
  symptomNameEn: string;
  symptomNameAr: string;
  severity: SideEffectSeverity;
}

export interface SymptomTriageRequest {
  symptoms: string;
  age: number | null;
  gender: TriageGender | null;
  onset: TriageOnset | null;
  duration: TriageDuration | null;
  severity: TriageSeverity | null;
  associatedSymptoms: string[];
  followUpRound: number;
  followUpAnswers: FollowUpAnswer[];
  forceFinalResult: boolean;
  selectedSymptomIds: number[];
  currentDrugIds: number[];
}

export interface SymptomTriageResponse {
  urgencyLevel: TriageUrgencyLevel;
  primarySpecialtyEn: string;
  primarySpecialtyAr: string;
  secondarySpecialtyEn: string | null;
  secondarySpecialtyAr: string | null;
  reasoningEn: string;
  reasoningAr: string;
  redFlagWarningEn: string | null;
  redFlagWarningAr: string | null;
  questionsForDoctorEn: string[];
  questionsForDoctorAr: string[];
  disclaimerEn: string;
  disclaimerAr: string;
  emergencyOverrideApplied: boolean;
  needsFollowUp: boolean;
  currentRound: number;
  maxRounds: number;
  followUpQuestions: FollowUpQuestion[];
  confidenceLevel: TriageConfidenceLevel;
  possibleConsiderationsEn: string[];
  possibleConsiderationsAr: string[];
  matchedRiskRuleEn: string | null;
  matchedRiskRuleAr: string | null;
  drugSideEffectAlerts: DrugSideEffectAlert[];
}
