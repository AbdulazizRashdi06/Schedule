import { viewAs } from './viewAs'
import type { Challenge } from 'altcha/types'

/** Errors the server sends as { error: "…" } are meant to be shown as-is. */
export class ApiError extends Error {
  status: number
  data: unknown
  constructor(status: number, message: string, data?: unknown) {
    super(message)
    this.status = status
    this.data = data
  }
}

/** Empty on the web (same origin). The iOS and Android builds set it to the live server (.env.native). */
export const API_BASE: string = import.meta.env.VITE_API_BASE ?? ''

async function request<T>(method: string, url: string, body?: unknown): Promise<T> {
  const init: RequestInit = { method, credentials: 'same-origin', cache: 'no-store', headers: {} }
  if (body instanceof FormData) init.body = body
  else if (body !== undefined) {
    init.body = JSON.stringify(body)
    ;(init.headers as Record<string, string>)['Content-Type'] = 'application/json'
  }
  // An owner looking at the teacher side as a teacher: only the teacher side's own calls say so. "/teachers/…" (the
  // page students open) must not match.
  const as = url === '/teach' || url.startsWith('/teach/') || url.startsWith('/teach?') ? viewAs.get() : null
  if (as) (init.headers as Record<string, string>)['X-Teach-As'] = as
  let res: Response
  try {
    res = await fetch(API_BASE + '/api' + url, init)
  } catch {
    throw new ApiError(0, "Can't reach the server. Check your connection.")
  }
  if (res.status === 204) return undefined as T
  const text = await res.text()
  let data: unknown = undefined
  try {
    data = text ? JSON.parse(text) : undefined
  } catch {
    /* not JSON */
  }
  if (!res.ok) {
    // Only sign-in can ask for a CAPTCHA. Load it on demand and retry this exact request once.
    const challenge = (data as { captcha?: Challenge } | null)?.captcha
    if (res.status === 403 && method === 'POST' && url.startsWith('/auth/') && challenge?.parameters && challenge.signature &&
        body && typeof body === 'object' && !(body instanceof FormData)) {
      if ('captcha' in body) throw new ApiError(403, 'The security check didn’t go through. Please try again.')
      const { checkSignIn } = await import('../components/SignInCheck').catch(() => {
        throw new ApiError(0, 'Couldn’t load the security check. Refresh the page and try again.')
      })
      const captcha = await checkSignIn(challenge)
      return request<T>(method, url, { ...body, captcha })
    }
    const msg = (data as { error?: string } | undefined)?.error
    if (res.status === 401 && !msg) throw new ApiError(401, 'Please sign in again.')
    if (res.status === 403 && !msg) throw new ApiError(403, "You don't have access to that.")
    throw new ApiError(res.status, msg ?? 'Something went wrong. Try again.', data)
  }
  return data as T
}

export const api = {
  get: <T>(url: string) => request<T>('GET', url),
  post: <T>(url: string, body?: unknown) => request<T>('POST', url, body ?? {}),
  put: <T>(url: string, body?: unknown) => request<T>('PUT', url, body ?? {}),
  del: <T>(url: string) => request<T>('DELETE', url),
  form: <T>(url: string, form: FormData) => request<T>('POST', url, form),
}

export const errorText = (e: unknown) => (e instanceof Error ? e.message : 'Something went wrong.')

/** localStorage that never throws (private mode, blocked storage). */
export const store = {
  get(key: string): string | null {
    try {
      return localStorage.getItem(key)
    } catch {
      return null
    }
  },
  set(key: string, value: string) {
    try {
      localStorage.setItem(key, value)
    } catch {
      /* ignore */
    }
  },
  remove(key: string) {
    try {
      localStorage.removeItem(key)
    } catch {
      /* ignore */
    }
  },
}
