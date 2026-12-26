export type ApiFieldErrors = Record<string, string[]>

export interface ApiErrorPayload {
  code?: string
  message?: string
  title?: string
  detail?: string
  error?: string
  errorCode?: string
  correlationId?: string
  errors?: Record<string, string[] | string>
}

export class ApiError extends Error {
  readonly status: number
  readonly code: string | undefined
  readonly correlationId: string | undefined
  readonly fieldErrors: ApiFieldErrors
  readonly retryable: boolean

  constructor(args: {
    status: number
    message: string
    code?: string
    correlationId?: string
    fieldErrors?: ApiFieldErrors
  }) {
    super(args.message)
    this.name = 'ApiError'
    this.status = args.status
    this.code = args.code
    this.correlationId = args.correlationId
    this.fieldErrors = args.fieldErrors ?? {}
    this.retryable = args.status === 408 || args.status === 429 || args.status >= 500
  }
}

function normalizeFieldErrors(value: ApiErrorPayload['errors']): ApiFieldErrors {
  if (!value) return {}
  return Object.fromEntries(
    Object.entries(value).map(([field, messages]) => [
      field,
      Array.isArray(messages) ? messages : [messages],
    ]),
  )
}

export async function toApiError(response: Response): Promise<ApiError> {
  let payload: ApiErrorPayload = {}

  try {
    const contentType = response.headers.get('content-type') ?? ''
    if (contentType.includes('application/json')) {
      payload = (await response.json()) as ApiErrorPayload
    }
  } catch {
    // A malformed error body must not hide the HTTP failure.
  }

  const correlationId =
    response.headers.get('x-correlation-id') ??
    response.headers.get('correlation-id') ??
    payload.correlationId

  return new ApiError({
    status: response.status,
    message:
      payload.detail ??
      payload.message ??
      payload.error ??
      payload.title ??
      response.statusText ??
      'The request failed.',
    code: payload.code ?? payload.errorCode,
    correlationId,
    fieldErrors: normalizeFieldErrors(payload.errors),
  })
}
