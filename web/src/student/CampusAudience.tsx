import { useState } from 'react'
import { Button, Icon, TextField, cx } from '../components/ui'
import type { Friend } from './FriendCards'

/** A draft selection. Only accepted link IDs can leave the picker, even if the list refreshes. */
export default function CampusAudience({ friends, initial, back, done }: {
  friends: Friend[]; initial: number[] | null
  back: () => void; done: (ids: number[]) => void
}) {
  const [picked, setPicked] = useState(() => new Set(initial))
  const [search, setSearch] = useState('')
  const filterable = friends.length > 6
  const query = filterable ? search.trim().toLowerCase() : ''
  const selected = friends.filter(friend => picked.has(friend.id))
  const matches = friends.filter(f => [f.alias, f.nickname, '#' + f.id].some(value => value?.toLowerCase().includes(query)))
    .sort((a, b) => (a.nickname || a.alias).localeCompare(b.nickname || b.alias) || a.id - b.id)

  function toggle(id: number) {
    setPicked(prev => {
      const next = new Set(prev)
      if (next.has(id)) next.delete(id)
      else next.add(id)
      return next
    })
  }

  return (
    <>
      <div className="flex shrink-0 items-center gap-3">
        <button type="button" aria-label="Back to Campus Mode" autoFocus
          className="press grid size-11 shrink-0 place-items-center rounded-full bg-paper tint" onClick={back}>
          <Icon name="back" />
        </button>
        <h2 className="display text-[26px] leading-tight tracking-[-0.035em]">Selected friends</h2>
      </div>
      <p className="text-[15px] leading-snug font-semibold text-muted">
        {friends.length === 0 ? 'Invite a friend first. Once they accept, you can choose them here.'
          : 'Only the friends you pick see this status. Your list stays private.'}
      </p>
      {filterable && <TextField type="search" label="Search your friends" hideLabel placeholder="Find a friend" autoComplete="off"
        boxClassName="[&>input]:h-full" value={search} onChange={e => setSearch(e.currentTarget.value)} />}
      <div role="group" aria-label="Friends who can see this status"
        className={cx('flex flex-col gap-2 overflow-y-auto overscroll-contain rounded-[20px] p-1', friends.length > 0 && 'min-h-20')}>
        {matches.map(f => {
          const name = f.nickname || f.alias
          const checked = picked.has(f.id)
          return (
            <button key={f.id} type="button" role="checkbox" aria-checked={checked} onClick={() => toggle(f.id)}
              className={cx('press flex min-h-16 shrink-0 items-center gap-3 rounded-[18px] px-3.5 py-2.5 text-left', checked ? 'bg-ice' : 'bg-paper')}>
              <span aria-hidden="true" className="display grid size-10 shrink-0 place-items-center rounded-[14px] bg-navy text-xl text-cream">
                {Array.from(name)[0].toUpperCase()}
              </span>
              <span className="min-w-0 flex-1">
                <span className="block text-[17px] leading-tight font-extrabold wrap-anywhere">{name}</span>
                <span className="mt-0.5 block text-sm font-semibold text-muted">
                  {f.nickname && <>{f.alias} · </>}<span className="sr">Connection number </span>#{f.id}
                </span>
              </span>
              <span aria-hidden="true" className={cx('grid size-6 shrink-0 place-items-center rounded-full',
                checked ? 'bg-navy text-cream' : 'border-2 border-navy/45')}>
                {checked && <Icon name="check" className="size-4" strokeWidth={3} />}
              </span>
            </button>
          )
        })}
        {query && !matches.length && <p className="py-3 text-center text-sm font-semibold text-muted">No matching friends.</p>}
      </div>
      {friends.length > 0 ?
        <Button className="shrink-0" disabled={selected.length === 0} onClick={() => done(selected.map(f => f.id))}>
          {selected.length ? `Done · ${selected.length} selected` : 'Select at least one friend'}
        </Button> :
        <Button className="shrink-0" onClick={back}>Back to status</Button>}
    </>
  )
}
