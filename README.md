# DASHOP

DASHOP is a web dashboard for managing blocked network stations and console users. Administrators review blocked stations, release them for a limited time, manage users, and follow activity on a message board. Admins can also send system notifications that appear live on the Stations screen.

This project was developed during technical training. Station and switch actions are simulated; there is no live network integration.

Architecture details, failure handling, and design trade-offs are in [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md). Application screenshots will be added under [docs/screenshots/](docs/screenshots/).

## Features

- Role-based access for Admin, Operator, and Viewer
- Stations tables with search, sort, column selection, timed release, and refresh
- Admin user management, plus read-only Roles and Segments views
- Message board of user and station actions
- System notifications through Kafka and Redis, with live SignalR toasts
- Cookie authentication, CSRF protection, and session checks against MySQL

## Stack

| Layer | Technology |
| --- | --- |
| Frontend | Angular 22, TypeScript, SCSS |
| Backend | ASP.NET Core 11 |
| Database | MySQL 8.4, EF Core |
| Messaging | Apache Kafka, Redis |
| Realtime | SignalR |
| Packaging | Docker Compose, Nginx |

## Prerequisites

| Tool | Version used |
| --- | --- |
| Docker | Compose v2 |
| Node.js | 26.x |
| .NET SDK | 11.x |

The fastest path is Docker Compose. Node.js and the .NET SDK are needed only for local development and tests.

## Run with Docker Compose

From the repository root:

```powershell
docker compose up --build
```

Open [http://127.0.0.1:4200](http://127.0.0.1:4200) and sign in with a demo account below.

| Service | Host address |
| --- | --- |
| Web UI | `http://127.0.0.1:4200` |
| API through Nginx | `http://127.0.0.1:5000` |
| Kafka UI | `http://127.0.0.1:8080` |
| MySQL | `127.0.0.1:3307` |
| Kafka | `127.0.0.1:9092` |
| Redis | `127.0.0.1:6379` |

Published ports are bound to localhost. Containers use `mysql:3306`, `kafka:29092`, and `redis:6379`.

```powershell
docker compose stop
docker compose start
docker compose down
docker compose down -v
```

`down` keeps named volumes. `down -v` deletes this project's volumes.

To run two API replicas:

```powershell
docker compose up --build --scale api=2
```

## Demo accounts

These accounts are for local demonstration only.

| Role | Email | Password |
| --- | --- | --- |
| Admin | `admin@gmail.com` | `Admin123@` |
| Operator | `operator@gmail.com` | `Operator123@` |
| Viewer | `viewer@gmail.com` | `Viewer123@` |

Viewer can inspect stations and the message board. Operator can also release stations. Admin can manage users and send system notifications.

## Local configuration

The default MySQL login, demo user passwords, and JWT signing key exist so the project starts with one command. They are **local demonstration values**. Replace them before any shared or deployed environment.

Copy [`.env.example`](.env.example) to `.env` to override Compose values:

```powershell
copy .env.example .env
```

| Variable | Used by | Purpose |
| --- | --- | --- |
| `MYSQL_ROOT_PASSWORD` | MySQL container | Root password |
| `MYSQL_PASSWORD` | MySQL container and API | Application database password |
| `JWT_KEY` | API container | JWT signing key, at least 32 characters |

ASP.NET Core also reads process environment variables:

- `ConnectionStrings__Dashop`
- `Jwt__Key`

For `dotnet run`, set those variables if you do not want the defaults in `backend/appsettings.json`. `appsettings.*.local.json` is gitignored.

## Run without the full Compose stack

Start MySQL, and start Kafka and Redis if you want notifications:

```powershell
docker compose up -d mysql kafka redis
```

Then run the API and Angular app in separate terminals:

```powershell
cd backend
dotnet run
```

```powershell
cd frontend
npm ci
npm start
```

- API: `http://localhost:5014`
- App: `http://localhost:4200`
- Local MySQL: `127.0.0.1:3307`

Do not run `npm start` on port 4200 while Compose is already publishing that port.

## Tests

Backend persistence tests need Docker. They start a disposable MySQL instance and do not use the Compose database.

```powershell
dotnet test backend/Dashop.Api.Tests/Dashop.Api.Tests.csproj
```

```powershell
cd frontend
npm ci
npm test
```

Redis-backed tests skip when Redis is not listening on `127.0.0.1:6379`. Set `DASHOP_REDIS_BACKPLANE_TEST=1` to fail instead of skipping.

## Production builds

```powershell
cd frontend
npm ci
npm run build
```

```powershell
cd backend
dotnet build -c Release
```

## Project structure

```text
frontend/     Angular application
backend/      ASP.NET Core API and tests
docs/         Architecture notes and screenshot folder
docker-compose.yml
```
