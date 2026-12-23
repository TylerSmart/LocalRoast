/**
 * Project-specific branding constants.
 *
 * When initializing a new project from this template (or maintaining a downstream fork),
 * keep all frontend brand names, icons, and localStorage prefixes in this file so shared
 * components and services merge cleanly without conflicts.
 */
export const APP_NAME = 'LocalRoast';
export const APP_STORAGE_PREFIX = 'local-roast';
export const APP_BRAND_ICON = 'skillet';
export const APP_BRAND_MARK_SRC = 'branding/mark-current-color.svg';
export const APP_BRAND_MARK_LIGHT_SRC = 'branding/mark-mono-black.svg';
export const APP_LOGIN_SUBTITLE =
  'Sign in to access your household cookbook, meal plans, and shopping lists';
export const APP_REGISTER_SUBTITLE =
  'Create an account to join your household cookbook, meal plans, and shopping lists';
export const APP_PWA_SUBTITLE = 'Add to your Home Screen for full-screen cooking & shopping';
export const APP_PUSH_DESCRIPTION =
  'Receive push notifications on this device when background recipe imports finish, need review, or fail.';
export const APP_PWA_SUPPRESS_UPDATE_URL_SEGMENTS: readonly string[] = ['/cook'];

export const APP_PREVIEW_HEADING = 'LocalRoast Cookbook';
export const APP_PREVIEW_CHIP = 'Ready to Cook';
export const APP_PREVIEW_BODY =
  'Preview how your Material 3 palette and typography look across recipes, meal plans, and shopping lists.';
export const APP_PREVIEW_PRIMARY_ICON = 'add';
export const APP_PREVIEW_PRIMARY_LABEL = 'New Recipe';
export const APP_PREVIEW_SECONDARY_ICON = 'skillet';
export const APP_PREVIEW_SECONDARY_LABEL = 'Cook Mode';

export const APP_FONT_SAMPLES: Readonly<
  Record<'roboto' | 'roboto-mono' | 'caveat' | 'share-tech' | 'pacifico', string>
> = {
  roboto: 'Crisp roasted garlic potatoes with lemon & thyme',
  'roboto-mono': '2 tbsp olive oil · 400°F',
  caveat: "Grandma's handwritten recipe notes",
  'share-tech': 'PREP 15 MIN // COOK 30 MIN // SERVES 4',
  pacifico: 'Sunday Morning Blueberry Pancakes',
};

export const APP_MCP_DESCRIPTION =
  'Personal access tokens allow AI agents (such as Antigravity, Claude Desktop, or Open WebUI) to securely search, query, ingest recipes, curate food catalog items, plan meals, and manage live shopping lists via the Model Context Protocol (MCP).';
export const APP_MCP_PLACEHOLDER = 'e.g. Antigravity Kitchen Assistant';
export const APP_MCP_CAPABILITIES: readonly { readonly icon: string; readonly label: string }[] = [
  { icon: 'menu_book', label: 'Cookbook & Search' },
  { icon: 'inventory_2', label: 'Food Catalog' },
  { icon: 'add_link', label: 'Recipe Ingestion' },
  { icon: 'calendar_month', label: 'Meal Planning' },
  { icon: 'shopping_cart', label: 'Live Shopping Lists' },
];

export interface AppLegalScope {
  readonly scope: string;
  readonly purpose: string;
}

export interface AppLegalConfig {
  readonly appSummary: string;
  readonly features: readonly string[];
  readonly dataCollected: readonly string[];
  readonly googleApiScopes?: readonly AppLegalScope[];
  readonly thirdPartyServices: readonly string[];
  readonly repositoryUrl: string;
  readonly lastUpdated: string;
}

export const APP_LEGAL: AppLegalConfig = {
  appSummary:
    'Self-hosted household cookbook, optional local-AI multimodal recipe ingestion, weekly meal planner, pantry matcher, and live collaborative shopping list platform.',
  features: [
    'Curate household recipes with structured ingredients, cook mode, and shareable links',
    'Ingest recipes from web URLs, text, or photos using an optional self-hosted local AI endpoint',
    'Plan weekly meals, match available fridge ingredients, and sync live shopping lists across devices',
    'Automate cookbook workflows through scoped OAuth / personal access tokens and MCP support',
  ],
  dataCollected: [
    'Account profile information (username, email address, and external sign-in provider identifier)',
    'Recipes, food catalog items, meal plans, shopping lists, uploaded recipe media, and user theme preferences',
    'Optional Web Push subscription endpoints and personal access / OAuth client tokens created in account settings',
  ],
  thirdPartyServices: [
    'Optional OIDC/OAuth identity providers configured by your instance administrator (such as Google or Microsoft)',
    'Optional self-hosted local LLM or recipe URLs fetched at user request during ingestion',
    'Google Fonts stylesheets loaded by the web client unless customized or disabled by your deployment',
  ],
  repositoryUrl: 'https://github.com/TylerSmart/LocalRoast',
  lastUpdated: 'December 23, 2026',
};
