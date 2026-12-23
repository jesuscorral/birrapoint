# Research: Publish competitions

## R-119-1 Real client address behind each cloud (FR-192)

- **Decision**: split the forwarded-headers step in two. `X-Forwarded-Proto` and `X-Forwarded-Host` keep today's settings (limit 1). `X-Forwarded-For` gets its own limit, `ForwardedHeaders:ClientIpHops` (default 1), which both Terraform roots set to **3**.
- **Rationale**: every proxy appends the address it received the request from, and ASP.NET Core reads the header from right to left up to `ForwardLimit`. Entries that a visitor invents stay to the left and are never reached. With today's limit of 1, every visitor would look like the same proxy and share one quota.

  | Cloud | `X-Forwarded-For` at the API (right-hand end) | Hops |
  |---|---|---|
  | Azure | `…, visitor, web ingress, nginx` | 3 |
  | AWS | `…, visitor, CloudFront edge, ALB` | 3 |

- **Sources**: [Container Apps ingress](https://learn.microsoft.com/azure/container-apps/ingress-overview#http-headers) (appends; only the rightmost value is provided by the platform), [ASP.NET Core proxies](https://learn.microsoft.com/aspnet/core/host-and-deploy/proxy-load-balancer) (right to left, `ForwardLimit`), [CloudFront custom origins](https://docs.aws.amazon.com/AmazonCloudFront/latest/DeveloperGuide/RequestAndResponseBehaviorCustomOrigin.html) (appends the viewer address; load balancers append the edge address), `nginx/default.conf.template` (`$proxy_add_x_forwarded_for`).
- **Not proven yet**: that the *internal* Container Apps ingress also appends, and that the ALB runs in its default append mode. No test in the repository can show it. The deployment docs get a check to run after the first deploy: two clients must have separate quotas, and a forged header must not reset one.
- **Alternatives**: `X-Real-IP` from nginx holds the previous proxy, not the visitor; known proxy ranges are not stable in either cloud.

## R-119-2 Anonymous rate limit (FR-192)

- **Decision**: fixed window per client address, 120 requests per minute, configurable in `RateLimiting:PublicRead`. An IPv6 client counts by its /64 prefix.
- **Rationale**: a page view costs one request, so the limit leaves room for many visitors behind one address at a venue. A single IPv6 user controls a whole /64.
- **Alternatives**: the platform's WAF costs money and exists on one cloud only.

## R-119-3 Slug (FR-184)

- **Decision**: name without accents, lower case, other characters as single hyphens, at most 80 characters; `concurso` when nothing is left; `-2`, `-3`… when taken. Publishing takes a transaction-level advisory lock, so two equal names published at once cannot pick the same slug. A unique index backs it.
- **Alternatives**: a random suffix on every slug is simpler but gives uglier links to share.

## R-119-4 Publishing in the aggregate (FR-183)

- **Decision**: `Competition.Publish(hasCategoryWithStyles, slug)` is the only way from `Draft` to `Active`; `ChangeState` keeps the other transitions. The endpoint stays `POST /competitions/{id}/state`.
- **Rationale**: the precondition and the slug cannot be skipped by calling another method.
- **Effect on tests**: test seeds that move a competition to `Active` need a window and a category. They change in the shared seeds, not test by test.

## R-119-5 Today's date (FR-189)

- **Decision**: `TimeProvider` converted to `Europe/Madrid`. `TimeProvider.System` is already registered; tests replace it. A task checks that the runtime image has the time zone data.

## R-119-6 Existing rows

- **Decision**: the migration gives competitions past `Draft` the slug `concurso-<last 8 characters of the id>`. The first ones are a timestamp (GUID v7), so competitions created together would collide on the unique index and stop the API at startup. Then it adds the unique index and the check constraint.
- **Rationale**: only development data exists.
