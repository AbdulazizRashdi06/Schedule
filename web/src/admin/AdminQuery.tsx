import { useCallback, useEffect, useState, type ReactNode } from 'react'
import { Button, ErrorText } from '../components/ui'
import { ApiError, api, errorText } from '../lib/api'

/** Hide the previous selection immediately, including during a debounced search. */
export function useAdminQuery<T>(path: string | null, delay = 0) {
  const [revision, setRevision] = useState(0)
  const [result, setResult] = useState<{ path: string; revision: number; data?: T; error?: string }>()
  const retry = useCallback(() => setRevision(v => v + 1), [])
  useEffect(() => {
    setResult(undefined)
    if (!path) return
    let current = true
    const load = () => api.get<T>(path).then(
      data => {
        if (!current) return
        setResult(data == null ? { path, revision, error: 'The server returned no data.' } : { path, revision, data })
      },
      e => { if (current) setResult({ path, revision, error: errorText(e) }) },
    )
    const timer = delay ? setTimeout(load, delay) : undefined
    if (!delay) void load()
    return () => { current = false; clearTimeout(timer) }
  }, [path, revision, delay])
  const shown = result?.path === path && result.revision === revision ? result : undefined
  return { data: shown?.data, error: shown?.error, retry }
}

export function staleEdit(e: unknown) {
  return e instanceof ApiError && e.status === 409 && (e.data as { code?: string } | undefined)?.code === 'stale_edit'
}

/** Keep the draft mounted while the user compares it with the latest saved data, even if the read fails. */
export function ReviewLatest<T>({ label, load, preview, onUseLatest }: {
  label: string; load: () => Promise<T>; preview: (value: T) => ReactNode; onUseLatest: (value: T) => void
}) {
  const [latest, setLatest] = useState<T>()
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  return (
    <div className="tint flex min-w-0 flex-col items-start gap-2 rounded-[14px] p-3 text-[14px] font-semibold [overflow-wrap:anywhere]">
      <p role="status">Your draft is still here. Compare it with the latest saved version before starting over.</p>
      <Button type="button" variant="secondary" size="sm" busy={busy} onClick={async () => {
        setError('')
        setBusy(true)
        try {
          setLatest(await load())
        } catch (e) {
          setLatest(undefined)
          setError(errorText(e))
        } finally {
          setBusy(false)
        }
      }}>Review latest {label}</Button>
      <ErrorText>{error}</ErrorText>
      {latest !== undefined && <>
        <div role="region" aria-label={`Latest ${label}`} tabIndex={0} className="max-h-52 w-full overflow-auto rounded-lg bg-paper p-2">
          {preview(latest)}
        </div>
        <Button type="button" size="sm" variant="danger" disabled={busy} onClick={() => onUseLatest(latest)}>Discard draft and use latest</Button>
      </>}
    </div>
  )
}

export function LoadError({ error, retry, label }: { error: string; retry: () => void; label: string }) {
  return (
    <div className="flex flex-wrap items-center gap-3">
      <ErrorText>{error}</ErrorText>
      <Button type="button" size="sm" variant="secondary" onClick={retry}>Retry {label}</Button>
    </div>
  )
}
