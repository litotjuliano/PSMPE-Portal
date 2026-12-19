import { useState } from 'react'
import { Link } from 'react-router-dom'
import { LuCheck, LuChevronDown, LuChevronUp, LuKeyRound, LuMail, LuPlus, LuSquarePen, LuTrash2 } from 'react-icons/lu'
import type { GetUsersParams, UserSummary } from '../../../core/api/endpoints/adminApi'
import { AssignableRoles, Roles, type Role } from '../../../core/types/auth'
import { LegacyFilterOptions, type LegacyFilterValue } from '../../../core/types/legacy'
import { ConfirmationModal } from '../components/shared/ConfirmationModal'
import { StandardButton } from '../components/shared/StandardButton'

type SortableColumn = NonNullable<GetUsersParams['sortBy']>

/** "Oct 7, 2:02 PM" - the year is dropped since a pending link is always recent. */
const formatSentAt = (iso: string) =>
  new Date(iso).toLocaleString(undefined, { month: 'short', day: 'numeric', hour: 'numeric', minute: '2-digit' })

interface AdminUsersTableProps {
  users: UserSummary[]
  canManageRoles: boolean
  /** Edit/Delete are Super-Admin-only - hidden entirely (not just disabled) for a regular Admin,
   *  who's left with only the Email Verification action on this page. */
  isSuperAdmin: boolean
  /** Gates "New user" and per-row email verification - both are Admin/Super-Admin-only server
   *  side (admin:manage-users permission / RequireAdmin policy respectively), so an Approval
   *  user (view-only here) must not see either. */
  canManageUsers: boolean
  /** The raw, un-debounced input value - AdminUsersPage owns the debounce timer. */
  searchInput?: string
  onSearchInputChange?: (value: string) => void
  roleFilter?: Role[]
  onRoleFilterToggle?: (role: Role) => void
  legacyFilter?: LegacyFilterValue | null
  onLegacyFilterChange?: (value: LegacyFilterValue | null) => void
  onToggleRole: (userId: string, role: Role, hasRole: boolean) => void
  onDelete: (id: string) => void
  onVerifyEmail: (userId: string) => void
  /** Server gate is the admin:manage-users permission; the client approximates it by role, since
   *  the token carries roles but not permissions. The API rejects it either way. */
  canSendPasswordReset: boolean
  onSendPasswordReset: (userId: string) => void
  /** Same admin:manage-users gate as the password reset, so the same client-side approximation. */
  onResendVerificationEmail: (userId: string) => void
  onResendVerificationToAll: () => void
  /** Disables the bulk button while a bulk send is running, so it can't be started twice. */
  bulkResending?: boolean
  currentUserEmail?: string
  sortBy: SortableColumn
  sortDir: 'asc' | 'desc'
  onSortChange: (column: SortableColumn) => void
  page: number
  pageSize: number
  totalCount: number
  onPageChange: (page: number) => void
}

function initialsOf(name: string) {
  return name
    .split(' ')
    .map((part) => part.charAt(0))
    .join('')
    .slice(0, 2)
    .toUpperCase()
}

function SortableHeader({
  column,
  label,
  sortBy,
  sortDir,
  onSortChange,
}: {
  column: SortableColumn
  label: string
  sortBy: SortableColumn
  sortDir: 'asc' | 'desc'
  onSortChange: (column: SortableColumn) => void
}) {
  const isActive = sortBy === column
  return (
    <th className="px-3.5 py-3 text-start">
      <button type="button" onClick={() => onSortChange(column)} className="inline-flex items-center gap-1 hover:text-default-900">
        {label}
        {isActive && (sortDir === 'asc' ? <LuChevronUp className="size-3.5" /> : <LuChevronDown className="size-3.5" />)}
      </button>
    </th>
  )
}

export const AdminUsersTable = ({
  users,
  canManageRoles,
  isSuperAdmin,
  canManageUsers,
  searchInput,
  onSearchInputChange,
  roleFilter,
  onRoleFilterToggle,
  legacyFilter,
  onLegacyFilterChange,
  onToggleRole,
  onDelete,
  onVerifyEmail,
  canSendPasswordReset,
  onSendPasswordReset,
  onResendVerificationEmail,
  onResendVerificationToAll,
  bulkResending = false,
  currentUserEmail,
  sortBy,
  sortDir,
  onSortChange,
  page,
  pageSize,
  totalCount,
  onPageChange,
}: AdminUsersTableProps) => {
  const totalPages = Math.max(1, Math.ceil(totalCount / pageSize))
  const [deletingUser, setDeletingUser] = useState<UserSummary | null>(null)
  const [verifyingUser, setVerifyingUser] = useState<UserSummary | null>(null)
  const [resettingUser, setResettingUser] = useState<UserSummary | null>(null)
  const [resendingUser, setResendingUser] = useState<UserSummary | null>(null)
  const [confirmingBulkResend, setConfirmingBulkResend] = useState(false)

  return (
    <div className="card">
      <div className="card-header flex justify-between items-center">
        <h6 className="card-title">Users</h6>
        {canManageUsers && (
          <StandardButton to="/admin/users/new" size="sm" variant="on-primary" icon={LuPlus}>
            New user
          </StandardButton>
        )}
      </div>

      {/* A plain toolbar, deliberately NOT a second .card-header - that class is bg-primary (navy),
          and these controls are styled for a light surface, so the active chip (bg-primary) was
          navy-on-navy and the inactive ones were dark grey on navy. Both were invisible, which also
          made filtering look broken: you couldn't see which filters were on. */}
      <div className="flex flex-wrap items-center gap-3 px-5 py-3 border-b border-default-200 bg-default-50">
        <input
          type="text"
          className="form-input max-w-xs"
          placeholder="Search by name or email…"
          value={searchInput ?? ''}
          onChange={(e) => onSearchInputChange?.(e.target.value)}
        />
        <div className="flex flex-wrap items-center gap-2">
          {AssignableRoles.map((role) => {
            const active = roleFilter?.includes(role) ?? false
            return (
              <button
                key={role}
                type="button"
                aria-pressed={active}
                onClick={() => onRoleFilterToggle?.(role)}
                className={`btn btn-sm whitespace-nowrap ${
                  active
                    ? 'bg-primary text-white border border-primary'
                    : 'border border-default-300 text-default-700 bg-white hover:bg-default-100'
                }`}
              >
                {role}
              </button>
            )
          })}
          {(roleFilter?.length ?? 0) > 0 && (
            <button
              type="button"
              onClick={() => roleFilter?.forEach((role) => onRoleFilterToggle?.(role))}
              className="btn btn-sm text-default-600 hover:text-default-900 underline underline-offset-2"
            >
              Clear
            </button>
          )}
          <select
            aria-label="Legacy records"
            className="form-input w-auto"
            value={legacyFilter ?? ''}
            onChange={(e) => onLegacyFilterChange?.(e.target.value === '' ? null : (e.target.value as LegacyFilterValue))}
          >
            <option value="">All users</option>
            {LegacyFilterOptions.map((o) => (
              <option key={o.value} value={o.value}>{o.label}</option>
            ))}
          </select>
          {canSendPasswordReset && (
            <div className="ms-auto">
              <StandardButton
                variant="secondary"
                size="sm"
                icon={LuMail}
                loading={bulkResending}
                loadingLabel="Sending…"
                onClick={() => setConfirmingBulkResend(true)}
              >
                Resend to all unverified (excludes legacy)
              </StandardButton>
            </div>
          )}
        </div>
      </div>

      <div className="flex flex-col">
        <div className="overflow-x-auto">
          <div className="min-w-full inline-block align-middle">
            <div className="overflow-hidden">
              <table className="min-w-full divide-y divide-default-200">
                <thead className="bg-default-150">
                  <tr className="text-sm font-normal text-default-700 whitespace-nowrap">
                    <SortableHeader column="displayName" label="Name" sortBy={sortBy} sortDir={sortDir} onSortChange={onSortChange} />
                    <SortableHeader column="email" label="Email" sortBy={sortBy} sortDir={sortDir} onSortChange={onSortChange} />
                    <th className="px-3.5 py-3 text-start">Roles</th>
                    <SortableHeader
                      column="emailConfirmed"
                      label="Email Verification"
                      sortBy={sortBy}
                      sortDir={sortDir}
                      onSortChange={onSortChange}
                    />
                    <th className="px-3.5 py-3 text-start">Data Privacy</th>
                    <SortableHeader column="createdAt" label="Joined" sortBy={sortBy} sortDir={sortDir} onSortChange={onSortChange} />
                    <th className="px-3.5 py-3 text-start">Actions</th>
                  </tr>
                </thead>
                <tbody className="divide-y divide-default-200">
                  {users.map((user) => {
                    // A Super Admin row is only ever the caller's own (backend hides every other
                    // Super Admin's row) - fully read-only, changes only happen via seeding/config/
                    // direct DB, never through this screen.
                    const isSuperAdminRow = user.roles.includes(Roles.SuperAdmin)
                    const isUnclaimedLegacy = user.isLegacyImport && !user.isLegacyClaimed
                    return (
                    <tr key={user.id} className="text-default-800 font-normal text-sm whitespace-nowrap">
                      <td className="flex py-3 px-3.5 items-center gap-3">
                        <div className="w-9 h-9 flex items-center justify-center rounded-full bg-primary/10 text-primary font-semibold text-xs">
                          {initialsOf(user.displayName)}
                        </div>
                        <span className="font-semibold">{user.displayName}</span>
                      </td>
                      <td className="py-3 px-3.5">{user.email}</td>
                      <td className="py-3 px-3.5">
                        <div className="flex flex-wrap gap-2.5">
                          {AssignableRoles.map((role) => {
                            const hasRole = user.roles.includes(role)
                            const disabled = !canManageRoles || isSuperAdminRow
                            return (
                              <label
                                key={role}
                                className={`py-0.5 px-2.5 inline-flex items-center gap-1.5 text-xs font-medium rounded ${
                                  hasRole ? 'bg-primary/10 text-primary' : 'bg-default-150 text-default-600'
                                } ${disabled ? 'cursor-default' : 'cursor-pointer'}`}
                              >
                                <input
                                  type="checkbox"
                                  className="form-checkbox size-3.5"
                                  checked={hasRole}
                                  disabled={disabled}
                                  onChange={() => onToggleRole(user.id, role, hasRole)}
                                />
                                {role}
                              </label>
                            )
                          })}
                        </div>
                      </td>
                      <td className="py-3 px-3.5">
                        {isUnclaimedLegacy ? (
                          <span
                            className="py-0.5 px-2.5 inline-flex items-center text-xs font-medium rounded bg-warning/10 text-warning"
                            title="Imported from the old directory. The member activates it via Claim your membership, or staff use the Legacy membership record panel on the member page."
                          >
                            Legacy – not activated
                          </span>
                        ) : user.emailConfirmed || isSuperAdminRow ? (
                          <span className="py-0.5 px-2.5 inline-flex items-center text-xs font-medium rounded bg-success/10 text-success">
                            Verified
                          </span>
                        ) : canManageUsers ? (
                          <div className="flex flex-col items-start gap-1">
                            <StandardButton variant="warning" size="sm" icon={LuCheck} onClick={() => setVerifyingUser(user)}>
                              Verify
                            </StandardButton>
                            {user.verificationEmailLastSentAt && (
                              <span className="text-xs text-success" title="A send, not a delivery - it may still be in spam.">
                                Email sent {formatSentAt(user.verificationEmailLastSentAt)}
                              </span>
                            )}
                          </div>
                        ) : (
                          <span className="py-0.5 px-2.5 inline-flex items-center text-xs font-medium rounded bg-default-150 text-default-600">
                            Unverified
                          </span>
                        )}
                      </td>
                      <td className="py-3 px-3.5">
                        {/* Null is "no consent on record" (seeded/admin-created accounts, or
                            registered before consent was captured) - deliberately not shown as a
                            refusal, and never back-filled. */}
                        {user.dataPrivacyConsentAt ? (
                          <span
                            className="py-0.5 px-2.5 inline-flex items-center text-xs font-medium rounded bg-success/10 text-success"
                            title={`Version ${user.dataPrivacyConsentVersion ?? 'unknown'} · ${new Date(
                              user.dataPrivacyConsentAt,
                            ).toLocaleString()}`}
                          >
                            Consented
                          </span>
                        ) : (
                          <span
                            className="py-0.5 px-2.5 inline-flex items-center text-xs font-medium rounded bg-default-150 text-default-600"
                            title="This account never went through public sign-up, so no consent was captured."
                          >
                            No record
                          </span>
                        )}
                      </td>
                      <td className="py-3 px-3.5 text-default-500">{new Date(user.createdAt).toLocaleDateString()}</td>
                      <td className="py-3 px-3.5">
                        <div className="flex items-center gap-1.5">
                          {/* Outside the isSuperAdmin block: an Admin holds admin:manage-users and
                              should be able to help someone back into their account, even though
                              they cannot edit or delete the record. Super Admin rows are excluded
                              because the API hides them from every other caller. */}
                          {canSendPasswordReset && !isSuperAdminRow && !user.emailConfirmed && !isUnclaimedLegacy && (
                            <StandardButton variant="secondary" size="sm" icon={LuMail} onClick={() => setResendingUser(user)}>
                              {user.verificationEmailLastSentAt ? 'Resend again' : 'Resend'}
                            </StandardButton>
                          )}
                          {canSendPasswordReset && !isSuperAdminRow && user.emailConfirmed && (
                            <button
                              onClick={() => setResettingUser(user)}
                              className="btn btn-icon size-8 hover:bg-default-150 rounded-full text-default-500"
                              aria-label="Send password reset email"
                              title="Send password reset email"
                            >
                              <LuKeyRound className="size-4" />
                            </button>
                          )}
                          {isSuperAdmin && (
                            <>
                              {isSuperAdminRow ? (
                                <span
                                  className="btn btn-icon size-8 rounded-full text-default-300 cursor-not-allowed"
                                  aria-label="Edit disabled - Super Admin accounts are read-only"
                                >
                                  <LuSquarePen className="size-4" />
                                </span>
                              ) : (
                                <Link
                                  to={`/admin/users/${user.id}`}
                                  className="btn btn-icon size-8 hover:bg-default-150 rounded-full text-default-500"
                                  aria-label="Edit"
                                >
                                  <LuSquarePen className="size-4" />
                                </Link>
                              )}
                              {user.email !== currentUserEmail && (
                                <button
                                  onClick={() => setDeletingUser(user)}
                                  className="btn btn-icon size-8 hover:bg-danger/10 hover:text-danger rounded-full text-default-500"
                                  aria-label="Delete"
                                >
                                  <LuTrash2 className="size-4" />
                                </button>
                              )}
                            </>
                          )}
                        </div>
                      </td>
                    </tr>
                    )
                  })}
                  {users.length === 0 && (
                    <tr>
                      <td colSpan={6} className="py-6 px-3.5 text-center text-default-500">
                        {/* Selecting two roles means "holds both". Most users hold exactly one, so
                            this is the expected result rather than a fault - say so, or it reads as
                            a broken filter. */}
                        {(roleFilter?.length ?? 0) > 1 ? (
                          <>
                            No user holds all of {roleFilter!.join(' + ')}. Role filters narrow the list — select
                            one at a time to see everyone with that role.
                          </>
                        ) : (roleFilter?.length ?? 0) === 1 || searchInput ? (
                          <>No users match this filter.</>
                        ) : (
                          <>No users yet.</>
                        )}
                      </td>
                    </tr>
                  )}
                </tbody>
              </table>
            </div>
          </div>
        </div>
      </div>

      <div className="card-footer flex items-center justify-between">
        <span className="text-sm text-default-500">
          Page {page} of {totalPages} ({totalCount} total)
        </span>
        <div className="flex items-center gap-1.5">
          <button
            type="button"
            className="btn btn-sm border border-default-200 disabled:opacity-50"
            disabled={page <= 1}
            onClick={() => onPageChange(page - 1)}
          >
            Previous
          </button>
          <button
            type="button"
            className="btn btn-sm border border-default-200 disabled:opacity-50"
            disabled={page >= totalPages}
            onClick={() => onPageChange(page + 1)}
          >
            Next
          </button>
        </div>
      </div>

      <ConfirmationModal
        isOpen={deletingUser !== null}
        title="Delete this user?"
        message={
          deletingUser
            ? `This permanently removes the login account for ${deletingUser.displayName} (${deletingUser.email}).`
            : undefined
        }
        confirmLabel="Delete"
        confirmVariant="danger"
        onConfirm={() => {
          if (deletingUser) onDelete(deletingUser.id)
          setDeletingUser(null)
        }}
        onCancel={() => setDeletingUser(null)}
      />

      <ConfirmationModal
        isOpen={verifyingUser !== null}
        title="Manually verify this email?"
        message={
          verifyingUser
            ? `This marks ${verifyingUser.email} as verified without them confirming via email link.`
            : undefined
        }
        confirmLabel="Verify"
        confirmVariant="primary"
        onConfirm={() => {
          if (verifyingUser) onVerifyEmail(verifyingUser.id)
          setVerifyingUser(null)
        }}
        onCancel={() => setVerifyingUser(null)}
      />

      <ConfirmationModal
        isOpen={confirmingBulkResend}
        title="Resend to every unverified account?"
        message="This emails a new verification link to every account that hasn't verified yet - not just the ones on this page. Check the list first: an address with a typo will bounce."
        confirmLabel="Send to all"
        confirmVariant="primary"
        onConfirm={() => {
          onResendVerificationToAll()
          setConfirmingBulkResend(false)
        }}
        onCancel={() => setConfirmingBulkResend(false)}
      />

      <ConfirmationModal
        isOpen={resendingUser !== null}
        title="Resend the verification email?"
        message={
          resendingUser
            ? resendingUser.verificationEmailLastSentAt
              ? `A verification email was already sent to ${resendingUser.email} on ${formatSentAt(resendingUser.verificationEmailLastSentAt)}. Send another?`
              : `${resendingUser.email} will be emailed a new link to verify their account.`
            : undefined
        }
        confirmLabel="Send"
        confirmVariant="primary"
        onConfirm={() => {
          if (resendingUser) onResendVerificationEmail(resendingUser.id)
          setResendingUser(null)
        }}
        onCancel={() => setResendingUser(null)}
      />

      <ConfirmationModal
        isOpen={resettingUser !== null}
        title="Send a password reset email?"
        message={
          resettingUser
            ? `${resettingUser.email} will be emailed a link to choose a new password. You won't see or set the password yourself, and their current one keeps working until they use the link.`
            : undefined
        }
        confirmLabel="Send"
        confirmVariant="primary"
        onConfirm={() => {
          if (resettingUser) onSendPasswordReset(resettingUser.id)
          setResettingUser(null)
        }}
        onCancel={() => setResettingUser(null)}
      />
    </div>
  )
}
