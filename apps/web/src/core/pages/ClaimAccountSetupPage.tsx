import { useEffect, useState, type FormEvent } from 'react'
import { Link, useNavigate, useSearchParams } from 'react-router-dom'
import { isAxiosError } from 'axios'
import { useAuth } from '../auth/useAuth'
import { legacyClaimApi } from '../api/endpoints/legacyClaimApi'
import type { LegacyClaimPreview } from '../types/legacy'
import { DataPrivacyConsentText } from '../constants/dataPrivacyConsent'
import { AuthSplitLayout, AuthTextInput, PageMeta } from '../../integrations/template'

function errorText(err: unknown, fallback: string): string {
  if (!isAxiosError(err) || !err.response) return 'Could not reach the server. Please check your connection and try again.'
  const data = err.response.data as { message?: string; errors?: Record<string, string[]> } | undefined
  if (data?.errors) return Object.values(data.errors).flat().join(' ')
  return data?.message ?? fallback
}

/** Step 2: opened from the emailed link. Shows whose record it is, then sets password + consent. */
export function ClaimAccountSetupPage() {
  const [searchParams] = useSearchParams()
  const userId = searchParams.get('userId') ?? ''
  const token = searchParams.get('token') ?? ''
  const { completeLegacyClaim } = useAuth()
  const navigate = useNavigate()

  const [preview, setPreview] = useState<LegacyClaimPreview | null>(null)
  const [previewError, setPreviewError] = useState<string | null>(null)
  const linkError =
    !userId || !token
      ? 'This activation link is incomplete. Please open the link from your email again.'
      : previewError
  const [password, setPassword] = useState('')
  const [confirm, setConfirm] = useState('')
  const [consent, setConsent] = useState(false)
  const [submitting, setSubmitting] = useState(false)
  const [error, setError] = useState<string | null>(null)

  useEffect(() => {
    if (!userId || !token) return
    let cancelled = false
    legacyClaimApi
      .preview(userId, token)
      .then((result) => {
        if (!cancelled) setPreview(result)
      })
      .catch((err) => {
        if (!cancelled) setPreviewError(errorText(err, 'This activation link is invalid or has expired.'))
      })
    return () => {
      cancelled = true
    }
  }, [userId, token])

  const handleSubmit = async (event: FormEvent) => {
    event.preventDefault()
    setError(null)
    if (password !== confirm) {
      setError('The two passwords do not match.')
      return
    }
    if (!consent) {
      setError('Please agree to the data privacy notice to continue.')
      return
    }
    setSubmitting(true)
    try {
      await completeLegacyClaim({ userId, token, newPassword: password, dataPrivacyConsent: true })
      navigate('/profile', { state: { justClaimed: true } })
    } catch (err) {
      setError(errorText(err, 'Could not activate your account. Please try again.'))
    } finally {
      setSubmitting(false)
    }
  }

  return (
    <>
      <PageMeta title="Activate Your Account" />
      <AuthSplitLayout heading="Activate Your Account" subheading="Set a password for your PSMPE membership record.">
        {linkError ? (
          <div className="w-full">
            <p className="text-sm text-danger mb-4">{linkError}</p>
            <p className="text-center text-sm">
              <Link to="/claim-membership" className="font-semibold text-primary">
                Request a new activation link
              </Link>
            </p>
          </div>
        ) : !preview ? (
          <p className="text-sm text-default-500">Checking your link…</p>
        ) : (
          <form onSubmit={handleSubmit} className="text-start w-full">
            <dl className="text-sm mb-6 grid grid-cols-[auto_1fr] gap-x-4 gap-y-1">
              <dt className="text-default-500">Name</dt>
              <dd className="font-semibold">{preview.displayName}</dd>
              <dt className="text-default-500">Membership No.</dt>
              <dd className="font-semibold">{preview.membershipNo ?? '—'}</dd>
              <dt className="text-default-500">Sign-in email</dt>
              <dd className="font-semibold break-all">{preview.email}</dd>
            </dl>
            <AuthTextInput label="New password" type="password" id="password" autoComplete="new-password" required
              value={password} onChange={(e) => setPassword(e.target.value)} />
            <div className="mt-4">
              <AuthTextInput label="Confirm password" type="password" id="confirm" autoComplete="new-password" required
                value={confirm} onChange={(e) => setConfirm(e.target.value)} />
            </div>
            <p className="text-xs text-default-500 mt-2">At least 8 characters, with an uppercase letter, a lowercase letter and a number.</p>
            <div className="mt-6 max-h-48 overflow-y-auto rounded border border-default-200 p-3 text-xs text-default-600">
              <DataPrivacyConsentText />
            </div>
            <label className="flex items-start gap-2 mt-3 text-sm">
              <input type="checkbox" className="mt-1" checked={consent} onChange={(e) => setConsent(e.target.checked)} />
              <span>I have read and agree to the data privacy notice.</span>
            </label>
            {error && <p className="text-sm text-danger mt-4">{error}</p>}
            <button type="submit" disabled={submitting} className="btn bg-primary text-white w-full min-h-11 mt-6 disabled:opacity-70">
              {submitting ? 'Activating…' : 'Activate My Account'}
            </button>
          </form>
        )}
      </AuthSplitLayout>
    </>
  )
}
