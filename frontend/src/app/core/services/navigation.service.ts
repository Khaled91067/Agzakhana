import { Location } from '@angular/common';
import { Injectable, inject } from '@angular/core';
import { NavigationEnd, NavigationStart, Router } from '@angular/router';

@Injectable({
  providedIn: 'root'
})
export class NavigationService {
  private readonly router = inject(Router);
  private readonly location = inject(Location);

  private readonly historyStack: string[] = [];
  private lastTriggerWasPopstate = false;

  constructor() {
    this.router.events.subscribe((event) => {
      if (event instanceof NavigationStart) {
        this.lastTriggerWasPopstate = event.navigationTrigger === 'popstate';
      } else if (event instanceof NavigationEnd) {
        if (this.lastTriggerWasPopstate) {
          if (this.historyStack.length > 1) {
            this.historyStack.pop();
          }
          if (this.historyStack.length === 0) {
            this.historyStack.push(event.urlAfterRedirects);
          }
        } else if (this.historyStack[this.historyStack.length - 1] !== event.urlAfterRedirects) {
          this.historyStack.push(event.urlAfterRedirects);
        }
        this.lastTriggerWasPopstate = false;
      }
    });
  }

  goBack(): void {
    if (this.historyStack.length > 1) {
      this.location.back();
    } else {
      void this.router.navigateByUrl('/');
    }
  }
}
