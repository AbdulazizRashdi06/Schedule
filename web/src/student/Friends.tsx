import { useCallback, useEffect, useRef, useState } from 'react'
import { Link, useLocation, useNavigate } from 'react-router-dom'
import { api, errorText } from '../lib/api'
import { minutes } from '../lib/time'
import { Button, Confirm, ErrorText, Icon, Sheet, Sk, TextField, Toast, cx, useToast } from '../components/ui'
import ConnectionsHeader from './ConnectionsHeader'
import { AliasForm, FriendRow, FriendsArt, type Friend, type Person } from './FriendCards'
import { InviteSheet, ReceivedInvite, type Invite } from './FriendInvite'
import { CampusButton, CampusPicker, type OwnCampusStatus } from './CampusMode'

type Pause = 'off' | 'today' | 'always'
type Overview = {
  alias: string | null
  setupDone: boolean
  minute: number
  serverNow: number
  campus: OwnCampusStatus | null
  pause: Pause
  inviteExpires: number | null
  inviteReusable: boolean
  friends: Friend[]
  incoming: Person[]
  outgoing: Person[]
  blocked: Person[]
}
type Group = { id: number; name: string }
type Decision = { person: Person; groups?: Group[] }
const root = '/me/friends'
const card = 'flex flex-col gap-3 rounded-[22px] bg-paper p-5'
const hint = 'text-[14px] leading-snug font-semibold text-muted'
const heading = 'text-[25px] leading-tight font-extrabold tracking-[-0.035em]'
const choices: Record<Pause, string> = { off: 'Off', today: 'Until tomorrow', always: 'Until I turn it off' }

export default function Friends() {
  const navigate = useNavigate()
  const location = useLocation()
  const token = location.hash.slice(1)
  const [data, setData] = useState<Overview & { requestedAt: number }>()
  const [sheet, setSheet] = useState<'invite' | 'pause' | 'campus' | 'alias' | 'breaks' | number | undefined>(() =>
    location.state?.action === 'campus' ? 'campus' : location.state?.action === 'breaks' ? 'breaks' : undefined)
  const [invite, setInvite] = useState<Invite | null>(null)
  const [decision, setDecision] = useState<Decision>()
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const toast = useToast()
  const version = useRef(0)

  // Never persist availability. Ignore late responses after a refresh or a privacy change.
  const load = useCallback(async () => {
    const request = ++version.current
    const requestedAt = Date.now()
    try {
      const result = await api.get<Overview>(root)
      if (request !== version.current) return
      result.friends.sort((a, b) => (a.sharedBreak?.start ?? '99').localeCompare(b.sharedBreak?.start ?? '99'))
      setData({ ...result, requestedAt })
      if (result.pause !== 'off') setSheet(current => current === 'campus' || current === 'breaks' ? undefined : current)
      setInvite(prev => prev?.expires === result.inviteExpires && prev.reusable === result.inviteReusable ? prev : null)
      setError('')
    } catch (e) {
      if (request !== version.current) return
      setData(undefined)
      setSheet(undefined)
      setError(errorText(e))
    }
  }, [])

  // Drop expired statuses and invitations even between polls. Count down from the server's clock so a
  // device set to a different time can't extend visibility. Only the next expiry needs a timer.
  useEffect(() => {
    if (!data) return
    const next = Math.min(data.inviteExpires ?? Infinity, data.campus?.expires ?? Infinity, ...data.friends.map(p => p.campus?.expires ?? Infinity))
    if (!Number.isFinite(next)) return
    const delay = next - data.serverNow - (Date.now() - data.requestedAt)
    const timer = window.setTimeout(() => {
      setData(current => current !== data ? current : {
        ...data,
        inviteExpires: data.inviteExpires === next ? null : data.inviteExpires,
        inviteReusable: data.inviteExpires !== next && data.inviteReusable,
        campus: data.campus?.expires === next ? null : data.campus,
        friends: data.friends.map(p => p.campus?.expires === next ? { ...p, campus: null } : p),
      })
    }, Math.max(0, delay))
    return () => window.clearTimeout(timer)
  }, [data])

  // Two friends scanning a code together should see the request while the code is still open.
  const scanning = sheet === 'invite' && !!invite && !!data?.inviteExpires
  useEffect(() => {
    const refresh = () => { if (!document.hidden) void load() }
    refresh()
    const timer = window.setInterval(refresh, scanning ? 5000 : 30000)
    document.addEventListener('visibilitychange', refresh)
    return () => {
      window.clearInterval(timer)
      document.removeEventListener('visibilitychange', refresh)
    }
  }, [load, scanning])

  async function run(action: () => Promise<unknown>, message?: string) {
    setBusy(true)
    version.current++
    try {
      await action()
      if (message) toast.show(message)
      await load()
    } catch (e) {
      toast.show(errorText(e))
      await load()
    } finally {
      setBusy(false)
    }
  }

  function openInvite() {
    if (!data?.inviteReusable || invite) return setSheet('invite')
    void run(async () => {
      try { setInvite(await api.get<Invite>(root + '/invite')) }
      finally { setSheet('invite') }
    })
  }

  function createInvite(reusable: boolean) {
    void run(async () => {
      const next = await api.post<Invite>(root + '/invite' + (reusable ? '?reusable=true' : ''))
      setInvite(next)
    })
  }

  function block(person: Person) {
    void run(async () => {
      const { groups } = await api.get<{ groups: Group[] }>(root + '/' + person.id + '/overlap')
      setSheet(undefined)
      setDecision({ person, groups })
    })
  }

  function remove(person: Person, state: 'pending' | 'blocked', message: string) {
    void run(() => api.del(root + '/' + person.id + '?state=' + state), message)
  }

  const dismiss = () => navigate('/connections', { replace: true })
  const close = () => setSheet(undefined)
  const selected = data?.friends.find(p => p.id === sheet)
  const currentBreaks = data?.friends.filter(p => p.sharedBreak && minutes(p.sharedBreak.start) <= data.minute &&
    minutes(p.sharedBreak.end) > data.minute).sort((a, b) => b.sharedBreak!.end.localeCompare(a.sharedBreak!.end)) ?? []
  const paused = data?.pause !== 'off'
  return (
    <div className="min-h-dvh bg-cream text-navy">
      <div className="mx-auto flex max-w-[480px] flex-col gap-6 px-6 pt-[max(1.75rem,env(safe-area-inset-top))] pb-10">
        <ConnectionsHeader />
        <ErrorText>{error}</ErrorText>
        {!data ? error ? <Button onClick={load}>Try again</Button> : <Sk className="h-40 rounded-[20px]" /> :
          <fieldset disabled={busy} className="flex min-w-0 flex-col gap-6">
            {token && <ReceivedInvite key={token} token={token} alias={data.alias} onDismiss={dismiss}
              onSent={() => { dismiss(); toast.show('Request sent'); void load() }} />}
            {!data.alias ? <AliasForm save={alias => run(() => api.put(root + '/profile', { alias, pause: 'off' }))} /> : <>
              <section className="rounded-[24px] bg-navy px-5 pt-5 text-cream">
                <div className="flex flex-wrap items-center justify-between gap-3 pb-4">
                  <button type="button" title="Change alias" aria-haspopup="dialog"
                    className="press min-h-12 max-w-full rounded-lg text-left" onClick={() => setSheet('alias')}>
                    <span className="sr">Change alias. </span>
                    <span className="label flex items-center gap-1.5 text-[11px] text-ice">Your alias
                      <svg aria-hidden="true" viewBox="0 0 24 24" className="size-4" fill="none" stroke="currentColor" strokeWidth="2.4" strokeLinecap="round" strokeLinejoin="round">
                        <path d="m15 5 4 4M4 16 17 3a2.8 2.8 0 0 1 4 4L8 20l-5 1 1-5Z" />
                      </svg>
                    </span>
                    <span className="display mt-1 block text-[clamp(23px,7.5vw,30px)] leading-none tracking-[-0.02em] wrap-anywhere">{data.alias}</span>
                  </button>
                  <Button variant="sky" aria-label="Invite a friend" className="px-4! enabled:text-[color:var(--p-navy)]" onClick={openInvite}>
                    <svg aria-hidden="true" width="19" height="19" viewBox="0 0 20 20" fill="none" stroke="currentColor" strokeWidth="2.2" strokeLinejoin="round">
                      <path d="M2 2h6v6H2zm10 0h6v6h-6zM2 12h6v6H2zm9 0h3v3h4m-6 1v3m6-8v2m-3 5h4" />
                    </svg>
                    Invite
                  </Button>
                </div>
                <CampusButton status={data.campus} paused={paused} onClick={() => setSheet(paused ? 'pause' : 'campus')} />
                <button className="press flex min-h-[54px] w-full items-center gap-2 py-2 text-left text-[15px] font-bold" onClick={() => setSheet('pause')}>
                  <svg viewBox="0 0 24 24" aria-hidden="true" className="size-5 shrink-0" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round">
                    <path d="M3 3l18 18M10 5.3q7-2 12 6.7-1 2-3 4M6 6.5Q3 9 2 12q6 10 15 5M10 10a3 3 0 0 0 4 4" />
                  </svg>
                  Invisible mode
                  <span className="ml-auto text-right text-ice">{data.pause === 'today' ? 'Today' : paused ? 'On' : 'Off'}</span>
                  <Icon name="back" className="size-4 rotate-180" />
                </button>
              </section>

              {data.incoming.length > 0 && <section className={card}>
                <h2 className={heading}>Requests ({data.incoming.length})</h2>
                <p className={hint}>Aliases can repeat. Check the request number with your friend. Accepting shares your breaks. You choose who sees each status.</p>
                {data.incoming.map(p => <div key={p.id} className="border-t border-navy/10 pt-3">
                  <strong className="text-lg">{p.alias}</strong> <span className="label text-xs text-muted">#{p.id}</span>
                  <div className="mt-2 flex flex-wrap gap-1 [&>button]:px-3">
                    <Button size="sm" onClick={() => run(() => api.post(root + '/' + p.id + '/accept'), 'Connected')}>Accept</Button>
                    <Button size="sm" variant="secondary" onClick={() => remove(p, 'pending', 'Declined')}>Decline</Button>
                    <Button size="sm" variant="danger" onClick={() => block(p)}>Block</Button>
                  </div>
                </div>)}
              </section>}

              {data.friends.length > 0 ? <section className="flex flex-col gap-2.5">
                <div className="flex items-center justify-between gap-2">
                  <h2 className={heading}>Shared breaks</h2>
                  <span className="label text-[11px] text-muted">Today</span>
                </div>
                {paused ? <p className={hint}>Breaks and statuses are paused. Your groups and rides are unchanged.</p> :
                  !data.setupDone ? <Link className="font-bold underline" to="/setup">Finish timetable setup →</Link> :
                    <p className={hint}>Timetable gaps of 30+ minutes in Oman time. Friends may be off campus.</p>}
                {data.friends.map(p => <FriendRow key={p.id} person={p} minute={data.minute} paused={paused} onClick={() => setSheet(p.id)} />)}
              </section> : !data.incoming.length && !token && <section className={cx(card, 'text-center')}>
                <FriendsArt />
                <h2 className={heading}>{data.outgoing.length ? 'Waiting for a reply' : 'Find a break together'}</h2>
                <p className={hint}>{data.outgoing.length ? 'Once your friend accepts, you’ll see your next shared break here.' : 'Invite a friend to see when you both have 30 minutes between classes. Your full timetable stays private.'}</p>
              </section>}

              {data.outgoing.length > 0 && <section className={card}>
                <h2 className="text-lg font-extrabold">Sent requests</h2>
                <p className={hint}>Share the request number with your friend. Requests expire after 14 days.</p>
                {data.outgoing.map(p => <div key={p.id} className="flex flex-wrap items-center justify-between gap-1">
                  <strong>{p.alias} <span className="label text-xs text-muted">#{p.id}</span></strong>
                  <Button size="sm" variant="secondary" onClick={() => remove(p, 'pending', 'Request cancelled')}>Cancel</Button>
                </div>)}
              </section>}
              {data.blocked.length > 0 && <details className={card}>
                <summary className="cursor-pointer font-bold">Blocked ({data.blocked.length})</summary>
                <p className={cx(hint, 'mt-3')}>Unblocking allows new requests and shared groups. You’ll need a new invitation to reconnect.</p>
                {data.blocked.map(p => <div key={p.id} className="mt-3 flex items-center justify-between">
                  <strong>{p.alias}</strong><Button variant="secondary" size="sm" onClick={() => remove(p, 'blocked', 'Unblocked')}>Unblock</Button>
                </div>)}
              </details>}

              <InviteSheet open={sheet === 'invite'} onClose={() => { close(); void load() }} alias={data.alias}
                invite={data.inviteExpires ? invite : null} active={!!data.inviteExpires} reusable={data.inviteReusable} now={data.serverNow}
                requests={data.incoming.length} busy={busy} create={createInvite}
                revoke={() => run(async () => { await api.del(root + '/invite'); close() }, 'Link disabled')} />
              <Sheet open={sheet === 'alias'} onClose={close} label="Change alias">
                <AliasForm key={data.alias} current={data.alias} onClose={close} busy={busy}
                  save={alias => run(async () => { await api.put(root + '/alias', { alias, previousAlias: data.alias }); close() }, 'Alias updated')} />
              </Sheet>
              <Sheet open={sheet === 'campus' && !paused} onClose={close} label="Campus Mode">
                <CampusPicker status={data.campus} friends={data.friends} busy={busy} close={close}
                  save={post => run(async () => { await api.put(root + (post.friendIds ? '/campus/selected' : '/campus'), post); close() }, 'Status shared')}
                  clear={() => run(async () => { await api.del(root + '/campus'); close() }, 'Status cleared')} />
              </Sheet>
              <Sheet open={sheet === 'breaks' && !paused} onClose={close} label="Shared breaks now">
                <div className="flex items-center justify-between gap-2">
                  <h2 className={heading}>Shared breaks now</h2>
                  <button type="button" aria-label="Close" className="press grid size-11 shrink-0 place-items-center rounded-full bg-paper" onClick={close}><Icon name="x" /></button>
                </div>
                <p className={hint}>{currentBreaks.length ? 'Your timetable overlap with each friend. They may be off campus.' : 'No shared breaks right now.'}</p>
                {currentBreaks.map(p => <FriendRow key={p.id} person={p} minute={data.minute} paused={paused} onClick={() => setSheet(p.id)} />)}
              </Sheet>
              <Sheet open={sheet === 'pause'} onClose={close} label="Invisible mode">
                <h2 className={heading}>Invisible mode</h2>
                <p className={hint}>Turning this on clears your status and hides breaks and statuses both ways. Friends won’t see that you paused. Groups and car rides keep using your timetable.</p>
                {(Object.keys(choices) as Pause[]).map(value =>
                  <button key={value} disabled={busy} aria-pressed={data.pause === value}
                    className={cx('press flex min-h-14 items-center justify-between rounded-2xl px-4 text-left font-extrabold', data.pause === value ? 'bg-navy text-cream' : 'bg-paper')}
                    onClick={() => run(async () => { await api.put(root + '/profile', { pause: value }); close() }, value === 'off' ? 'Invisible mode off' : 'Invisible mode on')}>
                    {choices[value]} {data.pause === value && <Icon name="check" />}
                  </button>)}
                <Button variant="ghost" onClick={close}>Close</Button>
              </Sheet>
              <Sheet open={!!selected} onClose={close} label="Manage friend">
                {selected && <form key={selected.id} className="flex flex-col gap-4" onSubmit={e => {
                  e.preventDefault()
                  const nickname = new FormData(e.currentTarget).get('nickname')
                  void run(async () => { await api.put(root + '/' + selected.id + '/nickname', { nickname }); close() }, 'Nickname saved')
                }}>
                  <div className="flex items-center justify-between">
                  <div>
                    <h2 className={heading}>{selected.alias}</h2>
                    <p className="text-sm font-semibold text-muted">Connection #{selected.id}</p>
                  </div>
                    <button type="button" aria-label="Close" className="press grid size-11 place-items-center rounded-full bg-paper" onClick={close}><Icon name="x" /></button>
                  </div>
                  <TextField label="Private nickname · Only you see it" name="nickname" maxLength={30} defaultValue={selected.nickname ?? ''} placeholder={selected.alias} />
                  <Button busy={busy}>Save nickname</Button>
                  <div className="flex flex-wrap justify-center border-t border-navy/10 pt-2">
                    <Button type="button" disabled={busy} variant="ghost" onClick={() => { close(); setDecision({ person: selected }) }}>Remove</Button>
                    <Button type="button" disabled={busy} variant="danger" onClick={() => block(selected)}>Block</Button>
                  </div>
                </form>}
              </Sheet>
            </>}
          </fieldset>}
        {decision && <Confirm open title={(decision.groups ? 'Block ' : 'Remove ') + decision.person.alias + '?'}
          body={decision.groups ? <>
            <p>This ends the connection and prevents new requests and shared groups.</p>
            {!!decision.groups.length && <>
              <p className="mt-3 font-bold">You’ll also leave these groups and their ride plans.</p>
              <ul className="mt-2 list-inside list-disc">{decision.groups.map(g => <li className="wrap-anywhere" key={g.id}>{g.name}</li>)}</ul>
            </>}
          </> : 'You’ll stop sharing breaks and statuses. Your shared groups will stay the same.'}
          danger confirmLabel={decision.groups ? 'Block' : 'Remove'} onClose={() => setDecision(undefined)}
          onConfirm={async () => {
            const path = root + '/' + decision.person.id
            if (decision.groups) await api.post(path + '/block', { groupIds: decision.groups.map(g => g.id) })
            else await api.del(path + '?state=accepted')
            toast.show(decision.groups ? 'Blocked' : 'Friend removed')
            await load()
          }} />}
        <Toast toast={toast} className={cx('pointer-events-none inset-x-5 z-[60]! mx-auto max-w-[432px] rounded-[20px] bg-ice px-5 py-4 text-center font-extrabold shadow-lg',
          sheet === undefined ? 'bottom-[max(1.5rem,env(safe-area-inset-bottom))]' : 'top-[max(0.5rem,env(safe-area-inset-top))]')} />
      </div>
    </div>
  )
}
