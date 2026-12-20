# Agent rules

## Workflow

- For comparison UI changes, leave one manual inspection window running via the [inspection launcher](tests/comparison-fixtures/README.md#manual-inspection-window).
- [Generating SpireAdvisor fixtures](tests/comparison-fixtures/generation.md)
- **Releases** ([workflow](docs/releasing.md)): "Prepare a release commit" = update docs/versions without committing; "Publish" = commit, push, tag, GitHub release, and Workshop submission.

## Documentation

English is authoritative except Workshop pages (Chinese). Edit only authoritative docs unless preparing a release. Keep player-facing docs and release notes free of technical details.

- [PLAN.md](PLAN.md) tracks upcoming work and priorities. Remove shipped items when preparing a release.
- [Gameplay design](design/DESIGN.md) defines gameplay rules and their rationale.
- Read and follow [UI design](docs/ui-design.md) before any UI work. Humans maintain this guide. Edit it only on explicit request and verify it stays under 150 words, including headings. Keep feature-specific rules in each feature’s documentation.
- [Run comparison](docs/history-comparison.md) describes current comparison behavior. [History recording](docs/history-recording.md) defines the saved data and recording rules.
- [README](README.md) covers setup and everyday use. [Workshop descriptions](workshop/descriptions/) cover public features, limitations and announced plans.
- [Release notes](docs/releases/) summarize changes by version. Follow the [release workflow](docs/releasing.md) for translations and Workshop notes.

## Design

- Read [DESIGN.md](design/DESIGN.md) (goals, scope, global rules, affected policies) first; keep UI out of `design/`. Judge tradeoffs by design goals and deviations against [preservation](design/DESIGN.md#goals-and-principles). Report policy conflicts; for ambiguities or surprising consequences of verified mechanics, show the smallest distinguishing example and ask before editing.
- Ground mechanics claims in code/references and check [mechanics clarifications](.agents/MECHANICS_CLARIFICATIONS.md).
- Follow [Document hierarchy](design/DESIGN.md#document-hierarchy). Define common behavior once and state exceptions explicitly. Put requirements in policies (intent/scope first, baseline last, rationale beside rules) and explanations in notes.
- Omit requirements implied by defaults, inherited policies or earlier rules. When trimming, ask what removing each sentence in the section would change or leave unclear.
- Use brief gameplay wording (no untracked-file refs), established terms (define new names before use), edge cases/exceptional sources, and `purpose` before `sharing scope` in address expressions.

## Implementation

- Fix only reachable issues within Seedline's documented scope (third-party limits stay out of scope); validate at input boundaries without repeating checks internally.
- Keep save compatibility with Seedline 0.2.0+.
- Regenerate each game reference in its own gitignored `sts2-decompiled/<version>-<commit>/` directory. Record the version, commit and DLL SHA-256 in `reference.json`. Never hand-edit generated code. Remove temporary comparison builds after use.
