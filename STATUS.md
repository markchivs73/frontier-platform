# Status — Frontier Platform (reusable .NET packages)

**Updated:** 2026-12-15
**State:** active
**One-liner:** Thirteen lockstep NuGet packages at v0.61.0 (2026-12-14), which frontier-workflow already consumes; next is PR #228, which adds EventPublishing as the fourteenth package and waits on Mark's review.

## Where it is
- `main` @ 7c7d014 = v0.61.0 (#227), published, with CI green and nothing unreleased. It signs each run's contract-budgets version into its audit record (ADR-PA55). `docs/DECISIONS.md` runs to ADR-PA55.
- 23 releases since v0.38.0. The main additions: JCS node hashing (v0.39.0), contracts as data in `Frontier.Platform.Contracts` (ADR-PA38, PA39, PA42, PA43), governed role definitions (PA40), audit records for failed and terminated runs (PA46, PA47), and runtime HTTP profiles (PA48). v0.60.0 added the bounded decided-by query (PA49), the design-history switch (PA51) and the audit tenant stamp (PA54).
- One open PR: #228 (`feature/S13.8a-event-publishing`, ADR-PA56, additive). CI is green and it merges cleanly. The advisory pr-verifier says FAIL on 04f48b8: 4 claims unverified and 1 contradicted. The contradiction is in the PR text, which names one coverage exclusion where there are four.
- Dependabot opens grouped PRs weekly and CodeQL runs weekly (#191). Corvus.Text.Json.Validator is held at 5.8.13.

## Decisions made
- 2026-12-14 — Corvus.Text.Json.Validator pinned back to 5.8.13: Bowtie had not reported on 5.8.14, and an engine pin needs conformance evidence before it ships (#225, ADR-PA38).
- 2026-12-02 — The budgets version rides the snapshot into the signed audit record (#223, ADR-PA55; Mark's 2026-11-24 triage).
- 2026-11-25 — The deployment tenant is stamped inside signed audit records, from one deployment option (#218, ADR-PA54; decided by Mark 2026-11-17).
- 2026-11-25 — With design history off, the conversation is dropped before the publish write (#213, ADR-PA51). Points 2 and 4 are still proposed.
- 2026-11-25 — A compensation that does not land is logged at Critical and contained, not repaired (#220). K6 stays open until consumer S13.328 (b) or (c).
- 2026-11-18 — A network policy refusal is permanent and never counts towards the breaker; 504 and 408 are transient (#203, ADR-PA48 amended).
- 2026-11-13 — Dependabot and CodeQL run weekly, not per PR, because Actions minutes are a paid budget (Mark, #191).
- 2026-10-22 — A release is a PR that ships the public API, then a tag on its merge commit; there is no hand-maintained changelog (Mark, #67).

## Blockers
- **Mark only:** review PR #228, including the nine "Proposed (run 5)" choices in its description. The consumer half of S13.8a waits on its merge and release.
- **Mark only:** confirm ADR-PA51 points 2 and 4 (no per-turn TTL; the welcome turn and a concurrent turn are kept).

## Next actions
- [15m] Correct PR #228's checklist: it says `EventGridSender` is the one coverage exclusion, but `RecordedFact`, `PlatformEventProvenance` and `OutboundCloudEvent` also carry `[ExcludeFromCodeCoverage]`. Done = the description names all four, each with its reason.
- [15m] Check Bowtie's draft 2020-12 report for Corvus.Text.Json.Validator 5.8.14 or later. Done = either a `deps:` PR moves the pin in `Directory.Packages.props` and records the evidence in ADR-PA38, or the pin stays because there is no clean report. `.github/dependabot.yml` has no ignore rule for it, so a weekly PR may propose it again first.
- [15m] Delete two stale remote branches once Mark OKs it: `ci/verifier-turns` (merged as #139) and `feature/S13.294-history-kill-switch` (no PR; the switch landed from another branch as #213, so compare the two first). Done = `git ls-remote --heads origin` shows only `main` and live PR branches.
- [1h] After Mark approves #228: merge it, then cut the next minor release by the `git-workflow` skill's Releasing steps. Done = the tag publishes fourteen packages. The consumer bump follows in frontier-workflow.
- [1h] Bound `IApprovalStore.GetDecidedAsync`: the consumer's `RecoverySweeper.ReraiseDecidedGatesAsync` still reads every decided approval ever. ADR-PA49 bounded only the approver's inbox read, so propose a window to Mark first.
- [deep] Design a durable retry or a reconciliation for lost compensations (consumer S13.328 (b) and (c)), which is what closes K6.
- [deep] Consumer S13.383, platform half: stamp design turns at publish and expire abandoned drafts' turns (split out by ADR-PA51).

## Parked ideas
- `Frontier.Platform.TestSupport` as its own package for `EmulatorCosmos` and `ContractRoundTripAssertions`; `tests/Shared` remains the highest-drift item ("Drift ownership").
- Shadow execution after the cloud proof, and whether a live canary blocks a new proposal (ADR-PA32 leaves this to Mark).
- A pending-marker document for the propose race (ADR-PA32), and a per-state projection if the cross-partition proposals query starts to hurt (ADR-PA34).
- Choosing a licence before the repo is made public or changes hands ("No licence declared").
