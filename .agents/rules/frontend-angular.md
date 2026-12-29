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
- **Angular Material 3 Component-First Discipline (No Bespoke UI Primitives):**
  - **Always Use Official Material / CDK Primitives First:** Never hand-roll custom HTML/CSS UI controls when `@angular/material` or `@angular/cdk` provides a canonical primitive:
    - **Toolbars & Headers:** Use `<mat-toolbar>` instead of custom `<header>` flex bars.
    - **Buttons & Interactive Surfaces:** Use Material button directives (`mat-button`, `mat-flat-button`, `mat-stroked-button`, `mat-icon-button`, `mat-mini-fab`) on `<button type="button">` / `<a>` instead of raw `<button class="btn...">`, and add `matRipple` to clickable cards, tiles, and `.mobile-bottom-nav` items.
    - **Forms, Inputs & Pickers:** Wrap inputs in `<mat-form-field appearance="outline" subscriptSizing="dynamic">` (`.compact-mat-field` for dense toolbars/filters) using `matInput` (`cdkTextareaAutosize` for auto-growing textareas), `<mat-select>`, `<mat-autocomplete>`, `<mat-checkbox>`, `<mat-slide-toggle>`, `<mat-radio-group>` / `<mat-radio-button>`, `<mat-slider discrete><input matSliderThumb /></mat-slider>`, `<mat-datepicker>`, and `<mat-timepicker>` + `<mat-timepicker-toggle>` (with `provideNativeDateAdapter()`) instead of raw `<input>`, `<select>`, `<textarea>`, `<input type="range">`, or `<input type="time">`.
    - **Segmented Toggles, Tabs & Wizards:** Use `<mat-button-toggle-group hideSingleSelectionIndicator class="compact-button-toggles">` for segmented mode/scale/preset switches, `<mat-tab-group>` or `<nav mat-tab-nav-bar>` + `<a mat-tab-link>` for tab bars, and `<mat-stepper>` for multi-step flows.
    - **Chips & Filter Pills:** Use `<mat-chip-listbox>` + `<mat-chip-option>` for selectable filter pills (never leave `<mat-chip-option>` orphaned outside `<mat-chip-listbox>`), `<mat-chip-set>` + `<mat-chip>` for static/link chips, and `<mat-chip-row>` + `matChipRemove` for removable tags.
    - **Cards, Lists, Trees, Tables & Dividers:** Use `<mat-card appearance="outlined">` for bordered cards/rows, `<mat-list>` / `<mat-nav-list>` / `<mat-action-list>` / `<mat-selection-list>` for structured lists and search/command results, `<mat-tree>` for hierarchies, `<table mat-table matSort>` + `mat-sort-header` + `<mat-paginator>` instead of raw `<table>`, and `<mat-divider>` (`[vertical]="true"` in toolbars) instead of `<hr>` or CSS border dividers.
    - **Dialogs, Confirmations, Menus, Drawers & Accordions:** Use `MatDialog` (`mat-dialog-title`, `mat-dialog-content`, `mat-dialog-actions`) for modals and lightboxes (never custom `.modal-backdrop` overlays); gate destructive actions with `ConfirmDialogComponent` (`isDestructive: true`) + `MatSnackBar` (never `window.confirm()`, `window.alert()`, or silent one-click deletes); use `<mat-menu>` or `CdkConnectedOverlay` for context menus and anchored popovers; use `<mat-sidenav-container>` / `<mat-drawer-container>` for sidebars and detail drawers (never manual `.drawer-backdrop` + `<aside>`); use `<mat-accordion>` / `<mat-expansion-panel>` for collapsible sections.
    - **Badges, Tooltips & Progress:** Use `matBadge` for unread/active counts (always set `aria-hidden="false"` on `<mat-icon [matBadge]>`, omit `matBadgeSize="small"` for numeric counts so digits render legibly, and keep `pointer-events: none` on button child `.mat-icon` / `.mat-badge-content`), `matTooltip` instead of HTML `title` attributes, and `<mat-progress-bar>` / `<mat-progress-spinner>` / `<mat-spinner>` instead of custom CSS progress bars or keyframe spinners.
  - **Material Accessibility, Contrast & Layout Pitfalls:**
    - **No Nested Interactive Controls (AXE `nested-interactive`):** Never nest `<mat-chip>`, `<button>`, or `<a>` inside another `<button>`, `<a>`, `<mat-radio-button>`, or `role="button"` `<mat-card>`. Render static status/category badges inside clickable rows as plain `<span>` elements, and bind card navigation on an inner `<a>` or header `<button mat-button>`.
    - **Descender Clearance, Radio Card Contrast & Mobile Drawers:** Never pair `overflow: hidden` or `text-box-trim: trim-both` on single-line button/select labels without `line-height >= 1.35` (which clips `g`/`j`/`p`/`y` descenders). Set `--mat-radio-label-text-color: var(--mat-sys-on-primary-container)` on selected primary-container radio cards. When `<mat-sidenav>` switches from `'side'` to `'over'` on mobile breakpoints, clear any static flex basis or `.mat-drawer-content` push margins and stack open drawers cleanly above sticky headers and `.mobile-bottom-nav`.
  - **Permitted Domain-Specific Custom Markup:** Custom non-Material markup is reserved strictly for specialized domain surfaces Angular Material does not model: `<canvas>` charts (Chart.js), interactive SVG / world-space diagram canvases, rich `contenteditable` prose/token editors, 2D drag/resize schedule or Gantt matrices, physical-inch print sheets, `<video>` barcode/QR scanners, native `<input type="color">` swatches, hidden `<input type="file">` inputs triggered by a Material button, `<kbd>` shortcut hints, and fixed `.mobile-bottom-nav` bars (enhanced with `matRipple` and `matBadge`).
- **Accessibility, Responsiveness & UI/UX Geometry Guardrails:**
  - Templates are linted with `angular-eslint` `templateAccessibility` and must meet WCAG AA (icon-only buttons require `aria-label`, form inputs require `<mat-label>` or associated labels).
  - Ensure all pages and dialogs work cleanly at `360px` mobile widths as well as desktop viewports without horizontal overflow or mid-word brand header wrapping.
  - **1:1 Circular Icon Buttons & Hover State Layers:** All icon-only buttons (`mat-icon-button`, `.compact-icon-btn`, `.icon-circle-btn`, `<button matChipRemove>`, and mobile icon-only collapsed triggers) must maintain square `1:1` boxes (`width === height`, `min-width === min-height`, `padding: 0`, `border-radius: 50%`, `aspect-ratio: 1 / 1`) with matching `--mat-icon-button-state-layer-size` and `--mdc-icon-button-state-layer-size` (and `--mat-icon-button-touch-target-display: none` when `< 44px`), plus `overflow: hidden` and circular `::before` / `::after` / ripple overlays so hover states never render as ovals. Never redeclare `display: inline-flex` on higher-specificity modifier selectors in `styles.scss` where it would override component `@media` `.desktop-only-action { display: none; }` rules.
  - **Mobile Collapsed Buttons, Badges & Split Buttons:** When collapsing a labeled Material button to icon-only at `<= 600px`, hide `.mdc-button__label` unless it contains a count badge (keep `.mdc-button__label` zero-sized `position: static; width: 0; height: 0; overflow: visible;` and absolutely position the badge with `overflow: visible` on the button), and explicitly override global mobile `@media (max-width: 600px)` `.mat-mdc-outlined-button` `min-height: 44px` rules on compact and split buttons.
  - **Material Symbols Ligatures & Stacked Rail Tooltips:** Never apply `transform: rotate(...)` directly to `<mat-icon>` (use native Material Symbols glyphs such as `stat_0` instead so glyph and icon bounds stay `1:1`). On vertically stacked sidebar/rail buttons, set `matTooltipPosition="right"` so hover tooltips do not block clicks on buttons directly below.
  - **Reactive Forms & Label Discipline:** Never bind `[disabled]` in templates on reactive form controls (`formControlName`); call `.enable()` / `.disable()` in TypeScript. Reset submitted `FormGroup`s via `FormGroupDirective.resetForm(...)` (`#formDir="ngForm"` + `viewChild<FormGroupDirective>(...)`) instead of bare `form.reset()`. Keep `<mat-label>` text concise enough never to clip in narrow multi-column grids or `360px` screens, hide inline `·` footer separators when flex rows wrap on mobile, and preserve flex column height chains through `.mat-mdc-dialog-surface`.
  - **iOS Standalone PWA Viewport & Fixed Bottom Nav Stability:** Root page shells (`body`, `app-shell :host`, `.shell-layout`) must use `min-height: 100vh; min-height: 100svh;` instead of `100dvh` (which shrinks and can lock on iOS standalone PWA virtual keyboard dismissal). `PwaService` owns `html.app-virtual-keyboard-open` (hiding `.mobile-bottom-nav` while typing) and `html[data-vv-offset='true']` `translate3d(...)` stabilization; do not add competing `transform` rules on `.top-bar` or `.mobile-bottom-nav`.
