import { useCallback, useEffect, useState } from 'react'
import { isAxiosError } from 'axios'
import { legacyMembersApi } from '../../../core/api/endpoints/legacyMembersApi'
import { IdentityChecks, type LegacyAccount } from '../../../core/types/legacy'

function apiError(err: unknown): string {
  const data = isAxiosError(err) ? (err.response?.data as { message?: string } | undefined) : undefined
  return data?.message ?? 'Something went wrong. Please try again.'
}

interface Props {
  memberId: string
  /** Whether the signed-in user may manage members (send links / activate). */
  canManage: boolean
}

/** Shown on the admin member page for imported legacy records only. */
export function LegacyAccountPanel({ memberId, canManage }: Props) {
  const [account, setAccount] = useState<LegacyAccount | null>(null)
  const [linkEmail, setLinkEmail] = useState('')
  const [activateEmail, setActivateEmail] = useState('')
  const [identityCheck, setIdentityCheck] = useState('')
  const [confirmed, setConfirmed] = useState(false)
  const [busy, setBusy] = useState(false)
  const [message, setMessage] = useState<string | null>(null)
  const [temporaryPassword, setTemporaryPassword] = useState<string | null>(null)

  const load = useCallback(() => {
    legacyMembersApi.getAccount(memberId).then((a) => {
      setAccount(a)
      setActivateEmail(a.hasPlaceholderEmail ? '' : a.email)
    }).catch(() => {
      // Keep whatever was loaded before: a failed refresh must not hide the panel (or a temporary password).
      setAccount((previous) => previous)
    })
  }, [memberId])

  useEffect(load, [load])

  // A first-load failure leaves account null, which renders nothing; later failures keep the old value.
  if (!account?.isLegacy) return null

  const canAct = canManage && !account.isClaimed && account.memberStatus !== 'Deactivated'

  const sendLink = async () => {
    setBusy(true)
    setMessage(null)
    try {
      const result = await legacyMembersApi.sendClaimLink(memberId, linkEmail.trim() || undefined)
      setMessage(`Activation link sent to ${result.sentTo}.${result.devClaimLink ? ` (Dev link: ${result.devClaimLink})` : ''}`)
      setLinkEmail('')
      load()
    } catch (err) {
      setMessage(apiError(err))
    } finally {
      setBusy(false)
    }
  }

  const activate = async () => {
    setBusy(true)
    setMessage(null)
    try {
      const result = await legacyMembersApi.activateForMember(memberId, activateEmail.trim(), identityCheck)
      setTemporaryPassword(result.temporaryPassword)
      setMessage(`Account activated for ${result.email}.`)
      load()
    } catch (err) {
      setMessage(apiError(err))
    } finally {
      setBusy(false)
    }
  }

  return (
    <div className="card max-w-3xl mb-6">
      <div className="card-header flex items-center justify-between">
        <h4 className="card-title">Legacy membership record</h4>
        <span className={`text-xs font-semibold ${account.isClaimed ? 'text-success' : 'text-warning'}`}>
          {account.isClaimed
            ? `Activated ${account.claimedAt ? new Date(account.claimedAt).toLocaleDateString() : ''}`
            : account.memberStatus === 'Deactivated' ? 'Deactivated' : 'Not yet activated'}
        </span>
      </div>
      <div className="card-body grid grid-cols-1 gap-3 text-sm">
        <p><span className="text-default-500">Sign-in email: </span>{account.hasPlaceholderEmail ? <em>No email on file</em> : account.email}</p>
        {account.legacyFullName && <p><span className="text-default-500">Name as listed in the old directory: </span>{account.legacyFullName}</p>}
        {account.legacyMemberClass && <p><span className="text-default-500">Membership class: </span>{account.legacyMemberClass}</p>}
        {account.legacyNotes && <p className="whitespace-pre-wrap"><span className="text-default-500">Notes from the directory:</span>{'\n'}{account.legacyNotes}</p>}

        {canAct && (
          <>
            <div className="border-t border-default-200 pt-3">
              <p className="font-semibold mb-2">Send an activation link</p>
              <div className="flex flex-col md:flex-row gap-2">
                <input id="legacy-link-email" aria-label="Email to send the activation link to" className="form-input flex-1" type="email" value={linkEmail} onChange={(e) => setLinkEmail(e.target.value)}
                  placeholder={account.hasPlaceholderEmail ? 'Member\'s current email (required)' : 'Leave blank to use the email above, or enter a new one'} />
                <button type="button" className="btn bg-primary text-white" disabled={busy || (account.hasPlaceholderEmail && !linkEmail.trim())} onClick={sendLink}>Send link</button>
              </div>
            </div>

            <div className="border-t border-default-200 pt-3">
              <p className="font-semibold mb-1">Activate for the member</p>
              <p className="text-default-500 mb-2">For members who can't use the link themselves. They get a temporary password and must change it at first sign-in.</p>
              <div className="grid grid-cols-1 md:grid-cols-2 gap-2">
                <input id="legacy-activate-email" aria-label="Email they will sign in with" className="form-input" type="email" value={activateEmail} onChange={(e) => setActivateEmail(e.target.value)}
                  placeholder="Email they will sign in with" />
                <select id="legacy-identity-check" aria-label="How the member's identity was confirmed" className="form-input" value={identityCheck} onChange={(e) => setIdentityCheck(e.target.value)}>
                  <option value="">How did you confirm their identity?</option>
                  {IdentityChecks.map((c) => <option key={c.value} value={c.value}>{c.label}</option>)}
                </select>
              </div>
              <label className="flex items-start gap-2 mt-2">
                <input type="checkbox" className="mt-1" checked={confirmed} onChange={(e) => setConfirmed(e.target.checked)} />
                <span>I confirmed this person's identity and they agreed to the data privacy notice.</span>
              </label>
              <button type="button" className="btn bg-success text-white mt-2" disabled={busy || !confirmed || !identityCheck || !activateEmail.trim()} onClick={activate}>
                Activate account
              </button>
            </div>
          </>
        )}

        {temporaryPassword && (
          <div className="rounded border border-success/40 bg-success/10 p-3">
            <p>Give this temporary password to the member: <strong className="font-mono text-base">{temporaryPassword}</strong></p>
            <p className="text-default-500 mt-1">They must change it the first time they sign in. It won't be shown again.</p>
          </div>
        )}
        {message && <p role="status" className="text-default-600 break-all">{message}</p>}
      </div>
    </div>
  )
}
