import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatSnackBar } from '@angular/material/snack-bar';
import { provideAnimationsAsync } from '@angular/platform-browser/animations/async';
import { PushSubscriptionDto } from '../../../core/models/push.models';
import { PushNotificationService } from '../../../core/services/push-notification/push-notification.service';
import { PwaService } from '../../../core/services/pwa/pwa.service';
import { PushNotificationsPanelComponent } from './push-notifications-panel.component';

describe('PushNotificationsPanelComponent', () => {
  let component: PushNotificationsPanelComponent;
  let fixture: ComponentFixture<PushNotificationsPanelComponent>;

  const mockIsSupported = signal(true);
  const mockIsServiceWorkerEnabled = signal(true);
  const mockPermission = signal<'default' | 'granted' | 'denied' | 'unsupported'>('default');
  const mockIsServerEnabled = signal(true);
  const mockSubscriptions = signal<PushSubscriptionDto[]>([]);
  const mockCurrentEndpointHash = signal<string | null>(null);
  const mockCurrentDeviceSubscription = signal<PushSubscriptionDto | null>(null);
  const mockIsCurrentDeviceSubscribed = signal(false);
  const mockIsLoading = signal(false);
  const mockIsBusy = signal(false);
  const mockErrorMessage = signal<string | null>(null);

  let mockPushService: {
    isSupported: ReturnType<typeof mockIsSupported.asReadonly>;
    isServiceWorkerEnabled: ReturnType<typeof mockIsServiceWorkerEnabled.asReadonly>;
    permission: ReturnType<typeof mockPermission.asReadonly>;
    isServerEnabled: ReturnType<typeof mockIsServerEnabled.asReadonly>;
    subscriptions: ReturnType<typeof mockSubscriptions.asReadonly>;
    currentEndpointHash: ReturnType<typeof mockCurrentEndpointHash.asReadonly>;
    currentDeviceSubscription: ReturnType<typeof mockCurrentDeviceSubscription.asReadonly>;
    isCurrentDeviceSubscribed: ReturnType<typeof mockIsCurrentDeviceSubscribed.asReadonly>;
    isLoading: ReturnType<typeof mockIsLoading.asReadonly>;
    isBusy: ReturnType<typeof mockIsBusy.asReadonly>;
    errorMessage: ReturnType<typeof mockErrorMessage.asReadonly>;
    loadState: ReturnType<typeof vi.fn>;
    enableOnThisDevice: ReturnType<typeof vi.fn>;
    disableOnThisDevice: ReturnType<typeof vi.fn>;
    updateSubscription: ReturnType<typeof vi.fn>;
    deleteSubscription: ReturnType<typeof vi.fn>;
    sendTestNotification: ReturnType<typeof vi.fn>;
  };

  const mockIsIosInstallable = signal(false);
  let mockPwaService: {
    isIosInstallable: ReturnType<typeof mockIsIosInstallable.asReadonly>;
    promptInstall: ReturnType<typeof vi.fn>;
  };

  let mockSnackBar: { open: ReturnType<typeof vi.fn> };

  beforeEach(async () => {
    mockIsSupported.set(true);
    mockIsServiceWorkerEnabled.set(true);
    mockPermission.set('default');
    mockIsServerEnabled.set(true);
    mockSubscriptions.set([]);
    mockCurrentEndpointHash.set(null);
    mockCurrentDeviceSubscription.set(null);
    mockIsCurrentDeviceSubscribed.set(false);
    mockIsLoading.set(false);
    mockIsBusy.set(false);
    mockErrorMessage.set(null);
    mockIsIosInstallable.set(false);

    mockPushService = {
      isSupported: mockIsSupported.asReadonly(),
      isServiceWorkerEnabled: mockIsServiceWorkerEnabled.asReadonly(),
      permission: mockPermission.asReadonly(),
      isServerEnabled: mockIsServerEnabled.asReadonly(),
      subscriptions: mockSubscriptions.asReadonly(),
      currentEndpointHash: mockCurrentEndpointHash.asReadonly(),
      currentDeviceSubscription: mockCurrentDeviceSubscription.asReadonly(),
      isCurrentDeviceSubscribed: mockIsCurrentDeviceSubscribed.asReadonly(),
      isLoading: mockIsLoading.asReadonly(),
      isBusy: mockIsBusy.asReadonly(),
      errorMessage: mockErrorMessage.asReadonly(),
      loadState: vi.fn().mockResolvedValue(undefined),
      enableOnThisDevice: vi.fn().mockResolvedValue(true),
      disableOnThisDevice: vi.fn().mockResolvedValue(true),
      updateSubscription: vi.fn().mockResolvedValue(null),
      deleteSubscription: vi.fn().mockResolvedValue(true),
      sendTestNotification: vi.fn().mockResolvedValue({
        subscriptionsTargeted: 1,
        successCount: 1,
        failureCount: 0,
        expiredRemovedCount: 0,
        attempts: [],
      }),
    };

    mockPwaService = {
      isIosInstallable: mockIsIosInstallable.asReadonly(),
      promptInstall: vi.fn(),
    };

    mockSnackBar = {
      open: vi.fn(),
    };

    await TestBed.configureTestingModule({
      imports: [PushNotificationsPanelComponent],
      providers: [
        provideAnimationsAsync(),
        { provide: PushNotificationService, useValue: mockPushService },
        { provide: PwaService, useValue: mockPwaService },
        { provide: MatSnackBar, useValue: mockSnackBar },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(PushNotificationsPanelComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('loads push state on init and renders empty device list', () => {
    expect(component).toBeTruthy();
    expect(mockPushService.loadState).toHaveBeenCalledTimes(1);
    expect(fixture.nativeElement.textContent).toContain(
      'No push notification devices registered yet',
    );
  });

  it('shows iOS Home Screen installation banner when isIosInstallable is true', () => {
    mockIsIosInstallable.set(true);
    fixture.detectChanges();

    const hint = fixture.nativeElement.querySelector('[data-testid="ios-push-install-hint"]');
    expect(hint).toBeTruthy();
    expect(hint.textContent).toContain('Home Screen');
  });

  it('enables push on this device with entered device name', async () => {
    component.deviceForm.controls.deviceName.setValue('Kitchen Tablet');
    await component.toggleCurrentDevice();

    expect(mockPushService.enableOnThisDevice).toHaveBeenCalledWith('Kitchen Tablet');
    expect(mockSnackBar.open).toHaveBeenCalled();
  });

  it('renders registered devices and supports test and delete actions', async () => {
    const sub: PushSubscriptionDto = {
      id: 'sub-1',
      deviceName: 'Pixel Phone',
      endpointHost: 'push.example.com',
      endpointHash: 'hash-1',
      isEnabled: true,
      lastDeliveredAt: '2026-12-11T12:00:00Z',
      lastDeliveryStatus: 'Simulated 201 Created',
      createdAt: '2026-12-11T10:00:00Z',
      modifiedAt: '2026-12-11T12:00:00Z',
    };
    mockSubscriptions.set([sub]);
    mockCurrentEndpointHash.set('hash-1');
    fixture.detectChanges();

    const row = fixture.nativeElement.querySelector('[data-testid="push-device-row"]');
    expect(row).toBeTruthy();
    expect(row.textContent).toContain('Pixel Phone');
    expect(row.textContent).toContain('This Device');

    await component.sendTest(sub.id);
    expect(mockPushService.sendTestNotification).toHaveBeenCalledWith('sub-1');

    await component.deleteSubscription(sub);
    expect(mockPushService.deleteSubscription).toHaveBeenCalledWith('sub-1');
  });
});
