# LootDrop owner-move release gate

The production legacy feed and existing installer identity stay unchanged. Audit work is not a repository move, release, or hosted-feed change. Keep draft [PR #14](https://github.com/remicks/LootDrop-Windows/pull/14) separate and rebase only when preparing the bridge itself.

## Stop conditions

- Confirm the distribution model before transfer. The current bridge reads the org GitHub release API **without credentials** and verifies the exact package before opening its download. A private/new feed that only works for a signed-in maintainer is a blocker, not an implementation fallback. Never add personal tokens or bypass verification.
- Retain the old feed and owner-bound signing identity through a verified bridge. A GitHub redirect alone does not fulfill legacy exact-URL validation.
- Do not ship the bridge as an automatic org install. The user should open only a verified official installer URL. Then the org build resumes normal signed updates.
- Verify importer/exporter behavior, installer identity, data roots, optional startup, and retained library bytes with disposable account fixtures. Never test with a real signed-in store account.

## Required Windows rehearsal

| Scenario | Expected outcome |
|---|---|
| Signed-out installed v1.0.4, signed legacy bridge available | Normal legacy verified handoff upgrades in place. |
| Signed-out portable v1.0.4, signed legacy bridge available | Exact portable package swaps executable, preserving the separate `LootDrop-Data` sentinel. |
| Bridge, org feed absent (404), unavailable, empty, or rate-limited | No download or handoff; an actionable not-ready/check-failed status, never an apparent installed upgrade. Library and settings remain available. |
| Bridge with tampered manifest, wrong owner URL, wrong digest, or wrong signature | Reject the package; do not open the browser and do not fall back to an unverified link. |
| Bridge with valid public org metadata and signed assets | Manual button opens the correct official package in a signed-out browser; no process executes automatically. |
| User missed the bridge | Official signed org installer installs over the recognized prior, same registered install and preserves the test library. |
| First installed org build, next verified org release | Normal signed update succeeds without the legacy feed; installer identity, app data, and startup sentinel still match. |
| Library save fails before handoff in any in-app path | Existing executable remains in place and no installer starts. |

These are release gates, not results. Existing draft fixture coverage and public page access do not establish a real anonymous Windows installation or the new org metadata/asset availability.
