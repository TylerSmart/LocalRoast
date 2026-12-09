import { DatePipe } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  OnInit,
  computed,
  inject,
  signal,
} from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { AppRoleDefinition, ManagedUserDto } from '../../../core/models/user-management.models';
import { AuthService } from '../../../core/services/auth/auth.service';
import { UserManagementService } from '../../../core/services/user-management/user-management.service';
import { UserInvitesPanelComponent } from '../../user-invites/user-invites-panel/user-invites-panel.component';

@Component({
  selector: 'app-users-management-panel',
  imports: [
    DatePipe,
    MatButtonModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
    MatProgressSpinnerModule,
    MatSelectModule,
    MatTooltipModule,
    UserInvitesPanelComponent,
  ],
  templateUrl: './users-management-panel.component.html',
  styleUrl: './users-management-panel.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class UsersManagementPanelComponent implements OnInit {
  private readonly userManagementService = inject(UserManagementService);
  private readonly authService = inject(AuthService);
  private readonly snackBar = inject(MatSnackBar);

  protected readonly users = signal<ManagedUserDto[]>([]);
  protected readonly availableRoles = signal<AppRoleDefinition[]>([]);
  protected readonly searchQuery = signal<string>('');
  protected readonly isLoading = signal<boolean>(true);
  protected readonly loadError = signal<string | null>(null);
  protected readonly busyUserId = signal<string | null>(null);
  protected readonly pendingDeleteUserId = signal<string | null>(null);

  protected readonly currentUserId = computed<string | null>(
    () => this.authService.currentUser()?.id ?? null,
  );

  protected readonly filteredUsers = computed<ManagedUserDto[]>(() => {
    const query = this.searchQuery().trim().toLowerCase();
    const list = this.users();
    if (!query) {
      return list;
    }

    return list.filter(
      (user) =>
        user.username.toLowerCase().includes(query) ||
        user.email.toLowerCase().includes(query) ||
        user.role.toLowerCase().includes(query),
    );
  });

  ngOnInit(): void {
    this.loadOverview();
  }

  loadOverview(): void {
    this.isLoading.set(true);
    this.loadError.set(null);

    this.userManagementService.getOverview().subscribe({
      next: (overview) => {
        this.users.set(overview.users);
        this.availableRoles.set(overview.availableRoles);
        this.isLoading.set(false);
      },
      error: (err) => {
        this.isLoading.set(false);
        this.loadError.set(
          err?.error?.detail || err?.error?.title || 'Failed to load registered users.',
        );
      },
    });
  }

  updateSearchQuery(value: string): void {
    this.searchQuery.set(value);
  }

  getRoleDisplayName(roleName: string): string {
    const match = this.availableRoles().find(
      (role) => role.name.toLowerCase() === roleName.toLowerCase(),
    );
    return match?.displayName ?? roleName;
  }

  changeUserRole(user: ManagedUserDto, nextRole: string): void {
    if (!nextRole || nextRole.toLowerCase() === user.role.toLowerCase()) {
      return;
    }

    this.busyUserId.set(user.id);
    this.userManagementService.updateUserRole(user.id, { role: nextRole }).subscribe({
      next: (updated) => {
        this.busyUserId.set(null);
        this.users.update((list) => list.map((item) => (item.id === updated.id ? updated : item)));
        this.snackBar.open(
          `Updated ${updated.username} role to ${this.getRoleDisplayName(updated.role)}.`,
          'Close',
          { duration: 3000 },
        );
      },
      error: (err) => {
        this.busyUserId.set(null);
        // Force list reference refresh so mat-select reverts visually to stored user.role
        this.users.update((list) => list.map((item) => ({ ...item })));
        this.snackBar.open(
          err?.error?.detail || err?.error?.title || 'Failed to update user role.',
          'Close',
          { duration: 4000 },
        );
      },
    });
  }

  requestDeleteUser(user: ManagedUserDto): void {
    if (user.id === this.currentUserId()) {
      return;
    }
    this.pendingDeleteUserId.set(user.id);
  }

  cancelDeleteUser(): void {
    this.pendingDeleteUserId.set(null);
  }

  confirmDeleteUser(user: ManagedUserDto): void {
    if (user.id === this.currentUserId()) {
      return;
    }

    this.busyUserId.set(user.id);
    this.userManagementService.deleteUser(user.id).subscribe({
      next: () => {
        this.busyUserId.set(null);
        this.pendingDeleteUserId.set(null);
        this.users.update((list) => list.filter((item) => item.id !== user.id));
        this.snackBar.open(`Removed user ${user.username}.`, 'Close', { duration: 3000 });
      },
      error: (err) => {
        this.busyUserId.set(null);
        this.pendingDeleteUserId.set(null);
        this.snackBar.open(
          err?.error?.detail || err?.error?.title || 'Failed to delete user account.',
          'Close',
          { duration: 4000 },
        );
      },
    });
  }
}
