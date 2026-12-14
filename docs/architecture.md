# Architecture

## Layers

| Project | Responsibility |
| --- | --- |
| `Agzakhana.Core` | Entities only (`Drug`, `DrugBrand`, `Category`, `ActiveIngredient`, `Pharmacy`, `PharmacyDrugStock`, `Symptom`, ...). No package dependencies. |
| `Agzakhana.Application` | Use-case logic and contracts. `Services/` (`DrugService`, `AvailabilityService`, `OrderOptimizerService`, `PharmacySubsetSolver`, ...), `Clinical/` (pure rules: `SymptomRedFlagAnalyzer`, `DrugInteractionAnalyzer`, `PrescriptionCandidateRanker`), `Validation/`, `Helpers/`, `Interfaces/`, `DTOs/<Domain>/`, `Options/`, `Exceptions/`. |
| `Agzakhana.Infrastructure` | Adapters: EF Core + repositories (`Persistence/`), Meilisearch (`Search/`), pharmacy scrapers (`Scraping/`), Overpass locator (`Location/`), image proxy/hydration (`Images/`), `BoundedMemoryCache` (`Caching/`), Gemini handlers (`AI/`). |
| `Agzakhana.Api` | Thin controllers, `UpstreamExceptionHandler` (maps `UpstreamServiceException` to a sanitized 502), `AdminJobGate`, `Program.cs` (migrate + seed on startup). |

### Why a service-based design instead of CQRS / MediatR

The API exposes 20 endpoints: 11 `GET`, 4 user-facing `POST` that are really read/compute calls (optimize, scan, interactions, triage), and 5 admin batch jobs. There are no `PUT`/`PATCH`/`DELETE` endpoints, no domain events, and no transactional aggregates. Cross-cutting concerns are already covered by ASP.NET middleware (`UpstreamExceptionHandler`) and purpose-built primitives (`AdminJobGate`, `AvailabilityRequestCoalescer`, `IBoundedMemoryCache`). Command/query handlers would add roughly 45-55 boilerplate files and a mediator hop for no gain, so controllers call services directly.

## Backend dependency flow

```mermaid
flowchart LR
    Api["Agzakhana.Api"] --> App["Agzakhana.Application"]
    Api --> Infra["Agzakhana.Infrastructure"]
    Infra --> App
    App --> Core["Agzakhana.Core"]
    Infra --> Core
    Tests["Agzakhana.Tests"] -.-> App
    Tests -.-> Infra

    subgraph AppInternals["Application internals"]
        Svc["Services/"] --> Clin["Clinical/"]
        Svc --> Help["Helpers/"]
        Svc --> Val["Validation/"]
        Svc --> Ifc["Interfaces/"]
    end

    subgraph InfraAdapters["Infrastructure adapters"]
        DB[("SQL Server via EF Core")]
        MS[("Meilisearch")]
        SC["Scrapers (Seif, Chefaa, Al-Fouad, Tay, Al Masry, Delmar, Vezeeta)"]
        OSM["Overpass / OSM"]
        GEM["Gemini AI handlers"]
    end

    Ifc -. "implemented by" .-> InfraAdapters
```

`Application` depends only on `Core`; it declares interfaces (`IDrugRepository`, `IPharmacyScraper`, `IDrugSearchEngine`, `IPharmacyBranchLocator`, `IBoundedMemoryCache`, `IPrescriptionScanner`, `IDrugInteractionChecker`, `ISymptomTriageService`, ...) that `Infrastructure` implements and `Api` wires in `DependencyInjection.cs`.

## Availability & order optimizer flow

```mermaid
flowchart TB
    Req["GET /api/drugs/{id}/availability"] --> Coal["AvailabilityRequestCoalescer (one in-flight run per drug)"]
    Coal --> Part["Partition pharmacies by SQL stock TTL (6 hours)"]
    Part -->|"fresh"| Cached["Use cached PharmacyDrugStock rows"]
    Part -->|"stale or forceRefresh"| Cool{"Scraper cooldown active? (IBoundedMemoryCache)"}
    Cool -->|"yes"| Skip["Return last known stock as failure"]
    Cool -->|"no"| Par["Parallel IPharmacyScraper calls (8 s timeout each)"]
    Par -->|"timeout / HTTP 403 / HTTP 429"| SetCool["Set 3-minute cooldown"]
    Par --> Upsert["Upsert stocks; sync lowest live price and image to SQL + Meilisearch"]
    Cached --> Merge["Sort and merge results"]
    Skip --> Merge
    Upsert --> Merge
    Merge --> Prox["Attach branch distances (Overpass + Haversine) when lat/lng supplied"]

    Opt["POST /api/orders/optimize"] --> Look["Resolve each drug via AvailabilityService (max 4 concurrent, optional in-stock alternatives)"]
    Look --> Solver["PharmacySubsetSolver: 2^N subsets, max 15 pharmacies"]
    Solver --> Best["Cheapest plan; ties by pharmacy count, online-only count, then distance"]
```

Limits: at most 20 distinct drugs per optimize request, up to 5 alternatives checked per out-of-stock drug.

## Data model (ERD)

```mermaid
erDiagram
    Category |o--o{ Drug : "classifies (SetNull)"
    Category |o--o{ DrugBrand : "groups (SetNull)"
    DrugBrand |o--o{ Drug : "has variants (SetNull)"
    Drug ||--o{ DrugIngredient : "contains (Cascade)"
    ActiveIngredient ||--o{ DrugIngredient : "used in (Restrict)"
    ActiveIngredient ||--o{ ActiveIngredientSideEffect : "causes (Cascade)"
    Symptom ||--o{ ActiveIngredientSideEffect : "side effect of (Restrict)"
    Drug ||--o{ PharmacyDrugStock : "stocked as (Cascade)"
    Pharmacy ||--o{ PharmacyDrugStock : "stocks (Cascade)"

    Category {
        int Id PK
        string Slug UK
        string NameEn
        string NameAr
        string Icon
        int DisplayOrder
    }
    DrugBrand {
        int Id PK
        string Name
        string NameAr
        string Slug UK
        int CategoryId FK
    }
    Drug {
        int Id PK
        string CommercialNameEn
        string CommercialNameAr
        string ScientificNameRaw
        string Manufacturer
        string DrugClass
        string Route
        string Concentration
        string DosageLabel
        string NormalizedIngredientsKey
        bool HasActiveIngredients
        decimal ReferencePriceEgp
        string ImageUrl
        int CategoryId FK
        int BrandId FK
    }
    ActiveIngredient {
        int Id PK
        string Name UK
        datetime SideEffectsMappedAtUtc
    }
    DrugIngredient {
        int DrugId PK,FK
        int ActiveIngredientId PK,FK
    }
    Symptom {
        int Id PK
        string Code UK
        string NameEn
        string NameAr
        string BodySystem
        bool IsCriticalRedFlag
    }
    ActiveIngredientSideEffect {
        int ActiveIngredientId PK,FK
        int SymptomId PK,FK
        enum Severity
    }
    Pharmacy {
        int Id PK
        string Name
        string ScraperKey UK
        string BaseUrl
        bool IsOnlineOnly
        bool IsActive
    }
    PharmacyDrugStock {
        int Id PK
        int DrugId FK
        int PharmacyId FK
        bool IsAvailable
        decimal LivePriceEgp
        string ProductUrl
        datetime LastCheckedAt
    }
```

`DrugIngredient` and `ActiveIngredientSideEffect` are join tables (composite keys); `PharmacyDrugStock` has a unique index on `(DrugId, PharmacyId)`. `Symptom` also carries `SynonymsEn` / `SynonymsAr` (omitted above).

## Caching & performance

| Mechanism | Where it is used |
| --- | --- |
| `IBoundedMemoryCache` (`BoundedMemoryCache`, `SizeLimit = 4096`, 25% compaction) | Gemini results (triage 15 min, interactions 12 h), scraper cooldowns (3 min), image URL lookups (30 min), sample prescriptions (30 min). |
| `IMemoryCache` (unbounded, small fixed key sets) | Category list (20 min, invalidated by `ICategoryRepository.InvalidateCache()` after classification) and Overpass distance lookups (30 min success / 2 min failure). |
| SQL `PharmacyDrugStocks` | 6-hour live stock TTL; unique index on `(DrugId, PharmacyId)` with included `IsAvailable`. |
| SQL covering index | `Drugs(NormalizedIngredientsKey, Route, Concentration)` including `BrandId`, `ReferencePriceEgp`, `HasActiveIngredients` for alternatives queries. |
| Meilisearch | `MeilisearchIndexBase` shares two `SocketsHttpHandler` pools (via `MeilisearchClientPair`) across the drug and symptom indexes; `DrugService` falls back to SQL when Meilisearch is disabled or unhealthy. |
| Image proxy | `DrugImageProxyService` streams through an 8 KB pooled buffer and aborts above a 5 MB cap; responses are sent with `Cache-Control: public, max-age=86400`. |
