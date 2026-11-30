import { apiClient } from '../apiClient'
import type { AssistedActivationResponse, LegacyAccount, SendLegacyClaimLinkResponse } from '../../types/legacy'

/** Staff actions on imported legacy members (keyed by member id). */
export const legacyMembersApi = {
  getAccount: (memberId: string) =>
    apiClient.get<LegacyAccount>(`/api/admin/legacy-members/${memberId}`).then((res) => res.data),

  sendClaimLink: (memberId: string, email?: string) =>
    apiClient
      .post<SendLegacyClaimLinkResponse>(`/api/admin/legacy-members/${memberId}/claim-link`, { email: email || null })
      .then((res) => res.data),

  activateForMember: (memberId: string, email: string, identityCheck: string) =>
    apiClient
      .post<AssistedActivationResponse>(`/api/admin/legacy-members/${memberId}/assisted-activation`, { email, identityCheck })
      .then((res) => res.data),
}
