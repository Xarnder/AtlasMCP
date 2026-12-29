## ADDED Requirements

### Requirement: Atlas analysis selection

Atlas SHALL preserve its tree, treemap and largest files results and allow the user to check individual files for a Codex analysis.

#### Scenario: Copy a selection

- **WHEN** the user checks files and copies the analysis prompt
- **THEN** Atlas puts a local selection reference on the clipboard without any filenames

#### Scenario: Review a returned assessment

- **WHEN** the user receives the assessment
- **THEN** Atlas shows per-file guidance and routes eligible review through the existing unchecked native helper

#### Scenario: Changed files

- **WHEN** an item no longer matches its indexed identity
- **THEN** the server refuses to act on it

#### Scenario: Confirm a clipboard write

- **WHEN** the user copies a prompt and the clipboard returns matching text
- **THEN** Atlas shows a temporary confirmation and a paste shortcut
- **AND** an unavailable clipboard or mismatch produces an error instead
