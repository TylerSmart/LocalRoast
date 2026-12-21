import { HttpClient, HttpParams } from '@angular/common/http';
import { Service, inject, signal } from '@angular/core';
import { Observable, catchError, of, take, tap } from 'rxjs';
import { apiUrl } from '../../api/api-url';
import {
  NotificationFeedDto,
  UnreadCountDto,
  UpdateNotificationPreferencesRequest,
  UserNotificationPreferenceDto,
} from '../../models/notification.models';
import { AuthService } from '../auth/auth.service';

@Service()
export class NotificationService {
  private readonly http = inject(HttpClient);
  private readonly authService = inject(AuthService);

  readonly unreadCount = signal(0);
  private timeZoneSynced = false;

  getFeed(unreadOnly = false, limit = 40): Observable<NotificationFeedDto> {
    const params = new HttpParams()
      .set('unreadOnly', String(unreadOnly))
      .set('limit', String(limit));
    return this.http
      .get<NotificationFeedDto>(apiUrl('/notifications'), { params })
      .pipe(tap((feed) => this.unreadCount.set(feed.unreadCount)));
  }

  getUnreadCount(): Observable<UnreadCountDto> {
    return this.http
      .get<UnreadCountDto>(apiUrl('/notifications/unread-count'))
      .pipe(tap((res) => this.unreadCount.set(res.unreadCount)));
  }

  refreshUnreadCountSafe(): void {
    if (!this.authService.isAuthenticated()) {
      this.unreadCount.set(0);
      return;
    }

    this.getUnreadCount()
      .pipe(
        take(1),
        catchError(() => of(null)),
      )
      .subscribe();
  }

  markRead(notificationId: string): Observable<void> {
    return this.http
      .post<void>(apiUrl(`/notifications/${notificationId}/read`), {})
      .pipe(tap(() => this.unreadCount.update((c) => Math.max(0, c - 1))));
  }

  markAllRead(): Observable<void> {
    return this.http
      .post<void>(apiUrl('/notifications/read-all'), {})
      .pipe(tap(() => this.unreadCount.set(0)));
  }

  getPreferences(): Observable<UserNotificationPreferenceDto> {
    return this.http.get<UserNotificationPreferenceDto>(apiUrl('/notifications/preferences'));
  }

  updatePreferences(
    request: UpdateNotificationPreferencesRequest,
  ): Observable<UserNotificationPreferenceDto> {
    return this.http.put<UserNotificationPreferenceDto>(
      apiUrl('/notifications/preferences'),
      request,
    );
  }

  syncBrowserTimeZoneSafe(): void {
    if (this.timeZoneSynced || !this.authService.isAuthenticated()) {
      return;
    }

    const timeZoneId =
      typeof Intl !== 'undefined' ? Intl.DateTimeFormat().resolvedOptions().timeZone : '';
    if (!timeZoneId) {
      return;
    }

    this.timeZoneSynced = true;
    this.http
      .post<void>(apiUrl('/notifications/timezone'), { timeZoneId })
      .pipe(
        take(1),
        catchError(() => {
          this.timeZoneSynced = false;
          return of(null);
        }),
      )
      .subscribe();
  }
}
