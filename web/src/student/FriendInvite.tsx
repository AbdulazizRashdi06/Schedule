import { lazy, Suspense, useEffect, useState, type ComponentProps, type ComponentType } from 'react'
import { api, errorText } from '../lib/api'
import { Button, ErrorText, Icon, Sheet, Sk } from '../components/ui'

// Keep the QR encoder out of the timetable bundle. The link also works if the chunk fails to load.
type CodeProps = ComponentProps<typeof import('qrcode.react').QRCodeSVG>
const Code = lazy<ComponentType<CodeProps>>(() => import('qrcode.react')
  .then(m => ({ default: m.QRCodeSVG }))
  .catch(() => ({ default: () => <p>QR code unavailable. Share the link below.</p> })))

export type Invite = { token: string; expires: number }
const note = 'text-[15px] leading-snug font-semibold text-muted'
const heading = 'text-[28px] leading-tight font-extrabold tracking-[-0.035em]'

/** The invitation stays in the URL fragment until the recipient makes a choice.
 * Preview only the alias. Sign-in, prefetching and link previews cannot redeem it. */
export function ReceivedInvite({ token, alias, onDismiss, onSent }: {
  token: string; alias: string | null; onDismiss: () => void; onSent: () => void
}) {
  const [from, setFrom] = useState('')
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  useEffect(() => {
    let current = true
    api.post<{ alias: string }>('/me/friends/invite/preview', { token }).then(
      p => { if (current) setFrom(p.alias) },
      e => { if (current) setError(errorText(e)) },
    )
    return () => { current = false }
  }, [token])

  async function send() {
    setBusy(true)
    try {
      await api.post('/me/friends/request', { token })
      onSent()
    } catch (e) {
      setError(errorText(e))
    } finally {
      setBusy(false)
    }
  }

  return (
    <section className="flex flex-col gap-2 rounded-[24px] bg-ice p-5">
      <div className="flex items-start justify-between gap-2">
        <div>
          <p className="label text-[11px]">Friend invitation</p>
          {from && <h2 className="text-[26px] leading-tight font-extrabold tracking-[-0.03em] wrap-anywhere">From {from}</h2>}
        </div>
        <button aria-label="Dismiss invitation" className="press -mt-2 -mr-2 grid size-11 shrink-0 place-items-center rounded-full tint" onClick={onDismiss}><Icon name="x" /></button>
      </div>
      {!from && !error && <Sk className="h-8 w-40 rounded-xl" />}
          {from && <p className={note}>{alias ? 'Check who sent the link. Once they accept, you’ll both see shared breaks and any statuses you choose to share.' : 'Choose an alias below, then send your request.'}</p>}
      <ErrorText>{error}</ErrorText>
      {from && alias && <Button busy={busy} className="mt-2" onClick={send}>Send request</Button>}
    </section>
  )
}

export function InviteSheet({ open, onClose, alias, invite, active, requests, busy, create, revoke }: {
  open: boolean; onClose: () => void; alias: string; invite: Invite | null; active: boolean; requests: number
  busy: boolean; create: () => void; revoke: () => void
}) {
  const [copied, setCopied] = useState(false)
  const [manual, setManual] = useState(false)
  const link = invite ? location.origin + '/connections#' + invite.token : ''

  async function copy() {
    try {
      await navigator.clipboard.writeText(link)
      setCopied(true)
    } catch {
      setManual(true)
    }
  }

  return (
    <Sheet open={open} onClose={onClose} label="Invite a friend">
      <div className="flex items-center justify-between gap-2">
        <h2 className={heading}>Invite a friend</h2>
        <button aria-label="Close invitation" className="press grid size-11 shrink-0 place-items-center rounded-full bg-paper" onClick={onClose}><Icon name="x" /></button>
      </div>
      {link ? <>
        <p className={note}>Show this code or send the link privately. They’ll see your alias, {alias}. You approve their request.</p>
        <div className="my-2 flex flex-col items-center gap-3 rounded-[24px] bg-navy p-5 text-ice">
          <Suspense fallback={<Sk className="size-[208px] rounded-2xl" />}>
            <Code title="Single-use invitation" value={link} size={208} marginSize={4} className="h-auto max-w-full shrink-0 rounded-2xl" />
          </Suspense>
          <span className="label text-[11px]">One use · Valid for 24 hours</span>
        </div>
        <div className="flex flex-wrap gap-2">
          <Button className="flex-1" onClick={copy}>{copied ? <><Icon name="check" /> Copied</> : 'Copy link'}</Button>
          {typeof navigator.share === 'function' && <Button variant="secondary" className="flex-1" onClick={async () => {
            try { await navigator.share({ url: link }) }
            catch (e) { if (!(e instanceof Error && e.name === 'AbortError')) setManual(true) }
          }}><Icon name="share" /> Share</Button>}
        </div>
        {manual && <input className="field w-full rounded-xl bg-paper p-3" aria-label="Select and copy invitation link" readOnly onFocus={e => e.target.select()} value={link} />}
      </> : active ? <>
        <p className={note}>Your last link is still active. Replacing it disables the old link and QR code.</p>
        <Button busy={busy} onClick={create}>Replace link</Button>
      </> : <p className={note}>{requests ? 'You have a request to review. Check the number with your friend before accepting.' : 'This link is no longer active.'}</p>}
      {!active && requests > 0 && <Button onClick={onClose}>Review requests</Button>}
      {active && <Button variant="ghost" busy={busy} onClick={revoke}>Disable link</Button>}
    </Sheet>
  )
}
