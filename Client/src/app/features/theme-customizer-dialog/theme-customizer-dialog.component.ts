import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatIconModule } from '@angular/material/icon';
import { MatTabsModule } from '@angular/material/tabs';
import { MatTooltipModule } from '@angular/material/tooltip';
import {
  APP_NAME,
  APP_PREVIEW_BODY,
  APP_PREVIEW_CHIP,
  APP_PREVIEW_HEADING,
  APP_PREVIEW_PRIMARY_ICON,
  APP_PREVIEW_PRIMARY_LABEL,
  APP_PREVIEW_SECONDARY_ICON,
  APP_PREVIEW_SECONDARY_LABEL,
} from '../../app.branding';
import {
  COLOR_PALETTES,
  FONT_OPTIONS,
  ThemeMode,
  ThemeService,
} from '../../core/services/theme/theme.service';

@Component({
  selector: 'app-theme-customizer-dialog',
  imports: [MatDialogModule, MatButtonModule, MatIconModule, MatTooltipModule, MatTabsModule],
  templateUrl: './theme-customizer-dialog.component.html',
  styleUrl: './theme-customizer-dialog.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ThemeCustomizerDialogComponent {
  readonly appName = APP_NAME;
  readonly previewHeading = APP_PREVIEW_HEADING;
  readonly previewChip = APP_PREVIEW_CHIP;
  readonly previewBody = APP_PREVIEW_BODY;
  readonly previewPrimaryIcon = APP_PREVIEW_PRIMARY_ICON;
  readonly previewPrimaryLabel = APP_PREVIEW_PRIMARY_LABEL;
  readonly previewSecondaryIcon = APP_PREVIEW_SECONDARY_ICON;
  readonly previewSecondaryLabel = APP_PREVIEW_SECONDARY_LABEL;
  readonly themeService = inject(ThemeService);
  private readonly dialogRef = inject(MatDialogRef<ThemeCustomizerDialogComponent>);

  readonly palettes = COLOR_PALETTES;
  readonly fonts = FONT_OPTIONS;

  setMode(mode: ThemeMode): void {
    this.themeService.setMode(mode);
  }

  setPrimary(id: string): void {
    this.themeService.setPrimaryPalette(id);
  }

  setSecondary(id: string): void {
    this.themeService.setSecondaryPalette(id);
  }

  setTertiary(id: string): void {
    this.themeService.setTertiaryPalette(id);
  }

  setFont(id: string): void {
    this.themeService.setFontFamily(id);
  }

  resetDefaults(): void {
    this.themeService.resetDefaults();
  }

  close(): void {
    this.dialogRef.close();
  }
}
