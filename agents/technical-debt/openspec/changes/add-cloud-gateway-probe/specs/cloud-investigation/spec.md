## ADDED Requirements

### Requirement: Bounded synthetic investigation

The agent SHALL accept only the fixture investigation in this cloud slice and SHALL use a configurable HTTPS gateway with managed identity.

#### Scenario: Model selects the fixture tool

- **WHEN** an authorized cloud job starts and the model requests the allowlisted fixture
- **THEN** the agent returns the synthetic evidence inline and validates the final evidence identifier

#### Scenario: Unsupported citation

- **WHEN** the model returns a citation without collecting that evidence
- **THEN** the investigation fails

#### Scenario: Throttling

- **WHEN** the gateway returns a retryable status
- **THEN** the agent retries within its configured attempt and time limits
