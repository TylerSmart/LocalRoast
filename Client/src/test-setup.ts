function createMemoryStorage(): Storage {
  const store = new Map<string, string>();
  return {
    get length(): number {
      return store.size;
    },
    clear(): void {
      store.clear();
    },
    getItem(key: string): string | null {
      return store.has(key) ? (store.get(key) ?? null) : null;
    },
    key(index: number): string | null {
      return Array.from(store.keys())[index] ?? null;
    },
    removeItem(key: string): void {
      store.delete(key);
    },
    setItem(key: string, value: string): void {
      store.set(String(key), String(value));
    },
  };
}

function ensureStorage(prop: 'localStorage' | 'sessionStorage'): void {
  let current: unknown;
  try {
    current = globalThis[prop];
  } catch {
    current = undefined;
  }

  const isUsable =
    current !== null &&
    typeof current === 'object' &&
    typeof (current as Storage).getItem === 'function' &&
    typeof (current as Storage).setItem === 'function' &&
    typeof (current as Storage).removeItem === 'function' &&
    typeof (current as Storage).clear === 'function';

  if (isUsable) {
    return;
  }

  const memoryStorage = createMemoryStorage();
  Object.defineProperty(globalThis, prop, {
    value: memoryStorage,
    configurable: true,
    writable: true,
  });

  if (typeof window !== 'undefined' && window !== (globalThis as unknown)) {
    Object.defineProperty(window, prop, {
      value: memoryStorage,
      configurable: true,
      writable: true,
    });
  }
}

ensureStorage('localStorage');
ensureStorage('sessionStorage');
