import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import {
  CreateUserInviteRequest,
  CreatedUserInviteDto,
  UserInviteDto,
} from '../../models/user-invite.models';
import { UserInviteService } from './user-invite.service';

describe('UserInviteService', () => {
  let service: UserInviteService;
  let httpMock: HttpTestingController;

  const mockInvite: UserInviteDto = {
    id: 'inv-1',
    label: 'Family Member',
    email: 'family@example.com',
    tokenPrefix: 'inv_abcd1234',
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

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), UserInviteService],
    });

    service = TestBed.inject(UserInviteService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('fetches invites via GET /api/account/invites', async () => {
    const promise = firstValueFrom(service.getInvites());
    const req = httpMock.expectOne('/api/account/invites');
    expect(req.request.method).toBe('GET');
    req.flush([mockInvite]);

    await expect(promise).resolves.toEqual([mockInvite]);
  });

  it('creates an invite via POST /api/account/invites', async () => {
    const request: CreateUserInviteRequest = {
      label: 'Family Member',
      email: 'family@example.com',
      expirationDays: 7,
    };
    const createdDto: CreatedUserInviteDto = {
      invite: mockInvite,
      plaintextToken: 'inv_secret1234567890abcdefghijklmnop',
    };

    const promise = firstValueFrom(service.createInvite(request));
    const req = httpMock.expectOne('/api/account/invites');
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual(request);
    req.flush(createdDto);

    await expect(promise).resolves.toEqual(createdDto);
  });

  it('revokes an invite via POST /api/account/invites/:id/revoke', async () => {
    const revokedInvite = { ...mockInvite, isRevoked: true, isActive: false };

    const promise = firstValueFrom(service.revokeInvite('inv-1'));
    const req = httpMock.expectOne('/api/account/invites/inv-1/revoke');
    expect(req.request.method).toBe('POST');
    req.flush(revokedInvite);

    await expect(promise).resolves.toEqual(revokedInvite);
  });

  it('deletes an invite via DELETE /api/account/invites/:id', async () => {
    const promise = firstValueFrom(service.deleteInvite('inv-1'));
    const req = httpMock.expectOne('/api/account/invites/inv-1');
    expect(req.request.method).toBe('DELETE');
    req.flush(null);

    await expect(promise).resolves.toBeNull();
  });
});
