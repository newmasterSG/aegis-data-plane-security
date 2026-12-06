import { DestroyRef, Injectable, computed, inject } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { map } from 'rxjs';
import { AegisApi } from '../api/aegis-api';
import { GatewayHealth, HealthState, toGatewayHealth } from '../domain/health';
import { ConnectionSettings } from '../settings/connection-settings';

const POLL_MS = 30_000;

/** Gateway health from /health, polled every 30 s and shared by the top bar, Overview and Providers. */
@Injectable({ providedIn: 'root' })
export class GatewayHealthStore {
  private readonly api = inject(AegisApi);
  private readonly settings = inject(ConnectionSettings);
  private readonly resource = rxResource({
    params: () => ({ revision: this.settings.revision() }),
    stream: () => this.api.health().pipe(map(toGatewayHealth)),
  });

  readonly health = computed<GatewayHealth | undefined>(() =>
    this.resource.hasValue() ? this.resource.value() : undefined,
  );
  readonly loading = computed(() => this.resource.isLoading() && !this.resource.hasValue());
  readonly error = computed(() => this.resource.error());

  /** Unreachable counts as offline: the console must never show a stale "healthy". */
  readonly state = computed<HealthState | null>(() => {
    if (this.resource.error()) {
      return 'offline';
    }
    return this.health()?.state ?? null;
  });

  constructor() {
    // reload() keeps the last value while fetching, so the indicator does not flicker between polls.
    const timer = setInterval(() => this.resource.reload(), POLL_MS);
    inject(DestroyRef).onDestroy(() => clearInterval(timer));
  }

  refresh(): void {
    this.resource.reload();
  }
}
