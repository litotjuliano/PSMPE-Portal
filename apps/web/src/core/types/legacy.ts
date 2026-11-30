export interface LegacyClaimRequestResponse {
  message: string
  devClaimLink?: string | null
}

export interface LegacyClaimPreview {
  displayName: string
  membershipNo: string | null
  email: string
}

export interface CompleteLegacyClaimRequest {
  userId: string
  token: string
  newPassword: string
  dataPrivacyConsent: boolean
}

export interface LegacyAccount {
  isLegacy: boolean
  isClaimed: boolean
  claimedAt: string | null
  email: string
  hasPlaceholderEmail: boolean
  legacyFullName: string | null
  legacyMemberClass: string | null
  legacyNotes: string | null
  importBatch: string | null
  memberStatus: string
}

export interface SendLegacyClaimLinkResponse {
  sentTo: string
  devClaimLink?: string | null
}

export interface AssistedActivationResponse {
  email: string
  temporaryPassword: string
}

/** Must match LegacyAccount.IdentityChecks on the server. */
export const IdentityChecks = [
  { value: 'PrcIdSeen', label: 'PRC ID seen' },
  { value: 'Phone', label: 'Phone call' },
  { value: 'VideoCall', label: 'Video call' },
  { value: 'WalkIn', label: 'Walk-in' },
] as const
