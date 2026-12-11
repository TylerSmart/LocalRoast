import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';
import { SwPush } from '@angular/service-worker';
import { BehaviorSubject, Subject } from 'rxjs';
import { PushSubscriptionDto } from '../../models/push.models';
import { PushNotificationService, detectDefaultDeviceName } from './push-notification.service';

describe('PushNotificationService', () => {
  let service: PushNotificationService;
  let httpMock: HttpTestingController;
  let mockRouter: { navigateByUrl: ReturnType<typeof vi.fn> };
  let subscription$: BehaviorSubject<PushSubscription | null>;
  let notificationClicks$: Subject<{
    action: string;
    notification: NotificationOptions & { title: string };
  }>;
  let pushSubscriptionChanges$: Subject<{
    oldSubscription: PushSubscription | null;
    newSubscription: PushSubscription | null;
  }>;
  let mockSwPush: {
    isEnabled: boolean;
    subscription: BehaviorSubject<PushSubscription | null>;
    notificationClicks: Subject<{
      action: string;
      notification: NotificationOptions & { title: string };
    }>;
    pushSubscriptionChanges: Subject<{
      oldSubscription: PushSubscription | null;
      newSubscription: PushSubscription | null;
    }>;
    requestSubscription: ReturnType<typeof vi.fn>;
    unsubscribe: ReturnType<typeof vi.fn>;
  };

  function createFakeBrowserSubscription(
    endpoint = 'https://push.example.com/sub/abc',
  ): PushSubscription {
    return {
      endpoint,
      expirationTime: null,
      options: {} as PushSubscriptionOptions,
      getKey: vi.fn().mockReturnValue(null),
      toJSON: vi.fn().mockReturnValue({
        endpoint,
        keys: {
          p256dh:
            'BCVxsr7N_eNgVRqvHtD0zTZsEc6-VV-JvLexhqUzORcxaOzi6-AYWXvTBHm4bjyPjs7Vd8pZGH6SRpkNtoIAiw4',
          auth: 'BTBZMqHH6r4Tts7J_aSIgg',
        },
      }),
      unsubscribe: vi.fn().mockResolvedValue(true),
    } as unknown as PushSubscription;
  }

  beforeEach(() => {
    subscription$ = new BehaviorSubject<PushSubscription | null>(null);
    notificationClicks$ = new Subject();
    pushSubscriptionChanges$ = new Subject();
    mockRouter = { navigateByUrl: vi.fn().mockResolvedValue(true) };
    mockSwPush = {
      isEnabled: true,
      subscription: subscription$,
      notificationClicks: notificationClicks$,
      pushSubscriptionChanges: pushSubscriptionChanges$,
      requestSubscription: vi.fn(),
      unsubscribe: vi.fn().mockResolvedValue(undefined),
    };

    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        PushNotificationService,
        { provide: SwPush, useValue: mockSwPush },
        { provide: Router, useValue: mockRouter },
      ],
    });

    service = TestBed.inject(PushNotificationService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
    vi.restoreAllMocks();
  });

  it('detects friendly device names from user agents', () => {
    expect(
      detectDefaultDeviceName(
        'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/130.0.0.0 Safari/537.36',
      ),
    ).toBe('Chrome on Windows');
    expect(
      detectDefaultDeviceName(
        'Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) AppleWebKit/605.1.15 Version/18.0 Mobile/15E148 Safari/604.1',
      ),
    ).toBe('Safari on iPhone');
    expect(
      detectDefaultDeviceName(
        'Mozilla/5.0 (Windows NT 10.0; Win64; x64) Chrome/130.0.0.0 Safari/537.36 Edg/130.0.0.0',
      ),
    ).toBe('Edge on Windows');
  });

  it('loads server config and existing subscriptions', async () => {
    const subs: PushSubscriptionDto[] = [
      {
        id: 'sub-1',
        deviceName: 'Chrome on Windows',
        endpointHost: 'push.example.com',
        endpointHash: 'hash-1',
        isEnabled: true,
        lastDeliveredAt: null,
        lastDeliveryStatus: null,
        createdAt: '2026-12-11T00:00:00Z',
        modifiedAt: '2026-12-11T00:00:00Z',
      },
    ];

    const promise = service.loadState();
    const cfgReq = httpMock.expectOne('/api/push/config');
    const subsReq = httpMock.expectOne('/api/push/subscriptions');
    cfgReq.flush({ enabled: true, publicKey: 'VAPID_PUB_KEY' });
    subsReq.flush(subs);
    await promise;

    expect(service.isServerEnabled()).toBe(true);
    expect(service.vapidPublicKey()).toBe('VAPID_PUB_KEY');
    expect(service.subscriptions()).toEqual(subs);
  });

  it('subscribes current browser via SwPush and registers with backend', async () => {
    const originalNotification = globalThis.Notification;
    const originalServiceWorker = navigator.serviceWorker;
    Object.defineProperty(globalThis, 'Notification', {
      value: { permission: 'granted', requestPermission: vi.fn() },
      configurable: true,
    });
    Object.defineProperty(navigator, 'serviceWorker', {
      value: {},
      configurable: true,
    });

    try {
      const loadPromise = service.loadState();
      httpMock.expectOne('/api/push/config').flush({ enabled: true, publicKey: 'VAPID_PUB_KEY' });
      httpMock.expectOne('/api/push/subscriptions').flush([]);
      await loadPromise;

      const fakeBrowserSub = createFakeBrowserSubscription();
      mockSwPush.requestSubscription.mockResolvedValue(fakeBrowserSub);

      const enablePromise = service.enableOnThisDevice('My Desktop');
      let postReq: ReturnType<typeof httpMock.expectOne> | undefined;
      await vi.waitFor(() => {
        postReq = httpMock.expectOne('/api/push/subscriptions');
      });

      expect(postReq!.request.method).toBe('POST');
      expect(postReq!.request.body.deviceName).toBe('My Desktop');
      expect(postReq!.request.body.endpoint).toBe('https://push.example.com/sub/abc');

      const savedDto: PushSubscriptionDto = {
        id: 'sub-new',
        deviceName: 'My Desktop',
        endpointHost: 'push.example.com',
        endpointHash: 'hash-abc',
        isEnabled: true,
        lastDeliveredAt: null,
        lastDeliveryStatus: null,
        createdAt: '2026-12-11T00:00:00Z',
        modifiedAt: '2026-12-11T00:00:00Z',
      };
      postReq!.flush(savedDto);

      const result = await enablePromise;
      expect(result).toBe(true);
      expect(mockSwPush.requestSubscription).toHaveBeenCalledWith({
        serverPublicKey: 'VAPID_PUB_KEY',
      });
      expect(service.isCurrentDeviceSubscribed()).toBe(true);
      expect(service.subscriptions()).toHaveLength(1);
      expect(service.subscriptions()[0].id).toBe('sub-new');
    } finally {
      if (originalNotification === undefined) {
        delete (globalThis as Record<string, unknown>)['Notification'];
      } else {
        Object.defineProperty(globalThis, 'Notification', {
          value: originalNotification,
          configurable: true,
        });
      }
      if (originalServiceWorker === undefined) {
        delete (navigator as unknown as Record<string, unknown>)['serviceWorker'];
      } else {
        Object.defineProperty(navigator, 'serviceWorker', {
          value: originalServiceWorker,
          configurable: true,
        });
      }
    }
  });

  it('navigates when SwPush notificationClicks emits a relative url', () => {
    notificationClicks$.next({
      action: '',
      notification: {
        title: 'Alarm',
        data: { url: '/alarms?incidentId=123' },
      },
    });

    expect(mockRouter.navigateByUrl).toHaveBeenCalledWith('/alarms?incidentId=123');
  });

  it('re-syncs rotated subscription when pushSubscriptionChanges emits a newSubscription', () => {
    const newSub = createFakeBrowserSubscription('https://push.example.com/sub/rotated');
    pushSubscriptionChanges$.next({
      oldSubscription: null,
      newSubscription: newSub,
    });

    const req = httpMock.expectOne('/api/push/subscriptions');
    expect(req.request.method).toBe('POST');
    expect(req.request.body.endpoint).toBe('https://push.example.com/sub/rotated');
    req.flush({
      id: 'sub-rotated',
      deviceName: 'Browser',
      endpointHost: 'push.example.com',
      endpointHash: 'hash-rotated',
      isEnabled: true,
      lastDeliveredAt: null,
      lastDeliveryStatus: null,
      createdAt: '2026-12-11T00:00:00Z',
      modifiedAt: '2026-12-11T00:00:00Z',
    });
  });

  it('unsubscribes current browser endpoint on logout with explicit bearer token', async () => {
    const fakeBrowserSub = createFakeBrowserSubscription('https://push.example.com/sub/logout');
    subscription$.next(fakeBrowserSub);

    const logoutPromise = service.unsubscribeCurrentDeviceOnLogout('jwt-abc');
    const req = httpMock.expectOne('/api/push/subscriptions/unsubscribe');
    expect(req.request.method).toBe('POST');
    expect(req.request.headers.get('Authorization')).toBe('Bearer jwt-abc');
    expect(req.request.body).toEqual({ endpoint: 'https://push.example.com/sub/logout' });
    req.flush(null);

    await logoutPromise;
    expect(mockSwPush.unsubscribe).toHaveBeenCalledTimes(1);
    expect(service.subscriptions()).toEqual([]);
  });

  it('clears isLoading immediately when swPush.subscription never emits and no devices exist', async () => {
    const neverEndingSub$ = new Subject<PushSubscription | null>();
    mockSwPush.subscription =
      neverEndingSub$ as unknown as BehaviorSubject<PushSubscription | null>;

    const promise = service.loadState();
    httpMock.expectOne('/api/push/config').flush({ enabled: true, publicKey: 'VAPID_PUB_KEY' });
    httpMock.expectOne('/api/push/subscriptions').flush([]);
    await promise;

    expect(service.isLoading()).toBe(false);
    expect(service.subscriptions()).toEqual([]);
  });
});
