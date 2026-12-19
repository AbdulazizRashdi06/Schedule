import { lazy, Suspense, useEffect, useState, type ComponentProps, type ComponentType } from 'react'
import { api, errorText } from '../lib/api'
import { Button, ErrorText, Icon, Sheet, Sk, cx } from '../components/ui'
import { fmtDuration } from '../lib/slots'

// Keep the QR encoder out of the timetable bundle. The link also works if the chunk fails to load.
type CodeProps = ComponentProps<typeof import('qrcode.react').QRCodeSVG>
const Code = lazy<ComponentType<CodeProps>>(() => import('qrcode.react')
  .then(m => ({ default: m.QRCodeSVG }))
  .catch(() => ({ default: () => <p>QR code unavailable. Share the link below.</p> })))

export type Invite = { token: string; expires: number; reusable: boolean }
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

type InviteOptions = {
  onClose: () => void; alias: string; invite: Invite | null; active: boolean; reusable: boolean; now: number
  requests: number; busy: boolean; create: (reusable: boolean) => void; revoke: () => void
}

export function InviteSheet({ open, ...props }: InviteOptions & { open: boolean }) {
  return (
    <Sheet open={open} onClose={props.onClose} label="Invite a friend">
      <div className="flex items-center justify-between gap-2">
        <h2 className={heading}>Invite a friend</h2>
        <button aria-label="Close invitation" className="press grid size-11 shrink-0 place-items-center rounded-full bg-paper" onClick={props.onClose}><Icon name="x" /></button>
      </div>
      <InvitePanel key={props.invite?.token ?? 'options'} {...props} />
    </Sheet>
  )
}

function InvitePanel({ onClose, alias, invite, active, reusable, now, requests, busy, create, revoke }: InviteOptions) {
  const [copied, setCopied] = useState(false)
  const [manual, setManual] = useState(false)
  const [replace, setReplace] = useState(false)
  const [multiple, setMultiple] = useState(reusable)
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
    <>
      {invite && !replace ? <>
        <p className={note}>{invite.reusable ? 'Share privately with several friends.' : 'Share privately with one friend.'} They’ll see your alias, {alias}. You approve each request.</p>
        <div className="my-2 flex flex-col items-center gap-3 rounded-[24px] bg-navy p-5 text-ice">
          <Suspense fallback={<Sk className="size-[208px] rounded-2xl" />}>
            <Code title={invite.reusable ? 'Reusable invitation' : 'Single-use invitation'} value={link} size={208} marginSize={4} className="h-auto max-w-full shrink-0 rounded-2xl" />
          </Suspense>
          <span className="label text-center text-[11px]">{invite.reusable ? 'Reusable' : 'Single use'} · {fmtDuration(Math.max(1, Math.ceil((invite.expires - now) / 60000)))} left</span>
        </div>
        <div className="flex flex-wrap gap-2">
          <Button className="flex-1" onClick={copy}>{copied ? <><Icon name="check" /> Copied</> : 'Copy link'}</Button>
          {typeof navigator.share === 'function' && <Button variant="secondary" className="flex-1" onClick={async () => {
            try { await navigator.share({ url: link }) }
            catch (e) { if (!(e instanceof Error && e.name === 'AbortError')) setManual(true) }
          }}><Icon name="share" /> Share</Button>}
        </div>
        {manual && <input className="field w-full rounded-xl bg-paper p-3" aria-label="Select and copy invitation link" readOnly onFocus={e => e.target.select()} value={link} />}
      </> : <>
        <p className={note}>Anyone with the link or QR code can see your alias, {alias}. You approve each request.</p>
        <div role="group" aria-label="Link type" className="mt-1 flex flex-col gap-2.5">
          {[false, true].map(many =>
            <button key={String(many)} type="button" aria-pressed={multiple === many} disabled={busy}
              className={cx('press flex items-center gap-3 rounded-[20px] p-4 text-left', multiple === many ? 'bg-ice ring-2 ring-inset ring-navy' : 'bg-paper')}
              onClick={() => setMultiple(many)}>
              <span className="flex-1">
                <span className="block text-lg leading-tight font-extrabold">{many ? 'Reusable link' : 'Single-use link'}</span>
                <span className="mt-1 block text-sm leading-snug font-semibold text-muted">{many ? 'Several friends can use it for 24 hours. One request each.' : 'For one friend. Expires after one request or 24 hours.'}</span>
              </span>
              <span className={cx('grid size-6 shrink-0 place-items-center rounded-full', multiple === many ? 'bg-navy text-cream' : 'border-2 border-navy/30')}>
                {multiple === many && <Icon name="check" className="size-4" strokeWidth={3} />}
              </span>
            </button>)}
        </div>
        {active && <p className={note}>Replacing your {reusable ? 'reusable' : 'single-use'} link disables its QR code and link. Existing requests stay open.</p>}
        <Button className="mt-1 shrink-0" busy={busy} onClick={() => create(multiple)}>{active ? 'Replace link' : 'Create link'}</Button>
      </>}
      {requests > 0 && <Button variant="secondary" className="shrink-0" onClick={onClose}>Review requests ({requests})</Button>}
      {active && <div className="flex flex-wrap justify-center gap-x-2">
        {invite && <Button className="px-3!" variant="ghost" disabled={busy} onClick={() => setReplace(!replace)}>{replace ? 'Back to code' : 'New link'}</Button>}
        <Button className="px-3!" variant="danger" disabled={busy} onClick={revoke}>Disable link</Button>
      </div>}
    </>
  )
}
