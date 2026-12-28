# Frontend (Angular 22) Conventions

## 1. Angular v22 Core Rules
- **Component Directory & File Structure (Strict Per-Component Folder Rule):**
  - **Dedicated Component Directory:** Every Angular component **MUST** reside in its own individual directory named after the component in kebab-case (e.g., `features/recipes/recipe-detail/`, `features/recipes/recipe-list/`, `features/food-catalog/food-catalog/`, `shared/components/confirm-dialog/`).
  - **NEVER** place multiple components flat inside a parent feature folder or place a component flat alongside child component directories. (Exceptions: root `src/app/app.component.*` and upstream template `src/app/features/auth/login.component.*` for template sync).
  - **Dedicated External Files:** Inside each component directory, always separate HTML templates, SCSS styles, and tests into dedicated sibling files: `<name>.component.ts`, `<name>.component.html`, `<name>.component.scss`, and `<name>.component.spec.ts`.
  - **NEVER** use inline `template: '...'` or inline `styles: '...'` inside `@Component({...})`.
  - Always specify `templateUrl: './<name>.component.html'` and `styleUrl: './<name>.component.scss'` in `@Component({...})`.
- **Standalone & OnPush:**
  - Do **NOT** set `standalone: true` in `@Component` or `@Directive` decorators (default in Angular v20+).
  - `ChangeDetectionStrategy.OnPush` is default in Angular v22+ (do not rely on Zone/mutable change detection).
- **Services (`@Service()`):**
  - Use the Angular v22 `@Service()` decorator from `@angular/core` for singleton services instead of `@Injectable({ providedIn: 'root' })`.
- **Dependency Injection:**
  - Always use `inject()` field initialization (`private readonly http = inject(HttpClient);`) instead of constructor injection.
- **Reactivity & Signals:**
  - Use `signal()`, `computed()`, and `linkedSignal()` for component and service state.
  - Use `input()`, `output()`, and `model()` instead of `@Input()` / `@Output()` decorators.
  - Never use `.mutate()` on signals; use `.set()` or `.update()`.
- **Templates & Forms:**
  - Always use native control flow (`@if`, `@for`, `@switch`) instead of `*ngIf`, `*ngFor`, `*ngSwitch`.
  - Do **NOT** import `CommonModule`; import only specific pipes/directives needed (e.g., `DatePipe`, `AsyncPipe`).
  - Use `[class]` and `[style]` bindings instead of `ngClass` and `ngStyle`.
  - Put host bindings/listeners inside `host: { ... }` in `@Component` / `@Directive`, never `@HostBinding` / `@HostListener`.
  - Prefer Signal Forms (`@angular/forms/signals`) or typed Reactive Forms (`FormBuilder.nonNullable`) over template-driven forms.

## 2. Branding, API Communication & Models
- **Centralized Branding (`src/app/app.branding.ts`):**
  - Read `APP_NAME`, `APP_STORAGE_PREFIX`, `APP_BRAND_ICON`, and `APP_LOGIN_SUBTITLE` from `app.branding.ts` rather than hardcoding app names or `localStorage` key prefixes in components/services.
- **API URL Helper:**
  - Always wrap backend endpoint paths with `apiUrl('/path')` from `src/app/core/api/api-url.ts`. Never hardcode `http://localhost:5041` or `/api` prefixes directly in services.
- **Error Handling:**
  - Backend errors return RFC 7807 `ProblemDetails`. Extract user-facing messages via `err?.error?.detail || err?.error?.title || 'Fallback message'`.

## 3. UI, Accessibility & Theming
- **Icons:** `MatIconRegistry` uses **Material Symbols Outlined** (`material-symbols-outlined` ligature font). Use standard Material Symbol names inside `<mat-icon>checklist</mat-icon>`.
- **Theming:** `ThemeService` (`src/app/core/services/theme/theme.service.ts`) manages `light`, `dark`, and `system` modes plus dynamic Material 3 palettes persisted to the user's account. Always style components with Material 3 CSS variables (`--mat-sys-*`, `--app-success*`, `--app-warning*`) so both light and dark themes remain legible.
- **Accessibility, Responsiveness & UI/UX Geometry Guardrails:**
  - Templates are linted with `angular-eslint` `templateAccessibility` and must meet WCAG AA (icon-only buttons require `aria-label`, form inputs require `<mat-label>` or associated labels).
  - Ensure all pages and dialogs work cleanly at `360px` mobile widths as well as desktop viewports without horizontal overflow or mid-word brand header wrapping.
  - **1:1 Circular Icon Buttons & Hover State Layers:** All icon-only buttons (`mat-icon-button`, `.compact-icon-btn`, `.icon-circle-btn`, `<button matChipRemove>`, and mobile icon-only collapsed triggers) must maintain square `1:1` boxes (`width === height`, `min-width === min-height`, `padding: 0`, `border-radius: 50%`, `aspect-ratio: 1 / 1`) with matching `--mat-icon-button-state-layer-size` and `--mdc-icon-button-state-layer-size` (and `--mat-icon-button-touch-target-display: none` when `< 44px`), plus `overflow: hidden` and circular `::before` / `::after` / ripple overlays so hover states never render as ovals. Never redeclare `display: inline-flex` on higher-specificity modifier selectors in `styles.scss` where it would override component `@media` `.desktop-only-action { display: none; }` rules.
  - **Mobile Collapsed Buttons, Badges & Split Buttons:** When collapsing a labeled Material button to icon-only at `<= 600px`, hide `.mdc-button__label` unless it contains a count badge (keep `.mdc-button__label` zero-sized `position: static; width: 0; height: 0; overflow: visible;` and absolutely position the badge with `overflow: visible` on the button), and explicitly override global mobile `@media (max-width: 600px)` `.mat-mdc-outlined-button` `min-height: 44px` rules on compact and split buttons.
  - **Material Symbols Ligatures & Stacked Rail Tooltips:** Never apply `transform: rotate(...)` directly to `<mat-icon>` (use native Material Symbols glyphs such as `stat_0` instead so glyph and icon bounds stay `1:1`). On vertically stacked sidebar/rail buttons, set `matTooltipPosition="right"` so hover tooltips do not block clicks on buttons directly below.
  - **Reactive Forms & Label Discipline:** Never bind `[disabled]` in templates on reactive form controls (`formControlName`); call `.enable()` / `.disable()` in TypeScript. Reset submitted `FormGroup`s via `FormGroupDirective.resetForm(...)` (`#formDir="ngForm"` + `viewChild<FormGroupDirective>(...)`) instead of bare `form.reset()`. Keep `<mat-label>` text concise enough never to clip in narrow multi-column grids or `360px` screens, hide inline `·` footer separators when flex rows wrap on mobile, and preserve flex column height chains through `.mat-mdc-dialog-surface`.
  - **iOS Standalone PWA Viewport & Fixed Bottom Nav Stability:** Root page shells (`body`, `app-shell :host`, `.shell-layout`) must use `min-height: 100vh; min-height: 100svh;` instead of `100dvh` (which shrinks and can lock on iOS standalone PWA virtual keyboard dismissal). `PwaService` owns `html.app-virtual-keyboard-open` (hiding `.mobile-bottom-nav` while typing) and `html[data-vv-offset='true']` `translate3d(...)` stabilization; do not add competing `transform` rules on `.top-bar` or `.mobile-bottom-nav`.
