# Agzakhana (أجزخانة)

Bilingual (**English / Arabic RTL**) Egyptian drug meta-search with live pharmacy availability, a multi-pharmacy order optimizer, and a Gemini-powered prescription / symptom assistant.

---

## Core Features & Engineering Highlights

**Catalog & Search**
- 25,070 Egyptian drugs seeded from `backend/egyptian-drugs.json`; Meilisearch search with automatic SQL Server fallback.
- Brand-grouped results with dosage chips, and exact-ingredient alternatives (`NormalizedIngredientsKey` + route + concentration) served by a SQL **covering index** on `Drugs(NormalizedIngredientsKey, Route, Concentration)`.

**Live Pharmacy Availability & Order Optimizer**
- Parallel scrapers (Seif, Chefaa, Al-Fouad, Tay, Al Masry, Delmar & Attalla; Vezeeta registered but disabled via `Scraping:DisabledScrapers`) behind a 6-hour SQL stock TTL, an 8-second per-scraper timeout, a 3-minute failure cooldown, and in-flight request coalescing.
- Optional proximity ranking: Overpass / OpenStreetMap branch lookup with Haversine distance.
- `PharmacySubsetSolver` evaluates all 2^N pharmacy subsets (max 15 pharmacies) to minimize total drug cost, with tie-breaks on pharmacy count and proximity; in-stock generic substitution when allowed.

**Local-First Gemini AI** (details in [docs/ai-pipeline.md](docs/ai-pipeline.md))
- Symptom triage: deterministic emergency red-flag and unambiguous single-specialty chip short-circuits skip Gemini entirely; Arabic-normalized cache keys.
- Drug interactions: deterministic duplicate-ingredient detection, local short-circuit for fewer than 2 distinct formulas, canonical `(NormalizedIngredientsKey, Route)` cache.
- Prescription OCR: client-side canvas downscale (1600 px), 4 MB cap, JPEG/PNG/WebP magic-byte validation, selective Pro retry only for low-confidence scans.
- Bounded `thinkingConfig` / `maxOutputTokens` per workload; fallback responses are never cached.

**Performance & Reliability**
- `IBoundedMemoryCache` (`SizeLimit = 4096`) for AI results, scraper cooldowns, image URLs, and sample prescriptions.
- Bounded-buffer streaming image proxy (`/api/drugs/{id}/image`) with a 5 MB cap.
- `AdminJobGate` prevents concurrent admin batch jobs (HTTP 409); `UpstreamServiceException` maps upstream failures to a sanitized HTTP 502.

---

## System Architecture

```mermaid
flowchart TB
    subgraph FE["Angular 22 SPA"]
        Pages["pages/ (home, drug, category, optimizer, triage-page)"]
        Comps["components/ + components/ui/"]
        Core["core/ (services, stores, utils, i18n)"]
        Pages --> Comps --> Core
    end

    subgraph API["ASP.NET Core .NET 10 (Agzakhana.Api)"]
        Ctrl["Controllers + UpstreamExceptionHandler"]
    end

    subgraph APP["Agzakhana.Application"]
        Svc["Services/"]
        Clin["Clinical/"]
        Val["Validation/"]
        Help["Helpers/"]
    end

    subgraph INF["Agzakhana.Infrastructure"]
        SQL[("SQL Server")]
        Meili[("Meilisearch")]
        Scr["Pharmacy scrapers"]
        OSM["Overpass / OpenStreetMap"]
        Gem["Gemini AI (GeminiApiClient)"]
    end

    Core -->|"HTTP /api/*"| Ctrl
    Ctrl --> Svc
    Ctrl --> Val
    Svc --> Clin
    Svc --> Help
    Svc --> SQL
    Svc --> Meili
    Svc --> Scr
    Svc --> OSM
    Svc --> Gem
```

---

## Repository Structure

```text
Agzakhana/
├── docker-compose.yml                  # Meilisearch v1.12
├── docs/                               # architecture, ai-pipeline, api-reference
├── backend/
│   ├── Agzakhana.slnx
│   ├── egyptian-drugs.json             # seed catalog (25,070 drugs)
│   ├── Agzakhana.Core/                 # Entities only (no package dependencies)
│   ├── Agzakhana.Application/          # Services/, Clinical/, Validation/, Helpers/, Interfaces/, DTOs/<Domain>/, Options/, Exceptions/
│   ├── Agzakhana.Infrastructure/       # AI/, Persistence/ (EF Core, repositories, seeding), Scraping/, Search/, Images/, Location/, Caching/
│   ├── Agzakhana.Api/                  # Controllers/, Concurrency/ (AdminJobGate), ExceptionHandlers/, Program.cs
│   └── Agzakhana.Tests/                # xUnit (145 tests)
└── frontend/
    ├── angular.json                    # initial bundle budget: warn 600 kB / error 1 MB
    ├── proxy.conf.json                 # /api -> http://localhost:5247
    └── src/app/
        ├── pages/                      # home-page, drug-page, category-page, optimizer-page, triage-page/
        ├── components/                 # feature components (search-hero, drug-details-card, ...)
        │   └── ui/                     # dosage-chips, drug-thumbnail, pagination, toast, navbar
        └── core/                       # models/, services/, stores/, utils/, i18n/
```

---

## Tech Stack

| Layer | Technology |
| --- | --- |
| Backend | .NET 10, ASP.NET Core Web API, EF Core 10 (SQL Server), Scalar OpenAPI (`/scalar/v1`, Development only), HtmlAgilityPack, xUnit |
| Frontend | Angular 22 (standalone components, Signals), Tailwind CSS v4, RxJS, custom EN/AR i18n |
| Search | Meilisearch v1.12 (Docker) with SQL fallback |
| AI | Google Gemini API (text, vision) |
| Geo | Overpass API (OpenStreetMap) |

---

## Getting Started

**Prerequisites:** .NET 10 SDK, Node.js 22+, SQL Server LocalDB (or any SQL Server), Docker (optional, for Meilisearch).

```bash
# 1. Meilisearch (optional; the API falls back to SQL search if unavailable)
docker compose up -d        # http://localhost:7700, master key: agzakhana_dev_master_key_123

# 2. Configuration (user-secrets keeps keys out of git)
dotnet user-secrets set "Gemini:ApiKey" "<YOUR_GEMINI_API_KEY>" --project backend/Agzakhana.Api
dotnet user-secrets set "Meilisearch:MasterKey" "agzakhana_dev_master_key_123" --project backend/Agzakhana.Api
# Optional override (default: (localdb)\mssqllocaldb, database AgzakhanaDb):
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "<SQL_SERVER_CONNECTION_STRING>" --project backend/Agzakhana.Api

# 3. API (applies EF migrations and seeds drugs + symptoms on startup)
dotnet run --project backend/Agzakhana.Api        # http://localhost:5247, docs at /scalar/v1

# 4. Frontend
cd frontend
npm install
npm start                                         # http://localhost:4200

# 5. Verify
dotnet test backend/Agzakhana.slnx                # 145 tests
cd frontend && npm run build                      # initial bundle ~595 kB
```

Equivalent environment variables use double underscores, e.g. `Gemini__ApiKey`, `Meilisearch__MasterKey`, `ConnectionStrings__DefaultConnection`. Without a Gemini key, AI endpoints return a sanitized HTTP 502, while deterministic paths (emergency red flags, duplicate-ingredient warnings) still work. After the first run, populate search and AI-derived data through the admin endpoints (`POST /api/admin/search/reindex`, `/categories/classify`, `/ingredients/map-side-effects`; see the API reference).

---

## Documentation

- [Architecture](docs/architecture.md): layers, dependency flow, ERD, availability & optimizer pipeline, caching.
- [AI Pipeline](docs/ai-pipeline.md): triage, prescription OCR, interaction checking, model tiers.
- [API Reference](docs/api-reference.md): all HTTP endpoints, including admin maintenance routes.
