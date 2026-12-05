# Agent rules

- English is authoritative for all documents except Workshop pages, where Chinese is authoritative. Modify only the authoritative document except when preparing a release.
- Update only relevant documents, concisely and without repetition.

## Design decisions

- Read and fully understand the [design document](design/DESIGN.md) first. Use its goals and priorities to judge tradeoffs and ask about unresolved design choices.
- Base claims about existing mechanics on code or reference evidence. Check [mechanics clarifications](.agents/MECHANICS_CLARIFICATIONS.md).
- When a verified mechanic gives a rule a surprising consequence, check it against the design intent and trace what else the rule governs. For ambiguities, show the smallest example that distinguishes them and ask which is intended before proposing an edit.
- Assess deviations against [behavior preservation](design/DESIGN.md#goals-and-principles) and report policy conflicts.

## Implementation constraints

- Regenerate game code references from the target build into dedicated gitignored `sts2-decompiled/`. Record version and DLL hash. Never hand-edit generated code.
- Keep older local builds and code only for version comparisons. Label their versions and purpose, then delete them afterward.
- Exclude compatibility work for older development saves.
- Avoid redundant defensive checks and over-engineering; keep validation at real input boundaries.

## Design document structure

- Follow [Document hierarchy](design/DESIGN.md#document-hierarchy). Define common behavior once, rely on preservation defaults, and state local exceptions explicitly; repeat only to clarify subtle implementation requirements.
- Keep authoring instructions here; reading guides serve navigation and interpretation.
- Put requirements in policies, explanations in notes, intent/scope first, baseline last, and rationale beside rules.

## Design writing

- Write for implementers and design reviewers. Prefer brief gameplay wording. Never include filler or refer to git-untracked files.
- Test every sentence for reader value. Cut obvious, implied or repeated information; keep only what changes meaning or use.
- Split distinct requirements or exceptions into separate sentences or paragraphs when clearer.
- Prefer established terms; define new names before use, only for distinct, reusable concepts. Review terminology and policies for necessity, propose clearer names, and retire redundancies.
- Include edge cases affecting implementation or interpretation; name exceptional sources directly.
- In address expressions, place purpose before sharing scope.

## Player-facing writing

- Never include technical details or filler.
- Release notes describe player-visible changes, one per line.
