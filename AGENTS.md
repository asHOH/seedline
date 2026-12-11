# Agent rules

## Workflow

- English is authoritative except Workshop pages (Chinese); edit only authoritative docs unless preparing a release. Keep player-facing docs and release notes free of technical details.
- For comparison UI changes, leave one manual inspection window running via the [inspection launcher](tests/comparison-fixtures/README.md#manual-inspection-window) (`zhs`, selectors closed unless requested).
- **Releases** ([workflow](docs/releasing.md)): "Prepare a release commit" = update docs/versions without committing; "Publish" = commit, push, tag, GitHub release, and Workshop submission.

## Design

- Read [DESIGN.md](design/DESIGN.md) (goals, scope, global rules, affected policies) first; keep UI out of `design/`. Judge tradeoffs by design goals and deviations against [preservation](design/DESIGN.md#goals-and-principles). Report policy conflicts; for ambiguities or surprising consequences of verified mechanics, show the smallest distinguishing example and ask before editing.
- Ground mechanics claims in code/references and check [mechanics clarifications](.agents/MECHANICS_CLARIFICATIONS.md).
- Follow [Document hierarchy](design/DESIGN.md#document-hierarchy): define common behavior once, rely on preservation defaults, state exceptions explicitly, put requirements in policies (intent/scope first, baseline last, rationale beside rules) and explanations in notes.
- Use brief gameplay wording (no untracked-file refs), established terms (define new names before use), edge cases/exceptional sources, and `purpose` before `sharing scope` in address expressions.

## Implementation

- Fix only reachable issues within Seedline's documented scope (third-party limits stay out of scope); validate at input boundaries without repeating checks internally.
- Keep save compatibility with Seedline 0.2.0+.
- Regenerate each game reference in its own gitignored `sts2-decompiled/<version>-<commit>/` directory. Record the version, commit and DLL SHA-256 in `reference.json`. Never hand-edit generated code. Remove temporary comparison builds after use.
