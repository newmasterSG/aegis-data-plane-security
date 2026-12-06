import { HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { ConnectionSettings } from '../settings/connection-settings';

/**
 * Adds the configured bearer credential to Aegis API calls. Only relative /v1 URLs get it, so the credential
 * can never be sent to another origin.
 */
export const authInterceptor: HttpInterceptorFn = (req, next) => {
  const settings = inject(ConnectionSettings);
  const token = settings.token();

  if (!token || !req.url.startsWith('/v1/')) {
    return next(req);
  }

  return next(req.clone({ setHeaders: { Authorization: `Bearer ${token}` } }));
};
