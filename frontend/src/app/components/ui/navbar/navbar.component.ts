import { CommonModule } from '@angular/common';
import { Component, inject, input, output } from '@angular/core';
import { I18nService } from '../../../core/services/i18n.service';

@Component({
  selector: 'app-navbar',
  standalone: true,
  imports: [CommonModule],
  templateUrl: './navbar.component.html'
})
export class NavbarComponent {
  readonly i18n = inject(I18nService);

  readonly isDark = input<boolean>(false);
  readonly cartCount = input.required<number>();

  readonly brandClick = output<void>();
  readonly toggleTheme = output<void>();
  readonly openTriage = output<void>();
  readonly openScanner = output<void>();
  readonly openCart = output<void>();
}
