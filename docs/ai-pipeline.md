# AI Pipeline

All Gemini traffic goes through `GeminiApiClient` (`Agzakhana.Infrastructure/AI/`). Deterministic rules live in `Agzakhana.Application/Clinical/` so they can short-circuit AI calls and stay unit-testable.

## Symptom triage (`SymptomSpecialtyTriageHandler`)

```mermaid
flowchart TB
    In["POST /api/ai/suggest-specialty"] --> Val["SymptomTriageValidator"]
    Val --> Key["Arabic-normalized, sorted cache key (ai:triage:v4)"]
    Key --> Hit{"Cache hit?"}
    Hit -->|"yes"| Out["Return cached response"]
    Hit -->|"no"| Red["SymptomRedFlagAnalyzer"]
    Red --> Emerg{"IsEmergency?"}
    Emerg -->|"yes"| E1["Deterministic emergency response (0 Gemini calls)"]
    Emerg -->|"no"| Chip{"Chip-only input, one unambiguous specialty?"}
    Chip -->|"yes"| E2["Local single-specialty response (0 Gemini calls)"]
    Chip -->|"no"| Gem["GeminiApiClient with GetOrderedTextModels()"]
    Gem --> Parse["SymptomTriageResponseParser"]
    Parse --> Ok{"Valid JSON?"}
    Ok -->|"yes"| Fin["FinalizeResponse + red-flag override, cache 15 min"]
    Ok -->|"no"| Fb["Safe fallback response, NOT cached"]
    E1 --> Cache["Cache 15 min"]
    E2 --> Cache
```

`SymptomRedFlagAnalyzer` matches single red flags (chest pain, breathing distress, stroke signs, loss of consciousness, severe bleeding, anaphylaxis, self-harm) and compound rules (thunderclap headache, meningeal signs, acute abdomen, pulmonary embolism, stroke cluster). High fever requires temperature context for 39-41, so a patient age or duration such as "I am 39" does not trigger an emergency.

## Prescription OCR and interaction checking

```mermaid
flowchart TB
    subgraph Client["Angular client"]
        Pick["File / drop / camera"] --> Down["canvas-image.utils.ts: downscale to 1600 px, JPEG 0.85"]
    end
    Down --> Up["POST /api/ai/scan-prescription (multipart, max 4 MB)"]
    Up --> Mime["MIME allow-list: jpeg, png, webp"]
    Mime --> Magic["ImageSignatureValidator (magic bytes)"]
    Magic --> Vis["PrescriptionVisionScanner: GetOrderedModels(), thinkingBudget up to 512"]
    Vis --> Low{"Items present and at least half low confidence?"}
    Low -->|"yes and model is not Pro"| Pro["Retry once on FallbackModel (Pro), keep better result"]
    Low -->|"no"| Match
    Pro --> Match["PrescriptionCandidateRanker.FindCatalogMatchesAsync (top 3 per item)"]
    Match --> Resp["Extracted items + catalog matches"]

    Chk["POST /api/ai/check-interactions (2-15 drug IDs)"] --> Load["Load drugs, DrugInteractionAnalyzer.DetectDuplicateIngredients"]
    Load --> Few{"Fewer than 2 distinct ingredient sets?"}
    Few -->|"yes"| Loc["Local response, no Gemini"]
    Few -->|"no"| Can{"Canonical cache hit? (sorted NormalizedIngredientsKey + Route)"}
    Can -->|"yes"| Remap["Remap drug names, merge duplicates"]
    Can -->|"no"| Gem["GeminiApiClient (text models, thinkingBudget 0)"]
    Gem --> Merge["MergeInteractions + ComputeOverallRisk"]
    Merge --> Store["Cache 12 h (skipped on parse fallback)"]
```

## AI services

| Service | Model order | `thinkingBudget` | `maxOutputTokens` | Caching |
| --- | --- | --- | --- | --- |
| Symptom triage (`SymptomSpecialtyTriageHandler`) | `GetOrderedTextModels()`: base (Flash-Lite), then primary (Flash) | 256 | 1024 | 15 min, Arabic-normalized key; local short-circuits cached too |
| Drug interactions (`DrugInteractionCheckerHandler`) | `GetOrderedTextModels()` | 0 | 1024 | 12 h per ID set plus canonical formula key (`ai:interactions:formula:v1`) |
| Prescription OCR (`PrescriptionVisionScanner`) | `GetOrderedModels()`: primary, fallback (Pro), base; Pro retry only when at least half of items are low confidence | `min(configured, 512)` | 1024 | None |
| Category classifier (`GeminiDrugCategoryClassifierService`) | `GetOrderedTextModels()` | 0 | 2048 | Admin batch; local `DrugClass` rules run first, remaining drugs grouped by `(DrugClass, NormalizedIngredientsKey)` |
| Side-effect mapper (`GeminiIngredientSideEffectMapperService`) | `GetOrderedTextModels()` | 0 | 2048 | Admin batch of 60 ingredients; cosmetic-only classes skipped locally |

Default model names come from `Gemini` configuration (`Model`, `PrimaryModel`, `FallbackModel`).

## Reliability rules (`GeminiApiClient`)

- `ExecuteWithModelFallbackAsync` moves to the next model only for retryable failures; HTTP 401/403 and non-model/schema HTTP 400 responses abort immediately.
- `GenerateJsonWithCapabilityFallbackAsync` retries a model without `thinkingConfig` and/or `responseSchema` only when HTTP 400 indicates the model rejected them.
- Fallback payloads produced by JSON parse failures are returned to the caller but never written to the cache.
- Failures surface as `GeminiApiException`/`UpstreamServiceException`, rendered as a sanitized HTTP 502 by `UpstreamExceptionHandler`.
