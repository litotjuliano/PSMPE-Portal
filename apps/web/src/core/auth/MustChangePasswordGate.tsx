import { useState, type FormEvent } from 'react'
import { Outlet } from 'react-router-dom'
import { isAxiosError } from 'axios'
import { useAuth } from './useAuth'
import { accountApi } from '../api/endpoints/accountApi'
import { AuthSplitLayout, AuthTextInput, PageMeta } from '../../integrations/template'

/**
 * After a staff-assisted activation the member signs in with a temporary password. Until they
 * choose their own, nothing else in the app is shown. Sits directly under ProtectedRoute.
 */
export function MustChangePasswordGate() {
  const { user, clearMustChangePassword, logout } = useAuth()
  const [current, setCurrent] = useState('')
  const [next, setNext] = useState('')
  const [confirm, setConfirm] = useState('')
  const [submitting, setSubmitting] = useState(false)
  const [error, setError] = useState<string | null>(null)

  if (!user?.mustChangePassword) {
    return <Outlet />
  }

  const handleSubmit = async (event: FormEvent) => {
    event.preventDefault()
    setError(null)
    if (next !== confirm) {
      setError('The two new passwords do not match.')
      return
    }
    setSubmitting(true)
    try {
      await accountApi.changePassword({ currentPassword: current, newPassword: next })
      clearMustChangePassword()
    } catch (err) {
      const data = isAxiosError(err) ? (err.response?.data as { message?: string; errors?: Record<string, string[]> } | undefined) : undefined
      setError(data?.errors ? Object.values(data.errors).flat().join(' ') : data?.message ?? 'Could not change your password. Please try again.')
    } finally {
      setSubmitting(false)
    }
  }

  return (
    <>
      <PageMeta title="Choose Your Password" />
      <AuthSplitLayout heading="Choose Your Password" subheading="You signed in with a temporary password. Please choose your own to continue.">
        <form onSubmit={handleSubmit} className="text-start w-full">
          <AuthTextInput label="Temporary password" type="password" id="current" autoComplete="current-password" required
            value={current} onChange={(e) => setCurrent(e.target.value)} />
          <div className="mt-4">
            <AuthTextInput label="New password" type="password" id="new" autoComplete="new-password" required
              value={next} onChange={(e) => setNext(e.target.value)} />
          </div>
          <div className="mt-4">
            <AuthTextInput label="Confirm new password" type="password" id="confirm" autoComplete="new-password" required
              value={confirm} onChange={(e) => setConfirm(e.target.value)} />
          </div>
          <p className="text-xs text-default-500 mt-2">At least 8 characters, with an uppercase letter, a lowercase letter and a number.</p>
          {error && <p className="text-sm text-danger mt-4">{error}</p>}
          <button type="submit" disabled={submitting} className="btn bg-primary text-white w-full min-h-11 mt-6 disabled:opacity-70">
            {submitting ? 'Saving…' : 'Save Password'}
          </button>
          <button type="button" onClick={logout} className="btn w-full mt-2 text-default-600">
            Sign out
          </button>
        </form>
      </AuthSplitLayout>
    </>
  )
}
