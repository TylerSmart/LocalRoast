import { provideAnimationsAsync } from '@angular/platform-browser/animations/async';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatSnackBar } from '@angular/material/snack-bar';
import { of, throwError } from 'rxjs';
import { UserManagementOverviewDto } from '../../../core/models/user-management.models';
import { AuthService } from '../../../core/services/auth/auth.service';
import { UserInviteService } from '../../../core/services/user-invite/user-invite.service';
import { UserManagementService } from '../../../core/services/user-management/user-management.service';
import { UsersManagementPanelComponent } from './users-management-panel.component';

describe('UsersManagementPanelComponent', () => {
  let component: UsersManagementPanelComponent;
  let fixture: ComponentFixture<UsersManagementPanelComponent>;

  let mockUserManagementService: {
    getOverview: ReturnType<typeof vi.fn>;
    updateUserRole: ReturnType<typeof vi.fn>;
    deleteUser: ReturnType<typeof vi.fn>;
  };

  let mockInviteService: {
    getInvites: ReturnType<typeof vi.fn>;
    createInvite: ReturnType<typeof vi.fn>;
    revokeInvite: ReturnType<typeof vi.fn>;
    deleteInvite: ReturnType<typeof vi.fn>;
  };

  let mockAuthService: {
    currentUser: ReturnType<typeof vi.fn>;
  };

  let mockSnackBar: {
    open: ReturnType<typeof vi.fn>;
  };

  const sampleOverview: UserManagementOverviewDto = {
    availableRoles: [
      { name: 'User', displayName: 'User', description: 'Standard user', isAdmin: false },
      { name: 'Admin', displayName: 'Admin', description: 'Full admin', isAdmin: true },
    ],
    users: [
      {
        id: 'u-admin',
        username: 'owneradmin',
        email: 'owner@example.com',
        role: 'Admin',
        isAdmin: true,
        hasPassword: true,
        externalProvider: null,
        createdAt: '2026-12-08T00:00:00Z',
        activeTokenCount: 1,
      },
      {
        id: 'u-member',
        username: 'familymember',
        email: 'family@example.com',
        role: 'User',
        isAdmin: false,
        hasPassword: true,
        externalProvider: null,
        createdAt: '2026-12-09T00:00:00Z',
        activeTokenCount: 0,
      },
    ],
  };

  beforeEach(async () => {
    mockUserManagementService = {
      getOverview: vi.fn().mockReturnValue(of(sampleOverview)),
      updateUserRole: vi.fn(),
      deleteUser: vi.fn(),
    };

    mockInviteService = {
      getInvites: vi.fn().mockReturnValue(of([])),
      createInvite: vi.fn(),
      revokeInvite: vi.fn(),
      deleteInvite: vi.fn(),
    };

    mockAuthService = {
      currentUser: vi.fn().mockReturnValue({
        id: 'u-admin',
        username: 'owneradmin',
        email: 'owner@example.com',
        isAdmin: true,
        role: 'Admin',
      }),
    };

    mockSnackBar = {
      open: vi.fn(),
    };

    await TestBed.configureTestingModule({
      imports: [UsersManagementPanelComponent],
      providers: [
        provideAnimationsAsync(),
        { provide: UserManagementService, useValue: mockUserManagementService },
        { provide: UserInviteService, useValue: mockInviteService },
        { provide: AuthService, useValue: mockAuthService },
        { provide: MatSnackBar, useValue: mockSnackBar },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(UsersManagementPanelComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('loads and renders registered users and invitations panel', () => {
    expect(mockUserManagementService.getOverview).toHaveBeenCalledTimes(1);
    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('[data-testid="managed-user-row-owneradmin"]')).toBeTruthy();
    expect(compiled.querySelector('[data-testid="managed-user-row-familymember"]')).toBeTruthy();
    expect(compiled.querySelector('app-user-invites-panel')).toBeTruthy();
  });

  it('updates a user role when changeUserRole is invoked', () => {
    const targetUser = sampleOverview.users[1];
    mockUserManagementService.updateUserRole.mockReturnValue(
      of({ ...targetUser, role: 'Admin', isAdmin: true }),
    );

    component.changeUserRole(targetUser, 'Admin');
    fixture.detectChanges();

    expect(mockUserManagementService.updateUserRole).toHaveBeenCalledWith('u-member', {
      role: 'Admin',
    });
    expect(mockSnackBar.open).toHaveBeenCalled();
  });

  it('removes a non-self user after confirmation', () => {
    const targetUser = sampleOverview.users[1];
    mockUserManagementService.deleteUser.mockReturnValue(of(undefined));

    component.requestDeleteUser(targetUser);
    fixture.detectChanges();
    component.confirmDeleteUser(targetUser);
    fixture.detectChanges();

    expect(mockUserManagementService.deleteUser).toHaveBeenCalledWith('u-member');
    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('[data-testid="managed-user-row-familymember"]')).toBeNull();
  });

  it('renders error banner when user overview fails to load', () => {
    mockUserManagementService.getOverview.mockReturnValue(
      throwError(() => ({ error: { detail: 'Forbidden' } })),
    );
    component.loadOverview();
    fixture.detectChanges();

    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('.alert-error')?.textContent).toContain('Forbidden');
  });
});
