import { DestroyRef, Service, inject, signal } from '@angular/core';
import {
  HubConnection,
  HubConnectionBuilder,
  HubConnectionState,
  LogLevel,
} from '@microsoft/signalr';
import { Subject } from 'rxjs';
import { apiUrl } from '../../api/api-url';
import {
  RealtimeSyncState,
  ShoppingListRealtimeEventDto,
  ShoppingListsCatalogChangedDto,
} from '../../models/shopping.models';
import { AuthService } from '../auth/auth.service';

const INITIAL_RETRY_DELAYS_MS = [3000, 6000, 12000, 20000] as const;

@Service()
export class ShoppingRealtimeService {
  private readonly authService = inject(AuthService);
  private readonly destroyRef = inject(DestroyRef);

  private connection: HubConnection | null = null;
  private currentListId: string | null = null;
  private shouldStayConnected = false;
  private initialRetryTimer: ReturnType<typeof setTimeout> | null = null;
  private initialRetryAttempt = 0;

  readonly syncState = signal<RealtimeSyncState>('disconnected');
  readonly listUpdated$ = new Subject<ShoppingListRealtimeEventDto>();
  readonly catalogChanged$ = new Subject<ShoppingListsCatalogChangedDto>();
  readonly reconnected$ = new Subject<void>();

  private readonly handleWindowOnline = (): void => {
    if (
      this.shouldStayConnected &&
      this.syncState() === 'disconnected' &&
      this.authService.token()
    ) {
      this.initialRetryAttempt = 0;
      void this.connect();
    }
  };

  private readonly handleVisibilityChange = (): void => {
    if (
      typeof document !== 'undefined' &&
      document.visibilityState === 'visible' &&
      this.shouldStayConnected &&
      this.syncState() === 'disconnected' &&
      this.authService.token()
    ) {
      void this.connect();
    }
  };

  constructor() {
    if (typeof window !== 'undefined' && typeof window.addEventListener === 'function') {
      window.addEventListener('online', this.handleWindowOnline);
    }
    if (typeof document !== 'undefined' && typeof document.addEventListener === 'function') {
      document.addEventListener('visibilitychange', this.handleVisibilityChange);
    }

    this.destroyRef.onDestroy(() => {
      this.clearInitialRetryTimer();
      if (typeof window !== 'undefined' && typeof window.removeEventListener === 'function') {
        window.removeEventListener('online', this.handleWindowOnline);
      }
      if (typeof document !== 'undefined' && typeof document.removeEventListener === 'function') {
        document.removeEventListener('visibilitychange', this.handleVisibilityChange);
      }
    });
  }

  get activeWatchedListId(): string | null {
    return this.currentListId;
  }

  async connect(): Promise<void> {
    const token = this.authService.token();
    if (!token) {
      this.shouldStayConnected = false;
      this.clearInitialRetryTimer();
      this.syncState.set('disconnected');
      return;
    }

    this.shouldStayConnected = true;
    this.clearInitialRetryTimer();

    if (
      this.connection &&
      (this.connection.state === HubConnectionState.Connected ||
        this.connection.state === HubConnectionState.Connecting ||
        this.connection.state === HubConnectionState.Reconnecting)
    ) {
      return;
    }

    this.syncState.set('connecting');

    const reconnectDelaysMs = [0, 1000, 2000, 5000, 10000, 15000];
    const builder = new HubConnectionBuilder()
      .withUrl(apiUrl('/hubs/shopping'), {
        accessTokenFactory: () => this.authService.token() ?? '',
        headers: { 'ngsw-bypass': 'true' },
      })
      .withAutomaticReconnect({
        nextRetryDelayInMilliseconds: (retryContext) => {
          if (!this.authService.token()) {
            return null;
          }
          const idx = Math.min(retryContext.previousRetryCount, reconnectDelaysMs.length - 1);
          return reconnectDelaysMs[idx];
        },
      })
      .configureLogging(LogLevel.None);

    const hub = builder.build();
    this.connection = hub;

    hub.on('ShoppingListUpdated', (payload: ShoppingListRealtimeEventDto) => {
      this.listUpdated$.next(payload);
    });

    hub.on('ShoppingListsCatalogChanged', (payload: ShoppingListsCatalogChangedDto) => {
      this.catalogChanged$.next(payload);
    });

    hub.onreconnecting(() => {
      this.syncState.set('reconnecting');
    });

    hub.onreconnected(async () => {
      this.syncState.set('live');
      if (this.currentListId && this.connection?.state === HubConnectionState.Connected) {
        try {
          await this.connection.invoke('JoinShoppingList', this.currentListId);
        } catch {
          // Non-fatal if join fails during reconnect
        }
      }
      this.reconnected$.next();
    });

    hub.onclose(() => {
      this.syncState.set('disconnected');
    });

    try {
      await hub.start();
      this.initialRetryAttempt = 0;
      this.syncState.set('live');
      if (this.currentListId && hub.state === HubConnectionState.Connected) {
        try {
          await hub.invoke('JoinShoppingList', this.currentListId);
        } catch {
          // Non-fatal
        }
      }
    } catch {
      this.connection = null;
      this.syncState.set('disconnected');
      this.scheduleInitialConnectRetry();
    }
  }

  private scheduleInitialConnectRetry(): void {
    if (
      !this.shouldStayConnected ||
      !this.authService.token() ||
      this.initialRetryTimer !== null ||
      (typeof navigator !== 'undefined' && navigator.onLine === false)
    ) {
      return;
    }

    const delay =
      INITIAL_RETRY_DELAYS_MS[
        Math.min(this.initialRetryAttempt, INITIAL_RETRY_DELAYS_MS.length - 1)
      ];
    this.initialRetryAttempt++;
    this.initialRetryTimer = setTimeout(() => {
      this.initialRetryTimer = null;
      if (this.shouldStayConnected && this.syncState() === 'disconnected') {
        void this.connect();
      }
    }, delay);
  }

  private clearInitialRetryTimer(): void {
    if (this.initialRetryTimer !== null) {
      clearTimeout(this.initialRetryTimer);
      this.initialRetryTimer = null;
    }
  }

  async watchList(listId: string | null): Promise<void> {
    const previousListId = this.currentListId;
    this.currentListId = listId;

    if (this.connection?.state === HubConnectionState.Connected) {
      if (previousListId && previousListId !== listId) {
        try {
          await this.connection.invoke('LeaveShoppingList', previousListId);
        } catch {
          // Ignore transient invoke failure
        }
      }
      if (listId && listId !== previousListId) {
        try {
          await this.connection.invoke('JoinShoppingList', listId);
        } catch {
          // Ignore transient invoke failure
        }
      }
    }
  }

  async disconnect(): Promise<void> {
    this.shouldStayConnected = false;
    this.clearInitialRetryTimer();
    this.currentListId = null;
    if (this.connection) {
      const conn = this.connection;
      this.connection = null;
      try {
        await conn.stop();
      } catch {
        // Ignore stop error
      }
    }
    this.syncState.set('disconnected');
  }
}
