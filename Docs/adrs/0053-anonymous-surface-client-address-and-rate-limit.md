# 0053 - Anonymous surface: two public reads, real client address and a per-client rate limit

**Status:** Accepted
**Date:** 2026-12-23

## Context

Constitution v1.8.0 (VII) approves anonymous reading of published competitions, and ADR-0050 puts it in Organization. These are the first anonymous business endpoints, so there is no identity to authorize or throttle by, only the client address. In both clouds the API sits behind three proxies that append to `X-Forwarded-For`. With the previous single-hop setting every visitor would look like the same proxy and share one quota.

## Decision

- **Surface.** Only `GET /api/v1/public/competitions`, `GET /api/v1/public/competitions/{slug}` and the webhook below, besides health, the Development-only OpenAPI document and the simulated-payments endpoint, mapped only with the simulated provider, which production refuses (ADR-0052; constitution v1.9.0 approves endpoints that production never maps). The DTOs of the two reads carry no person data, entry data or internal ids. `AnonymousEndpointsTests` lists every anonymous endpoint and fails on a new one.
- **Client address.** `X-Forwarded-For` gets its own limit, `ForwardedHeaders:ClientIpHops` (default 1; both Terraform roots set 3). `X-Forwarded-Proto` and `X-Forwarded-Host` keep limit 1. Entries a client invents stay to the left of the counted hops and are never read. Known proxies and networks stay cleared, because the clouds' internal ranges are not stable.

  | Cloud | Proxies, visitor first |
  |---|---|
  | Azure | web external ingress, nginx, API internal ingress |
  | AWS | CloudFront, ALB, nginx |

- **Rate limit.** Policy `PublicRead`: fixed window per client address, 120 requests per 60 s (`RateLimiting:PublicRead`), no queue. An IPv6 client counts by its /64. Over the limit: `429 rate-limited` with `Retry-After`.
- **Payment webhook.** `POST /api/v1/webhooks/stripe` is the second anonymous exception the constitution approves: Stripe has no session, so the signature over the raw body is verified before any effect. Bodies are limited to 256 KB. It has no per-client limit, because Stripe sends its bursts from few addresses and a refusal would only delay deliveries it repeats. A forged request costs a signature check and no database access.

## Consequences

- No new dependency or cloud resource, and the same behaviour on both clouds.
- **The hop count comes from platform documentation and is not verified on a real deployment.** One proxy more than configured and all visitors share a quota; one fewer and a forged header dodges the limit. No test in the repository can show this, so `Docs/deployment/{azure,aws}.md` require a check after deploying. Any change to the proxy chain means changing the setting.
- The API trusts the header from whoever reaches it. In Azure any workload inside the Container Apps environment that skips nginx can choose its own address. In AWS the security group admits only the web tasks.
- Counters are in memory, per API instance. They are exact only with one replica.
- Visitors behind one address (a venue network, carrier NAT) share a quota.
- The limit is per address, not global: it does not stop a distributed client, or keep public traffic from waking Neon compute (ADR-0025).

## Alternatives considered

- **Platform WAF:** costs money and would differ per cloud.
- **`X-Real-IP` from nginx:** holds the previous proxy, not the visitor.
- **Known proxy networks instead of a hop count:** ranges are not stable in either cloud.
