import { createContext, useCallback, useMemo, useState, type ReactNode } from 'react'
import { authApi } from '../api/endpoints/authApi'
import { tokenStorage } from '../api/apiClient'
import { legacyClaimApi } from '../api/endpoints/legacyClaimApi'
import type { CompleteLegacyClaimRequest } from '../types/legacy'
import type { AuthResponse, AuthUser, LoginRequest, RegisterRequest, RegisterResponse } from '../types/auth'

interface AuthContextValue {
  user: AuthUser | null
  isAuthenticated: boolean
  login: (request: LoginRequest) => Promise<void>
  register: (request: RegisterRequest) => Promise<RegisterResponse>
  verifyEmail: (userId: string, token: string) => Promise<void>
  /**
   * Refreshes the cached display name after the account edits itself. The JWT is not reissued -
   * its ClaimTypes.Name keeps the old value until it expires - but nothing authorizes on that
   * claim, and the interface reads this cache. Without it a rename appears not to have saved
   * until the user signs out and back in.
   */
  updateCachedDisplayName: (displayName: string) => void
  /** Activates a legacy record from its claim link and signs the member in. */
  completeLegacyClaim: (request: CompleteLegacyClaimRequest) => Promise<void>
  /** Called after a forced password change succeeds. */
  clearMustChangePassword: () => void
  logout: () => void
}

// eslint-disable-next-line react-refresh/only-export-components
export const AuthContext = createContext<AuthContextValue | undefined>(undefined)

const USER_STORAGE_KEY = 'psmpe.auth.user'

function readStoredUser(): AuthUser | null {
  const raw = localStorage.getItem(USER_STORAGE_KEY)
  return raw ? (JSON.parse(raw) as AuthUser) : null
}

export function AuthProvider({ children }: { children: ReactNode }) {
  const [user, setUser] = useState<AuthUser | null>(() => readStoredUser())

  const persist = useCallback((token: string, authUser: AuthUser) => {
    tokenStorage.set(token)
    localStorage.setItem(USER_STORAGE_KEY, JSON.stringify(authUser))
    setUser(authUser)
  }, [])

  const persistResponse = useCallback(
    (response: AuthResponse) =>
      persist(response.token, {
        email: response.email,
        displayName: response.displayName,
        roles: response.roles,
        permissions: response.permissions,
        mustChangePassword: response.mustChangePassword ?? false,
      }),
    [persist],
  )

  const login = useCallback(
    async (request: LoginRequest) => {
      persistResponse(await authApi.login(request))
    },
    [persistResponse],
  )

  const register = useCallback(async (request: RegisterRequest) => {
    // No token yet - the account can't be used until the email is verified (see verifyEmail).
    return authApi.register(request)
  }, [])

  const verifyEmail = useCallback(
    async (userId: string, token: string) => {
      persistResponse(await authApi.verifyEmail(userId, token))
    },
    [persistResponse],
  )

  const updateCachedDisplayName = useCallback((displayName: string) => {
    setUser((current) => {
      if (current === null) {
        return current
      }
      const next = { ...current, displayName }
      // Token deliberately untouched - only the cached profile changes.
      localStorage.setItem(USER_STORAGE_KEY, JSON.stringify(next))
      return next
    })
  }, [])

  const completeLegacyClaim = useCallback(
    async (request: CompleteLegacyClaimRequest) => persistResponse(await legacyClaimApi.complete(request)),
    [persistResponse],
  )

  const clearMustChangePassword = useCallback(() => {
    setUser((current) => {
      if (current === null) return current
      const next = { ...current, mustChangePassword: false }
      localStorage.setItem(USER_STORAGE_KEY, JSON.stringify(next))
      return next
    })
  }, [])

  const logout = useCallback(() => {
    tokenStorage.clear()
    localStorage.removeItem(USER_STORAGE_KEY)
    setUser(null)
  }, [])

  const value = useMemo(
    () => ({
      user,
      isAuthenticated: user !== null,
      login,
      register,
      verifyEmail,
      updateCachedDisplayName,
      completeLegacyClaim,
      clearMustChangePassword,
      logout,
    }),
    [user, login, register, verifyEmail, updateCachedDisplayName, completeLegacyClaim, clearMustChangePassword, logout],
  )

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>
}
