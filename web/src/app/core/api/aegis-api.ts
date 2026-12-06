import { HttpClient, HttpErrorResponse, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, catchError, of, throwError } from 'rxjs';
import {
  ApiKeyInfo,
  AuditEventRecord,
  CreateApiKeyRequest,
  CreatedApiKey,
  HealthReport,
  LicenseInfo,
  Me,
  PolicyActivationResult,
  PolicyVersionDocument,
  PolicyVersionInfo,
  SecurityEventQuery,
  SecurityEventRecord,
} from './models';

/**
 * Typed client for the Aegis admin API. One method per endpoint, no view logic.
 * Requests go to relative URLs: the dev server proxies them (proxy.conf.json); in demo mode the mock backend
 * interceptor answers them.
 */
@Injectable({ providedIn: 'root' })
export class AegisApi {
  private readonly http = inject(HttpClient);

  me(): Observable<Me> {
    return this.http.get<Me>('/v1/me');
  }

  /** /health answers 503 with the same body when unhealthy, so treat both as a report. */
  health(): Observable<HealthReport> {
    return this.http
      .get<HealthReport>('/health')
      .pipe(
        catchError((error: unknown) =>
          error instanceof HttpErrorResponse && error.status === 503 && error.error?.checks
            ? of(error.error as HealthReport)
            : throwError(() => error),
        ),
      );
  }

  // --- policies ------------------------------------------------------------------------------------------------

  policies(): Observable<PolicyVersionInfo[]> {
    return this.http.get<PolicyVersionInfo[]>('/v1/admin/policies');
  }

  policy(version: number): Observable<PolicyVersionDocument> {
    return this.http.get<PolicyVersionDocument>(`/v1/admin/policies/${version}`);
  }

  activePolicy(): Observable<PolicyVersionDocument> {
    return this.http.get<PolicyVersionDocument>('/v1/admin/policies/active');
  }

  createPolicy(rego: string, notes: string | null): Observable<PolicyVersionInfo> {
    return this.http.post<PolicyVersionInfo>('/v1/admin/policies', { rego, notes });
  }

  activatePolicy(version: number): Observable<PolicyActivationResult> {
    return this.http.post<PolicyActivationResult>(`/v1/admin/policies/${version}/activate`, null);
  }

  // --- API keys ------------------------------------------------------------------------------------------------

  apiKeys(tenant?: string): Observable<ApiKeyInfo[]> {
    const params = tenant ? new HttpParams().set('tenant', tenant) : undefined;
    return this.http.get<ApiKeyInfo[]>('/v1/admin/api-keys', { params });
  }

  createApiKey(request: CreateApiKeyRequest): Observable<CreatedApiKey> {
    return this.http.post<CreatedApiKey>('/v1/admin/api-keys', request);
  }

  revokeApiKey(id: string): Observable<void> {
    return this.http.post<void>(`/v1/admin/api-keys/${encodeURIComponent(id)}/revoke`, null);
  }

  // --- events --------------------------------------------------------------------------------------------------

  securityEvents(query: SecurityEventQuery = {}): Observable<SecurityEventRecord[]> {
    let params = new HttpParams();
    for (const [key, value] of Object.entries(query)) {
      if (value !== undefined && value !== null && value !== '') {
        params = params.set(key, String(value));
      }
    }
    return this.http.get<SecurityEventRecord[]>('/v1/admin/security-events', { params });
  }

  auditEvents(limit = 1000): Observable<AuditEventRecord[]> {
    return this.http.get<AuditEventRecord[]>('/v1/admin/audit-events', {
      params: new HttpParams().set('limit', limit),
    });
  }

  // --- license (enterprise module) -----------------------------------------------------------------------------

  license(): Observable<LicenseInfo> {
    return this.http.get<LicenseInfo>('/v1/admin/license');
  }

  installLicense(token: string): Observable<LicenseInfo> {
    return this.http.put<LicenseInfo>('/v1/admin/license', { token });
  }
}
