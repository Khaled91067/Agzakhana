import { Injectable, computed, signal } from '@angular/core';

export interface UserCoordinates {
  lat: number;
  lng: number;
}

export type LocationPermissionStatus = 'idle' | 'requesting' | 'granted' | 'denied' | 'unsupported';

const STORAGE_KEY = 'agzakhana:user-location';

function loadStoredCoords(): UserCoordinates | null {
  try {
    if (typeof window === 'undefined' || !window.sessionStorage) {
      return null;
    }
    const raw = window.sessionStorage.getItem(STORAGE_KEY);
    if (!raw) {
      return null;
    }
    const parsed = JSON.parse(raw) as Partial<UserCoordinates>;
    if (
      typeof parsed.lat === 'number' &&
      typeof parsed.lng === 'number' &&
      Number.isFinite(parsed.lat) &&
      Number.isFinite(parsed.lng) &&
      parsed.lat >= -90 &&
      parsed.lat <= 90 &&
      parsed.lng >= -180 &&
      parsed.lng <= 180
    ) {
      return { lat: parsed.lat, lng: parsed.lng };
    }
  } catch {
    // Ignore storage access errors
  }
  return null;
}

@Injectable({
  providedIn: 'root'
})
export class UserLocationService {
  private readonly initial = loadStoredCoords();

  readonly coords = signal<UserCoordinates | null>(this.initial);
  readonly status = signal<LocationPermissionStatus>(this.initial ? 'granted' : 'idle');
  readonly hasLocation = computed(() => this.coords() !== null);

  requestLocation(): Promise<boolean> {
    if (typeof navigator === 'undefined' || !navigator.geolocation) {
      this.status.set('unsupported');
      return Promise.resolve(false);
    }

    this.status.set('requesting');

    return new Promise<boolean>((resolve) => {
      navigator.geolocation.getCurrentPosition(
        (pos) => {
          const next: UserCoordinates = {
            lat: pos.coords.latitude,
            lng: pos.coords.longitude
          };
          this.coords.set(next);
          this.status.set('granted');
          try {
            window.sessionStorage.setItem(STORAGE_KEY, JSON.stringify(next));
          } catch {
            // Ignore storage errors
          }
          resolve(true);
        },
        () => {
          this.status.set(this.coords() ? 'granted' : 'denied');
          resolve(false);
        },
        {
          enableHighAccuracy: false,
          timeout: 8000,
          maximumAge: 300_000
        }
      );
    });
  }

  clearLocation(): void {
    this.coords.set(null);
    this.status.set('idle');
    try {
      if (typeof window !== 'undefined' && window.sessionStorage) {
        window.sessionStorage.removeItem(STORAGE_KEY);
      }
    } catch {
      // Ignore storage errors
    }
  }
}
