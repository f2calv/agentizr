# CasCap.App.Server

The .NET 11 ASP.NET Core entry host for agentizr. It composes the
[application backend](../CasCap.Backend/README.md) and serves the
[Blazor WebAssembly frontend](../CasCap.App.Client/README.md).

## Quick Start

Follow the [source-run commands](../../README.md#run-from-source) and
[backend configuration examples](../CasCap.Backend/README.md#configuration-examples).
Development can run without PostgreSQL, Redis or authentication; inference still requires a
reachable model provider and an installed agent definition.

## Runtime Roles

The [AppHost](AppHost.cs) selects `agentizr`, `ingestion`, `agentizr,ingestion` or the finite
`DbMigrator` role. The existing `--migrate` argument selects migration-only execution without
starting a listener or worker. Both build configurations support these roles; their prerequisites are documented
in the [backend role reference](../CasCap.Backend/README.md#runtime-roles).

This project owns the executable identity `agentizr`, the
[Program test marker](Program.cs), lifecycle orchestration, entry-assembly configuration and the
[browser shell](Components/App.razor). Backend registration methods preserve application service
ownership and expose only the wiring needed by the host.

The [feature partial](AppHost.Features.cs) owns role-gated runtime/persistence and ingestion
composition, reusing backend registration methods. Runtime prerequisites follow tenant authentication
selection; ingestion and conditional background supervision follow administration, frontend and MCP
registration. The finite migration branch bypasses both feature stages.

The [Web API partial](AppHost.WebApi.cs) gates runtime HTTP registration and returns the tenant
authentication state needed by feature composition. The [endpoint partial](AppHost.Endpoints.cs)
selects runtime middleware, controllers, MCP and frontend mapping, or the ingestion-only status
and health surface. These partials directly own controller discovery, API policies, authentication
registration and middleware ordering; backend services retain their implementation and DI lifetimes.
Request summaries remain first in either pipeline. Finite migration maps no endpoints.

[MCP composition](AppHost.Mcp.cs) directly owns the optional runtime status tool, stateless transport
and Origin-guarded route. Registration follows frontend setup; endpoint composition maps MCP before
the frontend. Ingestion-only and finite migration roles expose no MCP endpoint.

## Persistence

The context, design-time factory and migrations live in
[CasCap.Data](../CasCap.Data/README.md). Runtime migration uses the same application image and
external finite role; PostgreSQL schema and migration identifiers remain unchanged.

For offline EF tooling, select Data as both migration and startup project without initializing this host:

```powershell
dotnet ef migrations list --project src\CasCap.Data --startup-project src\CasCap.Data --no-connect
```

Run from the repository root with the repository's tool manifest restored. Applying migrations or
connecting to a database is a separate operation; see [persistence](../../docs/persistence.md).

## Tests

[Server tests](../CasCap.App.Server.Tests/README.md) retain the real
`WebApplicationFactory<Program>` boundary, frontend coverage and infrastructure integration.
[Backend tests](../CasCap.Backend.Tests/README.md) cover application services independently of this
executable.
