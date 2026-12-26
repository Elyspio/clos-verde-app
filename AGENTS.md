# Copilot instructions for ClosVerdeApp

## Build, run, and lint

### .NET

- aspire run

### Frontend

Run these from `ClosVerdeApp.Front`:

- `pnpm install`
- `pnpm dev`
- `pnpm build`
- `pnpm check` (`vp check`: Oxfmt + type-aware Oxlint + type checking)
- `pnpm lint` (`vp lint`)
- `pnpm fmt` (`vp fmt`)
- `pnpm refresh-api`

### Tests

- Front E2E tests:`pnpm e2e:auth` then `pnpm e2e`
- Front unit tests: `pnpm test` (`vp test run`)
- Backend unit/integration tests: `dotnet test --solution ClosVerdeApp.slnx` (xunit.v3 on Microsoft.Testing.Platform; integration tests start MongoDB with Testcontainers, so Docker must be running)

## Architecture

- `ClosVerdeApp.slnx` contains the .NET solution entry points.
- `ClosVerdeApp.AppHost` uses Aspire to wire MongoDB, the API, and the Vite frontend together and injects environment variables for CORS, JWT, and API endpoints.
- `ClosVerdeApp.Api` is split into:
  - `ClosVerdeApp.Api.Abstractions`: DTOs, shared interfaces, exceptions, tracing helpers, and transport/entity models
  - `ClosVerdeApp.Api.Core`: business services such as auth and reservations
  - `ClosVerdeApp.Api.Adapters.Mongo`: MongoDB repositories and persistence helpers
  - `ClosVerdeApp.Api.Adapters.Rest`: external REST adapter layer
  - `ClosVerdeApp.Api.Web`: controllers, startup wiring, Swagger, CORS, JWT auth, SignalR, and telemetry
- `ClosVerdeApp.Front` is a Vite+ (vite-plus) + React + TypeScript app with Redux Toolkit state, generated API clients, and SignalR-based reservation updates.

## Conventions

- Service and repository registration is done through `IDotnetModule` and Scrutor scanning. Keep new classes in the existing namespaces so they are picked up automatically.
- Controllers, services and repositories open `using var trace = logger.Trace(...)` scopes (`Elyspio.Utils.Telemetry`, configured by the standard `OTEL_*` variables) and throw `HttpException`; API errors are shaped by the `HttpExceptionFilter`.
- Keep transport/models in `ClosVerdeApp.Api.Abstractions`; controllers and services should not depend on frontend types.
- User-facing messages are written in French in both backend and frontend code.
- JWT claims use `sub`, `email`, and `name`; the frontend stores the token in `sessionStorage` or `localStorage` under `clos-verde-app.token`.
- Frontend imports use the `@/` alias for `src/*`.
- Generated API types live in `ClosVerdeApp.Front/src/core/api/generated`; refresh them with `pnpm refresh-api`.
- Realtime updates flow through aggregate-level SignalR events such as `ReservationChanged`, `TopicChanged`, and `MessageChanged`; targeted read receipts continue to use `ReadReceiptUpdated`.
- The app runs on several instances without session affinity. `ConnectionStrings:Redis` (optional on a single instance) is the SignalR backplane, channel prefix `clos-verde-app`; Sentinel through `serviceName=<master>`. Publish events through `BestEffortBroadcaster`: losing Redis must only degrade realtime.
- Hubs are opened with `openHub` (front): WebSocket without negotiation, endless reconnection, then `onResync` reloads the data once the hub has sent `Ready` (hubs inherit from `RealtimeHub`).
- Background work and seeds run on every instance: claim each item with a MongoDB update that repeats every condition of the read (see `ReservationRepository.TryAutoCancel`) or a fixed `_id`, never with an in-process lock.
- A write that takes a period goes through `ReservationRepository.WriteIfPeriodIsFree`: one transaction that modifies the `CalendarLock` document, checks for overlaps, then writes. The driver can run it several times, so events and notifications come after it. After 20 s without success it answers 503, and nothing was stored. A standalone MongoDB (local development) has no transactions: the check still runs, without protection against simultaneous bookings, and the API logs a warning at startup.
- MongoDB collection names are derived from entity class names by stripping the `Entity` suffix.
- For MongoDB persistence, prefer NoSQL aggregate modeling with embedded subdocuments or dictionaries inside the owning document instead of relational-style join collections, unless an explicit independent query/use case requires a separate collection.
- Never update frontend's api client or DTOs manually; always update the backend models and run `pnpm refresh-api` to regenerate them.
- Never declare stub/placeholder/duplicate frontend DTOs that shadow types owned by the generated client (no local `XxxDto` aliases, no `declare module "@apis/rest/api/generated"` augmentations to "pre-fill" missing fields, no copy-pasted shapes in helpers/tests). If the type is missing, the backend model is the source of truth: add/update it there, then run `pnpm refresh-api` yourself before continuing the frontend work. The only acceptable manual types are ones with no backend counterpart (e.g. pure UI-state shapes).
- Always add unit / integration tests or E2E tests for new features and bug fixes, and update existing tests if the behavior changes. If you are unsure about how to write tests for a particular change, ask for guidance.
- Always run the full test suite and linting before pushing changes, and ensure that your code is formatted according to the existing style. Use `pnpm fmt` and `pnpm check` to help with this.
