# API Reference

Base URL (development): `http://localhost:5247`. Interactive OpenAPI UI: `/scalar/v1` (Development only). Errors use ASP.NET `ProblemDetails`; upstream AI failures return a sanitized `502`.

## Drugs (`/api/drugs`)

| Method | Route | Purpose | Key parameters |
| --- | --- | --- | --- |
| GET | `/api/drugs/search` | Brand-grouped search (Meilisearch, SQL fallback) | `q`, `page` (1), `pageSize` (10) |
| GET | `/api/drugs/{id}` | Drug details with ingredients and side effects | `id` ≥ 1 |
| GET | `/api/drugs/{id}/image` | Proxied drug image (CORS-safe, size-capped) | `id` ≥ 1 |
| GET | `/api/drugs/{id}/alternatives` | Grouped same-ingredient alternatives | `page` (1), `pageSize` (12), `cheaperOnly`, `exactConcentration` |
| GET | `/api/drugs/{id}/availability` | Live pharmacy stock and prices | `forceRefresh`, `lat`, `lng`, `pickupOnly` |

## Categories (`/api/categories`)

| Method | Route | Purpose | Key parameters |
| --- | --- | --- | --- |
| GET | `/api/categories` | All categories with drug counts | none |
| GET | `/api/categories/{slug}/drugs` | Brand cards in a category | `page` (1), `pageSize` (12) |

## Orders (`/api/orders`)

| Method | Route | Purpose | Key parameters |
| --- | --- | --- | --- |
| POST | `/api/orders/optimize` | Cheapest multi-pharmacy plan | Body: `drugIds` (1-20), `allowAlternatives`, `forceRefresh`, `lat`, `lng`, `pickupOnly` |
| GET | `/api/orders/sample-prescriptions` | Demo prescriptions for the landing page | none |

## Symptoms (`/api/symptoms`)

| Method | Route | Purpose | Key parameters |
| --- | --- | --- | --- |
| GET | `/api/symptoms/search` | Bilingual symptom autocomplete | `q`, `limit` (10) |
| GET | `/api/symptoms/quick-picks` | Quick-pick symptom chips | none |

## AI (`/api/ai`)

| Method | Route | Purpose | Key parameters |
| --- | --- | --- | --- |
| POST | `/api/ai/scan-prescription` | OCR a prescription image and match catalog drugs | `multipart/form-data` field `file`; JPEG/PNG/WebP, max 4 MB, magic bytes verified |
| POST | `/api/ai/check-interactions` | Duplicate-ingredient and drug-drug interaction analysis | Body: `drugIds` (2-15 positive IDs) |
| POST | `/api/ai/suggest-specialty` | Adaptive symptom triage | Body: `symptoms`, `age`, `gender`, `onset`, `duration`, `severity`, `associatedSymptoms`, `followUpRound` (0-2), `followUpAnswers`, `forceFinalResult`, `selectedSymptomIds` (≤15), `currentDrugIds` (≤15) |

Status codes: `400` validation, `502` Gemini unavailable or misconfigured.

## Admin maintenance (`/api/admin/...`)

| Method | Route | Purpose | Key parameters |
| --- | --- | --- | --- |
| POST | `/api/admin/search/reindex` | Rebuild drug and symptom Meilisearch indexes | none |
| POST | `/api/admin/search/reindex-symptoms` | Rebuild the symptom index only | none |
| GET | `/api/admin/search/status` | Index health and document counts | none |
| POST | `/api/admin/categories/classify` | Classify unclassified drugs into categories (local rules, then Gemini) | `forceReclassify`, `maxBatches` |
| POST | `/api/admin/ingredients/map-side-effects` | Map active ingredients to side-effect symptoms via Gemini | `forceRemap`, `maxBatches` |
| POST | `/api/admin/brands/backfill` | Backfill `DrugBrand` grouping | none |

Each job is serialized by `AdminJobGate`; starting a job while one with the same key is running returns `409 Conflict` (`reindex` and `reindex-symptoms` share one key).

> [!WARNING]
> Admin endpoints have **no authentication or authorization** in the current code (`Program.cs` only calls `UseAuthorization()` and no policies are defined). Before any non-local deployment, require authentication (for example JWT or an API-key policy with `[Authorize]` on the `Admin*Controller` classes), or block `/api/admin/*` at the reverse proxy. The classify and map-side-effects jobs also consume Gemini quota.
