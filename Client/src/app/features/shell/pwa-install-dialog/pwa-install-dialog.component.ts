import { Component, inject } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatIconModule } from '@angular/material/icon';
import {
  APP_BRAND_ICON,
  APP_BRAND_MARK_SRC,
  APP_NAME,
  APP_PWA_SUBTITLE,
} from '../../../app.branding';

@Component({
  selector: 'app-pwa-install-dialog',
  imports: [MatDialogModule, MatButtonModule, MatIconModule],
  templateUrl: './pwa-install-dialog.component.html',
  styleUrl: './pwa-install-dialog.component.scss',
})
export class PwaInstallDialogComponent {
  protected readonly appName = APP_NAME;
  protected readonly brandIcon = APP_BRAND_ICON;
  protected readonly brandMarkSrc = APP_BRAND_MARK_SRC;
  protected readonly pwaSubtitle = APP_PWA_SUBTITLE;
  private readonly dialogRef = inject(MatDialogRef<PwaInstallDialogComponent>);

  close(): void {
    this.dialogRef.close();
  }
}
