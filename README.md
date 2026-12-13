# PartnerPassPlatform

## Members API

`POST /v1/members` creates a member using JSON `{ "externalRef": "...", "email": "..." }`.
Supply an `Idempotency-Key` header (1-128 characters). A repeat with the same partner,
key and request values returns the original 201 response and Location; a different request
returns 422. Keys are retained indefinitely. Request values are compared after JSON
deserialization, so property order and whitespace do not affect idempotency. Unknown
properties, including a client-supplied partner ID, are rejected.

`GET /v1/members/{id}` returns a member only for its owning partner. Both endpoints require
an Entra v2 application token containing the `Members.Access` application role. The API
validates the token independently, rejects delegated tokens, and uses the token's `azp`
application ID as the partner ID. Provision role assignments only to intended partners.
Errors use Problem Details with a `correlationId`.

## Configuration and database

Provide configuration through environment variables, user secrets, or a secure configuration
provider (do not commit credentials):

- `Authentication__Authority`: the tenant-specific Entra v2 authority, e.g.
  `https://login.microsoftonline.com/<tenant-id>/v2.0`.
- `Authentication__Audience`: the API's configured token audience.
- `ConnectionStrings__PartnerDatabase`: the SQL Server connection string. Azure SQL supports
  managed identity authentication through Microsoft.Data.SqlClient; grant the identity the
  necessary database permissions.

Apply the EF migration as a deployment step before starting the API. With the .NET 10
`dotnet-ef` tool installed, provide the database connection outside source control and run:

```powershell
dotnet ef database update --project PartnerPassPlatform.Infrastructure --startup-project PartnerPassPlatform.Infrastructure --connection $env:ConnectionStrings__PartnerDatabase
```

The application does not apply migrations automatically. Creation and idempotency response
storage share one transaction, with a unique partner/key hash index resolving concurrent
requests. Database provisioning, Entra app registration and role assignment are deployment
responsibilities.

Run integration tests with `dotnet test PartnerPassPlatform.IntegrationTests`. The tests use
signed test JWTs and SQLite; SQL Server-specific locking and deployment are not exercised.