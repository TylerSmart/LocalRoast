import { DatePipe } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  OnInit,
  computed,
  inject,
  input,
  signal,
  viewChild,
} from '@angular/core';
import { FormBuilder, FormGroupDirective, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar } from '@angular/material/snack-bar';
import { CreatedUserInviteDto, UserInviteDto } from '../../../core/models/user-invite.models';
import { AppRoleDefinition } from '../../../core/models/user-management.models';
import { UserInviteService } from '../../../core/services/user-invite/user-invite.service';

export interface InviteExpirationOption {
  label: string;
  days: number;
}

export const INVITE_EXPIRATION_OPTIONS: InviteExpirationOption[] = [
  { label: '1 day', days: 1 },
  { label: '7 days', days: 7 },
  { label: '30 days', days: 30 },
  { label: '90 days', days: 90 },
];

const DEFAULT_ROLE_OPTIONS: AppRoleDefinition[] = [
  {
    name: 'User',
    displayName: 'User',
    description: 'Standard application access',
    isAdmin: false,
  },
  {
    name: 'Admin',
    displayName: 'Admin',
    description: 'Full administrative access, user management, and system settings',
    isAdmin: true,
  },
];

@Component({
  selector: 'app-user-invites-panel',
  imports: [
    DatePipe,
    ReactiveFormsModule,
    MatButtonModule,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    MatIconModule,
    MatProgressSpinnerModule,
  ],
  templateUrl: './user-invites-panel.component.html',
  styleUrl: './user-invites-panel.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class UserInvitesPanelComponent implements OnInit {
  private readonly fb = inject(FormBuilder);
  private readonly inviteService = inject(UserInviteService);
  private readonly snackBar = inject(MatSnackBar);

  protected readonly expirationOptions = INVITE_EXPIRATION_OPTIONS;

  readonly availableRoles = input<AppRoleDefinition[]>([]);

  protected readonly roleOptions = computed<AppRoleDefinition[]>(() => {
    const provided = this.availableRoles();
    return provided.length > 0 ? provided : DEFAULT_ROLE_OPTIONS;
  });

  protected readonly invites = signal<UserInviteDto[]>([]);
  protected readonly isLoading = signal<boolean>(true);
  protected readonly loadError = signal<string | null>(null);

  protected readonly isCreating = signal<boolean>(false);
  protected readonly createError = signal<string | null>(null);
  protected readonly newlyCreatedInvite = signal<CreatedUserInviteDto | null>(null);

  protected readonly busyInviteId = signal<string | null>(null);
  private readonly inviteFormDir = viewChild<FormGroupDirective>('inviteFormDir');

  protected readonly inviteLinkUrl = computed<string | null>(() => {
    const created = this.newlyCreatedInvite();
    if (!created) {
      return null;
    }

    const origin =
      typeof window !== 'undefined' && window.location?.origin
        ? window.location.origin
        : 'http://localhost:4200';
    return `${origin}/login?invite=${encodeURIComponent(created.plaintextToken)}`;
  });

  readonly inviteForm = this.fb.nonNullable.group({
    label: ['', [Validators.required, Validators.minLength(2), Validators.maxLength(100)]],
    email: ['', [Validators.email, Validators.maxLength(256)]],
    role: ['User'],
    expirationDays: [7],
  });

  ngOnInit(): void {
    this.loadInvites();
  }

  loadInvites(): void {
    this.isLoading.set(true);
    this.loadError.set(null);

    this.inviteService.getInvites().subscribe({
      next: (invites) => {
        this.invites.set(invites);
        this.isLoading.set(false);
      },
      error: (err) => {
        this.isLoading.set(false);
        this.loadError.set(
          err?.error?.detail || err?.error?.title || 'Failed to load user invitations.',
        );
      },
    });
  }

  createInvite(): void {
    this.createError.set(null);

    if (this.inviteForm.invalid) {
      this.inviteForm.markAllAsTouched();
      return;
    }

    const { label, email, role, expirationDays } = this.inviteForm.getRawValue();
    const trimmedEmail = email.trim();

    this.isCreating.set(true);
    this.inviteService
      .createInvite({
        label: label.trim(),
        email: trimmedEmail.length > 0 ? trimmedEmail : null,
        expirationDays,
        role,
      })
      .subscribe({
        next: (created) => {
          this.isCreating.set(false);
          this.newlyCreatedInvite.set(created);
          this.invites.update((list) => [
            created.invite,
            ...list.filter((item) => item.id !== created.invite.id),
          ]);
          const resetValues = { label: '', email: '', role: 'User', expirationDays: 7 };
          const formDir = this.inviteFormDir();
          if (formDir) {
            formDir.resetForm(resetValues);
          } else {
            this.inviteForm.reset(resetValues);
          }
          this.snackBar.open('Invitation link generated.', 'Close', {
            duration: 4000,
          });
        },
        error: (err) => {
          this.isCreating.set(false);
          this.createError.set(
            err?.error?.detail || err?.error?.title || 'Failed to generate invitation.',
          );
        },
      });
  }

  dismissRevealBanner(): void {
    this.newlyCreatedInvite.set(null);
  }

  copyInviteLink(): void {
    const link = this.inviteLinkUrl();
    if (!link) {
      return;
    }

    this.copyToClipboard(link, 'Invitation link copied to clipboard!');
  }

  revokeInvite(invite: UserInviteDto): void {
    this.busyInviteId.set(invite.id);

    this.inviteService.revokeInvite(invite.id).subscribe({
      next: (updated) => {
        this.busyInviteId.set(null);
        this.invites.update((list) =>
          list.map((item) => (item.id === updated.id ? updated : item)),
        );
        this.snackBar.open(`Invitation "${invite.label}" revoked.`, 'Close', {
          duration: 3000,
        });
      },
      error: (err) => {
        this.busyInviteId.set(null);
        this.snackBar.open(
          err?.error?.detail || err?.error?.title || 'Failed to revoke invitation.',
          'Close',
          { duration: 4000 },
        );
      },
    });
  }

  deleteInvite(invite: UserInviteDto): void {
    this.busyInviteId.set(invite.id);

    this.inviteService.deleteInvite(invite.id).subscribe({
      next: () => {
        this.busyInviteId.set(null);
        this.invites.update((list) => list.filter((item) => item.id !== invite.id));
        this.snackBar.open(`Invitation "${invite.label}" deleted.`, 'Close', {
          duration: 3000,
        });
      },
      error: (err) => {
        this.busyInviteId.set(null);
        this.snackBar.open(
          err?.error?.detail || err?.error?.title || 'Failed to delete invitation.',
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
