import { HttpClient } from '@angular/common/http';
import { DestroyRef, Service, computed, effect, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatDialog, MatDialogRef } from '@angular/material/dialog';
import { EMPTY, Subject, catchError, debounceTime, switchMap, tap } from 'rxjs';
import { APP_STORAGE_PREFIX } from '../../../app.branding';
import type { ThemeCustomizerDialogComponent } from '../../../features/theme-customizer-dialog/theme-customizer-dialog.component';
import { apiUrl } from '../../api/api-url';
import { AuthService } from '../auth/auth.service';
import {
  COLOR_PALETTES,
  COLOR_PALETTES_MAP,
  ColorPalette,
  DEFAULT_THEME_CONFIG,
  FONT_OPTIONS,
  FONT_OPTIONS_MAP,
  FontOption,
  ResolvedTheme,
  ThemeConfig,
  ThemeMode,
} from './theme.models';

export type { ThemeMode, ResolvedTheme, ColorPalette, FontOption, ThemeConfig };
export { DEFAULT_THEME_CONFIG, COLOR_PALETTES, COLOR_PALETTES_MAP, FONT_OPTIONS, FONT_OPTIONS_MAP };

const STORAGE_KEY = `${APP_STORAGE_PREFIX}-theme`;
const STORAGE_CONFIG_KEY = `${APP_STORAGE_PREFIX}-theme-config`;
const REMOTE_SAVE_DEBOUNCE_MS = 500;

interface ChartSeriesColor {
  readonly light: string;
  readonly dark: string;
}

const CHART_SERIES_COLORS: readonly ChartSeriesColor[] = [
  { light: '#1d4ed8', dark: '#60a5fa' }, // Blue
  { light: '#7c3aed', dark: '#c084fc' }, // Violet
  { light: '#0f766e', dark: '#2dd4bf' }, // Teal
  { light: '#db2777', dark: '#f472b6' }, // Pink-Magenta
];

function parseHex(hex: string): [number, number, number] {
  const clean = hex.replace('#', '');
  const full =
    clean.length === 3
      ? clean
          .split('')
          .map((c) => `${c}${c}`)
          .join('')
      : clean;
  const num = Number.parseInt(full, 16);
  if (Number.isNaN(num)) {
    return [0, 0, 0];
  }
  return [(num >> 16) & 255, (num >> 8) & 255, num & 255];
}

function toHexChannel(value: number): string {
  return Math.max(0, Math.min(255, Math.round(value)))
    .toString(16)
    .padStart(2, '0');
}

function mixHex(hexA: string, hexB: string, weightB: number): string {
  const w = Math.max(0, Math.min(1, weightB));
  const [r1, g1, b1] = parseHex(hexA);
  const [r2, g2, b2] = parseHex(hexB);
  const r = r1 * (1 - w) + r2 * w;
  const g = g1 * (1 - w) + g2 * w;
  const b = b1 * (1 - w) + b2 * w;
  return `#${toHexChannel(r)}${toHexChannel(g)}${toHexChannel(b)}`;
}

@Service()
export class ThemeService {
  private readonly mediaQuery: MediaQueryList | null =
    typeof window !== 'undefined' && window.matchMedia
      ? window.matchMedia('(prefers-color-scheme: dark)')
      : null;

  private readonly dialog = inject(MatDialog, { optional: true });
  private readonly http = inject(HttpClient, { optional: true });
  private readonly authService = inject(AuthService, { optional: true });
  private readonly destroyRef = inject(DestroyRef);

  private readonly remoteSaveSubject = new Subject<ThemeConfig>();
  private lastSyncedRemoteJson: string | null = null;

  private readonly systemDarkState = signal<boolean>(this.mediaQuery?.matches ?? false);
  private readonly configState = signal<ThemeConfig>(this.readStoredConfig());

  readonly mode = computed<ThemeMode>(() => this.configState().mode);
  readonly themeColor = computed<string>(() => this.configState().themeColor);
  readonly fontFamily = computed<string>(() => this.configState().fontFamily);

  readonly themeColorDef = computed<ColorPalette>(
    () =>
      COLOR_PALETTES_MAP[this.themeColor()] ?? COLOR_PALETTES_MAP[DEFAULT_THEME_CONFIG.themeColor],
  );
  readonly fontFamilyDef = computed<FontOption>(
    () => FONT_OPTIONS_MAP[this.fontFamily()] ?? FONT_OPTIONS_MAP[DEFAULT_THEME_CONFIG.fontFamily],
  );

  readonly systemDark = this.systemDarkState.asReadonly();

  readonly effectiveTheme = computed<ResolvedTheme>(() => {
    const currentMode = this.configState().mode;
    if (currentMode === 'system') {
      return this.systemDarkState() ? 'dark' : 'light';
    }
    return currentMode;
  });

  readonly isDark = computed<boolean>(() => this.effectiveTheme() === 'dark');

  constructor() {
    if (this.mediaQuery) {
      this.mediaQuery.addEventListener('change', (event: MediaQueryListEvent) => {
        this.systemDarkState.set(event.matches);
        if (this.configState().mode === 'system') {
          this.applyTheme(this.effectiveTheme());
        }
      });
    }

    this.applyMode(this.configState().mode);
    this.applyTheme(this.effectiveTheme());

    this.remoteSaveSubject
      .pipe(
        debounceTime(REMOTE_SAVE_DEBOUNCE_MS),
        switchMap((config) => {
          if (!this.http) {
            return EMPTY;
          }
          const serialized = JSON.stringify(config);
          return this.http.put(apiUrl('/account/theme'), { settings: config }).pipe(
            tap(() => {
              this.lastSyncedRemoteJson = serialized;
              this.authService?.updateCurrentUserThemeSettings?.(serialized);
            }),
            catchError(() => EMPTY),
          );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe();

    if (this.authService && typeof this.authService.currentUser === 'function') {
      effect(() => {
        const user = this.authService?.currentUser?.();
        if (!user) {
          this.lastSyncedRemoteJson = null;
          return;
        }

        const rawTheme = user.themeSettings;
        if (!rawTheme || rawTheme === this.lastSyncedRemoteJson) {
          return;
        }

        try {
          const parsed = JSON.parse(rawTheme) as Partial<ThemeConfig> & { primaryPalette?: string };
          const sanitized = this.sanitizeConfig(parsed);
          this.lastSyncedRemoteJson = rawTheme;
          this.setConfig(sanitized, false);
        } catch {
          // Ignore malformed server JSON
        }
      });
    }
  }

  setMode(mode: ThemeMode): void {
    this.updateConfig({ mode });
  }

  setThemeColor(themeColor: string): void {
    if (COLOR_PALETTES_MAP[themeColor]) {
      this.updateConfig({ themeColor });
    }
  }

  setFontFamily(fontFamily: string): void {
    if (FONT_OPTIONS_MAP[fontFamily]) {
      this.updateConfig({ fontFamily });
    }
  }

  resetDefaults(): void {
    this.setConfig(DEFAULT_THEME_CONFIG);
  }

  async openThemeSettingsDialog(): Promise<
    MatDialogRef<ThemeCustomizerDialogComponent> | undefined
  > {
    if (!this.dialog) {
      return undefined;
    }
    const { ThemeCustomizerDialogComponent } =
      await import('../../../features/theme-customizer-dialog/theme-customizer-dialog.component');
    return this.dialog.open(ThemeCustomizerDialogComponent, {
      width: '640px',
      maxWidth: '95vw',
      panelClass: 'theme-customizer-dialog-panel',
      autoFocus: false,
    });
  }

  private updateConfig(partial: Partial<ThemeConfig>): void {
    const current = this.configState();
    const next: ThemeConfig = { ...current, ...partial };
    this.setConfig(next);
  }

  private setConfig(next: ThemeConfig, persistRemote = true): void {
    this.configState.set(next);
    if (typeof localStorage !== 'undefined') {
      localStorage.setItem(STORAGE_CONFIG_KEY, JSON.stringify(next));
      localStorage.setItem(STORAGE_KEY, next.mode);
    }
    this.applyMode(next.mode);
    this.applyTheme(this.effectiveTheme());

    const isAuthenticated =
      typeof this.authService?.isAuthenticated === 'function'
        ? this.authService.isAuthenticated()
        : !!this.authService?.currentUser?.();

    if (persistRemote && this.http && isAuthenticated) {
      this.remoteSaveSubject.next(next);
    }
  }

  private sanitizeConfig(parsed: Partial<ThemeConfig> & { primaryPalette?: string }): ThemeConfig {
    const candidateColor = parsed.themeColor ?? parsed.primaryPalette;
    return {
      mode:
        parsed.mode === 'light' || parsed.mode === 'dark' || parsed.mode === 'system'
          ? parsed.mode
          : DEFAULT_THEME_CONFIG.mode,
      themeColor:
        candidateColor && COLOR_PALETTES_MAP[candidateColor]
          ? candidateColor
          : DEFAULT_THEME_CONFIG.themeColor,
      fontFamily:
        parsed.fontFamily && FONT_OPTIONS_MAP[parsed.fontFamily]
          ? parsed.fontFamily
          : DEFAULT_THEME_CONFIG.fontFamily,
    };
  }

  private readStoredConfig(): ThemeConfig {
    if (typeof localStorage === 'undefined') {
      return { ...DEFAULT_THEME_CONFIG };
    }

    const configRaw = localStorage.getItem(STORAGE_CONFIG_KEY);
    if (configRaw) {
      try {
        const parsed = JSON.parse(configRaw) as Partial<ThemeConfig> & { primaryPalette?: string };
        return this.sanitizeConfig(parsed);
      } catch {
        // Fall back to legacy if json parse fails
      }
    }

    const legacy = localStorage.getItem(STORAGE_KEY);
    const mode: ThemeMode =
      legacy === 'light' || legacy === 'dark' ? legacy : DEFAULT_THEME_CONFIG.mode;
    return {
      ...DEFAULT_THEME_CONFIG,
      mode,
    };
  }

  private applyMode(mode: ThemeMode): void {
    if (typeof document !== 'undefined') {
      document.documentElement.setAttribute('data-theme', mode);
    }
  }

  private applyTheme(theme: ResolvedTheme): void {
    if (typeof document === 'undefined') {
      return;
    }

    const rootStyle = document.documentElement.style;
    rootStyle.colorScheme = theme;

    const palette = this.themeColorDef();
    const tones = palette.tones;
    const font = this.fontFamilyDef();

    if (theme === 'light') {
      // Primary
      rootStyle.setProperty('--mat-sys-primary', tones[40]);
      rootStyle.setProperty('--mat-sys-on-primary', tones[100]);
      rootStyle.setProperty('--mat-sys-primary-container', tones[90]);
      rootStyle.setProperty('--mat-sys-on-primary-container', tones[10]);
      rootStyle.setProperty('--mat-sys-inverse-primary', tones[80]);
      rootStyle.setProperty('--mat-sys-surface-tint', tones[40]);
      rootStyle.setProperty('--mat-sys-primary-fixed', tones[90]);
      rootStyle.setProperty('--mat-sys-primary-fixed-dim', tones[80]);
      rootStyle.setProperty('--mat-sys-on-primary-fixed', tones[10]);
      rootStyle.setProperty('--mat-sys-on-primary-fixed-variant', tones[30]);

      // Secondary (muted monochrome tint of the active theme hue)
      const secContainer = mixHex(tones[90], '#e6e8ec', 0.38);
      rootStyle.setProperty('--mat-sys-secondary', mixHex(tones[40], '#5c6066', 0.32));
      rootStyle.setProperty('--mat-sys-on-secondary', '#ffffff');
      rootStyle.setProperty('--mat-sys-secondary-container', secContainer);
      rootStyle.setProperty('--mat-sys-on-secondary-container', tones[10]);
      rootStyle.setProperty('--mat-sys-secondary-fixed', secContainer);
      rootStyle.setProperty('--mat-sys-secondary-fixed-dim', mixHex(tones[80], '#cfd3da', 0.35));
      rootStyle.setProperty('--mat-sys-on-secondary-fixed', tones[10]);
      rootStyle.setProperty('--mat-sys-on-secondary-fixed-variant', tones[30]);

      // Tertiary (deeper tonal step of the active theme hue)
      const terContainer = mixHex(tones[90], tones[80], 0.32);
      rootStyle.setProperty('--mat-sys-tertiary', tones[30]);
      rootStyle.setProperty('--mat-sys-on-tertiary', '#ffffff');
      rootStyle.setProperty('--mat-sys-tertiary-container', terContainer);
      rootStyle.setProperty('--mat-sys-on-tertiary-container', tones[10]);
      rootStyle.setProperty('--mat-sys-tertiary-fixed', terContainer);
      rootStyle.setProperty('--mat-sys-tertiary-fixed-dim', tones[80]);
      rootStyle.setProperty('--mat-sys-on-tertiary-fixed', tones[10]);
      rootStyle.setProperty('--mat-sys-on-tertiary-fixed-variant', tones[30]);
    } else {
      // Dark theme
      // Primary
      rootStyle.setProperty('--mat-sys-primary', tones[80]);
      rootStyle.setProperty('--mat-sys-on-primary', tones[20]);
      rootStyle.setProperty('--mat-sys-primary-container', tones[30]);
      rootStyle.setProperty('--mat-sys-on-primary-container', tones[90]);
      rootStyle.setProperty('--mat-sys-inverse-primary', tones[40]);
      rootStyle.setProperty('--mat-sys-surface-tint', tones[80]);
      rootStyle.setProperty('--mat-sys-primary-fixed', tones[90]);
      rootStyle.setProperty('--mat-sys-primary-fixed-dim', tones[80]);
      rootStyle.setProperty('--mat-sys-on-primary-fixed', tones[10]);
      rootStyle.setProperty('--mat-sys-on-primary-fixed-variant', tones[30]);

      // Secondary (muted dark monochrome tint of the active theme hue)
      rootStyle.setProperty('--mat-sys-secondary', mixHex(tones[80], '#a8aeb8', 0.32));
      rootStyle.setProperty('--mat-sys-on-secondary', tones[20]);
      rootStyle.setProperty('--mat-sys-secondary-container', mixHex(tones[30], '#2b2e33', 0.42));
      rootStyle.setProperty('--mat-sys-on-secondary-container', tones[90]);
      rootStyle.setProperty('--mat-sys-secondary-fixed', mixHex(tones[90], '#e6e8ec', 0.38));
      rootStyle.setProperty('--mat-sys-secondary-fixed-dim', mixHex(tones[80], '#cfd3da', 0.35));
      rootStyle.setProperty('--mat-sys-on-secondary-fixed', tones[10]);
      rootStyle.setProperty('--mat-sys-on-secondary-fixed-variant', tones[30]);

      // Tertiary (richer dark tonal step of the active theme hue)
      rootStyle.setProperty('--mat-sys-tertiary', tones[70]);
      rootStyle.setProperty('--mat-sys-on-tertiary', tones[10]);
      rootStyle.setProperty('--mat-sys-tertiary-container', mixHex(tones[25], tones[40], 0.35));
      rootStyle.setProperty('--mat-sys-on-tertiary-container', tones[95]);
      rootStyle.setProperty('--mat-sys-tertiary-fixed', mixHex(tones[90], tones[80], 0.32));
      rootStyle.setProperty('--mat-sys-tertiary-fixed-dim', tones[80]);
      rootStyle.setProperty('--mat-sys-on-tertiary-fixed', tones[10]);
      rootStyle.setProperty('--mat-sys-on-tertiary-fixed-variant', tones[30]);
    }

    // Fixed, theme-independent categorical chart series colors (distinct from semantic warning/error/success)
    rootStyle.setProperty('--app-chart-1', CHART_SERIES_COLORS[0][theme]);
    rootStyle.setProperty('--app-chart-2', CHART_SERIES_COLORS[1][theme]);
    rootStyle.setProperty('--app-chart-3', CHART_SERIES_COLORS[2][theme]);
    rootStyle.setProperty('--app-chart-4', CHART_SERIES_COLORS[3][theme]);

    // Sync PWA title bar / mobile status bar theme color
    const themeColorMeta = document.querySelector<HTMLMetaElement>('meta[name="theme-color"]');
    if (themeColorMeta) {
      themeColorMeta.content = theme === 'dark' ? '#1a1715' : '#f0edf1';
    }

    // Typography & Font
    rootStyle.setProperty('--app-font-family', font.fontFamily);
    rootStyle.setProperty('--mat-sys-body-large-font', font.fontFamily);
    rootStyle.setProperty('--mat-sys-body-medium-font', font.fontFamily);
    rootStyle.setProperty('--mat-sys-body-small-font', font.fontFamily);
    rootStyle.setProperty('--mat-sys-display-large-font', font.fontFamily);
    rootStyle.setProperty('--mat-sys-display-medium-font', font.fontFamily);
    rootStyle.setProperty('--mat-sys-display-small-font', font.fontFamily);
    rootStyle.setProperty('--mat-sys-headline-large-font', font.fontFamily);
    rootStyle.setProperty('--mat-sys-headline-medium-font', font.fontFamily);
    rootStyle.setProperty('--mat-sys-headline-small-font', font.fontFamily);
    rootStyle.setProperty('--mat-sys-title-large-font', font.fontFamily);
    rootStyle.setProperty('--mat-sys-title-medium-font', font.fontFamily);
    rootStyle.setProperty('--mat-sys-title-small-font', font.fontFamily);
    rootStyle.setProperty('--mat-sys-label-large-font', font.fontFamily);
    rootStyle.setProperty('--mat-sys-label-medium-font', font.fontFamily);
    rootStyle.setProperty('--mat-sys-label-small-font', font.fontFamily);
  }
}
