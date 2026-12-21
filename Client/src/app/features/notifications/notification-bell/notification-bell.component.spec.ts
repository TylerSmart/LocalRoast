import { OverlayContainer } from '@angular/cdk/overlay';
import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';
import { of } from 'rxjs';
import { NotificationTypes } from '../../../core/models/notification.models';
import { AccountService } from '../../../core/services/account/account.service';
import { AuthService } from '../../../core/services/auth/auth.service';
import { NotificationService } from '../../../core/services/notification/notification.service';
import { PwaService } from '../../../core/services/pwa/pwa.service';
import { NotificationBellComponent } from './notification-bell.component';

describe('NotificationBellComponent', () => {
  let fixture: ComponentFixture<NotificationBellComponent>;
  let component: NotificationBellComponent;
  let overlayContainerElement: HTMLElement;
  const unreadCount = signal(2);
  const mockNotificationService = {
    unreadCount: unreadCount.asReadonly(),
    refreshUnreadCountSafe: vi.fn(),
    syncBrowserTimeZoneSafe: vi.fn(),
    getFeed: vi.fn(() =>
      of({
        unreadCount: 2,
        items: [
          {
            id: 'n-1',
            type: NotificationTypes.RecipeImported,
            title: 'Recipe Imported',
            body: '"Focaccia" is ready in your cookbook.',
            actionUrl: '/recipes/rec-1',
            isRead: false,
            readAt: null,
            createdAt: '2026-12-21T00:00:00Z',
          },
          {
            id: 'n-2',
            type: NotificationTypes.RecipeReviewNeeded,
            title: 'Recipe Ready for Review',
            body: '"Sourdough" needs your review.',
            actionUrl: '/ingest',
            isRead: true,
            readAt: '2026-12-21T01:00:00Z',
            createdAt: '2026-12-21T00:30:00Z',
          },
        ],
      }),
    ),
    markAllRead: vi.fn(() => {
      unreadCount.set(0);
      return of(undefined);
    }),
    markRead: vi.fn(() => {
      unreadCount.update((c) => Math.max(0, c - 1));
      return of(undefined);
    }),
  };
  const mockRouter = { navigateByUrl: vi.fn() };
  const mockAccountService = { openAccountSettingsDialog: vi.fn() };
  const mockPwaService = { setAppBadge: vi.fn() };

  beforeEach(async () => {
    unreadCount.set(2);
    mockNotificationService.refreshUnreadCountSafe.mockClear();
    mockNotificationService.syncBrowserTimeZoneSafe.mockClear();
    mockNotificationService.getFeed.mockClear();
    mockNotificationService.markAllRead.mockClear();
    mockNotificationService.markRead.mockClear();
    mockRouter.navigateByUrl.mockClear();
    mockAccountService.openAccountSettingsDialog.mockClear();
    mockPwaService.setAppBadge.mockClear();

    await TestBed.configureTestingModule({
      imports: [NotificationBellComponent],
      providers: [
        { provide: NotificationService, useValue: mockNotificationService },
        { provide: AuthService, useValue: { isAuthenticated: () => true } },
        { provide: Router, useValue: mockRouter },
        { provide: AccountService, useValue: mockAccountService },
        { provide: PwaService, useValue: mockPwaService },
      ],
    }).compileComponents();

    overlayContainerElement = TestBed.inject(OverlayContainer).getContainerElement();
    fixture = TestBed.createComponent(NotificationBellComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  afterEach(() => {
    overlayContainerElement.innerHTML = '';
  });

  it('refreshes unread count, renders mat-card feed items, opens items, and opens settings', () => {
    expect(mockNotificationService.refreshUnreadCountSafe).toHaveBeenCalledTimes(1);
    const badge = fixture.nativeElement.querySelector(
      '[data-testid="notification-unread-badge"]',
    ) as HTMLElement;
    expect(badge?.textContent?.trim()).toBe('2');

    const bellBtn = fixture.nativeElement.querySelector(
      '[data-testid="notification-bell-btn"]',
    ) as HTMLButtonElement;
    bellBtn.click();
    fixture.detectChanges();

    const cards = overlayContainerElement.querySelectorAll(
      'mat-card[data-testid="notification-feed-item"]',
    );
    expect(cards).toHaveLength(2);
    expect(cards[0].classList.contains('unread')).toBe(true);
    expect(cards[0].getAttribute('data-tone')).toBe('success');
    expect(cards[1].getAttribute('data-tone')).toBe('warning');

    (cards[0] as HTMLElement).click();
    fixture.detectChanges();
    expect(mockNotificationService.markRead).toHaveBeenCalledWith('n-1');
    expect(mockRouter.navigateByUrl).toHaveBeenCalledWith('/recipes/rec-1');

    component['markAllRead']();
    fixture.detectChanges();
    expect(mockNotificationService.markAllRead).toHaveBeenCalledTimes(1);

    component['openNotificationSettings']();
    expect(mockAccountService.openAccountSettingsDialog).toHaveBeenCalledWith('notifications');
  });
});
