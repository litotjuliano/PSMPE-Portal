import type { LegacyFilterValue } from '../../types/legacy'
import { apiClient } from '../apiClient'
import type { Role } from '../../types/auth'

export interface UserSummary {
  id: string
  email: string
  displayName: string
  roles: Role[]
  createdAt: string
  emailConfirmed: boolean
  isLegacyImport: boolean
  isLegacyClaimed: boolean
  /** Null for accounts that never went through public sign-up (seeded, admin-created) — "no
   *  consent on record", not "refused". */
  dataPrivacyConsentAt: string | null
  dataPrivacyConsentVersion: string | null
  /** When a verification email was last handed to the mail provider for this account, or null if
   *  none has been sent. A send, not a delivery - it can still be in spam or have bounced. */
  verificationEmailLastSentAt: string | null
}

export interface BulkResendResult {
  /** Every unverified account (Super Admin excluded), whether or not this call reached it. */
  total: number
  attempted: number
  sent: number
  failed: number
  /** True when sending gave up after repeated failures - the email provider looks to be down. */
  stoppedEarly: boolean
}

export interface RoleSummary {
  id: string
  name: Role
  permissions: string[]
}

export interface PagedResult<T> {
  items: T[]
  totalCount: number
  page: number
  pageSize: number
}

export interface GetUsersParams {
  page?: number
  pageSize?: number
  sortBy?: 'displayName' | 'email' | 'createdAt' | 'emailConfirmed'
  sortDir?: 'asc' | 'desc'
  /** Matches display name or email - case-insensitive substring match. */
  search?: string
  /** Union of every role listed - a user matching any one of them is included. */
  roles?: Role[]
  legacy?: LegacyFilterValue
}

export interface CreateUserRequest {
  email: string
  displayName: string
  password: string
  role?: Role
}

export interface UpdateUserRequest {
  displayName: string
  email: string
  newPassword?: string
}

export const adminApi = {
  getUsers: (params: GetUsersParams = {}) =>
    apiClient.get<PagedResult<UserSummary>>('/api/admin/users', { params }).then((res) => res.data),

  getUserById: (id: string) => apiClient.get<UserSummary>(`/api/admin/users/${id}`).then((res) => res.data),

  createUser: (request: CreateUserRequest) =>
    apiClient.post<UserSummary>('/api/admin/users', request).then((res) => res.data),

  updateUser: (id: string, request: UpdateUserRequest) =>
    apiClient.put(`/api/admin/users/${id}`, request).then((res) => res.data),

  deleteUser: (id: string) => apiClient.delete(`/api/admin/users/${id}`).then((res) => res.data),

  assignRole: (userId: string, role: Role) =>
    apiClient.post(`/api/admin/users/${userId}/roles`, { role }).then((res) => res.data),

  removeRole: (userId: string, role: Role) =>
    apiClient.delete(`/api/admin/users/${userId}/roles`, { data: { role } }).then((res) => res.data),

  verifyEmail: (userId: string) => apiClient.post(`/api/admin/users/${userId}/verify-email`).then((res) => res.data),

  /** Emails the same reset link self-service forgot-password issues - the administrator never
   *  sees or sets the password. Also the recovery path for a locked-out account, since completing
   *  a reset clears the lockout. */
  sendPasswordReset: (userId: string) =>
    apiClient.post(`/api/admin/users/${userId}/password-reset`).then(() => undefined),
  resendVerificationEmail: (userId: string) =>
    apiClient.post(`/api/admin/users/${userId}/resend-verification`).then(() => undefined),
  resendVerificationToAllUnverified: () =>
    apiClient.post<BulkResendResult>('/api/admin/users/resend-verification').then((res) => res.data),

  getRoles: () => apiClient.get<RoleSummary[]>('/api/admin/roles').then((res) => res.data),

  updateRolePermissions: (roleId: string, permissions: string[]) =>
    apiClient.put(`/api/admin/roles/${roleId}/permissions`, { permissions }).then((res) => res.data),

  getPermissions: () => apiClient.get<string[]>('/api/admin/permissions').then((res) => res.data),
}
