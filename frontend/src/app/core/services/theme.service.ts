import { Injectable, signal } from '@angular/core';

@Injectable({
  providedIn: 'root'
})
export class ThemeService {
  private static readonly StorageKey = 'agzakhana-theme';

  readonly isDark = signal<boolean>(this.resolveInitialTheme());

  constructor() {
    this.applyTheme(this.isDark());
  }

  toggle(): void {
    this.setDark(!this.isDark());
  }

  setDark(dark: boolean): void {
    this.isDark.set(dark);
    this.applyTheme(dark);
    try {
      localStorage.setItem(ThemeService.StorageKey, dark ? 'dark' : 'light');
    } catch {
      // Ignore storage access errors
    }
  }

  private resolveInitialTheme(): boolean {
    try {
      const stored = localStorage.getItem(ThemeService.StorageKey);
      if (stored === 'dark') {
        return true;
      }
      if (stored === 'light') {
        return false;
      }
    } catch {
      // Ignore storage access errors
    }

    if (typeof window !== 'undefined' && typeof window.matchMedia === 'function') {
      return window.matchMedia('(prefers-color-scheme: dark)').matches;
    }

    return false;
  }

  private applyTheme(dark: boolean): void {
    if (typeof document === 'undefined') {
      return;
    }
    document.documentElement.classList.toggle('dark', dark);
  }
}
