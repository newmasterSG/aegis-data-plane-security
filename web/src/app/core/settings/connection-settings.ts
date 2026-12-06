import { Injectable, computed, signal } from '@angular/core';

/**
 * Where the console gets its data from.
 * - `demo`: an in-browser mock of the admin API (core/mock). No backend needed.
 * - `live`: the real Aegis API, through the dev-server proxy (proxy.conf.json) or the same origin in production.
 */
export type DataSource = 'demo' | 'live';

const DATA_SOURCE_KEY = 'aegis.dataSource';
const TOKEN_KEY = 'aegis.bearerToken';

/**
 * Connection settings for the admin API.
 *
 * The bearer token (an Aegis API key or a Keycloak access token) lives in sessionStorage only, so it is gone when
 * the tab closes, and the UI only ever shows a masked form of it. Replace this with an OIDC code flow before
 * production use.
 */
@Injectable({ providedIn: 'root' })
export class ConnectionSettings {
  private readonly dataSourceState = signal<DataSource>(readDataSource());
  private readonly tokenState = signal<string | null>(readSession(TOKEN_KEY));
  private readonly revisionState = signal(0);

  readonly dataSource = this.dataSourceState.asReadonly();
  readonly isDemo = computed(() => this.dataSourceState() === 'demo');
  readonly hasToken = computed(() => !!this.tokenState());
  readonly maskedToken = computed(() => maskSecret(this.tokenState()));

  /** Bumps whenever the data source or credentials change. Include it in resource params to refetch. */
  readonly revision = this.revisionState.asReadonly();

  /** Read by the auth interceptor only. */
  token(): string | null {
    return this.tokenState();
  }

  setDataSource(source: DataSource): void {
    if (source === this.dataSourceState()) {
      return;
    }
    this.dataSourceState.set(source);
    writeStorage(localStorage, DATA_SOURCE_KEY, source);
    this.revisionState.update((r) => r + 1);
  }

  setToken(token: string): void {
    const trimmed = token.trim();
    this.tokenState.set(trimmed || null);
    writeStorage(sessionStorage, TOKEN_KEY, trimmed || null);
    this.revisionState.update((r) => r + 1);
  }

  clearToken(): void {
    this.setToken('');
  }
}

/** Shows enough of a credential to recognize it, never the secret part. */
export function maskSecret(value: string | null): string | null {
  if (!value) {
    return null;
  }
  if (value.startsWith('eyJ')) {
    return 'JWT ••••••••';
  }
  return `${value.slice(0, Math.min(8, Math.floor(value.length / 4)))}••••••••`;
}

function readDataSource(): DataSource {
  try {
    return localStorage.getItem(DATA_SOURCE_KEY) === 'live' ? 'live' : 'demo';
  } catch {
    return 'demo';
  }
}

function readSession(key: string): string | null {
  try {
    return sessionStorage.getItem(key);
  } catch {
    return null;
  }
}

function writeStorage(storage: Storage, key: string, value: string | null): void {
  try {
    if (value === null) {
      storage.removeItem(key);
    } else {
      storage.setItem(key, value);
    }
  } catch {
    // Storage can be unavailable (privacy mode); the in-memory signal still applies for this session.
  }
}
