import { useState } from 'react'
import { Button, Icon, TextField, cx } from '../components/ui'
import { fmtDuration } from '../lib/slots'
import { fmtRange, minutes } from '../lib/time'
import { FriendStatus, type CampusStatus } from './CampusMode'

export type Person = { id: number; alias: string }
export type Friend = Person & { nickname: string | null; sharedBreak: { start: string; end: string } | null; campus: CampusStatus | null }

const note = 'text-[15px] leading-snug font-semibold text-muted'

/** Two of the rounded timetable tiles from sign-in, meeting in the gap. */
export function FriendsArt({ onNavy = false }: { onNavy?: boolean }) {
  return (
    <svg aria-hidden="true" viewBox="0 0 224 122" className={onNavy ? 'w-full' : 'mx-auto w-[184px] max-w-full'}>
      <g fill="var(--p-navy)">
        <g transform="rotate(-12 79 62)">
          <rect x="37" y="22" width="84" height="84" rx="26" fill="var(--p-sky)" />
          <rect x="68" y="48" width="7" height="14" rx="3.5" />
          <rect x="93" y="48" width="7" height="14" rx="3.5" />
          <path d="M70 72q14 16 28 0" fill="none" stroke="var(--p-navy)" strokeWidth="5" strokeLinecap="round" />
        </g>
        <g transform="rotate(10 146 68)">
          <rect x="108" y="29" width="79" height="79" rx="25" fill="var(--p-navy)" stroke="var(--color-paper)" strokeWidth="5" />
          <g stroke="var(--p-cream)" strokeWidth="5" strokeLinecap="round" fill="none">
            <path d="M126 64q5-10 10 0m14 0q5-10 10 0M132 76q11 14 22 0" />
          </g>
        </g>
        <path fill={onNavy ? '#eca658' : 'var(--color-tan)'} d="M143 0q1 13 14 14-13 1-14 14-1-13-14-14 13-1 14-14M22 74q1 9 10 10-9 1-10 10-1-9-10-10 9-1 10-10" />
        <path d="m198 54 10-6m-8 17 12 1M29 33l-10-7m19-3-4-11" fill="none" stroke={onNavy ? 'var(--p-ice)' : 'var(--color-navy)'} strokeWidth="4" strokeLinecap="round" />
      </g>
    </svg>
  )
}

const suggestions = ['Sun', 'Moon', 'Sea', 'Sand', 'Sky', 'Star']
  .flatMap(start => ['leaf', 'beam', 'wave', 'bird', 'mist', 'rose'].map(end => start + end))

export function AliasForm({ save, current = '', onClose, busy = false }: {
  save: (alias: string) => void; current?: string; onClose?: () => void; busy?: boolean
}) {
  const [alias, setAlias] = useState(current)
  const valid = /^[A-Za-z]{3,8}$/.test(alias) && alias !== current
  const invalid = /[^A-Za-z]/.test(alias)
  function generate() {
    const choices = suggestions.filter(s => s !== alias && s !== current)
    setAlias(choices[Math.floor(Math.random() * choices.length)])
  }
  return (
    <form className={cx('flex flex-col gap-4', !current && 'rounded-[26px] bg-paper p-5')} onSubmit={e => { e.preventDefault(); if (valid && !busy) save(alias) }}>
      {current ? <>
        <div className="flex items-center justify-between gap-2">
          <h2 className="display text-[28px] leading-tight tracking-[-0.035em]">Change alias</h2>
          <button type="button" aria-label="Close" className="press grid size-11 shrink-0 place-items-center rounded-full bg-paper tint" onClick={onClose}><Icon name="x" /></button>
        </div>
        <p className={note}>Use a nickname instead of your real name. Your new alias will appear on friend lists, requests and active invitations.</p>
      </> : <>
        <FriendsArt />
        <div className="text-center">
          <h2 className="display text-[32px] leading-none tracking-[-0.04em]">Choose your alias</h2>
          <p className={cx(note, 'mt-2')}>Use a nickname instead of your real name. Friends see your alias, shared breaks and any status you choose to share.</p>
        </div>
      </>}
      <div>
        <TextField label="3–8 English letters" maxLength={8} autoComplete="off" spellCheck={false} value={alias} disabled={busy}
          onChange={e => setAlias(e.target.value)} invalid={invalid} placeholder="Sunbeam"
          trailing={<span className="label text-xs text-muted">{alias.length}/8</span>} />
        {invalid && <p role="alert" className="mt-1 text-sm font-bold text-alert">Use letters A–Z only.</p>}
        <button type="button" disabled={busy} className="press mx-auto mt-1 flex min-h-11 items-center justify-center gap-2 text-[15px] font-bold" onClick={generate}>
          <Icon name="redo" className="size-4" /> Generate an alias
        </button>
      </div>
      <Button busy={busy} disabled={!valid}>Save alias <Icon name={current ? 'check' : 'arrow'} /></Button>
      <p className="text-center text-sm font-semibold text-muted">{current ? 'Your friends, private nicknames and groups stay the same.' : 'Aliases can repeat. Groups work without one.'}</p>
    </form>
  )
}

export function FriendRow({ person, minute, paused, onClick }: { person: Friend; minute: number; paused: boolean; onClick: () => void }) {
  const { alias, nickname, sharedBreak: gap } = person
  const current = gap && minutes(gap.start) <= minute
  const name = nickname || alias
  return (
    <button type="button" onClick={onClick} className={cx('press flex min-h-[76px] w-full items-center gap-3 rounded-[20px] px-4 py-3.5 text-left', current ? 'bg-ice' : 'bg-paper')}>
      <span aria-hidden="true" className={cx('display grid size-11 shrink-0 place-items-center rounded-[15px] text-2xl', current ? 'bg-navy text-cream' : 'bg-ice text-navy')}>{Array.from(name)[0].toUpperCase()}</span>
      <span className="min-w-0 flex-1">
        <span className="block text-[19px] leading-tight font-extrabold wrap-anywhere">{name}</span>
        {(!paused || nickname) && <span className="mt-1 flex flex-wrap items-center gap-x-1.5 text-[14px] leading-snug font-semibold text-muted">
          {gap ? <>
            <span className="font-bold text-navy tabular-nums">{fmtRange(gap.start, gap.end)}</span>
            <span>· {fmtDuration(minutes(gap.end) - (current ? minute : minutes(gap.start)))}{current && ' left'}</span>
          </> : paused ? alias : 'No shared break'}
        </span>}
        {!paused && person.campus && <FriendStatus status={person.campus} />}
      </span>
      <Icon name="back" className="rotate-180" />
    </button>
  )
}
