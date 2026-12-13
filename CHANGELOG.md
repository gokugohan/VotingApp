# Changelog

Every release of the application, newest first. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the numbers follow [Semantic Versioning](https://semver.org/):

- **MAJOR** changes something staff or data users depend on: a workflow step, the database in a way old versions cannot read, or the open data format.
- **MINOR** adds pages or features without breaking those.
- **PATCH** fixes faults.

Versions 0.x are pilot releases. 1.0.0 will be the first release approved by the electoral authorities.

How to release (see *Versions and releases* in the README):

1. Set `VersionPrefix` in `Directory.Build.props`.
2. Rename *Unreleased* below to the version and date.
3. Commit, then tag the commit `vX.Y.Z`. CI checks that the tag matches both, and publishes the image `ghcr.io/…/votingapp:X.Y.Z`.

## [Unreleased]

### Added
- Two-step sign-in with an authenticator app (such as Google or Microsoft Authenticator). It is required for administrators and for staff who may approve, lock or correct sheets: at their next sign-in they are taken to set it up, and they get 10 one-time recovery codes. Others may turn it on under *My account*. An administrator can reset it for someone who lost their phone.
- Staff are signed out after 30 minutes without activity. Two minutes before, a dialog offers *Stay signed in*; typing on a page counts as activity. Figures typed on a result sheet but not yet saved are filled back in after signing in again.

### Changed
- *Keep me signed in on this device* is gone: a staff session never outlives the browser.
- A disabled account, a password reset or a new role takes effect within a minute instead of up to 30 minutes.
- In a municipality, the polling stations and result sheets pages fold each administrative post to one line; open one, or *Expand all*. The whole municipality is on one page. Posts stay open when searching, when one post is chosen, or when the list is short.
- The Candidates page opens on the latest presidential election; *All presidential elections* shows every one. An election not yet voted on lists its ballot, in ballot order with each candidate's note and no figures, and appears on the candidates' profiles as *not yet voted on*.

### Fixed
- Every page passes the automated accessibility check (axe, WCAG 2.2 AA): the test-environment and pilot banners are now part of the page header, the live dashboard's notices are a named region, and the results record's action links are a navigation landmark.
- The live dashboard of a round not counted yet now opens that election's ballot page instead of *Page not found*.

## [0.9.0] - not yet released (pilot)

The first numbered release. It covers everything built since the move to .NET 8, from November to December 2026.

### Results workflow
- Results are entered per polling station. Each sheet is entered, then verified by a second, independent entry, then approved; national tabulation locks it.
- A scan of the signed sheet is required before approval, and the approver checks the figures against the scan side by side.
- Locked sheets change only through formal corrections, which record a reason and are kept in the history.
- Offline result entry syncs without duplicates when the connection returns.
- The result sheets page works as a queue: an overview by municipality; stages (to enter, to verify, to approve, done, problems); grouped by administrative post and suco; 50 a page.

### Public results
- Provisional results are shown nationally, by municipality and by polling station. Only approved sheets are counted.
- Each polling station has a public page showing its sheet's figures and scan once approved.
- A live dashboard shows a map, charts and the latest reports.
- A printable results record carries a data fingerprint. Open data is available as CSV and JSON.
- An election that has not been voted on shows its ballot, with no figures.
- The 2017–2023 presidential and parliamentary results are kept as read-only historical records, at the most detailed level published, with their sources.
- Candidates are listed by presidential election, with the term and the outcome.
- Parties and coalitions are listed with their full names and member parties, and compared with the previous election.
- Parliamentary elections show party lists, seat allocation (D'Hondt, 4% threshold), elected members and their replacements.

### Reference data
- The administrative areas of Timor-Leste ship with the application: 13 municipalities, 65 administrative posts and 442 sucos.
- Polling stations are organised by municipality, administrative post and suco, with coverage and gaps. Each election keeps its own list of stations.

### Administration
- Users: a searchable list, and a page per account for roles, municipalities, disabling the account and setting a temporary password.
- Roles carry permissions, and staff are limited to their municipalities.
- Audit log: every change, with filters, 50 entries a page, the changed fields shown before and after, sign-ins named, and CSV export.

### Languages, design and accessibility
- Every page is in English, Portuguese and Tetun. Dates and numbers follow the page language.
- A neutral public-service design, with a place for the official emblem once it is approved.
- The service has its own error pages (not found, access denied, server error), and pages are checked with automated accessibility tests (WCAG 2.2 AA).

### Security and operations
- Security hardening: a Content-Security-Policy, HTTPS-only cookies, trusted proxies, rate limits, lockout after failed sign-ins, and no public registration.
- A container image, a compose stack and a CI pipeline.
- Backup and restore scripts, an election runbook and a results-night load test.
- The version and build commit are shown in the page footer and at `/version`.
