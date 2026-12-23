# LocalRoast Brand Suite

Self-hosted household cookbook, local-AI multimodal ingestion, meal planner, and live co-shopping.

All vector assets in this directory are exported from the single source of truth: **[`LocalRoast.vectorcraft`](./LocalRoast.vectorcraft)**.

## Monochrome & Material 3 Adaptive System

- **Pure Monochrome Compound Vectors**: Every logomark is built as a single filled compound vector path (outlined strokes + Boolean `unite` / `minusFront`), with zero gradients, drop shadows, or multi-color dependencies.
- **Live Theme Inheritance**: The Angular client renders `Client/public/branding/mark-current-color.svg` inside `.brand-badge` / `.auth-brand-emblem` using a CSS mask colored by `currentColor` (`--mat-sys-on-primary-container` on `--mat-sys-primary-container`), automatically adapting to Light, Dark, and custom Material 3 user themes.

## Palette Reference

| Token | Hex | Usage |
| :--- | :--- | :--- |
| **Obsidian Surface** | `#121418` | Dark tile, favicon, app icon, and banner backgrounds |
| **Crisp Chalk** | `#F8FAFC` | Primary logomark and headline fill on dark surfaces |
| **Slate Midtone** | `#64748B` / `#94A3B8` | Secondary wordmark weight and supporting metadata |
| **Adaptive M3** | `currentColor` | Live Material 3 primary-container foreground in the app UI |

## Master & Exported Files

| File | Purpose |
| :--- | :--- |
| `LocalRoast.vectorcraft` | Master VectorCraft source document (14 artboards across 5 layers) |
| `mark-current-color.svg` | Theme-adaptive `currentColor` logomark (`512×512`) |
| `mark-color-light.svg` / `mark-color-dark.svg` | High-contrast standalone marks for light and dark surfaces |
| `mark-mono-black.svg` / `mark-mono-white.svg` | Pure `#111111` and `#FFFFFF` monochrome marks |
| `lockup-horizontal-light.svg` / `dark.svg` | Horizontal mark + `Inter` wordmark lockups |
| `lockup-stacked-light.svg` / `dark.svg` | Stacked square mark + wordmark lockups |
| `app-icon-1024.svg` / `.png` | Full-bleed `1024×1024` app icon |
| `app-icon-adaptive-fg.svg` / `.png` | Transparent `66%` safe-zone foreground for Android adaptive icons |
| `app-icon-mono-1024.svg` / `.png` | Transparent monochrome safe-zone icon |
| `favicon.svg` | Rounded-tile browser favicon (`512×512`) |
| `oauth-logo-120x120.png` | `120×120` rounded-tile logo for OAuth consent screens (e.g. Google Cloud) |
| `social-banner-1280x640.svg` / `.png` | Repository social preview & README hero banner |
| `brand-palette-guide.svg` | Visual typography & color spec sheet |