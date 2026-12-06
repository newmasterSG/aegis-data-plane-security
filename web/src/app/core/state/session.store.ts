import { HttpErrorResponse } from '@angular/common/http';
import { Injectable, computed, inject } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { catchError, of, throwError } from 'rxjs';
import { AegisApi } from '../api/aegis-api';
import { LicenseInfo, Me, Permission } from '../api/models';
import { ConnectionSettings } from '../settings/connection-settings';

/**
 * Who is signed in (/v1/me) and which edition is in force (/v1/admin/license). Screens use `can()` to decide
 * whether an action is offered, and `hasFeature()` to keep unlicensed features from looking functional.
 * The API enforces both regardless; this only shapes the UI.
 */
@Injectable({ providedIn: 'root' })
export class SessionStore {
  private readonly api = inject(AegisApi);
  private readonly settings = inject(ConnectionSettings);

  private readonly meResource = rxResource({
    params: () => ({ revision: this.settings.revision() }),
    stream: () => this.api.me(),
  });

  /** null = the license module is not part of this build (Community), or the caller may not read it. */
  private readonly licenseResource = rxResource({
    params: () => ({ revision: this.settings.revision() }),
    stream: () =>
      this.api
        .license()
        .pipe(
          catchError((error: unknown) =>
            error instanceof HttpErrorResponse && [403, 404].includes(error.status)
              ? of(null)
              : throwError(() => error),
          ),
        ),
  });

  readonly me = computed<Me | null>(() =>
    this.meResource.hasValue() ? this.meResource.value() : null,
  );
  readonly meError = computed(() => this.meResource.error());
  readonly license = computed<LicenseInfo | null>(() =>
    this.licenseResource.hasValue() ? this.licenseResource.value() : null,
  );
  readonly licenseLoaded = computed(
    () => this.licenseResource.hasValue() || !!this.licenseResource.error(),
  );

  readonly edition = computed(() => this.license()?.edition ?? 'community');
  readonly editionLabel = computed(() => {
    const e = this.edition();
    return e.charAt(0).toUpperCase() + e.slice(1);
  });

  readonly displayName = computed(() => {
    const me = this.me();
    return me?.name ?? me?.subject ?? 'Not signed in';
  });

  can(permission: Permission): boolean {
    return this.me()?.permissions.includes(permission) ?? false;
  }

  hasFeature(feature: string): boolean {
    const license = this.license();
    return (
      !!license && ['valid', 'grace'].includes(license.status) && license.features.includes(feature)
    );
  }

  reloadLicense(): void {
    this.licenseResource.reload();
  }
}
