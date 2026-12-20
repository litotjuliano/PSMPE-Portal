import { useEffect, useRef, useState } from 'react'
import { LuEye, LuTriangleAlert, LuUpload } from 'react-icons/lu'
import { memberApi } from '../../../../core/api/endpoints/memberApi'
import { paymentApi, type MembershipFees, type Payment } from '../../../../core/api/endpoints/paymentApi'
import { uploadApi } from '../../../../core/api/endpoints/uploadApi'
import type { Member } from '../../../../core/types/member'
import { describeError } from '../../../../core/utils/apiError'
import { ConfirmationModal } from './ConfirmationModal'
import { FilePreviewModal } from './FilePreviewModal'
import { PipeStepper } from './PipeStepper'
import { StandardButton } from './StandardButton'

const MAX_LENGTH = 32

// Philippine calendar day (UTC+8, no DST) - the server's "today" for the issue-date default and future check.
const manilaToday = () => new Date(Date.now() + 8 * 3600_000).toISOString().slice(0, 10)

/** Long enough that a normal typing burst is one request, short enough to feel immediate. */
const CHECK_DEBOUNCE_MS = 350

type AvailabilityStatus = 'idle' | 'checking' | 'available' | 'taken' | 'unknown'

const STEP_RMP = 0
const STEP_PAYMENT = 1
const STEP_ID = 2
const STEP_CONFIRM = 3

const STEPS = ['RMP Licence', 'Payment', 'Membership ID', 'Confirm']

const peso = new Intl.NumberFormat('en-PH', { style: 'currency', currency: 'PHP' })

interface ApproveApplicationWizardProps {
  /** Null closes the wizard; a member opens it. */
  member: Member | null
  /** Called after a successful approval so the caller can refetch. */
  onApproved: () => void | Promise<void>
  onCancel: () => void
}

/**
 * The single path for admitting an application, replacing the old Membership-ID-only dialog.
 *
 * Approving used to be possible while the applicant's RMP licence had never been checked — the
 * licence is the eligibility criterion, and approving issues a control number, generates a receipt
 * and emails the member, so doing it first was backwards. `MemberService.ApproveAsync` now refuses
 * an unverified member outright; this wizard is what stops that gate becoming a round trip between
 * two tabs, by putting the verification decision immediately before the approval it blocks.
 *
 * An already-verified member skips straight to step 2 — re-verifying would write a meaningless
 * extra row into `PrcVerificationHistory`.
 */
export const ApproveApplicationWizard = ({ member, onApproved, onCancel }: ApproveApplicationWizardProps) => {
  const [step, setStep] = useState(0)
  const [verified, setVerified] = useState(false)
  const [membershipNo, setMembershipNo] = useState('')
  const [certificateNo, setCertificateNo] = useState('')
  const [issueDate, setIssueDate] = useState(manilaToday)
  const [availability, setAvailability] = useState<AvailabilityStatus>('idle')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [rejecting, setRejecting] = useState(false)
  const [previewing, setPreviewing] = useState(false)

  // Payment step. An applicant who came through the wizard already has a payment (created at
  // submit) and the admin only reviews it; an admin-created profile has none, so the admin records
  // what was actually paid. Both end at the same place: Confirm sends one request that admits the
  // member and accepts the payment together.
  const [existingPayment, setExistingPayment] = useState<Payment | null>(null)
  const [paymentsLoaded, setPaymentsLoaded] = useState(false)
  const [fees, setFees] = useState<MembershipFees | null>(null)
  const [amount, setAmount] = useState('')
  // Auto-synced from `amount` as it's typed (see handleAmountChange) until the admin directly
  // toggles the checkbox themselves - portalManuallyToggledRef then latches so a later typo fix in
  // Amount can't silently overwrite a deliberate override with no warning. Reset alongside the
  // rest of the payment-step state below whenever the wizard opens for a different member, so a
  // fresh session always starts in auto-sync mode.
  const [includePortalAccess, setIncludePortalAccess] = useState(false)
  const portalManuallyToggledRef = useRef(false)
  const [referenceNo, setReferenceNo] = useState('')
  const [paidOn, setPaidOn] = useState(() => new Date().toISOString().slice(0, 10))
  const [proofKey, setProofKey] = useState<string | null>(null)
  const [uploadingProof, setUploadingProof] = useState(false)
  const [previewingPayment, setPreviewingPayment] = useState(false)
  const proofInputRef = useRef<HTMLInputElement>(null)

  const isOpen = member !== null
  const memberId = member?.id
  // A member can be listed for verification either because their licence was never reviewed or
  // because they changed it after submitting; the pending value is what's under review when set.
  const licenceUnderReview = member?.pendingPrcLicenseNo ?? member?.prcLicenseNo ?? null

  useEffect(() => {
    if (!member) return
    const alreadyVerified = member.prcIdVerified
    setVerified(alreadyVerified)
    setStep(alreadyVerified ? STEP_PAYMENT : STEP_RMP)
    setMembershipNo('')
    setCertificateNo('')
    setIssueDate(manilaToday())
    setAvailability('idle')
    setBusy(false)
    setError(null)
    setRejecting(false)
    setPreviewing(false)

    setExistingPayment(null)
    setPaymentsLoaded(false)
    setProofKey(null)
    setReferenceNo('')
    setPaidOn(new Date().toISOString().slice(0, 10))
    // Opt-in default: a fresh walk-in entry starts unticked at the without-portal amount, same as
    // the registration wizard's own default. Otherwise this would leak the previous wizard
    // session's checkbox state onto an unrelated member.
    setIncludePortalAccess(false)
    portalManuallyToggledRef.current = false
    if (proofInputRef.current) proofInputRef.current.value = ''

    void Promise.all([paymentApi.getPaymentsForMember(member.id), paymentApi.getFees()])
      .then(([payments, loadedFees]) => {
        const registration = payments.find((p) => p.kind === 'NewMembership' && p.status !== 'Rejected')
        setExistingPayment(registration ?? null)
        setFees(loadedFees)
        // Pre-filled with what PSMPE actually charges, so the common walk-in case is one click.
        setAmount(registration ? String(registration.amount) : String(loadedFees.registrationTotalWithoutPortal))
      })
      .catch(() => setError('Could not load this member\'s payment details.'))
      .finally(() => setPaymentsLoaded(true))
  }, [member])

  const trimmed = membershipNo.trim()
  const tooLong = trimmed.length > MAX_LENGTH
  const trimmedCertificateNo = certificateNo.trim()
  const certificateTooLong = trimmedCertificateNo.length > MAX_LENGTH

  // Same advisory pre-check the standalone dialog had: the approve call re-checks, and the
  // database's case-insensitive unique index is the actual guarantee.
  useEffect(() => {
    if (!isOpen || step !== STEP_ID || !trimmed || tooLong) {
      setAvailability('idle')
      return
    }

    let cancelled = false
    setAvailability('checking')
    const timer = setTimeout(() => {
      memberApi
        .checkMembershipNoAvailability(trimmed, memberId)
        .then((result) => {
          // Discard a response for a value that's since been typed over - debounced requests can
          // resolve out of order.
          if (cancelled || result.membershipNo !== trimmed) return
          setAvailability(result.isAvailable ? 'available' : 'taken')
        })
        .catch(() => {
          if (!cancelled) setAvailability('unknown')
        })
    }, CHECK_DEBOUNCE_MS)

    return () => {
      cancelled = true
      clearTimeout(timer)
    }
  }, [isOpen, step, trimmed, tooLong, memberId])

  useEffect(() => {
    if (!isOpen) return
    const handleKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape' && !rejecting && !previewing) onCancel()
    }
    document.addEventListener('keydown', handleKeyDown)
    return () => document.removeEventListener('keydown', handleKeyDown)
  }, [isOpen, rejecting, previewing, onCancel])

  if (!member) return null

  const handleVerify = async () => {
    setError(null)
    setBusy(true)
    try {
      await memberApi.approvePrcVerification(member.id)
      setVerified(true)
      setStep(STEP_PAYMENT)
    } catch (err) {
      setError(describeError(err, 'Could not verify this RMP licence. Please try again.'))
    } finally {
      setBusy(false)
    }
  }

  const handleReject = async (reason?: string) => {
    if (!reason) return
    setError(null)
    setBusy(true)
    try {
      await memberApi.rejectPrcVerification(member.id, reason)
      setRejecting(false)
      // Rejecting ends the flow - the application is not approved, and the member stays in the
      // RMP Verification queue with the reason attached.
      await onApproved()
      onCancel()
    } catch (err) {
      setRejecting(false)
      setError(describeError(err, 'Could not reject this RMP licence. Please try again.'))
    } finally {
      setBusy(false)
    }
  }

  const handleApprove = async () => {
    setError(null)
    setBusy(true)
    try {
      // One request: admits the member and accepts the registration payment together, so there
      // is no moment where they are approved but unpaid. The payment block is sent only when the
      // member had none on record - supplying it otherwise is rejected server-side.
      await memberApi.approveMember(member.id, trimmed, trimmedCertificateNo, issueDate, existingPayment ? undefined : {
        amount: Number(amount),
        referenceNo: referenceNo.trim() || null,
        paidOn,
        proofStorageKey: proofKey!,
        includePortalAccess,
      })
      await onApproved()
      onCancel()
    } catch (err) {
      // Stays open on a duplicate Membership ID - the admin has to pick another, and closing
      // would lose what they typed. Sent back to the step holding the field.
      setError(describeError(err, 'Could not approve this application. Please try again.'))
      setStep(STEP_ID)
    } finally {
      setBusy(false)
    }
  }

  // The certificate number is typed alongside the Membership ID and is required - the server enforces it too.
  const canContinueFromId =
    Boolean(trimmed) && !tooLong && availability !== 'taken' && Boolean(trimmedCertificateNo) && !certificateTooLong && Boolean(issueDate)

  // Either the member already has a payment to review, or the admin has entered a valid one.
  const recordedAmount = Number(amount)
  const canContinueFromPayment = existingPayment
    ? existingPayment.hasProof
    : Boolean(proofKey) && Number.isFinite(recordedAmount) && recordedAmount > 0 && Boolean(paidOn)

  // Auto-syncs the checkbox from what's typed: this is the one context where the amount is a
  // known, already-collected fact rather than a declared intent, so it drives the checkbox rather
  // than the other way around. Stops once the admin has directly toggled the checkbox themselves
  // (see the input below) - otherwise fixing an unrelated typo in Amount afterward would silently
  // overwrite a deliberate override with no warning, exactly the kind of silent mismatch this
  // whole feature exists to catch.
  const handleAmountChange = (value: string) => {
    setAmount(value)
    if (portalManuallyToggledRef.current) return
    const parsed = Number(value)
    setIncludePortalAccess(Boolean(fees) && Number.isFinite(parsed) && parsed >= fees!.registrationTotalWithPortal)
  }

  // Walk-in branch: does the typed amount actually match what the checkbox claims? Soft warning
  // only - Amount is never hard-validated against configured fees anywhere in this codebase.
  const walkInExpectedTotal = fees
    ? includePortalAccess
      ? fees.registrationTotalWithPortal
      : fees.registrationTotalWithoutPortal
    : null
  const walkInPortalMismatch =
    fees !== null && Number.isFinite(recordedAmount) &&
    (includePortalAccess ? recordedAmount < fees.registrationTotalWithPortal : recordedAmount >= fees.registrationTotalWithPortal)

  // Read-only review branch: does what the applicant actually paid match what their own declared
  // IncludesPortalAccess implies? This is the admin's one chance to catch the mismatch before
  // approving - after that, verification is what grants/restricts portal access, driven by this
  // same flag.
  const existingExpectedTotal =
    existingPayment && fees
      ? existingPayment.includesPortalAccess
        ? fees.registrationTotalWithPortal
        : fees.registrationTotalWithoutPortal
      : null
  const existingPortalMismatch = existingExpectedTotal !== null && existingPayment!.amount !== existingExpectedTotal

  const handleProofSelected = async (file: File | undefined) => {
    if (!file || !member) return
    setError(null)
    setUploadingProof(true)
    try {
      // Stored now, referenced by key at Confirm - so a failed approval doesn't leave an orphaned
      // Payment row behind, only an unreferenced file.
      const { storageKey } = await paymentApi.uploadProofForMember(member.id, file)
      setProofKey(storageKey)
    } catch (err) {
      setError(describeError(err, 'Could not upload the proof of payment.'))
      if (proofInputRef.current) proofInputRef.current.value = ''
    } finally {
      setUploadingProof(false)
    }
  }

  return (
    <div className="fixed inset-0 z-100 flex items-center justify-center p-4">
      <div className="absolute inset-0 bg-black/50" onClick={onCancel} />
      <div className="relative card w-full max-w-lg max-h-full overflow-y-auto">
        <div className="card-header">
          <h6 className="card-title">
            Approve Application - {member.firstName} {member.lastName}
          </h6>
        </div>

        <div className="card-body flex flex-col gap-4">
          <PipeStepper steps={STEPS} step={step} maxStepReached={step} onStepClick={() => {}} navigating />

          {error && <p className="text-sm font-medium text-danger">{error}</p>}

          {step === STEP_RMP && (
            <div className="flex flex-col gap-3">
              <p className="text-sm text-default-600">
                Check this licence against the uploaded RMP ID before admitting the application.
              </p>
              <dl className="grid grid-cols-2 gap-3 text-sm">
                <div>
                  <dt className="font-medium text-default-900 mb-1">RMP License No.</dt>
                  <dd className="font-semibold text-default-800">{licenceUnderReview || '-'}</dd>
                </div>
                <div>
                  <dt className="font-medium text-default-900 mb-1">Status</dt>
                  <dd className="font-semibold text-default-800">
                    {member.pendingPrcLicenseNo ? 'Changed after submission' : 'Never reviewed'}
                  </dd>
                </div>
                <div>
                  <dt className="font-medium text-default-900 mb-1">Registration Date</dt>
                  <dd className="font-semibold text-default-800">
                    {member.pendingPrcRegistrationDate ?? member.prcRegistrationDate ?? '-'}
                  </dd>
                </div>
                <div>
                  <dt className="font-medium text-default-900 mb-1">Valid Until</dt>
                  <dd className="font-semibold text-default-800">
                    {member.pendingPrcValidUntilDate ?? member.prcValidUntilDate ?? '-'}
                  </dd>
                </div>
              </dl>
              <div>
                <StandardButton variant="view" size="sm" icon={LuEye} onClick={() => setPreviewing(true)}>
                  View uploaded RMP ID
                </StandardButton>
              </div>
            </div>
          )}

          {step === STEP_PAYMENT && (
            <div className="flex flex-col gap-3">
              {!paymentsLoaded ? (
                <p className="text-sm text-default-500">Loading payment details…</p>
              ) : existingPayment ? (
                <>
                  <p className="text-sm text-default-600">
                    This applicant submitted a payment. Check it against the proof before admitting them.
                  </p>
                  <dl className="grid grid-cols-2 gap-3 text-sm">
                    <div>
                      <dt className="font-medium text-default-900 mb-1">Amount</dt>
                      <dd className="font-semibold text-default-800">{peso.format(existingPayment.amount)}</dd>
                    </div>
                    <div>
                      <dt className="font-medium text-default-900 mb-1">Reference</dt>
                      <dd className="font-semibold text-default-800">{existingPayment.referenceNo || '-'}</dd>
                    </div>
                    <div>
                      <dt className="font-medium text-default-900 mb-1">Paid On</dt>
                      <dd className="font-semibold text-default-800">
                        {new Date(existingPayment.paidOn).toLocaleDateString()}
                      </dd>
                    </div>
                    <div>
                      <dt className="font-medium text-default-900 mb-1">Expected</dt>
                      <dd className="font-semibold text-default-800">
                        {existingExpectedTotal !== null ? peso.format(existingExpectedTotal) : '—'}
                      </dd>
                    </div>
                    <div>
                      <dt className="font-medium text-default-900 mb-1">Portal Access</dt>
                      <dd className="font-semibold text-default-800">
                        {existingPayment.includesPortalAccess ? 'Included' : 'Not included'}
                      </dd>
                    </div>
                  </dl>
                  {existingPortalMismatch && (
                    <p className="text-sm text-warning bg-warning/10 rounded-lg px-3 py-2 flex items-start gap-2">
                      <LuTriangleAlert className="size-4 shrink-0 mt-0.5" />
                      This payment's amount doesn't match what {existingPayment.includesPortalAccess ? 'including' : 'not including'} Portal
                      Access would come to ({peso.format(existingExpectedTotal!)}). Not a hard rule - use your judgment.
                    </p>
                  )}
                  {existingPayment.hasProof ? (
                    <div>
                      <StandardButton variant="view" size="sm" icon={LuEye} onClick={() => setPreviewingPayment(true)}>
                        View proof of payment
                      </StandardButton>
                    </div>
                  ) : (
                    <p className="text-sm text-danger">
                      This payment has no proof attached, so it can't be accepted. Ask the member to upload one.
                    </p>
                  )}
                </>
              ) : (
                <>
                  <p className="text-sm text-default-600">
                    This member has no payment on record — an admin-created profile, or a walk-in. Record what they
                    actually paid; it's accepted as part of the approval.
                  </p>
                  <div className="grid grid-cols-1 sm:grid-cols-3 gap-3">
                    <div>
                      <label htmlFor="wizard-amount" className="block font-medium text-default-900 text-sm mb-2">
                        Amount Paid
                      </label>
                      <input
                        id="wizard-amount"
                        className="form-input"
                        type="number"
                        min="0"
                        step="0.01"
                        value={amount}
                        onChange={(e) => handleAmountChange(e.target.value)}
                      />
                    </div>
                    <div>
                      <label htmlFor="wizard-reference" className="block font-medium text-default-900 text-sm mb-2">
                        Reference No.
                      </label>
                      <input
                        id="wizard-reference"
                        className="form-input"
                        value={referenceNo}
                        onChange={(e) => setReferenceNo(e.target.value)}
                      />
                    </div>
                    <div>
                      <label htmlFor="wizard-paid-on" className="block font-medium text-default-900 text-sm mb-2">
                        Date Paid
                      </label>
                      <input
                        id="wizard-paid-on"
                        className="form-input"
                        type="date"
                        max={new Date().toISOString().slice(0, 10)}
                        value={paidOn}
                        onChange={(e) => setPaidOn(e.target.value)}
                      />
                    </div>
                  </div>
                  <div>
                    <label className="flex items-center gap-2 text-sm text-default-800">
                      <input
                        type="checkbox"
                        className="form-checkbox"
                        checked={includePortalAccess}
                        onChange={(e) => {
                          portalManuallyToggledRef.current = true
                          setIncludePortalAccess(e.target.checked)
                        }}
                      />
                      Include Portal Access {fees ? `(+${peso.format(fees.portalFee)})` : ''}
                    </label>
                    {walkInPortalMismatch && (
                      <p className="text-sm text-warning bg-warning/10 rounded-lg px-3 py-2 mt-2 flex items-start gap-2">
                        <LuTriangleAlert className="size-4 shrink-0 mt-0.5" />
                        {includePortalAccess
                          ? "The typed amount is less than the total with Portal Access included."
                          : 'The typed amount looks like it includes Portal Access, but the box is unticked.'}{' '}
                        Not a hard rule - use your judgment on what was actually paid.
                      </p>
                    )}
                  </div>
                  <div className="flex flex-wrap items-center gap-3">
                    <input
                      ref={proofInputRef}
                      type="file"
                      accept="image/jpeg,image/png,application/pdf"
                      className="hidden"
                      onChange={(e) => void handleProofSelected(e.target.files?.[0])}
                    />
                    <StandardButton
                      variant="secondary"
                      size="sm"
                      icon={LuUpload}
                      onClick={() => proofInputRef.current?.click()}
                      loading={uploadingProof}
                      loadingLabel="Uploading…"
                    >
                      Choose file
                    </StandardButton>
                    {proofKey && !uploadingProof && <span className="text-xs text-success font-medium">Proof attached.</span>}
                  </div>
                  <p className="text-xs text-default-500">
                    Expected total {walkInExpectedTotal !== null ? peso.format(walkInExpectedTotal) : '—'}. JPG, PNG or PDF up to 1 MB.
                  </p>
                </>
              )}
            </div>
          )}

          {step === STEP_ID && (
            <div className="flex flex-col gap-3">
              {verified && <p className="text-sm text-success font-medium">RMP licence verified.</p>}
              <p className="text-sm text-default-600">Enter the PSMPE Membership ID and the Certificate No. to assign to this member.</p>
              <div>
                <label htmlFor="wizard-membership-no" className="block font-medium text-default-900 text-sm mb-2">
                  Membership ID
                </label>
                <input
                  id="wizard-membership-no"
                  className="form-input"
                  value={membershipNo}
                  maxLength={MAX_LENGTH}
                  aria-invalid={tooLong || availability === 'taken'}
                  aria-describedby="wizard-membership-no-status"
                  onChange={(e) => setMembershipNo(e.target.value)}
                  autoFocus
                />
                <p id="wizard-membership-no-status" aria-live="polite" className="text-xs mt-1 min-h-4">
                  {tooLong ? (
                    <span className="text-danger font-medium">Membership ID must be {MAX_LENGTH} characters or fewer.</span>
                  ) : availability === 'checking' ? (
                    <span className="text-default-500">Checking availability…</span>
                  ) : availability === 'taken' ? (
                    <span className="text-danger font-medium">
                      "{trimmed}" is already assigned to another member. IDs are compared ignoring letter case.
                    </span>
                  ) : availability === 'available' ? (
                    <span className="text-success font-medium">"{trimmed}" is available.</span>
                  ) : availability === 'unknown' ? (
                    <span className="text-default-500">Couldn't check for duplicates - approving will still verify.</span>
                  ) : null}
                </p>
              </div>
              <div>
                <label htmlFor="wizard-certificate-no" className="block font-medium text-default-900 text-sm mb-2">
                  Certificate No.
                </label>
                <input
                  id="wizard-certificate-no"
                  className="form-input"
                  value={certificateNo}
                  maxLength={MAX_LENGTH}
                  aria-invalid={certificateTooLong}
                  onChange={(e) => setCertificateNo(e.target.value)}
                />
                {certificateTooLong && (
                  <p className="text-xs mt-1 text-danger font-medium">Certificate No. must be {MAX_LENGTH} characters or fewer.</p>
                )}
              </div>
              <div>
                <label htmlFor="wizard-certificate-issue-date" className="block font-medium text-default-900 text-sm mb-2">
                  Certificate Issue Date
                </label>
                <input
                  id="wizard-certificate-issue-date"
                  type="date"
                  className="form-input"
                  value={issueDate}
                  max={manilaToday()}
                  onChange={(e) => setIssueDate(e.target.value)}
                />
                <p className="text-xs text-default-500 mt-1">Printed on the certificate. Defaults to today.</p>
              </div>
            </div>
          )}

          {step === STEP_CONFIRM && (
            <div className="flex flex-col gap-3">
              <dl className="grid grid-cols-2 gap-3 text-sm">
                <div>
                  <dt className="font-medium text-default-900 mb-1">Name</dt>
                  <dd className="font-semibold text-default-800">
                    {member.firstName} {member.lastName}
                  </dd>
                </div>
                <div>
                  <dt className="font-medium text-default-900 mb-1">Chapter</dt>
                  <dd className="font-semibold text-default-800">{member.chapter}</dd>
                </div>
                <div>
                  <dt className="font-medium text-default-900 mb-1">RMP License No.</dt>
                  <dd className="font-semibold text-default-800">{licenceUnderReview || '-'}</dd>
                </div>
                <div>
                  <dt className="font-medium text-default-900 mb-1">Membership ID</dt>
                  <dd className="font-semibold text-default-800">{trimmed}</dd>
                </div>
                <div>
                  <dt className="font-medium text-default-900 mb-1">Certificate No.</dt>
                  <dd className="font-semibold text-default-800">{trimmedCertificateNo}</dd>
                </div>
                <div>
                  <dt className="font-medium text-default-900 mb-1">Certificate Issue Date</dt>
                  <dd className="font-semibold text-default-800">{issueDate}</dd>
                </div>
                <div>
                  <dt className="font-medium text-default-900 mb-1">Payment</dt>
                  <dd className="font-semibold text-default-800">
                    {peso.format(existingPayment ? existingPayment.amount : Number(amount) || 0)}
                    {(existingPayment ? existingPayment.includesPortalAccess : includePortalAccess) && ' (includes Portal Access)'}
                  </dd>
                </div>
              </dl>
              <p className="text-xs text-default-500">
                Approving assigns this Membership ID, generates the member's receipt and emails it to them. The ID can
                be corrected later on their record, but the approval itself is not reversible here.
              </p>
            </div>
          )}
        </div>

        <div className="card-footer flex items-center justify-between gap-2">
          <StandardButton variant="secondary" onClick={onCancel} disabled={busy}>
            Cancel
          </StandardButton>

          <div className="flex items-center gap-2">
            {step === STEP_RMP && (
              <>
                <StandardButton variant="danger" onClick={() => setRejecting(true)} disabled={busy}>
                  Reject
                </StandardButton>
                <StandardButton variant="success" onClick={handleVerify} loading={busy} loadingLabel="Verifying…">
                  Verify
                </StandardButton>
              </>
            )}
            {step === STEP_PAYMENT && (
              <>
                {/* Only when there was an RMP step to return to. */}
                {!member.prcIdVerified && (
                  <StandardButton variant="secondary" onClick={() => setStep(STEP_RMP)} disabled={busy}>
                    Back
                  </StandardButton>
                )}
                <StandardButton onClick={() => setStep(STEP_ID)} disabled={!canContinueFromPayment || busy || uploadingProof}>
                  Continue
                </StandardButton>
              </>
            )}
            {step === STEP_ID && (
              <>
                <StandardButton variant="secondary" onClick={() => setStep(STEP_PAYMENT)} disabled={busy}>
                  Back
                </StandardButton>
                <StandardButton onClick={() => setStep(STEP_CONFIRM)} disabled={!canContinueFromId || busy}>
                  Continue
                </StandardButton>
              </>
            )}
            {step === STEP_CONFIRM && (
              <>
                <StandardButton variant="secondary" onClick={() => setStep(STEP_ID)} disabled={busy}>
                  Back
                </StandardButton>
                <StandardButton variant="success" onClick={handleApprove} loading={busy} loadingLabel="Approving…">
                  Approve
                </StandardButton>
              </>
            )}
          </div>
        </div>
      </div>

      <ConfirmationModal
        isOpen={rejecting}
        title="Reject RMP verification"
        message="This will discard the pending RMP change and notify the member with your reason. The application will not be approved."
        confirmLabel="Reject"
        confirmVariant="danger"
        reasonRequired
        onConfirm={handleReject}
        onCancel={() => setRejecting(false)}
      />

      {previewingPayment && existingPayment && (
        <FilePreviewModal
          isOpen
          title="Proof of Payment"
          fetchFile={() => paymentApi.fetchProofUrl(existingPayment.id)}
          onClose={() => setPreviewingPayment(false)}
        />
      )}

      {previewing && (
        <FilePreviewModal
          isOpen
          title="RMP ID Document"
          fetchFile={() => uploadApi.fetchMemberPrcIdUrl(member.id)}
          onClose={() => setPreviewing(false)}
        />
      )}
    </div>
  )
}
