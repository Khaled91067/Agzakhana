import { DrugSearchItem } from './drug.models';

export interface OptimizeOrderRequest {
  drugIds: number[];
  allowAlternatives: boolean;
  forceRefresh: boolean;
  lat?: number;
  lng?: number;
  pickupOnly?: boolean;
}

export interface PlannedDrugItem {
  requestedDrugId: number;
  requestedDrugNameEn: string;
  requestedDrugNameAr: string;
  isSubstituted: boolean;
  fulfilledDrugId: number;
  fulfilledDrugNameEn: string;
  fulfilledDrugNameAr: string;
  unitPriceEgp: number;
  productUrl: string | null;
}

export interface PharmacyOrderGroup {
  pharmacyId: number;
  pharmacyName: string;
  scraperKey: string;
  isOnlineOnly: boolean;
  nearestDistanceKm?: number | null;
  drugsSubtotalEgp: number;
  items: PlannedDrugItem[];
}

export interface UnfulfilledDrug {
  drugId: number;
  commercialNameEn: string;
  commercialNameAr: string;
  reason: string;
}

export interface OptimizeOrderResponse {
  totalDrugsCostEgp: number;
  pharmaciesCount: number;
  estimatedSavingsEgp: number;
  pharmacyOrders: PharmacyOrderGroup[];
  unfulfilledDrugs: UnfulfilledDrug[];
}

export interface SamplePrescription {
  id: string;
  title: string;
  titleAr?: string;
  description: string;
  descriptionAr?: string;
  drugs: DrugSearchItem[];
}
