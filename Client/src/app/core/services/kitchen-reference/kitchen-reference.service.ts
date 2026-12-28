import { Service, inject, signal } from '@angular/core';
import { MatDialog, MatDialogRef } from '@angular/material/dialog';
import { APP_STORAGE_PREFIX } from '../../../app.branding';
import type { KitchenReferenceTab } from '../../utils/kitchen-reference-data';
import type { KitchenReferenceDialogComponent } from '../../../features/kitchen-reference-dialog/kitchen-reference-dialog.component';

const TAB_STORAGE_KEY = `${APP_STORAGE_PREFIX}-kitchen-ref-tab`;
const KITCHEN_REFERENCE_DIALOG_ID = 'kitchen-reference-dialog';
const VALID_TABS: readonly KitchenReferenceTab[] = [
  'convert',
  'temps',
  'glossary',
  'swaps',
  'ratios',
];

export interface OpenKitchenReferenceOptions {
  tab?: KitchenReferenceTab;
  query?: string;
}

@Service()
export class KitchenReferenceService {
  private readonly dialog = inject(MatDialog, { optional: true });

  readonly activeTab = signal<KitchenReferenceTab>(this.readStoredTab());
  readonly searchQuery = signal<string>('');

  setActiveTab(tab: KitchenReferenceTab): void {
    this.activeTab.set(tab);
    if (typeof localStorage !== 'undefined') {
      localStorage.setItem(TAB_STORAGE_KEY, tab);
    }
  }

  setSearchQuery(query: string): void {
    this.searchQuery.set(query);
  }

  private findOpenDialog(): MatDialogRef<KitchenReferenceDialogComponent> | undefined {
    if (!this.dialog) {
      return undefined;
    }
    return this.dialog.openDialogs.find((d) => d.id === KITCHEN_REFERENCE_DIALOG_ID) as
      MatDialogRef<KitchenReferenceDialogComponent> | undefined;
  }

  isOpen(): boolean {
    return Boolean(this.findOpenDialog());
  }

  async openDialog(
    options?: OpenKitchenReferenceOptions,
  ): Promise<MatDialogRef<KitchenReferenceDialogComponent> | undefined> {
    if (!this.dialog) {
      return undefined;
    }

    if (options?.tab && VALID_TABS.includes(options.tab)) {
      this.setActiveTab(options.tab);
    }
    if (options?.query !== undefined) {
      this.searchQuery.set(options.query);
    }

    const existing = this.findOpenDialog();
    if (existing) {
      return existing;
    }

    const { KitchenReferenceDialogComponent } =
      await import('../../../features/kitchen-reference-dialog/kitchen-reference-dialog.component');

    const alreadyOpen = this.findOpenDialog();
    if (alreadyOpen) {
      return alreadyOpen;
    }

    return this.dialog.open(KitchenReferenceDialogComponent, {
      id: KITCHEN_REFERENCE_DIALOG_ID,
      width: '780px',
      maxWidth: '95vw',
      panelClass: 'kitchen-reference-dialog-panel',
      autoFocus: false,
    });
  }

  async toggleDialog(): Promise<void> {
    if (!this.dialog) {
      return;
    }
    const existing = this.findOpenDialog();
    if (existing) {
      existing.close();
      return;
    }
    await this.openDialog();
  }

  private readStoredTab(): KitchenReferenceTab {
    if (typeof localStorage === 'undefined') {
      return 'convert';
    }
    const stored = localStorage.getItem(TAB_STORAGE_KEY) as KitchenReferenceTab | null;
    return stored && VALID_TABS.includes(stored) ? stored : 'convert';
  }
}
