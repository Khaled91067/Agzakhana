# Agzakhana (أجزخانة)

Bilingual (**English / Arabic RTL**) Egyptian medication search, live pharmacy price comparison, smart generic alternatives, and AI-assisted prescription optimization platform.

Agzakhana indexes **25,000+ Egyptian medications**, checks live stock and prices across **6 active Egyptian pharmacy chains** in real time, finds exact-ingredient therapeutic alternatives, flags duplicate active ingredients and clinical drug-drug interactions via Gemini AI, and solves for the lowest combined multi-pharmacy order total (drug prices + delivery fees).

---

## Key Features

- **Bilingual Brand-Grouped Search (EN / AR RTL):** Instant Meilisearch-powered search with automatic SQL Server fallback, grouping multi-dosage variants under a single brand card with interactive dosage chips.
- **Live Availability Across 6 Active Egyptian Pharmacies:** Concurrent live scraping across **Seif**, **Chefaa**, **Al-Fouad**, **Tay**, **Al Masry**, and **Delmar & Attalla**, backed by a 6-hour SQL Server stock cache and a config-driven `Scraping:DisabledScrapers` kill-switch (`vezeeta` disabled by default while keeping its scraper and tests intact).
- **Smart Generic Alternatives:** Exact active-ingredient, concentration, and route matching (with ingredient + route fallback), savings indicators, and cheaper-only / exact-concentration filters.
- **Multi-Pharmacy Order Optimizer:** Exact subset optimization over active pharmacies minimizing `drugs subtotal + delivery fees`, with automatic in-stock generic substitution, `SemaphoreSlim(4)` bounded parallel lookups, in-flight scrape coalescing, and 3-minute per-pharmacy failure cooldowns.
- **AI Prescription Scanner & Interaction Checker:** Upload or capture a prescription photo via camera to match medications with Gemini vision, and run bilingual drug-drug interaction + deterministic duplicate active-ingredient checks before checkout.
- **Polished Dual-Theme UX:** Zoneless Angular 22 SPA with lazy-loaded routes, browser back/forward history, full Arabic RTL layout, a 3-tier clinical Light Mode surface system, and Dark Mode with native `color-scheme` scrollbars.

---

## Tech Stack & Monorepo Structure

| Layer | Stack |
| --- | --- |
| **Backend** | .NET 10, ASP.NET Core Web API, Clean Architecture (`Core` → `Application` → `Infrastructure` → `Api`), EF Core 10, SQL Server, Meilisearch, Scalar OpenAPI (`/scalar/v1`), `IMemoryCache`, HtmlAgilityPack, xUnit (54 unit tests) |
| **Frontend** | Angular 22 (zoneless, standalone components, Signals, lazy `loadComponent` routes), Tailwind CSS v4, RxJS (`debounceTime` + `distinctUntilChanged` + `switchMap`), custom EN/AR i18n |
| **AI & Search** | Google Gemini API (vision scanning, interaction analysis, category classification with multi-model fallback), Meilisearch v1.12 via Docker Compose |

```text
Agzakhana/
├── docker-compose.yml                  # Local Meilisearch v1.12 container
├── backend/
│   ├── Agzakhana.slnx
│   ├── egyptian-drugs.json             # 25,000+ Egyptian drug seed catalog
│   ├── Agzakhana.Core/                 # Domain entities (zero external dependencies)
│   ├── Agzakhana.Application/          # DTOs, interfaces, options, AvailabilityService, OrderOptimizerService
│   ├── Agzakhana.Infrastructure/       # EF Core, migrations, seeder, 7 scrapers, image proxy/hydration, Meilisearch, Gemini AI
│   ├── Agzakhana.Api/                  # REST controllers, Scalar OpenAPI, exception handler, Program.cs
│   └── Agzakhana.Tests/                # xUnit suite (54 tests)
└── frontend/
    ├── angular.json                    # Angular 22 application builder + bundle budgets
    ├── proxy.conf.json                 # Dev proxy (/api -> http://localhost:5247)
    └── src/app/
        ├── core/                       # Models, API services, signal cart store, EN/AR translations, theme/nav/toast
        ├── pages/                      # Lazy-loaded Home, Drug, Category, and Optimizer pages
        └── components/                 # Navbar, Search Hero, Details, Alternatives, Drawer, Scanner, Optimizer View
```

---

## High-Level Architecture

```mermaid
flowchart LR
    UI["Angular 22 SPA (Zoneless, Signals, EN/AR RTL)"] --> API["ASP.NET Core 10 Web API (/api/*)"]

    subgraph Backend["Agzakhana Backend (.NET 10)"]
        API --> Cache["IMemoryCache (Categories, Samples, Interactions, Cooldowns)"]
        API --> Search["Meilisearch Engine (SQL Fallback)"]
        API --> DB["EF Core 10 + SQL Server (Catalog + 6h Stock Cache)"]
        API --> Coalescer["AvailabilityRequestCoalescer + SemaphoreSlim(4)"]
        API --> AI["Gemini AI Handlers (Vision, Interactions, Classifier)"]
    end

    Coalescer --> Scrapers["6 Active Pharmacy Scrapers (Kill-Switchable via Config)"]
    Scrapers --> Pharmacies["Seif · Chefaa · Al-Fouad · Tay · Al Masry · Delmar & Attalla"]
    AI --> Gemini["Google Gemini API"]
    Search --> Meili["Meilisearch v1.12 (Docker)"]
```

---

## Database Schema (ERD)

```mermaid
erDiagram
    Categories {
        int Id PK
        string Slug UK
        string NameEn
        string NameAr
        string Icon
        int DisplayOrder
    }

    DrugBrands {
        int Id PK
        string Name
        string NameAr
        string Slug UK
        int CategoryId FK
    }

    Drugs {
        int Id PK
        string CommercialNameEn
        string CommercialNameAr
        string ScientificNameRaw
        string Manufacturer
        string DrugClass
        string Route
        decimal ReferencePriceEgp
        string Concentration
        string NormalizedIngredientsKey
        bool HasActiveIngredients
        string ImageUrl
        string DosageLabel
        int CategoryId FK
        int BrandId FK
    }

    ActiveIngredients {
        int Id PK
        string Name UK
    }

    DrugIngredients {
        int DrugId PK,FK
        int ActiveIngredientId PK,FK
    }

    Pharmacies {
        int Id PK
        string Name
        string ScraperKey UK
        string BaseUrl
        decimal DeliveryFeeEgp
        bool IsActive
    }

    PharmacyDrugStocks {
        int Id PK
        int DrugId FK,UK
        int PharmacyId FK,UK
        bool IsAvailable
        decimal LivePriceEgp
        string ProductUrl
        datetime LastCheckedAt
    }

    Categories |o--o{ DrugBrands : "groups"
    Categories |o--o{ Drugs : "classifies"
    DrugBrands |o--o{ Drugs : "has variants"
    Drugs ||--o{ DrugIngredients : "contains"
    ActiveIngredients ||--o{ DrugIngredients : "used in"
    Drugs ||--o{ PharmacyDrugStocks : "tracked at"
    Pharmacies ||--o{ PharmacyDrugStocks : "stocks"
```

> **Indexing highlights:** Composite unique index on `PharmacyDrugStocks(DrugId, PharmacyId)`, composite lookup index on `Drugs(NormalizedIngredientsKey, Concentration, Route)` for fast generic alternative queries, and `DrugBrands(CategoryId, Name)` for category pagination.

---

## Key Engineering Decisions

- **Clean Architecture Boundaries:** `Agzakhana.Core` has zero package dependencies; `Agzakhana.Application` owns domain orchestration, DTOs, options, and concurrency primitives; `Agzakhana.Infrastructure` isolates EF Core, scrapers, Meilisearch, and Gemini HTTP clients.
- **In-Flight Scrape Coalescing (`AvailabilityRequestCoalescer`):** Deduplicates concurrent live availability requests for the same `drugId` inside an isolated DI scope, preventing duplicate upstream scraping and unique-index insert collisions on `PharmacyDrugStocks`.
- **Bounded Concurrency & Tail-Latency Protection:** `OrderOptimizerService` parallelizes per-drug lookups with `SemaphoreSlim(4)` + isolated scopes, while `AvailabilityService` enforces an 8-second per-scraper timeout and a 3-minute `IMemoryCache` cooldown after timeouts, HTTP `403`, or HTTP `429` blocks.
- **Config-Driven Scraper Kill-Switch (`Scraping:DisabledScrapers`):** Disabling a scraper key (e.g., `"vezeeta"`) in `appsettings.json` excludes it from live scraping, cached stock results, and image hydration without deleting code or tests.
- **Pragmatic Single-Instance Caching:** Combines SQL Server's 6-hour `PharmacyDrugStocks` TTL with `IMemoryCache` for semi-static endpoints (`GET /api/categories` with admin invalidation, `GET /api/orders/sample-prescriptions`, and Gemini interaction results) — avoiding premature distributed cache infrastructure.
- **Zoneless Angular 22 + First-Class RTL:** Signal-driven state (`PrescriptionCartStore`), parallel drug details/alternatives/availability fetching, `untracked()` route effects to prevent duplicate category fetches, and logical CSS properties (`ps-*`, `pe-*`, `text-start`, `<bdi dir="auto">`) for seamless English/Arabic switching.

---

## Local Setup & Commands

### Prerequisites
- [.NET 10 SDK](https://dotnet.microsoft.com/)
- SQL Server LocalDB (or SQL Server instance configured via `ConnectionStrings:DefaultConnection`)
- [Node.js 22+ & npm](https://nodejs.org/)
- [Docker Desktop](https://www.docker.com/) *(optional — required only for Meilisearch; the API automatically falls back to SQL Server search if Meilisearch is unavailable)*

### 1. Start Meilisearch (Optional)
```bash
docker compose up -d
```
Meilisearch runs on `http://localhost:7700` with dev master key `agzakhana_dev_master_key_123`.

### 2. Configure Secrets (Optional — Required for Gemini AI Features)
Set your Gemini API key via .NET User Secrets so it is never committed to source control:
```bash
dotnet user-secrets set "Gemini:ApiKey" "YOUR_GEMINI_API_KEY" --project backend/Agzakhana.Api
```
To re-enable or disable any pharmacy scraper, update `Scraping:DisabledScrapers` in `backend/Agzakhana.Api/appsettings.json`:
```json
"Scraping": {
  "DisabledScrapers": [ "vezeeta" ]
}
```

### 3. Run the Backend API
```bash
dotnet run --project backend/Agzakhana.Api
```
On startup, the API automatically applies pending EF Core migrations and seeds the drug catalog from `backend/egyptian-drugs.json`.
- **API Base URL:** `http://localhost:5247` (HTTPS: `https://localhost:7174`)
- **Interactive Scalar OpenAPI Docs:** `http://localhost:5247/scalar/v1`

### 4. Run the Frontend SPA
```bash
cd frontend
npm install
npm start
```
- **App URL:** `http://localhost:4200` (proxies `/api/*` to `http://localhost:5247` via `proxy.conf.json`)

### 5. Build & Test Verification
```bash
# Backend Release build
dotnet build backend/Agzakhana.slnx -c Release

# Backend unit tests (54 tests)
dotnet test backend/Agzakhana.Tests/Agzakhana.Tests.csproj

# Frontend production build
cd frontend && npm run build
```
