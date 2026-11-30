# Security Review

Review date: 2026-11-30

## Finding

| Severity | File | Lines | Finding | Confidence |
|---|---|---:|---|---:|
| Medium | `ThreeDPrintStore/appsettings.json` | 22 | A Stripe test secret key is stored in application configuration and may be exposed through source control. | 10/10 |

### Recommended remediation

Revoke and rotate the exposed Stripe key, remove it from tracked configuration and Git history, and supply its replacement through a deployment secret store or environment variable such as `StripeSettings__SecretKey`. Do not put secret values in this report or commit them to the repository.

No other actionable findings were reported in the reviewed Stripe, email, environment-variable, and session-handling areas.
