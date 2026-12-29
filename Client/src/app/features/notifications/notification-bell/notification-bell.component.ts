import { DatePipe } from '@angular/common';
import {
  Component,
  DestroyRef,
  ElementRef,
  OnInit,
  afterRenderEffect,
  effect,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatBadgeModule } from '@angular/material/badge';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatRippleModule } from '@angular/material/core';
import { MatDividerModule } from '@angular/material/divider';
import { MatIconModule } from '@angular/material/icon';
import { MatMenuModule, MatMenuTrigger } from '@angular/material/menu';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatTooltipModule } from '@angular/material/tooltip';
import { Router } from '@angular/router';
import { catchError, of } from 'rxjs';
import {
  NotificationTypes,
  type NotificationType,
  type UserNotificationDto,
} from '../../../core/models/notification.models';
import { AccountService } from '../../../core/services/account/account.service';
import { AuthService } from '../../../core/services/auth/auth.service';
import { NotificationService } from '../../../core/services/notification/notification.service';
import { PwaService } from '../../../core/services/pwa/pwa.service';

export interface NotificationCardMeta {
  readonly icon: string;
  readonly label: string;
  readonly tone: 'accent' | 'success' | 'warning' | 'error' | 'neutral';
}

const NOTIFICATION_META_MAP: Record<number, NotificationCardMeta> = {
  [NotificationTypes.General]: { icon: 'notifications', label: 'Notification', tone: 'accent' },
  [NotificationTypes.RecipeImported]: {
    icon: 'menu_book',
    label: 'Recipe imported',
    tone: 'success',
  },
  [NotificationTypes.RecipeReviewNeeded]: {
    icon: 'rate_review',
    label: 'Needs review',
    tone: 'warning',
  },
  [NotificationTypes.RecipeImportFailed]: {
    icon: 'error_outline',
    label: 'Import failed',
    tone: 'error',
  },
  [NotificationTypes.System]: { icon: 'campaign', label: 'System', tone: 'accent' },
};

const DEFAULT_NOTIFICATION_META: NotificationCardMeta = {
  icon: 'notifications',
  label: 'Notification',
  tone: 'neutral',
};

@Component({
  selector: 'app-notification-bell',
  imports: [
    DatePipe,
    MatBadgeModule,
    MatButtonModule,
    MatCardModule,
    MatDividerModule,
    MatIconModule,
    MatMenuModule,
    MatProgressSpinnerModule,
    MatRippleModule,
    MatTooltipModule,
  ],
  templateUrl: './notification-bell.component.html',
  styleUrl: './notification-bell.component.scss',
})
export class NotificationBellComponent implements OnInit {
  private readonly notificationService = inject(NotificationService);
  private readonly authService = inject(AuthService);
  private readonly accountService = inject(AccountService, { optional: true });
  private readonly pwaService = inject(PwaService, { optional: true });
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private readonly hostRef = inject(ElementRef<HTMLElement>);

  private readonly menuTrigger = viewChild(MatMenuTrigger);
  private readonly menuSurface = viewChild<ElementRef<HTMLElement>>('notifMenuSurface');

  protected readonly unreadCount = this.notificationService.unreadCount;
  protected readonly loading = signal(false);
  protected readonly items = signal<readonly UserNotificationDto[]>([]);

  constructor() {
    effect(() => {
      void this.pwaService?.setAppBadge?.(this.unreadCount());
    });

    afterRenderEffect(() => {
      this.unreadCount();
      const badgeEl = this.hostRef.nativeElement.querySelector('.mat-badge-content');
      badgeEl?.setAttribute('data-testid', 'notification-unread-badge');
    });

    effect((onCleanup) => {
      const surface = this.menuSurface()?.nativeElement;
      if (!surface) {
        return;
      }

      const stopPanelClose = (event: Event): void => {
        event.stopPropagation();
      };
      surface.addEventListener('click', stopPanelClose);
      onCleanup(() => surface.removeEventListener('click', stopPanelClose));
    });
  }

  protected notificationMeta(type: NotificationType): NotificationCardMeta {
    return NOTIFICATION_META_MAP[type] ?? DEFAULT_NOTIFICATION_META;
  }

  ngOnInit(): void {
    if (this.authService.isAuthenticated()) {
      this.notificationService.refreshUnreadCountSafe();
      this.notificationService.syncBrowserTimeZoneSafe?.();
    }

    if (typeof document !== 'undefined') {
      const handleVisibilityChange = (): void => {
        if (document.visibilityState === 'visible' && this.authService.isAuthenticated()) {
          this.notificationService.refreshUnreadCountSafe();
        }
      };
      document.addEventListener('visibilitychange', handleVisibilityChange);
      this.destroyRef.onDestroy(() => {
        document.removeEventListener('visibilitychange', handleVisibilityChange);
      });
    }

    if (typeof window !== 'undefined') {
      const pollId = window.setInterval(() => {
        if (this.authService.isAuthenticated()) {
          this.notificationService.refreshUnreadCountSafe();
        }
      }, 60_000);
      this.destroyRef.onDestroy(() => window.clearInterval(pollId));
    }
  }

  protected openNotificationSettings(): void {
    this.menuTrigger()?.closeMenu();
    void this.accountService?.openAccountSettingsDialog?.('notifications');
  }

  protected loadFeed(): void {
    if (!this.authService.isAuthenticated()) {
      return;
    }

    this.loading.set(true);
    this.notificationService
      .getFeed(false, 25)
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        catchError(() => of(null)),
      )
      .subscribe((feed) => {
        if (feed) {
          this.items.set(feed.items);
        }
        this.loading.set(false);
      });
  }

  protected markAllRead(): void {
    this.notificationService
      .markAllRead()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.items.update((list) => list.map((item) => ({ ...item, isRead: true })));
        },
      });
  }

  protected openNotification(item: UserNotificationDto): void {
    if (!item.isRead) {
      this.notificationService
        .markRead(item.id)
        .pipe(takeUntilDestroyed(this.destroyRef))
        .subscribe({
          next: () => {
            this.items.update((list) =>
              list.map((entry) => (entry.id === item.id ? { ...entry, isRead: true } : entry)),
            );
          },
        });
    }

    if (item.actionUrl) {
      void this.router.navigateByUrl(item.actionUrl);
    }

    this.menuTrigger()?.closeMenu();
  }
}
