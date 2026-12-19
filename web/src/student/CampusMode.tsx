import { useRef, useState } from 'react'
import { Button, ErrorText, Icon, cx } from '../components/ui'
import { campusTime, clock, nowMinutes } from '../lib/slots'
import { fmtTime } from '../lib/time'
import CampusAudience from './CampusAudience'
import type { Friend } from './FriendCards'

const labels = {
  coffee: 'Up for coffee',
  study: 'Study together?',
  lunch: 'Lunch anyone?',
  chill: 'Chilling',
}
const durations = [
  { minutes: 30, label: '30 min' },
  { minutes: 60, label: '1 hour' },
  { minutes: 120, label: '2 hours' },
]
type Kind = keyof typeof labels
export type CampusStatus = { kind: Kind; expires: number }
export type OwnCampusStatus = CampusStatus & { friendIds: number[] | null }
type CampusPost = { kind: Kind; minutes: number; friendIds: number[] | null; previousFriendIds: number[] | null }

function audience(ids: number[] | null) {
  return ids ? `Only ${ids.length} ${ids.length === 1 ? 'friend' : 'friends'}` : 'All friends'
}

function recipientSummary(selected: Friend[], friends: Friend[]) {
  const names = selected.slice(0, 2).map(f => {
    const name = f.nickname || f.alias
    const duplicate = friends.some(p => p.id !== f.id && (p.nickname || p.alias).toLowerCase() === name.toLowerCase())
    return duplicate ? `${name} #${f.id}` : name
  })
  return names.join(', ') + (selected.length > 2 ? ` +${selected.length - 2} more` : '')
}

function until(expires: number) {
  return fmtTime(clock(nowMinutes(campusTime(new Date(expires)))))
}

// Small illustrations use the student's own accent palette, even on dark cards.
export function Sticker({ kind, className }: { kind?: Kind; className: string }) {
  return (
    <svg aria-hidden="true" className={cx('shrink-0', className)} viewBox="0 0 48 48" fill="var(--p-paper)"
      stroke="var(--p-navy)" strokeWidth="2.6" strokeLinecap="round" strokeLinejoin="round">
      {!kind && <>
        <path d="M37 22v8a9 9 0 0 1-9 9H18L8 44v-9a10 10 0 0 1-3-7V17a9 9 0 0 1 9-9h10" />
        <path d="M14 20v3m11-3v3m-10 5q5 5 10 0" fill="none" />
        <path d="M36 3q1 9 9 10-8 1-9 10-1-9-10-10 9-1 10-10Z" fill="var(--p-sky)" />
      </>}
      {kind === 'coffee' && <>
        <path d="M33 19h5a6 6 0 0 1 0 12h-6" fill="none" strokeWidth="4" />
        <path d="M6 16h29v10a14 14 0 0 1-14 14h-1A14 14 0 0 1 6 26Z" />
        <path d="M13 24v2m14-2v2m-10 4q3 4 6 0M14 11c-4-3 3-5 0-8m9 8c-4-3 3-5 0-8" fill="none" />
        <path d="M4 40h36" strokeWidth="3" />
      </>}
      {kind === 'study' && <>
        <path d="M4 12q12-4 20 3 8-7 20-3v27q-12-4-20 3-8-7-20-3Z" fill="var(--p-sky)" />
        <path d="M7 7q10-2 17 4 7-6 17-4v27q-10-2-17 4-7-6-17-4Zm17 4v27" />
        <path d="M12 15h6m-6 6h6m-6 6h4m14-13v12l3-3 3 3V12" fill="var(--p-sky)" />
      </>}
      {kind === 'lunch' && <>
        <path d="M6 29h36v5a7 7 0 0 1-7 7H13a7 7 0 0 1-7-7Z" />
        <rect x="4" y="24" width="40" height="9" rx="4.5" fill="var(--p-sky)" />
        <path d="M7 19h34v5H27l-6 6-6-6H7Z" />
        <path d="M5 20C5 1 43 1 43 20Zm11-7h.3m7-2h.3m7 2h.3" />
      </>}
      {kind === 'chill' && <>
        <path d="M11 12c5-4 9 0 13 0s8-4 13 0c5 3 9 22 6 25-4 5-10-5-14-5H19c-4 0-10 10-14 5-3-3 1-22 6-25Z" />
        <path d="M11 22h9m-4.5-4.5v9" strokeWidth="3.3" />
        <circle cx="30" cy="24" r="2.25" fill="var(--p-sky)" />
        <circle cx="36" cy="19" r="2.25" fill="var(--p-sky)" />
      </>}
    </svg>
  )
}

export function CampusButton({ status, paused, onClick }: {
  status: OwnCampusStatus | null; paused: boolean; onClick: () => void
}) {
  return (
    <button type="button" aria-haspopup="dialog" onClick={onClick}
      className="press flex w-full items-center gap-3 rounded-[18px] bg-ice px-3.5 py-3 text-left text-navy max-[360px]:gap-2 max-[360px]:px-2.5">
      <Sticker kind={status?.kind} className="size-10 max-[360px]:size-8" />
      <span className="min-w-0 flex-1">
        <span className="block text-[17px] leading-tight font-extrabold">Campus Mode</span>
        <span className="mt-0.5 flex flex-wrap gap-x-1 text-sm leading-snug font-semibold text-muted">
          {paused ? 'Paused by Invisible mode' : status ? <><span>{labels[status.kind]}</span><span className="whitespace-nowrap">until {until(status.expires)}</span></> : 'Set a status'}
        </span>
        {!paused && status && <span className="mt-0.5 block text-[13px] leading-tight font-bold">{audience(status.friendIds)}</span>}
      </span>
      <Icon name="back" className="size-4 rotate-180" />
    </button>
  )
}

export function FriendStatus({ status }: { status: CampusStatus }) {
  return (
    <span className="mt-2 flex items-center gap-2 text-[14px] leading-tight">
      <span className="grid size-8 shrink-0 place-items-center rounded-[10px] bg-[var(--p-ice)]">
        <Sticker kind={status.kind} className="size-6" />
      </span>
      <span className="flex flex-wrap items-baseline gap-x-1.5 gap-y-0.5">
        <span className="font-extrabold">{labels[status.kind]}</span>
        <span className="whitespace-nowrap font-semibold text-muted">until {until(status.expires)}</span>
      </span>
    </span>
  )
}

export function CampusPicker({ status, friends, busy, close, save, clear }: {
  status: OwnCampusStatus | null; friends: Friend[]; busy: boolean; close: () => void
  save: (post: CampusPost) => void; clear: () => void
}) {
  const [choice, setChoice] = useState(status?.kind)
  const [minutes, setMinutes] = useState(30)
  // Keep the audience the student actually opened, even as the page polls in the background.
  const [previousFriendIds] = useState(status?.friendIds ?? null)
  const [friendIds, setFriendIds] = useState(previousFriendIds)
  const [choosing, setChoosing] = useState(false)
  const pickButton = useRef<HTMLButtonElement>(null)
  const changed = previousFriendIds?.join() !== status?.friendIds?.join()
  const ids = new Set(friendIds)
  const selected = friends.filter(f => ids.has(f.id))
  const missing = friendIds !== null && (!selected.length || selected.length !== friendIds.length)
  function back() {
    setChoosing(false)
    requestAnimationFrame(() => pickButton.current?.focus({ preventScroll: true }))
  }
  if (choosing) return <CampusAudience friends={friends} initial={friendIds} back={back} done={ids => { setFriendIds(ids); back() }} />

  return (
    <>
      <div className="flex items-center justify-between gap-2">
        <h2 className="display text-[28px] leading-tight tracking-[-0.035em]">Campus Mode</h2>
        <button type="button" aria-label="Close" className="press grid size-11 shrink-0 place-items-center rounded-full bg-paper tint" onClick={close}><Icon name="x" /></button>
      </div>
      <p className="text-[15px] leading-snug font-semibold text-balance text-muted">Choose who sees this status. Classy doesn’t track your location.</p>
      <div role="group" aria-label="Status" className="mt-1 grid grid-cols-2 gap-2.5">
        {(Object.keys(labels) as Kind[]).map(kind =>
          <button key={kind} type="button" aria-pressed={choice === kind} disabled={busy} onClick={() => setChoice(kind)}
            className={cx('press relative flex min-h-[clamp(80px,14dvh,104px)] flex-col items-center justify-center gap-1.5 rounded-[20px] px-1.5 py-2 text-[15px] leading-tight font-extrabold',
              choice === kind ? 'bg-ice ring-2 ring-inset ring-navy' : 'bg-paper')}>
            <Sticker kind={kind} className="size-[clamp(36px,6.4dvh,48px)] rounded-2xl bg-[var(--p-ice)] p-1" />
            {labels[kind]}
            {choice === kind && <span className="absolute top-2 right-2 grid size-5 place-items-center rounded-full bg-navy text-cream"><Icon name="check" className="size-3.5" strokeWidth={3} /></span>}
          </button>)}
      </div>
      <p className="label mt-1 text-[11px] text-muted" id="campus-audience">Share with</p>
      <div role="group" aria-labelledby="campus-audience" className="grid shrink-0 grid-cols-[0.8fr_1.2fr] gap-2 max-[360px]:[&>button]:text-sm">
        <button type="button" aria-pressed={friendIds === null} disabled={busy} onClick={() => setFriendIds(null)}
          className={cx('press min-h-11 rounded-full px-2 text-[15px] font-extrabold', friendIds === null ? 'bg-navy text-cream' : 'bg-paper')}>
          All friends
        </button>
        <button type="button" ref={pickButton} aria-pressed={friendIds !== null} disabled={busy} onClick={() => setChoosing(true)}
          className={cx('press flex min-h-11 items-center justify-center gap-1 rounded-full px-1 text-[15px] font-extrabold', friendIds ? 'bg-navy text-cream' : 'bg-paper')}>
          {friendIds ? audience(friendIds) : 'Selected friends'} <Icon name="back" className="size-4 shrink-0 rotate-180" />
        </button>
      </div>
      {changed ? <ErrorText>Your audience changed. Reopen Campus Mode to review it.</ErrorText> :
        missing ? <ErrorText>Your friend list changed. Review your selection.</ErrorText> :
          <p className="text-sm leading-snug font-semibold wrap-anywhere text-muted">
            {friendIds ? recipientSummary(selected, friends)
              : 'Includes friends you add before this status expires.'}
          </p>}
      <p className="label mt-2 text-[11px] text-muted" id="campus-duration">{status ? 'Reset timer to' : 'Share for'}</p>
      <div role="group" aria-labelledby="campus-duration" className="mb-2 grid grid-cols-3 gap-2">
        {durations.map(d =>
          <button key={d.minutes} type="button" aria-pressed={minutes === d.minutes} disabled={busy} onClick={() => setMinutes(d.minutes)}
            className={cx('press min-h-11 rounded-full text-[15px] font-extrabold', minutes === d.minutes ? 'bg-navy text-cream' : 'bg-paper')}>
            {d.label}
          </button>)}
      </div>
      <div className={cx('grid shrink-0 gap-2', status && 'grid-cols-2 [&>button]:px-2 [&>button]:text-[15px]')}>
        {status && <Button variant="secondary" disabled={busy} onClick={clear}>Clear status</Button>}
        <Button variant="sky" className="enabled:text-[color:var(--p-navy)]" disabled={!choice || busy || missing || changed}
          onClick={() => choice && save({ kind: choice, minutes, friendIds, previousFriendIds })}>
          {status ? 'Update status' : 'Share status'}
        </Button>
      </div>
    </>
  )
}
