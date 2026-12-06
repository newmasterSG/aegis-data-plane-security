import { HttpErrorResponse } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { catchError, of, throwError } from 'rxjs';
import { AegisApi } from '../api/aegis-api';
import { ApiKeyInfo } from '../api/models';
import { GatewayEvent, keyNameIndex, toGatewayEvent } from '../domain/gateway-events';
import { ConnectionSettings } from '../settings/connection-settings';

/** The admin API returns at most this many audit rows per call. */
export const AUDIT_PAGE_LIMIT = 1000;

/**
 * Recent gateway decisions (/v1/admin/audit-events) joined with API key names. Shared by Overview, Security
 * Events, Applications, Providers, Data Protection and Model Routing, so one fetch serves every screen.
 * Key names need apikey:manage; without it, events still load and show key ids instead of names.
 */
@Injectable({ providedIn: 'root' })
export class TrafficStore {
  private readonly api = inject(AegisApi);
  private readonly settings = inject(ConnectionSettings);
  private readonly fetchedAt = signal<number>(Date.now());

  private readonly auditResource = rxResource({
    params: () => ({ revision: this.settings.revision() }),
    stream: () => {
      this.fetchedAt.set(Date.now());
      return this.api.auditEvents(AUDIT_PAGE_LIMIT);
    },
  });

  private readonly keysResource = rxResource({
    params: () => ({ revision: this.settings.revision() }),
    stream: () =>
      this.api
        .apiKeys()
        .pipe(
          catchError((error: unknown) =>
            error instanceof HttpErrorResponse && error.status === 403
              ? of<ApiKeyInfo[]>([])
              : throwError(() => error),
          ),
        ),
  });

  readonly keys = computed<ApiKeyInfo[]>(() =>
    this.keysResource.hasValue() ? this.keysResource.value() : [],
  );

  readonly events = computed<GatewayEvent[]>(() => {
    if (!this.auditResource.hasValue()) {
      return [];
    }
    const names = keyNameIndex(this.keys());
    return this.auditResource.value().map((r) => toGatewayEvent(r, names));
  });

  readonly loading = computed(
    () => this.auditResource.isLoading() && !this.auditResource.hasValue(),
  );
  readonly refreshing = computed(() => this.auditResource.isLoading());
  readonly error = computed(() => this.auditResource.error());
  readonly ready = computed(() => this.auditResource.hasValue());
  /** "now" for time windows: the moment the data was requested, so windows match the data. */
  readonly now = this.fetchedAt.asReadonly();

  refresh(): void {
    this.fetchedAt.set(Date.now());
    this.auditResource.reload();
    this.keysResource.reload();
  }
}
