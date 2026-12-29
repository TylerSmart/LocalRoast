You are an expert in TypeScript, Angular, and scalable web application development. You write functional, maintainable, performant, and accessible code following Angular and TypeScript best practices.

## TypeScript Best Practices

- Use strict type checking
- Prefer type inference when the type is obvious
- Avoid the `any` type; use `unknown` when type is uncertain

## Angular Best Practices

- Always use standalone components over NgModules
- Must NOT set `standalone: true` inside Angular decorators. It's the default in Angular v20+.
- Do NOT set `changeDetection: ChangeDetectionStrategy.OnPush` explicitly unless needed for clarity. `OnPush` is the default in Angular v22+.
- Use signals for state management
- Implement lazy loading for feature routes
- Do NOT use the `@HostBinding` and `@HostListener` decorators. Put host bindings inside the `host` object of the `@Component` or `@Directive` decorator instead
- Use `NgOptimizedImage` for all static images.
  - `NgOptimizedImage` does not work for inline base64 images.

## Accessibility Requirements

- It MUST pass all AXE checks.
- It MUST follow all WCAG AA minimums, including focus management, color contrast, and ARIA attributes.

### Components

- Keep components small and focused on a single responsibility
- **NEVER** use inline `template` or inline `styles` in `@Component({...})`. Always place templates and styles in separate sibling `.component.html` and `.component.scss` files referenced via relative `templateUrl` and `styleUrl`.
- Use `input()` and `output()` functions instead of decorators
- Use `model()` for two-way bound properties with `[(prop)]` syntax instead of pairing `input()` with `output()`
- Use `computed()` for derived state
- Use `linkedSignal()` for state derived from multiple reactive sources that must stay synchronized
- Prefer Signal Forms (`@angular/forms/signals`) for new forms. They are stable in Angular v22+ and provide signal-based state, type-safe field access, and schema-based validation
- When not using Signal Forms, prefer Reactive forms instead of Template-driven ones
- Do NOT use `ngClass`, use `class` bindings instead
- Do NOT use `ngStyle`, use `style` bindings instead
- Do NOT import `CommonModule`, import only the directives and pipes the template uses, such as `AsyncPipe` or `DatePipe`

## State Management

- Use signals for local component state
- Use `computed()` for derived state
- Keep state transformations pure and predictable
- Do NOT use `mutate` on signals, use `update` or `set` instead

## Templates

- Keep templates simple and avoid complex logic
- Use native control flow (`@if`, `@for`, `@switch`) instead of `*ngIf`, `*ngFor`, `*ngSwitch`
- Use the async pipe to handle observables
- Do not assume globals like (`new Date()`) are available.

## Services

- Design services around a single responsibility
- Use the `providedIn: 'root'` option for singleton services
- Prefer the `@Service` decorator over `@Injectable({providedIn: 'root'})` for new singleton services (Angular v22+)
- Use the `inject()` function instead of constructor injection

## UI/UX & Material 3 Guardrails

- **Canonical Angular Material 3 Component-First Rule (No Bespoke Primitives):** Always use `@angular/material` / `@angular/cdk` components and directives instead of custom HTML/CSS controls: `<mat-toolbar>` (not custom `<header>` bars); Material button directives + `matRipple` (not raw `<button class="btn...">`); `<mat-form-field appearance="outline" subscriptSizing="dynamic">` wrapping `matInput` / `cdkTextareaAutosize`, `<mat-select>`, `<mat-autocomplete>`, `<mat-checkbox>`, `<mat-slide-toggle>`, `<mat-radio-group>`, `<mat-slider discrete>`, `<mat-datepicker>`, and `<mat-timepicker>` + `<mat-timepicker-toggle>` (not raw `<input>`, `<select>`, `<textarea>`, `type="range"`, or `type="time"`); `<mat-button-toggle-group hideSingleSelectionIndicator class="compact-button-toggles">` for segmented switches; `<mat-tab-group>` or `<nav mat-tab-nav-bar>` for tabs; `<mat-stepper>` for wizards; `<mat-chip-listbox>` + `<mat-chip-option>` (never orphaned), `<mat-chip-set>` + `<mat-chip>`, and `<mat-chip-row>` + `matChipRemove`; `<mat-card appearance="outlined">`, `<mat-list>` / `<mat-nav-list>` / `<mat-action-list>` / `<mat-selection-list>`, `<mat-tree>`, `<table mat-table matSort>` + `<mat-paginator>`, and `<mat-divider>`; `MatDialog` for modals/lightboxes, `ConfirmDialogComponent` (`isDestructive: true`) + `MatSnackBar` for destructive actions (never `window.confirm()` / `alert()` or silent deletes), `<mat-menu>` / `CdkConnectedOverlay` for menus/popovers, `<mat-sidenav-container>` / `<mat-drawer-container>` for sidebars/drawers, and `<mat-accordion>` / `<mat-expansion-panel>` for collapsibles; `matBadge` (with `aria-hidden="false"` on `<mat-icon [matBadge]>`, no `matBadgeSize="small"` on numeric counts, and `pointer-events: none` on button child `.mat-icon` / `.mat-badge-content`), `matTooltip` (never native `title`), and `<mat-progress-bar>` / `<mat-progress-spinner>` / `<mat-spinner>`. Reserve custom markup strictly for domain-specialized visuals (`<canvas>` charts, SVG/world-space canvases, `contenteditable` prose/token editors, 2D drag/resize grids, physical print sheets, `<video>` scanners, native `<input type="color">` swatches, hidden `<input type="file">` triggers, `<kbd>`, and fixed `.mobile-bottom-nav` with `matRipple`/`matBadge`).
- **Material Accessibility, Contrast & Drawer Pitfalls:** Never nest interactive `<mat-chip>`, `<button>`, or `<a>` inside another `<button>`, `<a>`, `<mat-radio-button>`, or `role="button"` `<mat-card>` (AXE `nested-interactive`; use plain `<span>` for static badges inside clickable rows). Never pair `overflow: hidden` or `text-box-trim: trim-both` on single-line button/select labels without `line-height >= 1.35` (prevents `g`/`j`/`p`/`y` descender clipping), set `--mat-radio-label-text-color: var(--mat-sys-on-primary-container)` on selected primary-container radio cards, and clear static sidebar flex widths / `.mat-drawer-content` push margins when `<mat-sidenav>` switches to `'over'` on mobile breakpoints.
- **1:1 Circular Icon Buttons & Hover Ripples:** All icon-only buttons (`mat-icon-button`, `.compact-icon-btn`, `.icon-circle-btn`, `<button matChipRemove>`, and mobile icon-only collapsed triggers) MUST render exact `1:1` square bounding boxes (`width === height`, `min-width === min-height`, `padding: 0`, `border-radius: 50%`, `aspect-ratio: 1 / 1`) with matching `--mat-icon-button-state-layer-size` and `--mdc-icon-button-state-layer-size` (plus `--mat-icon-button-touch-target-display: none` when `< 44px`), and circular ripple/focus-overlay wrappers with `overflow: hidden` so hover/focus state layers never render as ovals or ovals clipped off-center.
- **Display Specificity Discipline:** Never redeclare `display: inline-flex` inside high-specificity modifier selectors (such as `.mat-mdc-icon-button.mat-mdc-button-base.compact-icon-btn` or `:not(.compact-icon-btn)`) in `styles.scss`; component `@media` `.desktop-only-action { display: none; }` rules rely on lower or equal specificity.
- **Mobile Collapsed Buttons & Badges:** When collapsing a labeled `mat-stroked-button` / `mat-flat-button` to a circular icon-only trigger at `<= 600px`, zero out margins/gaps and hide `.mdc-button__label` unless a count badge lives inside `.mdc-button__label` (in which case keep `.mdc-button__label` zero-sized `position: static; width: 0; height: 0; overflow: visible; padding: 0; margin: 0;` and absolutely position the badge with `overflow: visible` on the button). Always override global `@media (max-width: 600px)` `.mat-mdc-outlined-button` `min-height: 44px` rules on compact and split buttons so paired segments stay aligned.
- **Material Symbols Ligatures & Stacked Tooltips:** Never apply CSS `transform: rotate(...)` directly to `<mat-icon>` (which enlarges the rotated bounding box relative to `font-size`); use native Material Symbols Outlined glyphs (`stat_0` for diamonds) and keep `<mat-icon>` `width`, `height`, and `font-size` matched `1:1`. On vertically stacked sidebar/rail buttons, set `matTooltipPosition="right"` so hover tooltips never obscure or intercept clicks on adjacent buttons below.
- **Reactive Forms Reset & Disabled State:** Never bind `[disabled]` in HTML on reactive form controls (`formControlName`); toggle `.enable()` / `.disable()` programmatically in TypeScript. Reset submitted `FormGroup`s via `FormGroupDirective.resetForm(...)` (`#formDir="ngForm"` + `viewChild<FormGroupDirective>(...)`) instead of `form.reset()` alone so `submitted` error states clear cleanly.
- **Responsive & Label Hygiene (`360px`–`1440px`):** Keep outline `<mat-label>` strings concise enough never to truncate inside multi-column grids or `360px` viewports, prevent mid-word brand wrapping in mobile headers (`min-width: 0; white-space: nowrap; flex-shrink: 0;`), hide inline `·` footer separators when flex rows wrap on mobile, and maintain full flex column height chains through `.mat-mdc-dialog-surface` (`> * > * > form` / `.dialog-shell`) for scrollable dialogs.
- **iOS Standalone PWA Viewport & Fixed Bottom Nav Stability:** Root page shells (`body`, `app-shell :host`, `.shell-layout`) must use `min-height: 100vh; min-height: 100svh;` instead of `100dvh` (which shrinks and can lock on iOS standalone PWA virtual keyboard dismissal). `html` and `body` enforce `overscroll-behavior-y: none` and `touch-action: pan-x pan-y` (and `.top-bar`/`.mobile-bottom-nav` enforce `overscroll-behavior: none`), paired with `maximum-scale=1, user-scalable=no` in `index.html` and `PwaService`'s mobile-only `gesturestart`/`gesturechange`/`gestureend` zoom suppression. `PwaService` owns `html.app-virtual-keyboard-open` (hiding `.mobile-bottom-nav` while typing) and `html[data-vv-offset='true']` `translate3d(...)` stabilization—applying `visualViewport.offsetTop` compensation strictly during active post-keyboard recovery (`hadKeyboardSession`) and never during rubber-band overscroll; do not add competing `transform` rules on `.top-bar` or `.mobile-bottom-nav`.
