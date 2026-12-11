import { HttpClient } from '@angular/common/http';
import { DestroyRef, Service, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Router } from '@angular/router';
import { SwPush } from '@angular/service-worker';
import { catchError, firstValueFrom, forkJoin, from, of, take, timeout } from 'rxjs';
import { apiErrorMessage } from '../../api/api-error';
import { apiUrl } from '../../api/api-url';
import {
  PushConfigDto,
  PushDispatchResultDto,
  PushSubscriptionDto,
  RegisterPushSubscriptionRequest,
  UpdatePushSubscriptionRequest,
} from '../../models/push.models';

export type BrowserNotificationPermissionState = NotificationPermission | 'unsupported';

export function detectDefaultDeviceName(userAgent: string): string {
  const ua = userAgent || '';

  let browser = 'Browser';
  if (/Edg\//i.test(ua)) {
    browser = 'Edge';
  } else if (/OPR\//i.test(ua) || /Opera/i.test(ua)) {
    browser = 'Opera';
  } else if (/Firefox\//i.test(ua) || /FxiOS/i.test(ua)) {
    browser = 'Firefox';
  } else if (/Chrome\//i.test(ua) || /CriOS/i.test(ua)) {
    browser = 'Chrome';
  } else if (/Safari\//i.test(ua)) {
    browser = 'Safari';
  }

  let os = '';
  if (/iPhone/i.test(ua)) {
    os = 'iPhone';
  } else if (/iPad/i.test(ua)) {
    os = 'iPad';
  } else if (/Android/i.test(ua)) {
    os = 'Android';
  } else if (/Windows/i.test(ua)) {
    os = 'Windows';
  } else if (/Macintosh|Mac OS X/i.test(ua)) {
    os = 'macOS';
  } else if (/Linux/i.test(ua)) {
    os = 'Linux';
  }

  return os ? `${browser} on ${os}` : browser;
}

function base64UrlToUint8Array(base64Url: string): Uint8Array<ArrayBuffer> {
  const padded = base64Url.replace(/-/g, '+').replace(/_/g, '/');
  const padding = '='.repeat((4 - (padded.length % 4)) % 4);
  const raw = atob(padded + padding);
  const bytes = new Uint8Array(new ArrayBuffer(raw.length));
  for (let i = 0; i < raw.length; i++) {
    bytes[i] = raw.charCodeAt(i);
  }
  return bytes;
}

function arrayBufferToBase64Url(buffer: ArrayBuffer): string {
  const bytes = new Uint8Array(buffer);
  let binary = '';
  for (const byte of bytes) {
    binary += String.fromCharCode(byte);
  }
  return btoa(binary).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
}

async function sha256Hex(value: string): Promise<string | null> {
  if (
    typeof crypto === 'undefined' ||
    typeof crypto.subtle?.digest !== 'function' ||
    typeof TextEncoder === 'undefined'
  ) {
    return null;
  }

  try {
    const digest = await crypto.subtle.digest('SHA-256', new TextEncoder().encode(value));
    return Array.from(new Uint8Array(digest))
      .map((b) => b.toString(16).padStart(2, '0'))
      .join('');
  } catch {
    return null;
  }
}

@Service()
export class PushNotificationService {
  private readonly http = inject(HttpClient);
  private readonly swPush = inject(SwPush, { optional: true });
  private readonly router = inject(Router, { optional: true });
  private readonly destroyRef = inject(DestroyRef);

  private readonly permissionState = signal<BrowserNotificationPermissionState>(
    this.readPermission(),
  );
  private readonly isServerEnabledState = signal<boolean>(true);
  private readonly vapidPublicKeyState = signal<string>('');
  private readonly subscriptionsState = signal<PushSubscriptionDto[]>([]);
  private readonly currentEndpointHashState = signal<string | null>(null);
  private readonly isLoadingState = signal<boolean>(false);
  private readonly isBusyState = signal<boolean>(false);
  private readonly errorMessageState = signal<string | null>(null);

  private currentBrowserEndpoint: string | null = null;

  readonly isSupported = computed(
    () =>
      typeof window !== 'undefined' &&
      typeof Notification !== 'undefined' &&
      typeof navigator !== 'undefined' &&
      'serviceWorker' in navigator,
  );
  readonly isServiceWorkerEnabled = computed(() => Boolean(this.swPush?.isEnabled));
  readonly permission = this.permissionState.asReadonly();
  readonly isServerEnabled = this.isServerEnabledState.asReadonly();
  readonly vapidPublicKey = this.vapidPublicKeyState.asReadonly();
  readonly subscriptions = this.subscriptionsState.asReadonly();
  readonly currentEndpointHash = this.currentEndpointHashState.asReadonly();
  readonly currentDeviceSubscription = computed(() => {
    const hash = this.currentEndpointHashState();
    if (!hash) {
      return null;
    }
    return this.subscriptionsState().find((s) => s.endpointHash === hash) ?? null;
  });
  readonly isCurrentDeviceSubscribed = computed(() => this.currentDeviceSubscription() !== null);
  readonly isLoading = this.isLoadingState.asReadonly();
  readonly isBusy = this.isBusyState.asReadonly();
  readonly errorMessage = this.errorMessageState.asReadonly();

  constructor() {
    this.initServiceWorkerListeners();
  }

  async loadState(): Promise<void> {
    this.permissionState.set(this.readPermission());
    this.isLoadingState.set(true);
    this.errorMessageState.set(null);

    try {
      const [config, subs] = await firstValueFrom(
        forkJoin([
          this.http.get<PushConfigDto>(apiUrl('/push/config')),
          this.http
            .get<PushSubscriptionDto[]>(apiUrl('/push/subscriptions'))
            .pipe(catchError(() => of([] as PushSubscriptionDto[]))),
        ]),
      );

      this.isServerEnabledState.set(config.enabled);
      this.vapidPublicKeyState.set(config.publicKey);
      this.subscriptionsState.set(subs);
      void this.syncCurrentBrowserEndpoint();
    } catch (err) {
      this.errorMessageState.set(
        apiErrorMessage(err, 'Failed to load push notification settings.'),
      );
    } finally {
      this.isLoadingState.set(false);
    }
  }

  async enableOnThisDevice(deviceName?: string): Promise<boolean> {
    this.permissionState.set(this.readPermission());
    this.errorMessageState.set(null);

    if (!this.isSupported()) {
      this.errorMessageState.set('This browser does not support Web Push notifications.');
      return false;
    }

    if (!this.swPush?.isEnabled) {
      this.errorMessageState.set(
        'Push registration requires an active service worker (available in production PWA builds).',
      );
      return false;
    }

    this.isBusyState.set(true);
    try {
      if (!this.vapidPublicKeyState()) {
        const config = await firstValueFrom(this.http.get<PushConfigDto>(apiUrl('/push/config')));
        this.isServerEnabledState.set(config.enabled);
        this.vapidPublicKeyState.set(config.publicKey);
      }

      if (!this.isServerEnabledState() || !this.vapidPublicKeyState()) {
        this.errorMessageState.set('Web Push notifications are disabled on this server.');
        return false;
      }

      const browserSub = await this.requestBrowserPushSubscription(this.vapidPublicKeyState());
      this.permissionState.set(this.readPermission());

      const payload = this.buildRegisterRequest(browserSub, deviceName);
      if (!payload) {
        this.errorMessageState.set('Browser returned an incomplete Web Push subscription.');
        return false;
      }

      const saved = await firstValueFrom(
        this.http.post<PushSubscriptionDto>(apiUrl('/push/subscriptions'), payload),
      );
      this.currentBrowserEndpoint = payload.endpoint;
      this.currentEndpointHashState.set(saved.endpointHash);
      this.upsertSubscriptionInList(saved);
      return true;
    } catch (err) {
      this.permissionState.set(this.readPermission());
      if (this.permissionState() === 'denied') {
        this.errorMessageState.set(
          'Notification permission was blocked. Allow notifications in your browser site settings and try again.',
        );
      } else {
        this.errorMessageState.set(
          apiErrorMessage(err, 'Failed to enable push notifications on this device.'),
        );
      }
      return false;
    } finally {
      this.isBusyState.set(false);
    }
  }

  async disableOnThisDevice(): Promise<boolean> {
    this.errorMessageState.set(null);
    this.isBusyState.set(true);

    try {
      const currentSub = this.currentDeviceSubscription();
      const endpoint = this.currentBrowserEndpoint;

      if (this.swPush?.isEnabled) {
        try {
          await this.swPush.unsubscribe();
        } catch {
          // Browser subscription may already be absent
        }
      }

      if (endpoint) {
        await firstValueFrom(
          this.http.post<void>(apiUrl('/push/subscriptions/unsubscribe'), { endpoint }),
        );
      } else if (currentSub) {
        await firstValueFrom(
          this.http.delete<void>(apiUrl(`/push/subscriptions/${currentSub.id}`)),
        );
      }

      this.currentBrowserEndpoint = null;
      const hash = this.currentEndpointHashState();
      this.currentEndpointHashState.set(null);

      if (currentSub) {
        this.subscriptionsState.update((list) => list.filter((s) => s.id !== currentSub.id));
      } else if (hash) {
        this.subscriptionsState.update((list) => list.filter((s) => s.endpointHash !== hash));
      }

      return true;
    } catch (err) {
      this.errorMessageState.set(
        apiErrorMessage(err, 'Failed to disable push notifications on this device.'),
      );
      return false;
    } finally {
      this.isBusyState.set(false);
    }
  }

  async updateSubscription(
    id: string,
    request: UpdatePushSubscriptionRequest,
  ): Promise<PushSubscriptionDto | null> {
    this.errorMessageState.set(null);
    try {
      const updated = await firstValueFrom(
        this.http.put<PushSubscriptionDto>(apiUrl(`/push/subscriptions/${id}`), request),
      );
      this.upsertSubscriptionInList(updated);
      return updated;
    } catch (err) {
      this.errorMessageState.set(apiErrorMessage(err, 'Failed to update device settings.'));
      return null;
    }
  }

  async deleteSubscription(id: string): Promise<boolean> {
    this.errorMessageState.set(null);
    const isCurrentDevice = this.currentDeviceSubscription()?.id === id;

    try {
      await firstValueFrom(this.http.delete<void>(apiUrl(`/push/subscriptions/${id}`)));
      this.subscriptionsState.update((list) => list.filter((s) => s.id !== id));

      if (isCurrentDevice) {
        this.currentBrowserEndpoint = null;
        this.currentEndpointHashState.set(null);
        if (this.swPush?.isEnabled) {
          void this.swPush.unsubscribe().catch(() => undefined);
        }
      }
      return true;
    } catch (err) {
      this.errorMessageState.set(apiErrorMessage(err, 'Failed to remove push device.'));
      return false;
    }
  }

  async sendTestNotification(subscriptionId?: string): Promise<PushDispatchResultDto | null> {
    this.errorMessageState.set(null);
    this.isBusyState.set(true);
    try {
      const query = subscriptionId ? `?subscriptionId=${encodeURIComponent(subscriptionId)}` : '';
      const result = await firstValueFrom(
        this.http.post<PushDispatchResultDto>(apiUrl(`/push/test${query}`), {}),
      );

      const subs = await firstValueFrom(
        this.http
          .get<PushSubscriptionDto[]>(apiUrl('/push/subscriptions'))
          .pipe(catchError(() => of(this.subscriptionsState()))),
      );
      this.subscriptionsState.set(subs);
      return result;
    } catch (err) {
      this.errorMessageState.set(apiErrorMessage(err, 'Failed to send test push notification.'));
      return null;
    } finally {
      this.isBusyState.set(false);
    }
  }

  async requestNotificationPermission(): Promise<BrowserNotificationPermissionState> {
    if (typeof Notification === 'undefined') {
      this.permissionState.set('unsupported');
      return 'unsupported';
    }

    try {
      const result = await Notification.requestPermission();
      this.permissionState.set(result);
      return result;
    } catch {
      const current = this.readPermission();
      this.permissionState.set(current);
      return current;
    }
  }

  async unsubscribeCurrentDeviceOnLogout(authToken?: string | null): Promise<void> {
    let endpoint = this.currentBrowserEndpoint;

    if (!endpoint) {
      const sub = await this.resolveCurrentBrowserSubscription();
      endpoint = sub?.endpoint ?? null;
    }

    if (endpoint && authToken) {
      this.http
        .post<void>(
          apiUrl('/push/subscriptions/unsubscribe'),
          { endpoint },
          { headers: { Authorization: `Bearer ${authToken}` } },
        )
        .subscribe({ error: () => undefined });
    }

    if (this.swPush?.isEnabled) {
      try {
        await this.swPush.unsubscribe();
      } catch {
        // Non-fatal during logout
      }
    }

    this.currentBrowserEndpoint = null;
    this.currentEndpointHashState.set(null);
    this.subscriptionsState.set([]);
  }

  private initServiceWorkerListeners(): void {
    if (!this.swPush) {
      return;
    }

    if (this.swPush.isEnabled) {
      this.swPush.subscription.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((sub) => {
        void this.applyBrowserSubscriptionEndpoint(sub?.endpoint ?? null);
      });

      this.swPush.pushSubscriptionChanges
        .pipe(takeUntilDestroyed(this.destroyRef))
        .subscribe((change) => {
          const next = change.newSubscription;
          if (!next) {
            void this.applyBrowserSubscriptionEndpoint(null);
            return;
          }

          const payload = this.buildRegisterRequest(next);
          if (!payload) {
            return;
          }

          this.http
            .post<PushSubscriptionDto>(apiUrl('/push/subscriptions'), payload)
            .pipe(catchError(() => of(null)))
            .subscribe((saved) => {
              if (saved) {
                this.currentBrowserEndpoint = payload.endpoint;
                this.currentEndpointHashState.set(saved.endpointHash);
                this.upsertSubscriptionInList(saved);
              }
            });
        });
    }

    this.swPush.notificationClicks.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((event) => {
      const data = event.notification?.data as { url?: unknown } | undefined;
      const targetUrl = typeof data?.url === 'string' ? data.url.trim() : '';
      if (targetUrl.startsWith('/')) {
        void this.router?.navigateByUrl(targetUrl);
      }
    });
  }

  private async syncCurrentBrowserEndpoint(): Promise<void> {
    try {
      const sub = await this.resolveCurrentBrowserSubscription();
      await this.applyBrowserSubscriptionEndpoint(sub?.endpoint ?? null);
    } catch {
      // Non-fatal
    }
  }

  private async resolveCurrentBrowserSubscription(
    timeoutMs = 1500,
  ): Promise<PushSubscription | null> {
    const hasSwController =
      typeof navigator !== 'undefined' && Boolean(navigator.serviceWorker?.controller);

    if (this.swPush?.isEnabled && hasSwController) {
      try {
        return await firstValueFrom(
          this.swPush.subscription.pipe(take(1), timeout({ first: timeoutMs })),
        );
      } catch {
        // Fall through to navigator.serviceWorker registration lookup if NgswCommChannel hasn't emitted.
      }
    }

    if (
      typeof navigator !== 'undefined' &&
      typeof navigator.serviceWorker?.getRegistration === 'function'
    ) {
      try {
        const registration = await navigator.serviceWorker.getRegistration();
        return (await registration?.pushManager?.getSubscription?.()) ?? null;
      } catch {
        return null;
      }
    }

    return null;
  }

  private async requestBrowserPushSubscription(serverPublicKey: string): Promise<PushSubscription> {
    if (
      typeof navigator !== 'undefined' &&
      navigator.serviceWorker &&
      !navigator.serviceWorker.controller &&
      typeof navigator.serviceWorker.getRegistration === 'function'
    ) {
      const registration =
        (await navigator.serviceWorker.getRegistration()) ??
        (await Promise.race([
          navigator.serviceWorker.ready,
          new Promise<null>((resolve) => setTimeout(() => resolve(null), 4000)),
        ]));
      if (registration?.pushManager) {
        return await registration.pushManager.subscribe({
          userVisibleOnly: true,
          applicationServerKey: base64UrlToUint8Array(serverPublicKey),
        });
      }
    }

    return await firstValueFrom(
      from(this.swPush!.requestSubscription({ serverPublicKey })).pipe(timeout({ first: 15000 })),
    );
  }

  private async applyBrowserSubscriptionEndpoint(endpoint: string | null): Promise<void> {
    this.currentBrowserEndpoint = endpoint;
    if (!endpoint) {
      this.currentEndpointHashState.set(null);
      return;
    }
    this.currentEndpointHashState.set(await sha256Hex(endpoint));
  }

  private buildRegisterRequest(
    subscription: PushSubscription,
    explicitDeviceName?: string,
  ): RegisterPushSubscriptionRequest | null {
    const endpoint = subscription.endpoint?.trim();
    if (!endpoint) {
      return null;
    }

    const json = typeof subscription.toJSON === 'function' ? subscription.toJSON() : undefined;
    let p256dh = json?.keys?.['p256dh'] ?? '';
    let auth = json?.keys?.['auth'] ?? '';

    if ((!p256dh || !auth) && typeof subscription.getKey === 'function') {
      const p256Buf = subscription.getKey('p256dh');
      const authBuf = subscription.getKey('auth');
      if (p256Buf) {
        p256dh = arrayBufferToBase64Url(p256Buf);
      }
      if (authBuf) {
        auth = arrayBufferToBase64Url(authBuf);
      }
    }

    if (!p256dh || !auth) {
      return null;
    }

    const userAgent = typeof navigator !== 'undefined' ? navigator.userAgent : '';
    const deviceName = explicitDeviceName?.trim() || detectDefaultDeviceName(userAgent);

    return {
      endpoint,
      p256dh,
      auth,
      deviceName,
      userAgent: userAgent || null,
    };
  }

  private upsertSubscriptionInList(saved: PushSubscriptionDto): void {
    this.subscriptionsState.update((list) => [saved, ...list.filter((s) => s.id !== saved.id)]);
  }

  private readPermission(): BrowserNotificationPermissionState {
    if (typeof Notification === 'undefined') {
      return 'unsupported';
    }
    return Notification.permission;
  }
}
