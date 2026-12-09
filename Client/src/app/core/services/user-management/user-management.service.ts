import { HttpClient } from '@angular/common/http';
import { Service, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { apiUrl } from '../../api/api-url';
import {
  ManagedUserDto,
  UpdateUserRoleRequest,
  UserManagementOverviewDto,
} from '../../models/user-management.models';

@Service()
export class UserManagementService {
  private readonly http = inject(HttpClient);

  getOverview(): Observable<UserManagementOverviewDto> {
    return this.http.get<UserManagementOverviewDto>(apiUrl('/account/users'));
  }

  updateUserRole(userId: string, request: UpdateUserRoleRequest): Observable<ManagedUserDto> {
    return this.http.put<ManagedUserDto>(apiUrl(`/account/users/${userId}/role`), request);
  }

  deleteUser(userId: string): Observable<void> {
    return this.http.delete<void>(apiUrl(`/account/users/${userId}`));
  }
}
