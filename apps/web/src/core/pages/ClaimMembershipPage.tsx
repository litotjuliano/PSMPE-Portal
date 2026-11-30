import { useState, type FormEvent } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { isAxiosError } from 'axios'
import { LuChevronLeft } from 'react-icons/lu'
import { legacyClaimApi } from '../api/endpoints/legacyClaimApi'
import { AuthSplitLayout, AuthTextInput, PageMeta } from '../../integrations/template'

/** Step 1 of activating an imported legacy membership record: request a link by email. */
export function ClaimMembershipPage() {
  const [searchParams] = useSearchParams()
  const [email, setEmail] = useState(searchParams.get('email') ?? '')
  const [submitting, setSubmitting] = useState(false)
  const [message, setMessage] = useState<string | null>(null)
  const [devLink, setDevLink] = useState<string | null>(null)
  const [error, setError] = useState<string | null>(null)

  const handleSubmit = async (event: FormEvent) => {
    event.preventDefault()
    setSubmitting(true)
    setError(null)
    try {
      const response = await legacyClaimApi.requestClaim(email)
      setMessage(response.message)
      setDevLink(response.devClaimLink ?? null)
    } catch (err) {
      setError(
        (isAxiosError(err) && (err.response?.data as { message?: string } | undefined)?.message) ||
          'Could not process your request right now. Please try again in a moment.',
      )
    } finally {
      setSubmitting(false)
    }
  }

  return (
    <>
      <PageMeta title="Claim Your Membership" />
      <AuthSplitLayout heading="Claim Your Membership" subheading="Already a PSMPE member? Activate your existing record.">
        {message ? (
          <div className="w-full">
            <p className="text-sm text-default-600 mb-4">{message}</p>
            {devLink && (
              <p className="text-xs text-default-500 mb-4 break-all">
                Dev only (no email provider configured):{' '}
                <a href={devLink} className="text-primary underline">
                  {devLink}
                </a>
              </p>
            )}
            <p className="text-sm text-default-500 mb-4">
              If nothing arrives within an hour, check your spam folder or contact your chapter or the PSMPE office.
              No email arrived, or you no longer use that address? Staff can activate your account for you.
            </p>
            <p className="text-center text-sm text-default-500">
              <Link to="/login" className="font-semibold text-primary">
                Back to sign in
              </Link>
            </p>
          </div>
        ) : (
          <form onSubmit={handleSubmit} className="text-start w-full">
            <p className="text-sm text-default-600 mb-4">
              Enter the email address you gave PSMPE. We'll send you a link to set your password.
            </p>
            <AuthTextInput
              label="Email you gave PSMPE"
              type="email"
              id="email"
              placeholder="you@example.com"
              autoComplete="email"
              required
              value={email}
              onChange={(e) => setEmail(e.target.value)}
            />
            <p className="text-xs text-default-500 mt-3">
              No email on file, or it no longer works? Contact your chapter or the PSMPE office — staff can activate your
              account for you.
            </p>
            {error && (
              <p role="alert" className="text-sm text-danger mt-4">
                {error}
              </p>
            )}
            <div className="flex justify-between items-center mt-8">
              <Link to="/login" className="inline-flex justify-center items-center gap-1 text-primary hover:text-primary/80 font-semibold">
                <LuChevronLeft className="size-4" aria-hidden="true" /> Back to sign in
              </Link>
              <button type="submit" disabled={submitting} className="btn bg-primary text-white min-h-11 disabled:opacity-70">
                {submitting ? 'Sending…' : 'Send Activation Link'}
              </button>
            </div>
          </form>
        )}
      </AuthSplitLayout>
    </>
  )
}
