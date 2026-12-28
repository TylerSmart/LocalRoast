import { DatePipe } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  OnInit,
  computed,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { FormBuilder, FormGroupDirective, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSnackBar } from '@angular/material/snack-bar';
import { APP_NAME } from '../../../app.branding';
import { CreatedMcpOAuthClientDto, McpOAuthClientDto } from '../../../core/models/mcp-oauth.models';
import { McpOAuthService } from '../../../core/services/mcp-oauth/mcp-oauth.service';

@Component({
  selector: 'app-mcp-oauth-clients-panel',
  imports: [
    DatePipe,
    ReactiveFormsModule,
    MatButtonModule,
    MatFormFieldModule,
    MatInputModule,
    MatIconModule,
    MatProgressSpinnerModule,
  ],
  templateUrl: './mcp-oauth-clients-panel.component.html',
  styleUrl: './mcp-oauth-clients-panel.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class McpOAuthClientsPanelComponent implements OnInit {
  private readonly fb = inject(FormBuilder);
  private readonly oauthService = inject(McpOAuthService);
  private readonly snackBar = inject(MatSnackBar);

  protected readonly appName = APP_NAME;

  protected readonly clients = signal<McpOAuthClientDto[]>([]);
  protected readonly isLoading = signal<boolean>(true);
  protected readonly loadError = signal<string | null>(null);

  protected readonly isCreating = signal<boolean>(false);
  protected readonly createError = signal<string | null>(null);
  protected readonly newlyCreatedClient = signal<CreatedMcpOAuthClientDto | null>(null);

  protected readonly busyClientId = signal<string | null>(null);
  private readonly clientFormDir = viewChild<FormGroupDirective>('clientFormDir');

  protected readonly baseOrigin = computed<string>(() => {
    if (typeof window !== 'undefined' && window.location?.origin) {
      return window.location.origin;
    }
    return 'http://localhost:5041';
  });

  protected readonly mcpEndpointUrl = computed<string>(() => `${this.baseOrigin()}/api/mcp`);
  protected readonly authorizeUrl = computed<string>(() => `${this.baseOrigin()}/oauth/authorize`);
  protected readonly tokenUrl = computed<string>(() => `${this.baseOrigin()}/api/oauth/token`);

  readonly clientForm = this.fb.nonNullable.group({
    name: ['', [Validators.required, Validators.minLength(2), Validators.maxLength(100)]],
    redirectUrisText: [''],
  });

  ngOnInit(): void {
    this.loadClients();
  }

  loadClients(): void {
    this.isLoading.set(true);
    this.loadError.set(null);

    this.oauthService.getClients().subscribe({
      next: (clients) => {
        this.clients.set(clients);
        this.isLoading.set(false);
      },
      error: (err) => {
        this.isLoading.set(false);
        this.loadError.set(
          err?.error?.detail || err?.error?.title || 'Failed to load MCP OAuth clients.',
        );
      },
    });
  }

  createClient(): void {
    this.createError.set(null);

    if (this.clientForm.invalid) {
      this.clientForm.markAllAsTouched();
      return;
    }

    const { name, redirectUrisText } = this.clientForm.getRawValue();
    const redirectUris = redirectUrisText
      .split(/[\r\n,]+/)
      .map((item) => item.trim())
      .filter((item) => item.length > 0);

    this.isCreating.set(true);
    this.oauthService
      .createClient({
        name: name.trim(),
        redirectUris: redirectUris.length > 0 ? redirectUris : null,
      })
      .subscribe({
        next: (result) => {
          this.isCreating.set(false);
          this.newlyCreatedClient.set(result);
          this.clients.update((list) => [
            result.client,
            ...list.filter((c) => c.id !== result.client.id),
          ]);
          const formDir = this.clientFormDir();
          if (formDir) {
            formDir.resetForm({ name: '', redirectUrisText: '' });
          } else {
            this.clientForm.reset({ name: '', redirectUrisText: '' });
          }
          this.snackBar.open('MCP OAuth client created successfully.', 'Close', {
            duration: 4000,
          });
        },
        error: (err) => {
          this.isCreating.set(false);
          this.createError.set(
            err?.error?.detail || err?.error?.title || 'Failed to create MCP OAuth client.',
          );
        },
      });
  }

  dismissCredentialsBanner(): void {
    this.newlyCreatedClient.set(null);
  }

  copyEndpointUrl(): void {
    this.copyToClipboard(this.mcpEndpointUrl(), 'MCP Server URL copied to clipboard!');
  }

  copyClientId(clientId: string): void {
    this.copyToClipboard(clientId, 'Client ID copied to clipboard!');
  }

  copyClientSecret(): void {
    const secret = this.newlyCreatedClient()?.clientSecret;
    if (!secret) return;
    this.copyToClipboard(secret, 'Client Secret copied to clipboard!');
  }

  revokeClient(client: McpOAuthClientDto): void {
    this.busyClientId.set(client.id);

    this.oauthService.revokeClient(client.id).subscribe({
      next: (updated) => {
        this.busyClientId.set(null);
        this.clients.update((list) =>
          list.map((item) => (item.id === updated.id ? updated : item)),
        );
        this.snackBar.open(`OAuth client "${client.name}" revoked.`, 'Close', { duration: 3000 });
      },
      error: (err) => {
        this.busyClientId.set(null);
        this.snackBar.open(
          err?.error?.detail || err?.error?.title || 'Failed to revoke OAuth client.',
          'Close',
          { duration: 4000 },
        );
      },
    });
  }

  deleteClient(client: McpOAuthClientDto): void {
    this.busyClientId.set(client.id);

    this.oauthService.deleteClient(client.id).subscribe({
      next: () => {
        this.busyClientId.set(null);
        this.clients.update((list) => list.filter((item) => item.id !== client.id));
        this.snackBar.open(`OAuth client "${client.name}" deleted.`, 'Close', { duration: 3000 });
      },
      error: (err) => {
        this.busyClientId.set(null);
        this.snackBar.open(
          err?.error?.detail || err?.error?.title || 'Failed to delete OAuth client.',
          'Close',
          { duration: 4000 },
        );
      },
    });
  }

  private copyToClipboard(text: string, successMessage: string): void {
    if (typeof navigator !== 'undefined' && navigator.clipboard) {
      navigator.clipboard.writeText(text).then(
        () => {
          this.snackBar.open(successMessage, 'Close', { duration: 3000 });
        },
        () => {
          this.snackBar.open(text, 'Close', { duration: 6000 });
        },
      );
    } else {
      this.snackBar.open(text, 'Close', { duration: 6000 });
    }
  }
}
