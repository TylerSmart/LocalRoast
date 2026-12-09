import { provideAnimationsAsync } from '@angular/platform-browser/animations/async';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatSnackBar } from '@angular/material/snack-bar';
import { of, throwError } from 'rxjs';
import { CreatedUserInviteDto, UserInviteDto } from '../../../core/models/user-invite.models';
import { UserInviteService } from '../../../core/services/user-invite/user-invite.service';
import { UserInvitesPanelComponent } from './user-invites-panel.component';

describe('UserInvitesPanelComponent', () => {
  let component: UserInvitesPanelComponent;
  let fixture: ComponentFixture<UserInvitesPanelComponent>;
  let mockInviteService: {
    getInvites: ReturnType<typeof vi.fn>;
    createInvite: ReturnType<typeof vi.fn>;
    revokeInvite: ReturnType<typeof vi.fn>;
    deleteInvite: ReturnType<typeof vi.fn>;
  };
  let mockSnackBar: {
    open: ReturnType<typeof vi.fn>;
  };

  const sampleInvite: UserInviteDto = {
    id: 'inv-123',
    label: 'Partner',
    email: null,
    tokenPrefix: 'inv_abcdef12',
    createdAt: '2026-12-08T00:00:00Z',
    expiresAt: '2026-12-15T00:00:00Z',
    redeemedAt: null,
    redeemedByUsername: null,
    revokedAt: null,
    isActive: true,
    isRevoked: false,
    isRedeemed: false,
    isExpired: false,
  };

  beforeEach(async () => {
    mockInviteService = {
      getInvites: vi.fn().mockReturnValue(of([sampleInvite])),
      createInvite: vi.fn(),
      revokeInvite: vi.fn(),
      deleteInvite: vi.fn(),
    };
    mockSnackBar = {
      open: vi.fn(),
    };

    await TestBed.configureTestingModule({
      imports: [UserInvitesPanelComponent],
      providers: [
        provideAnimationsAsync(),
        { provide: UserInviteService, useValue: mockInviteService },
        { provide: MatSnackBar, useValue: mockSnackBar },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(UserInvitesPanelComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('loads and displays existing invitations', () => {
    expect(component).toBeTruthy();
    expect(mockInviteService.getInvites).toHaveBeenCalled();
    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('.invite-label')?.textContent).toContain('Partner');
  });

  it('creates an invite and shows one-time invite link banner', () => {
    const created: CreatedUserInviteDto = {
      invite: { ...sampleInvite, id: 'inv-456', label: 'Guest', email: 'guest@example.com' },
      plaintextToken: 'inv_mockPlaintextInviteToken1234567890',
    };
    mockInviteService.createInvite.mockReturnValue(of(created));

    component.inviteForm.controls.label.setValue('Guest');
    component.inviteForm.controls.email.setValue('guest@example.com');
    component.inviteForm.controls.expirationDays.setValue(7);
    component.createInvite();
    fixture.detectChanges();

    expect(mockInviteService.createInvite).toHaveBeenCalledWith({
      label: 'Guest',
      email: 'guest@example.com',
      expirationDays: 7,
      role: 'User',
    });
    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('.invite-link-value')?.textContent).toContain(
      '/login?invite=inv_mockPlaintextInviteToken1234567890',
    );
  });

  it('revokes an invite and updates badge', () => {
    mockInviteService.revokeInvite.mockReturnValue(
      of({
        ...sampleInvite,
        isActive: false,
        isRevoked: true,
        revokedAt: '2026-12-08T01:00:00Z',
      }),
    );

    component.revokeInvite(sampleInvite);
    fixture.detectChanges();

    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('.badge-revoked')?.textContent).toContain('Revoked');
  });

  it('deletes an invite and shows empty state', () => {
    mockInviteService.deleteInvite.mockReturnValue(of(undefined));

    component.deleteInvite(sampleInvite);
    fixture.detectChanges();

    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('.empty-invites-state')).toBeTruthy();
  });

  it('renders error banner when loading invites fails', () => {
    mockInviteService.getInvites.mockReturnValue(
      throwError(() => ({ error: { detail: 'Forbidden' } })),
    );
    component.loadInvites();
    fixture.detectChanges();

    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('.alert-error')?.textContent).toContain('Forbidden');
  });
});
