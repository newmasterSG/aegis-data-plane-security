import { HttpErrorResponse } from '@angular/common/http';
import { ApiErrorBody } from './models';

/** A failure the UI can explain: what went wrong and whether retrying or signing in could help. */
export interface ApiProblem {
  status: number;
  code: string;
  title: string;
  message: string;
}

/** Turns any thrown value (HttpErrorResponse with the Aegis error body, network error, ...) into an ApiProblem. */
export function toApiProblem(error: unknown): ApiProblem {
  if (error instanceof HttpErrorResponse) {
    const body = error.error as Partial<ApiErrorBody> | null;
    const code = body?.error?.code ?? defaultCode(error.status);
    const message = body?.error?.message ?? defaultMessage(error.status);
    return { status: error.status, code, title: titleFor(error.status, code), message };
  }
  return {
    status: 0,
    code: 'unexpected_error',
    title: 'Something went wrong',
    message: error instanceof Error ? error.message : 'An unexpected error occurred.',
  };
}

function titleFor(status: number, code: string): string {
  if (code === 'feature_not_licensed') {
    return 'Not included in your edition';
  }
  switch (status) {
    case 0:
      return 'Aegis API is unreachable';
    case 401:
      return 'Authentication required';
    case 403:
      return 'Permission denied';
    case 404:
      return 'Not found';
    case 422:
      return 'Rejected';
    case 503:
      return 'Service unavailable';
    default:
      return status >= 500 ? 'Server error' : 'Request failed';
  }
}

function defaultCode(status: number): string {
  return status === 0 ? 'network_error' : `http_${status}`;
}

function defaultMessage(status: number): string {
  switch (status) {
    case 0:
      return 'The browser could not reach the API. Check that Aegis is running and the dev proxy targets it.';
    case 401:
      return 'Add an Aegis API key or Keycloak access token in Settings → Connection.';
    case 403:
      return 'Your credentials do not carry the permission this page needs.';
    case 404:
      return 'This endpoint is not available on the connected Aegis build.';
    default:
      return `The API answered with HTTP ${status}.`;
  }
}
