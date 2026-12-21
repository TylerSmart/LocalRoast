import { DatePipe } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  OnInit,
  computed,
  inject,
  signal,
} from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSlideToggleModule } from '@angular/material/slide-toggle';
import { MatSnackBar } from '@angular/material/snack-bar';
import { APP_NAME, APP_PUSH_DESCRIPTION } from '../../../app.branding';
import { PushSubscriptionDto } from '../../../core/models/push.models';
import { NotificationService } from '../../../core/services/notification/notification.service';
import {
  PushNotificationService,
  detectDefaultDeviceName,
} from '../../../core/services/push-notification/push-notification.service';
import { PwaService } from '../../../core/services/pwa/pwa.service';

@Component({
  selector: 'app-push-notifications-panel',
  imports: [
    DatePipe,
    ReactiveFormsModule,
    MatButtonModule,
    MatFormFieldModule,
    MatInputModule,
    MatIconModule,
    MatProgressSpinnerModule,
    MatSlideToggleModule,
  ],
  templateUrl: './push-notifications-panel.component.html',
  styleUrl: './push-notifications-panel.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PushNotificationsPanelComponent implements OnInit {
  private readonly fb = inject(FormBuilder);
  private readonly snackBar = inject(MatSnackBar);
  private readonly notificationService = inject(NotificationService, { optional: true });
  protected readonly pushService = inject(PushNotificationService);
  protected readonly pwaService = inject(PwaService);

  protected readonly appName = APP_NAME;
  protected readonly pushDescription = APP_PUSH_DESCRIPTION;
  protected readonly busyDeviceId = signal<string | null>(null);

  protected readonly canRegisterThisDevice = computed(
    () =>
      this.pushService.isSupported() &&
      this.pushService.isServiceWorkerEnabled() &&
      this.pushService.isServerEnabled() &&
      !this.pwaService.isIosInstallable(),
  );

  readonly deviceForm = this.fb.nonNullable.group({
    deviceName: [
      detectDefaultDeviceName(typeof navigator !== 'undefined' ? navigator.userAgent : ''),
      [Validators.required, Validators.maxLength(150)],
    ],
  });

  ngOnInit(): void {
    void this.pushService.loadState();
  }

  async toggleCurrentDevice(): Promise<void> {
    if (this.pushService.isBusy()) {
      return;
    }

    if (this.pushService.isCurrentDeviceSubscribed()) {
      const removed = await this.pushService.disableOnThisDevice();
      if (removed) {
        this.snackBar.open('Push notifications disabled for this device.', 'Close', {
          duration: 3000,
        });
      }
      return;
    }

    const name = this.deviceForm.controls.deviceName.value.trim();
    const enabled = await this.pushService.enableOnThisDevice(name || undefined);
    if (enabled) {
      this.snackBar.open('Push notifications enabled for this device.', 'Close', {
        duration: 3500,
      });
    }
  }

  async sendTest(subscriptionId?: string): Promise<void> {
    const result = await this.pushService.sendTestNotification(subscriptionId);
    if (!result) {
      return;
    }

    if (result.subscriptionsTargeted === 0) {
      this.snackBar.open('No enabled push devices found to notify.', 'Close', { duration: 3500 });
      return;
    }

    if (result.successCount > 0) {
      this.notificationService?.refreshUnreadCountSafe();
      this.snackBar.open(`Sent test push to ${result.successCount} device(s).`, 'Close', {
        duration: 3500,
      });
    } else if (result.expiredRemovedCount > 0) {
      this.snackBar.open(
        'Expired push subscription was automatically removed. Re-enable this device to subscribe again.',
        'Close',
        { duration: 5000 },
      );
    } else {
      const detail = result.attempts[0]?.responseSummary || 'Push delivery failed.';
      this.snackBar.open(`Test failed: ${detail}`, 'Close', { duration: 4500 });
    }
  }

  async toggleSubscriptionEnabled(sub: PushSubscriptionDto, nextEnabled: boolean): Promise<void> {
    this.busyDeviceId.set(sub.id);
    const updated = await this.pushService.updateSubscription(sub.id, {
      deviceName: sub.deviceName,
      isEnabled: nextEnabled,
    });
    this.busyDeviceId.set(null);

    if (updated) {
      this.snackBar.open(
        `${updated.deviceName} ${updated.isEnabled ? 'enabled' : 'paused'}.`,
        'Close',
        { duration: 2500 },
      );
    }
  }

  async deleteSubscription(sub: PushSubscriptionDto): Promise<void> {
    this.busyDeviceId.set(sub.id);
    const deleted = await this.pushService.deleteSubscription(sub.id);
    this.busyDeviceId.set(null);

    if (deleted) {
      this.snackBar.open(`Removed device "${sub.deviceName}".`, 'Close', { duration: 3000 });
    }
  }

  isCurrentDevice(sub: PushSubscriptionDto): boolean {
    const currentHash = this.pushService.currentEndpointHash();
    return Boolean(currentHash && sub.endpointHash === currentHash);
  }
}
