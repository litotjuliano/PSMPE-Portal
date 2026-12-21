# Changelog

All notable, user-facing changes to the PSMPE Portal are recorded here. Format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/); versions follow
[Semantic Versioning](https://semver.org/). See
`openspec/changes/add-release-versioning/proposal.md` for how versions are cut and where the
running app's own footer/"What's New" card get their copy from (`apps/web/src/core/data/releaseNotes.ts`).

## [Unreleased]

### Added

- Approval, Admin and Super Admin users can download a sharp, print-ready membership ID card (JPEG) and membership certificate (PDF)
  for any active member from the Members list. Both are drawn fresh from the member's current details, and a
  copy is saved when a membership is approved.
  The ID card follows the PSMPE reference design, with a barcode generated from each member's Membership ID.
- A Certificate No. field. It is typed in when approving a membership (alongside the Membership ID) and can be
  entered later on a member's edit form - this is how members migrated from the old directory, who have no
  certificate number yet, get theirs. Their certificate can be downloaded once it is entered.
- A Certificate Issue Date field next to the Certificate No. It is filled in when approving a membership (it
  starts as today and can be changed) and can be set later on a member's edit form. The certificate prints this
  date, so it no longer changes between downloads; a certificate needs both the number and the date.

## [1.5.3] - 2026-11-27

### Changed

- Portal updates are now checked after they go live: if the server does not start properly, the update is
  undone automatically and the previous version keeps running, so a bad update no longer takes the portal
  offline. Nothing changes in how you use the portal.

## [1.5.2] - 2026-11-27

### Fixed

- The server could fail to start, taking the whole portal offline, when an administrative account had a
  membership profile with payments recorded against it. Startup now leaves such a profile in place and logs a
  warning for an admin to review, instead of trying to delete it.
- An account that is both an Admin and a Member is now treated as a real member who also has admin access. They
  can fill in and submit a membership application, appear in the member list once they have a profile, and keep
  their profile across server restarts. Only accounts with an administrative role and no Member role are
  treated as staff-only, with no membership profile.

## [1.5.1] - 2026-11-13

### Fixed

- The Add chapter button on the Chapters page, and the Add region, province and city buttons on Locations,
  were white on a light background and couldn't be seen. They now show as solid buttons.

## [1.5.0] - 2026-11-04

### Added

- An Export to Excel button on Members > Payments downloads every payment awaiting verification, with each
  member's name, email, address and mobile number, the payment details, and a Proof link
  that opens that payment's own sheet with the proof shown large. PDF proofs show
  their first page. Each export is recorded in the system logs.

## [1.4.0] - 2026-10-21

### Added

- A new Chapters page (Super Admin only) to add, rename, reorder and deactivate chapters, with search and
  an Active/Inactive filter. A chapter that members or events still use can't be deleted, only
  deactivated, and renaming one updates everyone on it.
- Events can be saved as a Draft with just a title and description. Dates, venue, capacity, fees and the
  rest can be filled in later; the start and end dates are only required to publish.

### Changed

- Chapter lists on member forms, the membership application, events and event filters now come from the
  Chapters page instead of a fixed list.
- The Venue field on the event form is a larger multi-line box.
- An event's description is now required.

### Fixed

- Saving an event with the start or end date left blank no longer freezes the form on "Saving…"; it now
  says what is missing.

## [1.3.0] - 2026-10-12

### Added

- A new Locations page (Super Admin only) to add, rename and remove regions, provinces and
  cities/municipalities, including their zip codes, with search and region/province filters. Changes
  show up in every address form right away, without a software update.

### Changed

- The address forms now read their regions, provinces and cities from the portal instead of a fixed
  list. Addresses members already saved are not changed.

## [1.2.1] - 2026-10-12

### Fixed

- Typing a province by hand (for example "zamboanga del sur" or "iloilo") no longer leaves the City
  or Municipality list empty, so Pagadian City, Iloilo City and the rest can be picked.
- Zamboanga Del Sur now lists exactly 27 places - Pagadian City and its 26 municipalities - instead
  of also showing the independent Zamboanga City.

## [1.2.0] - 2026-10-07

### Added

- A "Resend to all unverified" button on the Users page emails a new verification link to every
  unverified account at once, and reports how many were sent.

- The Users page now marks an unverified account with "Email sent <date>" once a verification
  email has gone out, relabels its button "Resend again", and asks before sending another - so an
  admin doesn't resend to the same person twice by accident.

### Changed

- The result of sending an email from the Users page (password reset, resend, bulk resend) now
  appears as a pop-up notification in the corner that disappears on its own, instead of a line of
  text at the top of the page.
- The per-account resend action on the Users page is now a labeled "Resend" button instead of an
  unlabeled mail icon.
- The verification email is now a proper message - a greeting, a "Confirm my email" button, and a
  line explaining why it was sent - with a plain-text version alongside, so it is less likely to be
  filed as junk. The "check your email" page also reminds members to look in their Junk or Spam
  folder.

### Fixed

- The Users page showed "No users yet." when the list failed to load; it now says what went wrong.

## [1.1.0] - 2026-10-07

### Added

- Admins can now resend a verification email to an unverified member from the Users page (a mail
  icon next to each unverified account), instead of the member having to request it themselves.

## [1.0.2] - 2026-10-07

### Fixed

- "Forgot password" and the admin "Send password reset" action now report a temporary email
  failure clearly instead of a generic error, and approving a member no longer shows an error
  when only the approval email fails — the approval itself had already succeeded.

## [1.0.1] - 2026-10-06

### Fixed

- If the verification email can't be sent when someone registers (e.g. the email provider is
  down), they now see a clear "your account was created, but we couldn't send the email — try
  again shortly" message instead of a generic error, and "Resend verification email" reports a
  temporary failure instead of silently doing nothing.

## [1.0.0] - 2026-08-31

First tagged release — the app was already live in production before this; this establishes
traceability going forward rather than marking a new milestone.

### Added

- Members can add the Portal Access add-on mid-cycle, without waiting for their next renewal —
  a standalone "Add Portal Access" card on the Profile page for anyone current on dues but
  missing the add-on.

### Fixed

- A newly registered account with no membership application yet no longer gets unrestricted
  portal access (including event registration) — it's now correctly restricted the same way an
  Expired or portal-access-less account is.
- The sidebar no longer collapses to "My Profile" only for a restricted member — every
  role-appropriate nav item stays visible, matching how the app behaves for anyone else.
- A restricted member is no longer redirected away from every page but Profile — pages stay
  reachable; the restriction now shows up as a disabled action (e.g. the Events page's Register
  button) with a message explaining why, instead of bouncing the whole page away.
- The Super Admin role's permissions are reconciled on every startup, so a newly added
  permission (e.g. Events) is never silently missing for that role.
