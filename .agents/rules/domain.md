# LocalRoast Domain Overview & Invariants

## 1. Source of Truth & Deployment Ports

- **Product Requirements:** [`docs/prd.md`](../../docs/prd.md) is the authoritative specification for LocalRoast entities, user workflows, and milestone phases.
- **Container / TrueNAS Port:** `62781:8080` (`docker-compose` production mapping).
- **Persistent Media Path:** `/data/uploads` in production containers (`/mnt/tank/localroast/uploads` on TrueNAS Scale), storing downloaded cover photos, WebP thumbnails, cook log photos, and uploaded ingestion PDFs/images outside SQL Server.

- **`User` (`IAuditable`):**
  - Stores local credentials (`Email`, `NormalizedEmail`, `Username`, `NormalizedUsername`, `PasswordHash`), `IsAdmin` privilege flag (granted automatically to the first registered user), and optional external OIDC identity (`ExternalProvider`, `ExternalSubjectId`).
  - Persists user-level UI preferences in `ThemeSettings` (JSON up to 4000 chars) via `AccountController` (`/api/account/theme`).
- **`UserInvite` (`IAuditable`):**
  - Stores single-use, expiring, SHA-256 hashed invitation tokens (`inv_...` prefix, `TokenPrefix`, `TokenHash`, optional `Email`/`NormalizedEmail`, `ExpiresAt`, `RedeemedAt`, `RedeemedByUserId`, `RevokedAt`) created by Admin users via `/api/account/invites`.
  - Controls account onboarding when `Authentication:Registration:Mode` is `FirstUserOnly` (Production default) or `InviteOnly`.
- **`PersonalAccessToken` (`IAuditable`):**
  - Stores SHA-256 hashed API/MCP tokens (`lr_pat_...` prefix, `TokenPrefix`, `TokenHash`, `ExpiresAt`, `RevokedAt`, `LastUsedAt`) scoped to `UserId`.
  - Authenticated by `PersonalAccessTokenAuthenticationHandler` for `/api/mcp` Streamable HTTP MCP endpoints and `/api/bulk-import`.

---

## 2. Built-In Shared Slices

- **Authentication & OIDC (`Auth`):**
  - Local email/password registration & login (`PBKDF2-SHA256` password hashing) plus optional external OAuth2/OIDC sign-in (`DualBearerAuthenticationHandler`).
  - Unique normalized email (`NormalizedEmail`) and normalized username (`NormalizedUsername`) per `User`.
- **Account & Theme Preferences (`Account`):**
  - Authenticated users can update their username, email, and password, and persist `ThemeSettings` JSON preferences across sessions.

---

## 3. Core LocalRoast Domain Invariants (`docs/prd.md`)

- **Single Global Household Tenancy:**
  - All authenticated users on the instance automatically share one global household cookbook, `FoodItem` catalog, ingestion review inbox, meal plan calendar, and set of shopping lists—there is no multi-tenant workspace or household-ID partitioning.
  - Individual user attribution is tracked via `IAuditable` (`CreatedBy`, `ModifiedBy`) and explicit actor fields (e.g., `CookLog.CookedByUserId`, `PersonalAccessToken.UserId`).
- **Canonical `FoodItem` & Culinary Math:**
  - Structured `RecipeIngredient` rows link to a canonical `FoodItem` (`DefaultStoreAisleId`, `IsPantryStaple`, synonyms/aliases) while preserving `OriginalRawText` and recipe-specific `DisplayName` / `PreparationNote`.
  - Butcher trims (`boneless`, `skinless`, `bone-in`, `skin-on`), OCR trim typos (`skiness`, `bonless`), and fat/lean percentages (`85% lean`, `80/20`) map to the base canonical grocery cut (`chicken breast`, `chicken thigh`, `ground beef`) with the trim/ratio preserved in `RecipeIngredient.PreparationNote`, while true anatomical cuts, cultivars, egg/citrus parts, and preservation forms remain distinct `FoodItem`s.
  - Newly ingested `FoodItem`s default to `IsPantryStaple = false` so pantry staples are curated manually (existing matched catalog items preserve their current `IsPantryStaple` setting).
  - Sub-recipe component links (`LinkedRecipeId`) must enforce a strict Directed Acyclic Graph (DAG)—rejecting self-links or circular recipe chains with `DomainValidationException` / `ConflictException`.
  - Nutritional tracking is deferred out of scope, so do not introduce macro/calorie UI unless `docs/prd.md` is updated.
- **Resilient Ingestion Queue & LLM Isolation:**
  - Submitting a URL, text, image, or PDF must enqueue a persistent `IngestionJob` in SQL Server immediately without blocking HTTP requests on LLM inference.
  - When the configured `Ollama` or OpenAI-compatible (`/v1`) host is unreachable or offline, the core web UI must remain 100% functional, 1-click AI helpers must gracefully disable/hide, and pending `IngestionJob`s must transition to `WaitingForLlmHost` without losing uploaded source files.
  - Completed (`Published` -> `/recipes/{id}`), `ReadyForReview` (`/ingest`), and terminal `Failed` (`/ingest`) ingestion jobs dispatch non-fatal household PWA Web Push notifications via `IPushNotificationService`, and `KitchenTimerService` exposes explicit browser notification permission opt-in in Cook Mode and Kitchen Reference timers.
- **Meal Plan & Shopping List Math:**
  - `MealPlanEntry` rows marked `IsLeftovers = true` (or freeform text notes without a recipe) **must never** contribute ingredient quantities when generating shopping lists.
  - Shopping lists render as clean **flat checklists** (no custom Store Layouts or shopping-list aisle grouping; `StoreAisle` remains strictly on `FoodItem` for Food Catalog organization).
  - Ingredients linked to a `FoodItem` with `IsPantryStaple = true` must be separated from active shopping list items into the Pantry Staples verification bucket during shopping list generation.
  - Every instance maintains a permanent, non-deletable Default `ShoppingList` (`IsDefault = true`, initially `"Shopping List"`), sorted first and pre-selected across shopping workflows; lists support clearing all items (`ClearAllItemsAsync`) without deleting the list entity.
- **Strict Public & MCP Access Boundaries:**
  - Public recipe share links (`/share/<token>`) are strictly read-only and scoped **solely** to the single shared `Recipe` while active/unrevoked—never exposing other recipes, user emails, meal plans, or shopping lists.
  - Embedded MCP requests (`/api/mcp`) authenticate via SHA-256-hashed `PersonalAccessToken`s (`lr_pat_...`) and execute domain services under the owning user's identity.

---

## 4. Live Local Environment & Ollama Hardware Constraints

1. **Running App & Pre-Populated Database (`http://localhost:4739` & `localhost,14793`):**
   - The local app is running at `http://localhost:4739` (proxying `/api` to `http://localhost:5150`) backed by the Docker SQL Server container `local-roast-sqlserver` (`localhost,14793`, database `LocalRoast`).
   - This database **already contains the 1,562 imported ATK cookbook recipes** exhibiting the ~50/50 split (`761` `Published`, `801` `ReadyForReview`, including _Ultracreamy Hummus_, _Antipasto Pasta Salad_, _Pasta alla Trapanese_, and _Blueberry Pie_ at `/recipes/d70c27f6-dfd2-4452-84c2-277823121962`).
   - Agents can inspect/query `LocalRoast` on `localhost,14793` or browse `http://localhost:4739` to verify real-world recipes and diagnostics. **Never drop, truncate, or wipe the `LocalRoast` development database.**
2. **Remote Ollama Host (`http://ThinkStationP3:11434`) — Strictly One Request at a Time:**
   - The live Ollama server runs on the home server at `http://ThinkStationP3:11434` (typically using `gemma4:e4b`).
   - **CRITICAL HARDWARE CONSTRAINT:** Because of hardware limits on `ThinkStationP3`, **only send ONE LLM request at a time (concurrency = 1)**.
   - Never run parallel LLM tests or concurrent evaluator processes against `http://ThinkStationP3:11434`. Before sending a live test/evaluator request to `ThinkStationP3`, ensure the local app's background ingestion queue is paused (`EnableIngestion = false`) so the app worker and your test do not send overlapping requests.
