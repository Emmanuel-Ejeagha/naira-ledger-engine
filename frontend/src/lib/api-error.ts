import axios from 'axios';

interface ApiErrorResponse {
  error?: string;
}

/** Extracts a safe, user-facing message from an API or client-side error. */
export function getApiErrorMessage(error: unknown, fallback: string): string {
  if (axios.isAxiosError<ApiErrorResponse>(error)) {
    return error.response?.data?.error ?? error.message ?? fallback;
  }

  return error instanceof Error ? error.message : fallback;
}
