# Agent rules

## Workflow

- Keep commit messages to one line.
- Remove your task’s one-off files once no process, review or follow-up needs them.
- Beyond required checks, run a costlier check only if it can catch a plausible failure that cheaper checks would miss.
- For comparison UI changes, [inspect the rendered result](tests/comparison-fixtures/README.md) and leave one manual inspection window running.
- [Generating SpireAdvisor fixtures](tests/comparison-fixtures/generation.md)
- **Releases** ([workflow](docs/releasing.md)): "Prepare a release commit" = update docs/versions without committing; "Publish" = commit, push, tag, GitHub release, and Workshop submission.

## Documentation

English is authoritative except Workshop pages (Chinese). Edit only authoritative docs unless preparing a release. Keep player-facing docs and release notes free of technical details.

- Use the [documentation map](docs/development.md#documentation-map) to check whether a change leaves readers with missing or outdated guidance. When adding or trimming text, ask what its absence would change or leave unclear for those readers.
- Check player-facing claims against the definitions in [gameplay design](design/DESIGN.md).
- Read and follow [UI design](docs/ui-design.md) before any UI work. Humans maintain this guide. Edit it only on explicit request and verify it stays under 150 words, including headings.

## Gameplay design

- Read the [goals and principles](design/DESIGN.md#goals-and-principles), scope, global rules and affected policies first. Keep UI out of `design/`. Assess tradeoffs against goals and deviations against preservation. Report policy conflicts. For ambiguities or surprising consequences of verified mechanics, show the smallest distinguishing example and ask before editing.
- Ground mechanics claims in code/references and check [mechanics clarifications](.agents/MECHANICS_CLARIFICATIONS.md).
- Follow [Document hierarchy](design/DESIGN.md#document-hierarchy). Put requirements in policies (intent/scope first, baseline last, rationale beside rules) and explanations in notes.
- Define shared behavior once, state exceptions and omit what defaults, inherited policies or earlier rules imply.
- Use brief gameplay wording (no untracked-file refs), established terms (define new names before use), edge cases/exceptional sources, and `purpose` before `sharing scope` in address expressions.

## Implementation

- Fix only reachable issues within Seedline's documented scope (third-party limits stay out of scope); validate at input boundaries without repeating checks internally.
- Keep save compatibility with Seedline 0.2.0+.
- Regenerate each game reference in its own gitignored `sts2-decompiled/<version>-<commit>/` directory. Record the version, commit and DLL SHA-256 in `reference.json`. Never hand-edit generated code. Remove temporary comparison builds after use.
