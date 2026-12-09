import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import {
  ManagedUserDto,
  UpdateUserRoleRequest,
  UserManagementOverviewDto,
} from '../../models/user-management.models';
import { UserManagementService } from './user-management.service';

describe('UserManagementService', () => {
  let service: UserManagementService;
  let httpMock: HttpTestingController;

  const sampleOverview: UserManagementOverviewDto = {
    availableRoles: [
      { name: 'User', displayName: 'User', description: 'Standard access', isAdmin: false },
      { name: 'Admin', displayName: 'Admin', description: 'Admin access', isAdmin: true },
    ],
    users: [
      {
        id: 'u-1',
        username: 'admin',
        email: 'admin@example.com',
        role: 'Admin',
        isAdmin: true,
        hasPassword: true,
        externalProvider: null,
        createdAt: '2026-12-08T00:00:00Z',
        activeTokenCount: 1,
      },
    ],
  };

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), UserManagementService],
    });

    service = TestBed.inject(UserManagementService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('fetches user management overview via GET /api/account/users', async () => {
    const promise = firstValueFrom(service.getOverview());
    const req = httpMock.expectOne('/api/account/users');
    expect(req.request.method).toBe('GET');
    req.flush(sampleOverview);

    await expect(promise).resolves.toEqual(sampleOverview);
  });

  it('updates a user role via PUT /api/account/users/:id/role', async () => {
    const request: UpdateUserRoleRequest = { role: 'Admin' };
    const updatedUser: ManagedUserDto = {
      ...sampleOverview.users[0],
      id: 'u-2',
      username: 'member',
      role: 'Admin',
      isAdmin: true,
    };

    const promise = firstValueFrom(service.updateUserRole('u-2', request));
    const req = httpMock.expectOne('/api/account/users/u-2/role');
    expect(req.request.method).toBe('PUT');
    expect(req.request.body).toEqual(request);
    req.flush(updatedUser);

    await expect(promise).resolves.toEqual(updatedUser);
  });

  it('deletes a user via DELETE /api/account/users/:id', async () => {
    const promise = firstValueFrom(service.deleteUser('u-2'));
    const req = httpMock.expectOne('/api/account/users/u-2');
    expect(req.request.method).toBe('DELETE');
    req.flush(null);

    await expect(promise).resolves.toBeNull();
  });
});
