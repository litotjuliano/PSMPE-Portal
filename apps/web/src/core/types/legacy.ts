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

/** Must match LegacyAccountFilter on the server. Omit for "everyone". */
export type LegacyFilterValue = 'Unclaimed' | 'Claimed' | 'Any' | 'None'

export const LegacyFilterOptions: { value: LegacyFilterValue; label: string }[] = [
  { value: 'Unclaimed', label: 'Legacy – not activated' },
  { value: 'Claimed', label: 'Legacy – activated' },
  { value: 'Any', label: 'All legacy records' },
  { value: 'None', label: 'Exclude legacy records' },
]
