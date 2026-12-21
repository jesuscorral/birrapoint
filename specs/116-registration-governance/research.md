# Spike results: registration governance

**Date**: 2026-12-22

## R-1. Role grant and token refresh (ADR-0049)

Tested on a throwaway `quay.io/keycloak/keycloak:26.2` container, the version the AppHost uses, with a public client.

| Check | Result |
|---|---|
| Realm roles in the token before the grant | none |
| Granting `JUDGE` twice through the Admin API | `204` both times |
| Roles after a `refresh_token` grant, no new sign-in | `JUDGE` |
| Authorization URL with `prompt=create` | registration form |
| Redirect URI with `?intent=judge&competition=...` under the client's origin | accepted |
| Redirect URI on another origin | `400` |

Not tested: the whole round trip in the PWA, and the return after the verification email.

## R-2. Email provider

Keycloak and the API both send through plain SMTP, and Terraform already takes the relay as variables (`smtp_*`) on both clouds. The provider is therefore configuration, not code.

| Option | Reaches external recipients | Limits | Notes |
|---|---|---|---|
| Amazon SES | Only after leaving the sandbox | [Sandbox: verified recipients only, 200 messages per 24 h, 1 per second](https://docs.aws.amazon.com/ses/latest/dg/request-production-access.html) | Works from both clouds over SMTP. Sandbox status is per AWS region |
| Azure Communication Services Email | Yes, with a verified custom domain | [Custom domain: 30 per minute and 100 per hour by default; Azure-managed domain: 5 and 10](https://learn.microsoft.com/en-us/azure/communication-services/concepts/service-limits). Raising it is a request that can take up to 72 h | [SMTP credentials come from a Microsoft Entra application](https://learn.microsoft.com/en-us/azure/communication-services/quickstarts/email/send-email-smtp/send-email-smtp-oauth). Microsoft announces [closed sign-ups for some of its services](https://learn.microsoft.com/en-us/azure/communication-services/concepts/email/email-smtp-overview) since 2026-10-23; check that email is not affected |
| Independent relay (for example Brevo) | Yes, with a verified domain | [300 per day on Brevo's free plan, according to third-party comparisons](https://sendlayer.com/blog/best-free-smtp-servers/); not checked with the vendor | Same setup on both clouds, one more supplier |

**Recommendation:** Amazon SES for both clouds. One setup and one verified domain serve either deployment. 100 emails per hour, the default in Azure, is little on the day registration opens, because each new account needs a verification email.

**Needs a human:** a domain with access to its DNS, and the SES production-access request. Ask early, because sign-up in production does not work without it. Locally Mailpit stays.

## R-3. Stripe

- **Direct charge:** the Checkout Session is created [with the `Stripe-Account` header](https://docs.stripe.com/connect/direct-charges.md?platform=web&ui=stripe-hosted) of the connected account. The charge lives in that account.
- **Session expiry:** [from 30 minutes to 24 hours, 24 hours by default](https://docs.stripe.com/api/checkout/sessions/create).
- **Account type, input for the onboarding issue:** Stripe now [recommends controller properties instead of the Standard and Express types](https://docs.stripe.com/connect/migrate-to-controller-properties). For direct charges it [recommends that Stripe, not the platform, covers negative balances](https://docs.stripe.com/connect/integration-recommendations). That matches the old Standard account and keeps BirraPoint out of the organizers' losses.
- **Not done:** the test-mode platform account with Connect enabled. A human creates it, together with its keys.

## R-4. Testing webhooks locally

Both, for different purposes:

- **Fake gateway** behind the `BuildingBlocks.Payments` interface, for automated tests. No network and no keys in CI.
- **Stripe CLI** for a manual check. `stripe listen` [forwards the events of connected accounts with `--forward-connect-to`, and needs `--events` or `--all-snapshot`](https://docs.stripe.com/cli/listen):

  ```bash
  stripe listen --events checkout.session.completed,checkout.session.expired,account.updated \
    --forward-to localhost:5121/api/v1/webhooks/stripe \
    --forward-connect-to localhost:5121/api/v1/webhooks/stripe
  ```

  The command prints the signing secret to use locally. Not executed here, because it needs the Stripe account.
