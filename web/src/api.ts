import type { TypedDocumentString } from './gql/graphql'

/** An error with a message that can be shown to the user. */
export class ApiError extends Error {
  readonly notSignedIn: boolean

  constructor(message: string, notSignedIn = false) {
    super(message)
    this.name = 'ApiError'
    this.notSignedIn = notSignedIn
  }
}

/** Reads data through GraphQL. */
export async function query<TResult, TVariables>(
  document: TypedDocumentString<TResult, TVariables>,
  variables: TVariables,
): Promise<TResult> {
  const response = await send('POST', '/graphql', { query: document.toString(), variables })
  const body = await response.json().catch(() => null)

  const error = body?.errors?.[0]
  if (error) throw new ApiError(error.message, error.extensions?.code === 'NOT_SIGNED_IN')
  // Without data, the request did not get as far as GraphQL, for example because there were too many.
  if (!body?.data) throw body?.detail ? new ApiError(body.detail) : unreachable()
  return body.data
}

/** Changes data through REST. Returns the ID if the request created something. */
export async function change(method: 'POST' | 'PUT' | 'DELETE', path: string, body?: object): Promise<string> {
  const response = await send(method, path, body)
  if (response.status === 401) throw new ApiError('Please sign in first.', true)
  if (response.status === 403) throw new ApiError('Only an admin can do this.')
  if (!response.ok) {
    // The API explains expected errors in the problem details format.
    const problem = await response.json().catch(() => null)
    const message = problem?.detail ?? Object.values<string[]>(problem?.errors ?? {})[0]?.[0]
    throw message ? new ApiError(message) : unreachable()
  }
  const created = await response.json().catch(() => null)
  return created?.id
}

async function send(method: string, path: string, body?: object) {
  try {
    return await fetch(`/backend${path}`, {
      method,
      headers: body && { 'Content-Type': 'application/json' },
      body: body && JSON.stringify(body),
    })
  } catch {
    throw unreachable()
  }
}

const unreachable = () => new ApiError('The shop is not answering. Check that the API is running, then try again.')
