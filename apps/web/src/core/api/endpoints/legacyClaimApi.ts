import { apiClient } from '../apiClient'
import type { AuthResponse } from '../../types/auth'
import type { CompleteLegacyClaimRequest, LegacyClaimPreview, LegacyClaimRequestResponse } from '../../types/legacy'

/** Public endpoints for activating an imported legacy membership record. */
export const legacyClaimApi = {
  requestClaim: (email: string) =>
    apiClient.post<LegacyClaimRequestResponse>('/api/auth/legacy-claim', { email }).then((res) => res.data),

  preview: (userId: string, token: string) =>
    apiClient.post<LegacyClaimPreview>('/api/auth/legacy-claim/preview', { userId, token }).then((res) => res.data),

  complete: (request: CompleteLegacyClaimRequest) =>
    apiClient.post<AuthResponse>('/api/auth/legacy-claim/complete', request).then((res) => res.data),
}
