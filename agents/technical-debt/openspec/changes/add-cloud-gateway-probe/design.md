# Design

Use a manual Container Apps Job with a dedicated user-assigned identity, a stateless HTTPS Responses client and an allowlisted fixture tool. Keep inline history for one bounded run; do not rely on provider stored conversation state. Reject unknown tools and unsupported citations. No raw model output in cloud logs. No durable restart support in this slice. Enterprise network access and trust roots are deployment responsibilities. SDK-based agent runtime compatibility is a later decision.
