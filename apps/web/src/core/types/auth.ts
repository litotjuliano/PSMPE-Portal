export const Roles = {
  SuperAdmin: 'Super Admin',
  Admin: 'Admin',
  Manager: 'Manager',
  Accounts: 'Accounts',
  Approval: 'Approval',
  Member: 'Member',
} as const

export type Role = (typeof Roles)[keyof typeof Roles]

/** Super Admin is never assignable/visible through the app - provisioned only via seeding/config/direct DB. */
export const AssignableRoles = Object.values(Roles).filter((role) => role !== Roles.SuperAdmin)

export interface AuthResponse {
  token: string
  expiresAt: string
  email: string
  displayName: string
  roles: Role[]
  permissions: string[]
  /** True after a staff-assisted activation: the app forces a password change first. */
  mustChangePassword?: boolean
}

/** Permissions that make the CMS Content area meaningful to a user (any one is enough). */
export const ContentPermissions = [
  'content:create',
  'content:update',
  'content:delete',
  'content:manage-others',
] as const

export interface LoginRequest {
  email: string
  password: string
}

export interface RegisterRequest {
  email: string
  password: string
  displayName: string
  username?: string
  /** RA 10173 consent. Required — the API rejects registration when this is false or omitted. */
  dataPrivacyConsent: boolean
}

/**
 * Registration no longer returns a usable token - the account can't be used until the email is
 * confirmed. devVerificationLink is only populated outside Production (no real email provider is
 * configured yet), so the flow is testable without one.
 */
export interface RegisterResponse {
  email: string
  message: string
  devVerificationLink?: string
  emailSent: boolean
}

export interface VerifyEmailRequest {
  userId: string
  token: string
}

export interface ResendVerificationEmailRequest {
  email: string
}

export interface ResendVerificationEmailResponse {
  message: string
  devVerificationLink?: string
}

export interface ForgotPasswordResponse {
  message: string
  devResetLink?: string
}

export interface ResetPasswordRequest {
  userId: string
  token: string
  newPassword: string
}

export interface ResetPasswordResponse {
  message: string
}

/**
 * `needsConsent` is decided by the server, not derived here — bumping the wording version takes
 * effect without a frontend deploy. `consentedVersion`/`consentedAt` are null for accounts that
 * never consented (seeded/admin-created, or registered before it was recorded).
 */
export interface DataPrivacyConsentStatus {
  needsConsent: boolean
  currentVersion: string
  consentedVersion: string | null
  consentedAt: string | null
}

export interface AuthUser {
  email: string
  displayName: string
  roles: Role[]
  /** Snapshot from login. Absent on a session cached before this field existed - treat as none. */
  permissions?: string[]
  /** True after a staff-assisted activation: the app forces a password change first. */
  mustChangePassword?: boolean
}
