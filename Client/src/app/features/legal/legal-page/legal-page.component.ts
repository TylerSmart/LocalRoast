import { Component, computed, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatDividerModule } from '@angular/material/divider';
import { MatIconModule } from '@angular/material/icon';
import { MatMenuModule } from '@angular/material/menu';
import { MatTabsModule } from '@angular/material/tabs';
import { MatToolbarModule } from '@angular/material/toolbar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { APP_BRAND_ICON, APP_BRAND_MARK_SRC, APP_LEGAL, APP_NAME } from '../../../app.branding';
import { AuthService } from '../../../core/services/auth/auth.service';
import { ThemeMode, ThemeService } from '../../../core/services/theme/theme.service';
import { BrandMarkComponent } from '../../../shared/components/brand-mark/brand-mark.component';

export type LegalPageKind = 'about' | 'privacy' | 'terms';

const THEME_ICONS: Record<ThemeMode, string> = {
  light: 'light_mode',
  dark: 'dark_mode',
  system: 'brightness_auto',
};

const THEME_LABELS: Record<ThemeMode, string> = {
  light: 'Light',
  dark: 'Dark',
  system: 'System',
};

@Component({
  imports: [
    RouterLink,
    MatButtonModule,
    MatCardModule,
    MatDividerModule,
    MatIconModule,
    MatMenuModule,
    MatTabsModule,
    MatToolbarModule,
    MatTooltipModule,
    BrandMarkComponent,
  ],
  selector: 'app-legal-page',
  styleUrl: './legal-page.component.scss',
  templateUrl: './legal-page.component.html',
})
export class LegalPageComponent {
  protected readonly appName = APP_NAME;
  protected readonly brandIcon = APP_BRAND_ICON;
  protected readonly brandMarkSrc = APP_BRAND_MARK_SRC;
  protected readonly legal = APP_LEGAL;
  protected readonly authService = inject(AuthService);
  protected readonly themeService = inject(ThemeService);
  private readonly route = inject(ActivatedRoute);

  private readonly routeData = toSignal(this.route.data, {
    initialValue: this.route.snapshot.data,
  });

  protected readonly page = computed<LegalPageKind>(() => {
    const value = this.routeData()['page'];
    return value === 'privacy' || value === 'terms' ? value : 'about';
  });

  protected readonly themeIcon = computed(() => THEME_ICONS[this.themeService.mode()]);
  protected readonly themeLabel = computed(() => THEME_LABELS[this.themeService.mode()]);
}
