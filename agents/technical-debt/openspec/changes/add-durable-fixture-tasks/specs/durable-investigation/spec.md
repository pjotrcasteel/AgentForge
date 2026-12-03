## ADDED Requirements

### Requirement: Durable authorized task lifecycle

The agent SHALL persist one synthetic task per client-generated identifier, enforce tenant and task ownership, and conditionally transition task state.

#### Scenario: Idempotent submission

- **WHEN** an authorized owner submits the same identifier twice
- **THEN** the same task is returned without creating a second execution

#### Scenario: Competing workers

- **WHEN** two workers claim the same pending or expired record
- **THEN** at most one conditional claim succeeds

#### Scenario: Cancelled task

- **WHEN** cancellation is committed before an in-flight completion
- **THEN** completion cannot replace cancellation

#### Scenario: Expired lease

- **WHEN** an interrupted task has an expired lease
- **THEN** it can restart from the beginning once, and further expired attempts become failed

#### Scenario: Unauthorized caller

- **WHEN** the caller lacks the configured role or attempts access to another owner's task
- **THEN** access is denied without revealing another owner's result
