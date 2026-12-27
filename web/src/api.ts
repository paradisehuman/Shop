import type { TypedDocumentString } from './gql/graphql'

/** An error with a message that can be shown to the user. */
export class ApiError extends Error {
  readonly notFound: boolean

  constructor(message: string, notFound = false) {
    super(message)
    this.name = 'ApiError'
    this.notFound = notFound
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
  if (error) throw new ApiError(error.message, error.extensions?.code === 'NOT_FOUND')
  if (!body?.data) throw unreachable()
  return body.data
}

/** Changes data through REST. Returns the ID if the request created something. */
export async function change(method: 'POST' | 'PUT' | 'DELETE', path: string, body?: object): Promise<string> {
  const response = await send(method, path, body)
  if (!response.ok) {
    // The API explains expected errors in the problem details format.
    const problem = await response.json().catch(() => null)
    throw problem?.detail ? new ApiError(problem.detail, response.status === 404) : unreachable()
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
