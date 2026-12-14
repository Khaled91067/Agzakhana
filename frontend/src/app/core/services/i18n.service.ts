import { Injectable, computed, signal } from '@angular/core';
import { AppLang, TRANSLATIONS, TranslationKey } from '../i18n/translations';

const STORAGE_KEY = 'agzakhana-lang';

@Injectable({ providedIn: 'root' })
export class I18nService {
  readonly lang = signal<AppLang>(this.resolveInitialLang());
  readonly isRtl = computed(() => this.lang() === 'ar');

  constructor() {
    this.applyToDocument(this.lang());
  }

  toggle(): void {
    this.setLang(this.lang() === 'en' ? 'ar' : 'en');
  }

  setLang(next: AppLang): void {
    this.lang.set(next);
    this.applyToDocument(next);
    try {
      localStorage.setItem(STORAGE_KEY, next);
    } catch {
      // Ignore storage errors (private browsing / restricted storage)
    }
  }

  t(key: TranslationKey, params?: Record<string, string | number>): string {
    const table = TRANSLATIONS[this.lang()];
    let value = table[key] ?? TRANSLATIONS.en[key] ?? key;

    if (params) {
      for (const [k, v] of Object.entries(params)) {
        value = value.replaceAll(`{{${k}}}`, String(v));
      }
    }

    return value;
  }

  formatPrice(price: number | null | undefined): string {
    if (price === null || price === undefined) {
      return this.t('app.na');
    }
    const unit = this.lang() === 'ar' ? 'ج.م' : 'EGP';
    return `${price.toFixed(2)} ${unit}`;
  }

  formatDate(isoDate: string): string {
    const parsed = new Date(isoDate);
    if (Number.isNaN(parsed.getTime())) {
      return isoDate;
    }
    const locale = this.lang() === 'ar' ? 'ar-EG' : 'en-US';
    return parsed.toLocaleString(locale, {
      month: 'short',
      day: 'numeric',
      hour: '2-digit',
      minute: '2-digit'
    });
  }

  pharmacyName(nameEn: string): string {
    if (this.lang() !== 'ar' || !nameEn) {
      return nameEn;
    }
    const lower = nameEn.toLowerCase();
    if (lower.includes('seif')) {
      return 'صيدليات سيف';
    }
    if (lower.includes('chefaa')) {
      return 'شفاء';
    }
    if (lower.includes('fouad')) {
      return 'صيدليات الفؤاد';
    }
    if (lower.includes('vezeeta')) {
      return 'صيدلية فيزيتا';
    }
    if (lower.includes('tay')) {
      return 'صيدليات تاي';
    }
    if (lower.includes('masry')) {
      return 'صيدلية المصري';
    }
    if (lower.includes('delmar')) {
      return 'صيدليات دلمار وعطالله';
    }
    return nameEn;
  }

  routeLabel(route: string | null | undefined): string {
    if (!route) {
      return this.t('app.na');
    }
    if (this.lang() !== 'ar') {
      return route;
    }
    const upper = route.toUpperCase();
    if (upper.includes('ORAL')) return 'فموي';
    if (upper.includes('INJ') || upper.includes('PARENTER') || upper.includes('IV') || upper.includes('IM')) return 'حقن';
    if (upper.includes('TOPICAL') || upper.includes('DERM') || upper.includes('SKIN') || upper.includes('CUTANEOUS')) return 'موضعي';
    if (upper.includes('OPHTH') || upper.includes('EYE')) return 'قطرة عين';
    if (upper.includes('OTIC') || upper.includes('EAR')) return 'قطرة أذن';
    if (upper.includes('NASAL')) return 'أنفي';
    if (upper.includes('INHAL')) return 'استنشاق';
    if (upper.includes('RECT')) return 'شرجي';
    if (upper.includes('VAGIN')) return 'مهبلي';
    if (upper.includes('DENTAL') || upper.includes('BUCCAL')) return 'فموي / للأسنان';
    return route;
  }

  pickText(en: string | null | undefined, ar: string | null | undefined): string {
    const cleanEn = en?.trim() || '';
    const cleanAr = ar?.trim() || '';
    return this.lang() === 'ar' ? (cleanAr || cleanEn) : (cleanEn || cleanAr);
  }

  pickName(
    en: string | null | undefined,
    ar: string | null | undefined
  ): { primary: string; secondary: string | null; primaryLang: AppLang; secondaryLang: AppLang } {
    const cleanEn = en?.trim() || '';
    const cleanAr = ar?.trim() || '';

    if (this.lang() === 'ar') {
      if (cleanAr) {
        return {
          primary: cleanAr,
          secondary: cleanEn && cleanEn !== cleanAr ? cleanEn : null,
          primaryLang: 'ar',
          secondaryLang: 'en'
        };
      }
      return { primary: cleanEn, secondary: null, primaryLang: 'en', secondaryLang: 'ar' };
    }

    if (cleanEn) {
      return {
        primary: cleanEn,
        secondary: cleanAr && cleanAr !== cleanEn ? cleanAr : null,
        primaryLang: 'en',
        secondaryLang: 'ar'
      };
    }
    return { primary: cleanAr, secondary: null, primaryLang: 'ar', secondaryLang: 'en' };
  }

  private resolveInitialLang(): AppLang {
    try {
      const stored = localStorage.getItem(STORAGE_KEY);
      if (stored === 'ar' || stored === 'en') {
        return stored;
      }
    } catch {
      // Ignore storage errors
    }
    return 'en';
  }

  private applyToDocument(lang: AppLang): void {
    if (typeof document === 'undefined') {
      return;
    }
    document.documentElement.lang = lang;
    document.documentElement.dir = lang === 'ar' ? 'rtl' : 'ltr';
    document.title = TRANSLATIONS[lang]['app.title'];
  }
}
