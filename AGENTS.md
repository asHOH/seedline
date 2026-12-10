# Agent rules

- English is authoritative except for Workshop pages, where Chinese is authoritative. Edit only authoritative documents unless preparing a release.
- Update only relevant documents. Omit filler and obvious, implied or repeated information.
- For run comparison UI changes, leave one **manual inspection window** running the latest build. Use the [inspection launcher](tests/comparison-fixtures/README.md#manual-inspection-window) with a fixture that shows the change. Prefer Simplified Chinese (zhs); it covers zht for visual checks. Keep both selectors closed unless requested otherwise. Provide at least two distinct, compatible run pairs, Fast mode, all gameplay content and Ascensions unlocked, and tutorials off.

## Design decisions

- Before design or gameplay work, read the [design goals, scope, global rules](design/DESIGN.md) and affected policies. Keep UI out of `design/`. Judge tradeoffs by the design goals and priorities, and deviations against [preservation](design/DESIGN.md#goals-and-principles). Report policy conflicts and ask about unresolved choices.
- Ground existing-mechanics claims in code or references. Check [mechanics clarifications](.agents/MECHANICS_CLARIFICATIONS.md).
- Check surprising consequences of verified mechanics against design intent and the rule's other applications. For ambiguities, show the smallest distinguishing example and ask which interpretation is intended before proposing an edit.

## Implementation constraints

- Fix only issues within Seedline's documented responsibilities. Making third-party limitation more visible does not put it in scope.
- Require a reachable path before adding a fix.
- Regenerate game references from the target build into dedicated, gitignored `sts2-decompiled/`. Record version and DLL hash. Never hand-edit generated code.
- Keep older local builds/code only for version comparisons, labeled with version and purpose. Delete them afterward.
- Future releases should remain compatible with saves from Seedline 0.2.0 and later.
- Validate at real input boundaries and avoid repeating those checks internally.

## Design document structure

- Follow [Document hierarchy](design/DESIGN.md#document-hierarchy). Define common behavior once, rely on preservation defaults and state local exceptions explicitly. Repeat only to clarify subtle implementation requirements.
- Keep authoring instructions here and reading guides for navigation and interpretation.
- Put requirements in policies, explanations in notes, intent/scope first, baseline last, and rationale beside rules.

## Design writing

- Write for implementers and design reviewers in brief gameplay wording. Never reference git-untracked files.
- Prefer established terms. Define new names before use, only for distinct, reusable concepts. Review terms and policies for necessity, propose clearer names and retire redundancies.
- Include edge cases affecting implementation or interpretation and name exceptional sources.
- In address expressions, place purpose before sharing scope.

## Player-facing writing

- Exclude technical details. Release notes list player-visible changes.

## Releases

"Prepare a release commit" means make documentation changes without commiting. "Publish" includes commiting, pushing, tagging, GitHub publication and Workshop submission. Follow the [release workflow](docs/development.md#releases).
