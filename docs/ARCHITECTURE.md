# DASHOP architecture

This document describes the current system: components, request flow, persistence, notifications, authentication, and failure behavior. Run instructions are in the [README](../README.md).

## Purpose and scope

DASHOP is a local dashboard for blocked stations and console users. An authenticated user can inspect stations, and authorized roles can release them for 1 or 10 hours. Admins manage users and send system notifications. Station, switch, and directory integrations are simulated.

The interface is English only. There is no registration, password reset, or password-change API. Roles and Segments are read-only views of seeded labels.

## System context

```text
Browser  http://127.0.0.1:4200          API client  http://127.0.0.1:5000
           |                                      |
           v                                      v
        Nginx (web)
           |  /        Angular files; unknown paths -> index.html
           |  /api/    proxy to api:8080
           |  :5000    proxy to api:8080
           v
        ASP.NET Core API (one or more replicas)
           |-- MySQL     users, stations, board messages
           |-- Kafka     topic admin-notifications
           |-- Redis     newest 20 notifications, SignalR backplane, session revocation
           |-- SignalR   /api/hubs/notifications
```

The Angular app never opens MySQL, Kafka, or Redis. Local `npm start` calls the API at `http://localhost:5014`. The Docker frontend build uses a relative `/api` base so the browser stays on port 4200.

## Frontend

The Angular application is organized as `core`, `shared`, `layout`, and `features`.

- Standalone components, Angular Router, Reactive Forms, and `HttpClient`
- Session and feature state live in services as Signals
- No NgRx
- Route guards protect authenticated pages; Admin pages also require the Admin role
- An HTTP interceptor sends cookies and `X-CSRF-TOKEN`
- Station search, sort, and column visibility run in the browser
- Stations refresh on demand, with optional 10-second polling that pauses when the browser tab is hidden

Main routes:

| Path | Access |
| --- | --- |
| `/login` | Signed-out users |
| `/stations/blocked`, `/stations/released` | Any signed-in role |
| `/admin/users`, `/admin/roles`, `/admin/segments`, `/admin/notifications` | Admin |

After login, users land on Blocked Stations. Unknown paths redirect there.

## Backend

The API uses controllers and services. Each service operation opens one EF Core context. User or station writes and the matching message-board line share one transaction.

Authorization:

| Action | Roles |
| --- | --- |
| List or get stations and board messages | Any signed-in user |
| Release stations | Admin or Operator |
| Create, update, or delete stations | Admin |
| User management | Admin |
| Publish or list system notifications | Admin |
| Live notification hub | Admin, Operator, or Viewer |

A new station is always Blocked. An update changes descriptive fields only, so a concurrent release is not cleared. Board messages have no public create, update, or delete API; they are the log of user and station actions.

API errors use `{ "message": "..." }` with 400, 401, 403, 404, 409, or 503 as appropriate. Password hashes are never returned.

## Authentication and sessions

Login accepts email and password, then sets an HttpOnly JWT cookie `dashop_auth`. The response body is the current user, not the token. Angular never stores the JWT.

State-changing requests, including SignalR negotiate, require `X-CSRF-TOKEN`. The CSRF cookie is issued by ASP.NET antiforgery.

After the JWT signature, issuer, audience, and lifetime succeed, the API loads that user from MySQL and authorizes with the stored roles. There is no in-process user cache.

| Event | Result |
| --- | --- |
| Missing or deleted user | 401; auth cookie cleared |
| MySQL unavailable | 503; cookie kept |
| Admin deletes their own account | 403 |
| Admin removes their own Admin role | 403 |
| Change would leave zero Admins | 409 |
| Role change | Next request uses the new roles; no forced login |

Angular polls `GET /api/auth/me` every 10 seconds while signed in. 401 signs the browser out. 503 or a network error does not.

JWT lifetime is 480 minutes. That is convenient for a local demo and too long for a public deployment.

## MySQL persistence

Users, stations, and board messages live in MySQL 8.4.

| Table | Role |
| --- | --- |
| `users` | Account fields and password hash |
| `user_roles`, `user_segments` | Ordered labels on the user |
| `stations` | Inventory and release state |
| `messages` | Board log |
| `database_initialization` | One `seed` row after the first successful initialization |

On startup the API retries a transient MySQL connection failure every 2 seconds for up to 60 seconds. Access denied and migration errors are not retried. Initialization then takes `GET_LOCK('dashop_init', 60)`, applies EF migrations, and seeds once when `Database:Seed` is true and the `seed` row is absent. The seed and that marker commit in one transaction. A later start does not restore deleted rows. Two API replicas are safe because only one holds the lock.

The compiled seed contains three demo users, 150 blocked stations, and three board lines. Passwords are stored as ASP.NET Identity hashes.

Host access uses `127.0.0.1:3307`. Containers use `mysql:3306`.

Expired temporary releases return to Blocked when stations are read.

## Notifications

Kafka and Redis are the stored notification path. SignalR is only the live toast.

1. Admin `POST /api/notifications` builds `id`, `createdAt`, and `sentBy`, publishes JSON to topic `admin-notifications`, and returns 202 only after Kafka persists the record.
2. A background consumer in the API reads group `dashop-api`.
3. The consumer writes Redis list `admin-notifications` with `LPUSH` and `LTRIM 0 19` in one transaction, keeping the newest 20.
4. Only after that write succeeds does the consumer commit the Kafka offset.
5. Then it broadcasts the notification on `/api/hubs/notifications`.

`GET /api/notifications` reads Redis only. The admin table loads when Show notifications or Refresh is clicked. Connecting to the hub does not replay the Redis list.

Delivery is at-least-once. A stop after the Redis write and before the offset commit can store the same notification twice. The admin table therefore tracks rows by position.

A malformed Kafka payload is logged and its offset is committed so one bad record cannot block the partition. A Redis failure retries and does not commit a later offset. If Kafka is down, publish returns 503 and other endpoints keep working. If Redis is down, the consumer does not commit and `GET /api/notifications` returns 503.

If the API is stopped, published records stay in Kafka. On restart, group `dashop-api` continues from the last committed offset.

A failed or slow SignalR broadcast is logged and does not rewrite Redis or reread Kafka. Info and Warning toasts close after 5 seconds. Critical stays until dismissed or the Stations visit ends.

The hub path is under `/api` so the auth cookie is sent. The browser opens the WebSocket directly. A negotiate POST still requires CSRF. The WebSocket `Origin` must be `http://localhost:4200` or `http://127.0.0.1:4200`. The JWT is not placed on the query string.

## Replicas, Nginx, and session revocation

The API service publishes no host port. Nginx resolves `api` through Docker DNS and can round-robin multiple replicas. `docker compose up --scale api=2` is supported.

Topic `admin-notifications` has one partition, so one consumer in group `dashop-api` stores each record. The Redis SignalR backplane, channel prefix `DashopSignalR`, delivers the subsequent toast to sockets on every replica.

Deleting a user publishes that user id on a separate Redis channel, `dashop:session-revoked`. Each replica aborts only that user's sockets. A failed publish does not undo the delete. If the message is missed, a 30-second MySQL sweep closes sockets for users who are gone or who no longer have Admin, Operator, or Viewer. A MySQL outage skips the sweep and leaves sockets up. One toast can still arrive while a socket is closing.

CSRF cookies use ASP.NET Data Protection keys stored on the `dashop-keys` volume so a recreated API, or a second replica, can still accept an existing CSRF cookie.

## Docker runtime

`docker compose up --build` starts Kafka, Kafka UI, Redis, MySQL, the API, and Nginx. One-shot services give the Kafka volume to uid 1000 and create topic `admin-notifications` when needed.

The API image runs as Production. Nginx speaks HTTP, so the CSRF cookie uses `SameAsRequest`. The auth cookie stays `Secure` in Production. The API process drops to user `app` after the keys directory is prepared.

Named volumes:

| Volume | Contents |
| --- | --- |
| `mysql-data` | Users, stations, board messages |
| `kafka-data` | Topic log and consumer offsets |
| `redis-data` | Notification list |
| `dashop-keys` | Data Protection keys |

Kafka and Redis have no authentication. That is acceptable only because Compose publishes them on localhost.

## Configuration and secrets

Local defaults in Compose, `appsettings.json`, and `.env.example` exist so a clone can start without extra setup. Those values are demonstration credentials:

- MySQL application and root passwords
- JWT signing key
- Seed user passwords

Override them with a gitignored `.env` file or process environment variables before any deployment. Compose interpolates `MYSQL_ROOT_PASSWORD`, `MYSQL_PASSWORD`, and `JWT_KEY`. The API reads `ConnectionStrings__Dashop` and `Jwt__Key`.

This repository does not include TLS termination, a secret manager, or production hosting.

## Testing

Backend tests use xUnit. API and persistence tests boot the application against a disposable MySQL container. Notification producer and store tests can use fakes. Redis backplane and session-revocation tests need Redis on localhost and otherwise skip unless `DASHOP_REDIS_BACKPLANE_TEST=1`.

Frontend tests use Vitest through `ng test`. HTTP calls are mocked.

## Limitations

- Local HTTP demo; no production deployment model
- Simulated station and network actions
- No registration, password reset, or password change
- Roles and Segments are read-only
- Kafka topic has one partition
- Kafka and Redis are unauthenticated
- Default secrets are public demo values
- Notification delivery is at-least-once
- Horizontal scaling is implemented for the API notification path, not as a full production topology
