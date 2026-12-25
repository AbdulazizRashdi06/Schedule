import { useCallback, useEffect, useState } from 'react'
import { api, errorText } from './api'

/** A result belongs to one selection. A delayed request must never appear under a newer heading.
 * The revision changes when the same URL needs fresh data (e.g. group sharing, or the current minute). */
export function useStudentQuery<T>(url: string | null, revision?: unknown) {
  const [attempt, setAttempt] = useState(0)
  const [reply, setReply] = useState<{ url: string; revision: unknown; attempt: number; data: T | null; error: string } | null>(null)
  const retry = useCallback(() => setAttempt(n => n + 1), [])
  useEffect(() => {
    if (!url) return
    let active = true
    api.get<T>(url).then(
      data => { if (active) setReply({ url, revision, attempt, data, error: '' }) },
      e => { if (active) setReply({ url, revision, attempt, data: null, error: errorText(e) }) },
    )
    return () => { active = false }
  }, [url, revision, attempt])
  const current = reply && reply.url === url && reply.revision === revision && reply.attempt === attempt ? reply : null
  const update = (data: T) => {
    if (url) setReply({ url, revision, attempt, data, error: '' })
  }
  return { data: current?.data ?? null, error: current?.error ?? '', retry, update }
}
