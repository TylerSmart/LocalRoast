import { HttpClient } from '@angular/common/http';
import { Service, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { apiUrl } from '../../api/api-url';
import {
  CreateUserInviteRequest,
  CreatedUserInviteDto,
  UserInviteDto,
} from '../../models/user-invite.models';

@Service()
export class UserInviteService {
  private readonly http = inject(HttpClient);

  getInvites(): Observable<UserInviteDto[]> {
    return this.http.get<UserInviteDto[]>(apiUrl('/account/invites'));
  }

  createInvite(request: CreateUserInviteRequest): Observable<CreatedUserInviteDto> {
    return this.http.post<CreatedUserInviteDto>(apiUrl('/account/invites'), request);
  }

  revokeInvite(id: string): Observable<UserInviteDto> {
    return this.http.post<UserInviteDto>(apiUrl(`/account/invites/${id}/revoke`), {});
  }

  deleteInvite(id: string): Observable<void> {
    return this.http.delete<void>(apiUrl(`/account/invites/${id}`));
  }
}
