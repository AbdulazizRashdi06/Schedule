import { Link } from 'react-router-dom'
import { Icon, cx } from '../components/ui'
import { fmtRange } from '../lib/time'
import { Sticker, type CampusStatus } from './CampusMode'
import { FriendsArt } from './FriendCards'
import type { FriendSummary, JoinedSummary } from './useTodayFriends'

const kinds = { coffee: 'Coffee', study: 'Study', lunch: 'Lunch', chill: 'Chill' }

function People() {
  return (
    <svg aria-hidden="true" viewBox="0 0 24 24" className="size-5 shrink-0" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round">
      <circle cx="8.5" cy="8" r="3.5" />
      <path d="M1.8 20v-1q0-4 5-4h3q5 0 5 4v1M15 4.7q5.8 3.4 0 6.5M17.8 15q4 0 4 4v1" />
    </svg>
  )
}

/** Use one sticker per visible activity, independent of friend count. No initials or aliases on Today. */
function Stack({ stickers }: { stickers: CampusStatus[] }) {
  if (!stickers.length) return <span className="w-[30cqw] shrink-0"><FriendsArt onNavy /></span>
  const tiles = [
    'z-30 -rotate-[8deg] bg-[var(--p-ice)]',
    'z-20 -translate-y-[0.85cqw] -rotate-1 bg-sky',
    'z-10 rotate-6 bg-paper',
    'rotate-12 bg-[color-mix(in_srgb,var(--p-sky)_70%,var(--p-paper))]',
  ]
  return (
    <span className="isolate flex shrink-0 pr-[1.5cqw]">
      {stickers.map(({ kind }, i) => (
        <span key={kind} className={cx('relative grid place-items-center rounded-[34%] ring-[0.65cqw] ring-navy',
          tiles[i], stickers.length === 1 ? 'size-[16cqw] rotate-[7deg]!' : stickers.length === 4 ? 'size-[12cqw]' : 'size-[13cqw]',
          i > 0 && '-ml-[3.45cqw] pl-[1.5cqw]')}>
          <Sticker kind={kind} className="w-[82%]" />
        </span>
      ))}
    </span>
  )
}

export function BreakCount({ summary }: { summary: JoinedSummary }) {
  const { count, stickers } = summary
  const noun = count === 1 ? 'friend' : 'friends'
  const description = stickers.map(s => kinds[s.kind]).join(', ')
  return (
    <Link to="/connections" state={{ action: 'breaks' }}
      className="press block border-b border-navy-line pt-4 pb-[3.4cqw]">
      <span className="label flex min-h-6 items-center gap-1.5 pr-[max(36cqw,125px)] @max-[340px]:[&>svg]:hidden text-[clamp(10px,3cqw,12px)] text-ice">
        <People /> Shared breaks now
      </span>
      <span className="mt-[2.5cqw] flex min-h-[18cqw] items-center justify-between gap-2">
        <span className={cx('display flex items-baseline gap-[3cqw] leading-none tracking-[-0.045em] text-sky',
          count >= 100 ? 'text-[9cqw]' : count >= 10 ? 'text-[9.9cqw]' : stickers.length === 4 ? 'text-[11.4cqw]' : stickers.length === 3 ? 'text-[13cqw]' : 'text-[14cqw]')}>
          <span className="text-[1.2em]">{count}</span> {noun}
        </span>
        <Stack stickers={stickers} />
        {description && <span className="sr"> · {description}</span>}
      </span>
    </Link>
  )
}

export function StatusShortcut({ summary }: { summary: JoinedSummary }) {
  const { campus, paused } = summary
  const status = campus ? kinds[campus.kind] : null
  return (
    <Link to="/connections" state={paused ? undefined : { action: 'campus' }}
      aria-label={paused ? 'Invisible mode is on' : status ? `Me · ${status}. My status. ${campus?.restricted ? 'Selected friends only' : 'All friends'}` : '+ Status. Set my status'}
      className="press absolute top-1.5 right-4 flex min-h-11 items-center rounded-full">
      <span className={cx('flex min-h-8 items-center gap-1 rounded-full bg-sky/20 px-2.5 text-[clamp(12px,3.6cqw,14px)] font-bold text-ice',
        campus && 'pl-1 text-cream @max-[340px]:gap-0.5 @max-[340px]:pr-2')}>
        {paused ? 'Invisible' : campus ? <>
          <Sticker className="size-6 rounded-full bg-ice p-0.5" kind={campus.kind} /> Me · {status}
          {campus.restricted && <svg aria-hidden="true" className="size-3.5" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.3"><rect x="5" y="10" width="14" height="11" rx="3" /><path d="M8 10V7a4 4 0 1 1 8 0v3" /></svg>}
        </> : '+ Status'}
      </span>
    </Link>
  )
}

export function ConnectionsHint({ summary }: { summary: FriendSummary }) {
  const invite = !summary.joined || !summary.hasFriends
  const next = summary.joined && !summary.paused ? summary.next : null
  return (
    <Link to="/connections" className="press flex min-h-16 items-center gap-2.5 border-t border-navy-line pt-2 pb-2.5">
      {invite ? <span className="-ml-1 w-[18cqw] shrink-0"><FriendsArt onNavy /></span> :
        <span className="grid size-10 shrink-0 place-items-center rounded-[14px] bg-sky/20 text-ice"><People /></span>}
      <span className="min-w-0 flex-1">
        <span className="block text-[18px] leading-tight font-extrabold tracking-tight">{!summary.joined ? 'Try Connections' : 'Connections'}</span>
        <span className="block text-[14px] leading-tight font-semibold text-ice">
          {!summary.joined ? 'Find shared breaks with friends' : invite ? 'Invite a friend to share breaks' :
            summary.paused ? 'Manage sharing' : next ? `Next shared break · ${fmtRange(next.start, next.end)}` : 'See friends and their statuses'}
        </span>
      </span>
      <Icon name="back" className="size-[18px] shrink-0 rotate-180" />
    </Link>
  )
}
